using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookFlow.Api.Tests.TestDoubles;
using BookFlow.Application.Models.Auth;
using BookFlow.Domain.Entities;
using BookFlow.Domain.Enums;
using BookFlow.Infrastructure.Identity;
using BookFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BookFlow.Api.Tests.Integration;

public sealed class AdminMetricsFactory : BookFlowAuthTestFactory
{
    public ConcurrentQueue<string> Commands { get; } = new();
    public Func<DbCommand, Task>? BeforeNonQuery { get; set; }
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<BookFlowDbContext>>();
            services.AddDbContext<BookFlowDbContext>(options => options.UseSqlServer(ConnectionString).AddInterceptors(new Capture(this)));
        });
    }

    private sealed class Capture(AdminMetricsFactory factory) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            factory.Commands.Enqueue(command.CommandText);
            return ValueTask.FromResult(result);
        }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            factory.Commands.Enqueue(command.CommandText);
            if (factory.BeforeNonQuery is { } before) await before(command);
            return result;
        }
    }
}

public class AdminMetricsTests(AdminMetricsFactory factory) : IClassFixture<AdminMetricsFactory>
{
    private const string Route = "/api/v1/admin/metrics";
    private const string Password = "SecurePassword123!";

    [Fact]
    public async Task AdminGetsGlobalCounts_OwnerForbidden_AnonymousUnauthorized()
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roles.RoleExistsAsync("Admin")) Assert.True((await roles.CreateAsync(new IdentityRole("Admin"))).Succeeded);
        var email = $"t47-{Guid.NewGuid():N}@example.com";
        var admin = new ApplicationUser { Email = email, UserName = email };
        Assert.True((await users.CreateAsync(admin, Password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(admin, "Admin")).Succeeded);
        var client = await Login(email);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync(Route)).StatusCode);
        AssertCounts(await client.GetAsync(Route), 0, 0, 0, 0);

        var first = await Owner();
        var second = await Owner();
        Assert.Equal(HttpStatusCode.Forbidden, (await first.Client.GetAsync(Route)).StatusCode);
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        (await db.Businesses.SingleAsync(b => b.Id == second.Id)).IsActive = false;
        await Seed(db, first.Id, [AppointmentStatus.Pending, AppointmentStatus.Confirmed]);
        await Seed(db, second.Id, [AppointmentStatus.Completed, AppointmentStatus.Cancelled]);
        await db.SaveChangesAsync();
        factory.Commands.Clear();
        var response = await client.GetAsync(Route);
        AssertCounts(response, 2, 1, 2, 4);
        var counts = factory.Commands.Where(sql => sql.Contains("COUNT(", StringComparison.OrdinalIgnoreCase)).ToArray();
        Assert.Equal(4, counts.Length);
        Assert.Contains(counts, sql => sql.Contains("[Businesses]") && sql.Contains("[IsActive]"));
        Assert.Contains(counts, sql => sql.Contains("[Customers]"));
        Assert.Contains(counts, sql => sql.Contains("[Appointments]"));
    }

    private static void AssertCounts(HttpResponseMessage response, int businesses, int active, int customers, int appointments)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = JsonDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement;
        Assert.Equal(new[] { "activeBusinesses", "totalAppointments", "totalCustomers", "totalRegisteredBusinesses" },
            json.EnumerateObject().Select(p => p.Name).OrderBy(x => x).ToArray());
        Assert.Equal(businesses, json.GetProperty("totalRegisteredBusinesses").GetInt32());
        Assert.Equal(active, json.GetProperty("activeBusinesses").GetInt32());
        Assert.Equal(customers, json.GetProperty("totalCustomers").GetInt32());
        Assert.Equal(appointments, json.GetProperty("totalAppointments").GetInt32());
    }

    private async Task<HttpClient> Login(string email)
    {
        var client = factory.CreateDefaultClient(new TestCsrfClientHandler());
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = email, Password = Password });
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Add("Cookie", login.Headers.GetValues("Set-Cookie").First(s => s.StartsWith(".AspNetCore.Identity.Application=")).Split(';')[0]);
        return client;
    }

    private async Task<(HttpClient Client, Guid Id)> Owner()
    {
        var email = $"t47-{Guid.NewGuid():N}@example.com";
        var registration = factory.CreateDefaultClient(new TestCsrfClientHandler());
        (await registration.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest { Email = email, Password = Password, BusinessName = "Metrics" })).EnsureSuccessStatusCode();
        var client = await Login(email);
        var me = await client.GetFromJsonAsync<AuthMeResponse>("/api/v1/auth/me");
        return (client, me!.BusinessId!.Value);
    }

    private static async Task Seed(BookFlowDbContext db, Guid businessId, AppointmentStatus[] statuses)
    {
        var customer = new Customer { Id = Guid.NewGuid(), BusinessId = businessId, Name = "Customer", NormalizedPhone = "+15551234567", IsPhoneValid = true };
        var service = new Service { Id = Guid.NewGuid(), BusinessId = businessId, Name = "Service", DurationMinutes = 30, Price = 10 };
        db.Customers.Add(customer);
        db.Services.Add(service);
        foreach (var status in statuses)
        {
            var id = Guid.NewGuid();
            var start = DateTime.UtcNow.AddDays((int)status + 1);
            db.Appointments.Add(new Appointment { Id = id, BusinessId = businessId, CustomerId = customer.Id, ServiceId = service.Id,
                ReferenceCode = id.ToString("N"), StartTime = start, EndTime = start.AddMinutes(30), Status = status,
                ServiceNameSnapshot = "Service", ServicePriceSnapshot = 10, ServiceDurationSnapshot = 30 });
        }
        await Task.CompletedTask;
    }
}
