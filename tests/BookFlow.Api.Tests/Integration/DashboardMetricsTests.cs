using System.Net;
using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Net.Http.Json;
using System.Text.Json;
using BookFlow.Api.Tests.TestDoubles;
using BookFlow.Application.Models.Auth;
using BookFlow.Domain.Entities;
using BookFlow.Domain.Enums;
using BookFlow.Infrastructure.Persistence;
using BookFlow.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookFlow.Api.Tests.Integration;

public sealed class DashboardMetricsFactory : BookFlowAuthTestFactory
{
    public ConcurrentQueue<string> Commands { get; } = new();
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<BookFlowDbContext>>();
            services.AddDbContext<BookFlowDbContext>(options => options.UseSqlServer(ConnectionString).AddInterceptors(new CommandCapture(Commands)));
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(new FixedClock());
        });
    }
    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2030, 6, 1, 0, 30, 0, TimeSpan.Zero);
    }
    private sealed class CommandCapture(ConcurrentQueue<string> commands) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            commands.Enqueue(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }
}

public class DashboardMetricsTests(DashboardMetricsFactory factory) : IClassFixture<DashboardMetricsFactory>
{
    private const string Route = "/api/v1/dashboard/metrics";
    private static int ip;

    [Fact]
    public async Task MetricsAreTenantScopedAndRespectBoundariesAndStatuses()
    {
        var a = await Owner();
        var b = await Owner();
        var empty = await Owner();
        await Seed(a.Id, "UTC", [
            (Guid.NewGuid(), "2030-05-31T23:59:59Z", AppointmentStatus.Completed),
            (Guid.NewGuid(), "2030-06-01T00:00:00Z", AppointmentStatus.Pending),
            (Guid.NewGuid(), "2030-06-01T00:30:00Z", AppointmentStatus.Confirmed),
            (Guid.NewGuid(), "2030-06-01T01:00:00Z", AppointmentStatus.Pending),
            (Guid.NewGuid(), "2030-06-01T02:00:00Z", AppointmentStatus.Cancelled),
            (Guid.NewGuid(), "2030-06-01T03:00:00Z", AppointmentStatus.Completed),
            (Guid.NewGuid(), "2030-06-02T00:00:00Z", AppointmentStatus.Confirmed),
            (Guid.NewGuid(), "2030-07-01T00:00:00Z", AppointmentStatus.Completed)]);
        await Seed(b.Id, "UTC", [(Guid.NewGuid(), "2030-06-01T01:00:00Z", AppointmentStatus.Pending),
            (Guid.NewGuid(), "2030-06-01T03:00:00Z", AppointmentStatus.Completed)]);
        factory.Commands.Clear();
        var result = await a.Client.GetFromJsonAsync<JsonElement>(Route);
        var counts = factory.Commands.Where(sql => sql.Contains("COUNT(", StringComparison.OrdinalIgnoreCase)).ToArray();
        Assert.Equal(4, counts.Length);
        Assert.All(counts, sql => Assert.Contains("BusinessId", sql, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(4, result.EnumerateObject().Count());
        Assert.Equal(4, result.GetProperty("todayAppointments").GetInt32());
        Assert.Equal(2, result.GetProperty("upcomingAppointments").GetInt32());
        Assert.Equal(1, result.GetProperty("totalCustomers").GetInt32());
        Assert.Equal(3, result.GetProperty("completedAppointments").GetInt32());
        var other = await b.Client.GetFromJsonAsync<JsonElement>(Route);
        Assert.Equal(2, other.GetProperty("todayAppointments").GetInt32());
        Assert.Equal(1, other.GetProperty("upcomingAppointments").GetInt32());
        Assert.Equal(1, other.GetProperty("totalCustomers").GetInt32());
        Assert.Equal(1, other.GetProperty("completedAppointments").GetInt32());
        var zero = await empty.Client.GetFromJsonAsync<JsonElement>(Route);
        Assert.All(zero.EnumerateObject(), p => Assert.Equal(0, p.Value.GetInt32()));
        foreach (var key in new[] { "businessId", "tenantId", "ownerId" })
            Assert.Equal(HttpStatusCode.BadRequest, (await a.Client.GetAsync(Route + "?" + key + "=" + b.Id)).StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        (await db.Businesses.SingleAsync(x => x.Id == a.Id)).IsActive = false;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.OK, (await a.Client.GetAsync(Route)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync(Route)).StatusCode);
    }

    [Fact]
    public async Task AdminIsForbidden()
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roles.RoleExistsAsync("Admin")) Assert.True((await roles.CreateAsync(new IdentityRole("Admin"))).Succeeded);
        var email = $"t45admin-{Guid.NewGuid():N}@example.com";
        const string password = "SecurePassword123!";
        var admin = new ApplicationUser { Email = email, UserName = email };
        Assert.True((await users.CreateAsync(admin, password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(admin, "Admin")).Succeeded);
        using var client = factory.CreateDefaultClient(new TestCsrfClientHandler());
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Add("Cookie", login.Headers.GetValues("Set-Cookie").First(s => s.StartsWith(".AspNetCore.Identity.Application=")).Split(';')[0]);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Route)).StatusCode);
    }

    private async Task<(HttpClient Client, Guid Id)> Owner()
    {
        var client = factory.CreateDefaultClient(new TestCsrfClientHandler());
        var number = Interlocked.Increment(ref ip);
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, $"10.145.{number / 250 + 1}.{number % 250 + 1}");
        var email = $"t45_{Guid.NewGuid():N}@example.com";
        const string password = "SecurePassword123!";
        (await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest { Email = email, Password = password, BusinessName = "Directory" })).EnsureSuccessStatusCode();
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest { Email = email, Password = password });
        login.EnsureSuccessStatusCode();
        var cookie = login.Headers.GetValues("Set-Cookie").First(s => s.StartsWith(".AspNetCore.Identity.Application=", StringComparison.Ordinal)).Split(';')[0];
        client.DefaultRequestHeaders.Add("Cookie", cookie);
        var me = await client.GetFromJsonAsync<AuthMeResponse>("/api/v1/auth/me");
        return (client, me!.BusinessId!.Value);
    }

    private async Task Seed(Guid businessId, string zone, (Guid Id, string Start, AppointmentStatus Status)[] appointments)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        (await db.Businesses.SingleAsync(b => b.Id == businessId)).TimeZoneId = zone;
        var customer = new Customer { Id = Guid.NewGuid(), BusinessId = businessId, Name = "Customer", NormalizedPhone = "+15551234567", IsPhoneValid = true, Notes = "private-secret-notes" };
        var service = new Service { Id = Guid.NewGuid(), BusinessId = businessId, Name = "Current service", DurationMinutes = 30, Price = 10 };
        db.Customers.Add(customer);
        db.Services.Add(service);
        foreach (var (id, startText, status) in appointments)
        {
            var start = DateTime.Parse(startText, null, System.Globalization.DateTimeStyles.AdjustToUniversal);
            db.Appointments.Add(new Appointment { Id = id, BusinessId = businessId, CustomerId = customer.Id, ServiceId = service.Id,
                ReferenceCode = id.ToString("N"), StartTime = start, EndTime = start.AddMinutes(30), Status = status,
                ServiceNameSnapshot = "Historical service", ServicePriceSnapshot = 10, ServiceDurationSnapshot = 30 });
        }
        await db.SaveChangesAsync();
    }
}
