using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookFlow.Api.Tests.TestDoubles;
using BookFlow.Application.Models.Auth;
using BookFlow.Domain.Entities;
using BookFlow.Domain.Enums;
using BookFlow.Infrastructure.Persistence;
using BookFlow.Infrastructure.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BookFlow.Api.Tests.Integration;

public sealed class AppointmentDirectoryFactory : BookFlowAuthTestFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services => { services.RemoveAll<TimeProvider>(); services.AddSingleton<TimeProvider>(new FixedClock()); });
    }
    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2030, 6, 1, 0, 30, 0, TimeSpan.Zero);
    }
}

public class AppointmentDirectoryTests(AppointmentDirectoryFactory factory) : IClassFixture<AppointmentDirectoryFactory>
{
    private const string Route = "/api/v1/appointments";
    private static int ip;

    [Fact]
    public async Task Directory_UsesHistoricalPriceAndChangesEtagWhenSnapshotChanges()
    {
        var owner = await Owner();
        var id = Guid.NewGuid();
        await Seed(owner.Id, "UTC", [(id, "2024-02-29T10:00:00Z", AppointmentStatus.Pending)]);
        const string query = "?startDate=2024-02-29&endDate=2024-02-29";
        var initial = await owner.Client.GetAsync(Route + query);
        var initialTag = initial.Headers.ETag!.ToString();
        var initialJson = await initial.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(10m, initialJson.GetProperty("items")[0].GetProperty("servicePriceSnapshot").GetDecimal());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            (await db.Services.SingleAsync(s => s.BusinessId == owner.Id)).Price = 99.95m;
            await db.SaveChangesAsync();
        }
        var afterCatalogChange = await owner.Client.GetAsync(Route + query);
        Assert.Equal(initialTag, afterCatalogChange.Headers.ETag!.ToString());
        var unchanged = await afterCatalogChange.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(10m, unchanged.GetProperty("items")[0].GetProperty("servicePriceSnapshot").GetDecimal());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            (await db.Appointments.SingleAsync(a => a.Id == id)).ServicePriceSnapshot = 12.34m;
            await db.SaveChangesAsync();
        }
        var afterSnapshotChange = await owner.Client.GetAsync(Route + query);
        Assert.NotEqual(initialTag, afterSnapshotChange.Headers.ETag!.ToString());
        var changed = await afterSnapshotChange.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(12.34m, changed.GetProperty("items")[0].GetProperty("servicePriceSnapshot").GetDecimal());
    }

    [Fact]
    public async Task Directory_EnforcesTenantPrivacyOrderingSnapshotsAndEtags()
    {
        var a = await Owner();
        var b = await Owner();
        var first = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var second = Guid.Parse("00000000-0000-0000-0000-000000000002");
        await Seed(a.Id, "Asia/Kathmandu", [(first, "2024-02-28T18:15:00Z", AppointmentStatus.Pending),
            (second, "2024-02-28T18:15:00Z", AppointmentStatus.Confirmed),
            (Guid.NewGuid(), "2024-02-29T18:15:00Z", AppointmentStatus.Cancelled)]);
        await Seed(b.Id, "Asia/Kathmandu", [(Guid.NewGuid(), "2024-02-28T18:15:00Z", AppointmentStatus.Pending)]);
        var query = "?startDate=2024-02-29&endDate=2024-02-29&status=Pending&status=Confirmed&status=Pending&pageSize=1";
        var response = await a.Client.GetAsync(Route + query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("private-secret-notes", json);
        Assert.DoesNotContain("notes", json, StringComparison.OrdinalIgnoreCase);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(2, doc.RootElement.GetProperty("totalCount").GetInt32());
        var item = Assert.Single(doc.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal(first, item.GetProperty("id").GetGuid());
        Assert.Equal("Historical service", item.GetProperty("serviceNameSnapshot").GetString());
        var tag = response.Headers.ETag!.ToString();
        Assert.Matches("^\"[A-F0-9]{64}\"$", tag);
        var equivalent = await a.Client.GetAsync(Route + "?endDate=2024-02-29&startDate=2024-02-29&status=confirmed&status=pending&pageSize=1");
        Assert.Equal(tag, equivalent.Headers.ETag!.ToString());
        var page2 = await a.Client.GetFromJsonAsync<JsonElement>(Route + query + "&page=2");
        Assert.Equal(second, page2.GetProperty("items")[0].GetProperty("id").GetGuid());
        var empty = await a.Client.GetFromJsonAsync<JsonElement>(Route + query + "&page=2147483647");
        Assert.Equal(2, empty.GetProperty("totalCount").GetInt32());
        Assert.Empty(empty.GetProperty("items").EnumerateArray());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            var customer = await db.Customers.SingleAsync(c => c.BusinessId == a.Id);
            customer.Name = "Changed";
            await db.SaveChangesAsync();
        }
        var customerTag = (await a.Client.GetAsync(Route + query)).Headers.ETag!.ToString();
        Assert.NotEqual(tag, customerTag);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
            (await db.Appointments.SingleAsync(a => a.Id == first)).ServiceNameSnapshot = "Updated snapshot";
            await db.SaveChangesAsync();
        }
        Assert.NotEqual(customerTag, (await a.Client.GetAsync(Route + query)).Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Client.GetAsync(Route + "?businessId=" + b.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Client.GetAsync(Route + "?tenantId=" + b.Id)).StatusCode);
    }

    [Theory]
    [InlineData("?startDate=2024-01-01", HttpStatusCode.BadRequest)]
    [InlineData("?startDate=&endDate=", HttpStatusCode.BadRequest)]
    [InlineData("?startDate=2024-02-30&endDate=2024-03-01", HttpStatusCode.BadRequest)]
    [InlineData("?startDate=2024-02-02&endDate=2024-02-01", HttpStatusCode.BadRequest)]
    [InlineData("?startDate=2024-01-01&endDate=2025-01-01", HttpStatusCode.BadRequest)]
    [InlineData("?startDate=2024-01-01&endDate=2024-12-31&pageSize=100", HttpStatusCode.OK)]
    [InlineData("?pageSize=101", HttpStatusCode.BadRequest)]
    [InlineData("?page=0", HttpStatusCode.BadRequest)]
    [InlineData("?status=1", HttpStatusCode.BadRequest)]
    [InlineData("?status=Unknown", HttpStatusCode.BadRequest)]
    public async Task Validation(string query, HttpStatusCode expected)
    {
        var owner = await Owner();
        Assert.Equal(expected, (await owner.Client.GetAsync(Route + query)).StatusCode);
    }

    [Theory]
    [InlineData("America/New_York", "2024-03-10", "2024-03-10T05:00:00Z", "2024-03-11T04:00:00Z")]
    [InlineData("America/New_York", "2024-11-03", "2024-11-03T04:00:00Z", "2024-11-04T05:00:00Z")]
    [InlineData("Asia/Kathmandu", "2024-02-29", "2024-02-28T18:15:00Z", "2024-02-29T18:15:00Z")]
    [InlineData("Asia/Kathmandu", "2024-01-01", "2023-12-31T18:15:00Z", "2024-01-01T18:15:00Z")]
    public async Task LocalBoundaries(string zone, string day, string lowerText, string upperText)
    {
        var owner = await Owner();
        var lower = DateTime.Parse(lowerText, null, System.Globalization.DateTimeStyles.AdjustToUniversal);
        var upper = DateTime.Parse(upperText, null, System.Globalization.DateTimeStyles.AdjustToUniversal);
        await Seed(owner.Id, zone, [(Guid.NewGuid(), lower.AddTicks(-1).ToString("O"), AppointmentStatus.Pending),
            (Guid.NewGuid(), lower.ToString("O"), AppointmentStatus.Pending),
            (Guid.NewGuid(), upper.AddTicks(-1).ToString("O"), AppointmentStatus.Pending),
            (Guid.NewGuid(), upper.ToString("O"), AppointmentStatus.Pending)]);
        var result = await owner.Client.GetFromJsonAsync<JsonElement>(Route + $"?startDate={day}&endDate={day}");
        Assert.Equal(2, result.GetProperty("totalCount").GetInt32());
        Assert.Equal(50, result.GetProperty("pageSize").GetInt32());
    }

    [Fact]
    public async Task AnonymousIsRejectedAndInactiveOwnerCanRead()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync(Route)).StatusCode);
        var owner = await Owner();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        (await db.Businesses.SingleAsync(b => b.Id == owner.Id)).IsActive = false;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.OK, (await owner.Client.GetAsync(Route)).StatusCode);
    }

    [Fact]
    public async Task DefaultMonthUsesBusinessLocalDateAcrossMonthBoundary()
    {
        var owner = await Owner();
        await Seed(owner.Id, "America/Los_Angeles", [(Guid.NewGuid(), "2030-05-31T23:00:00Z", AppointmentStatus.Pending),
            (Guid.NewGuid(), "2030-06-01T07:00:00Z", AppointmentStatus.Pending)]);
        var result = await owner.Client.GetFromJsonAsync<JsonElement>(Route);
        Assert.Equal(1, result.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, result.GetProperty("page").GetInt32());
        Assert.Equal(50, result.GetProperty("pageSize").GetInt32());
    }

    [Fact]
    public async Task AdministratorIsForbidden()
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roles.RoleExistsAsync("Admin")) Assert.True((await roles.CreateAsync(new IdentityRole("Admin"))).Succeeded);
        var email = $"t35admin-{Guid.NewGuid():N}@example.com";
        var admin = new ApplicationUser { Email = email, UserName = email };
        const string password = "SecurePassword123!";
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
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, $"10.94.{number / 250 + 1}.{number % 250 + 1}");
        var email = $"t35_{Guid.NewGuid():N}@example.com";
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
