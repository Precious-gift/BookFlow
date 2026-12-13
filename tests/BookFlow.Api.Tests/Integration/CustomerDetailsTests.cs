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
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookFlow.Api.Tests.Integration;

public class CustomerDetailsTests(AvailabilityTestFactory factory, Xunit.Abstractions.ITestOutputHelper output)
    : IClassFixture<AvailabilityTestFactory>, IDisposable
{
    private const string Route = "/api/v1/customers/";
    private static int ip;
    private readonly List<HttpClient> clients = [];
    public void Dispose()
    {
        factory.Commands.BeforeReader = null;
        foreach (var client in clients) client.Dispose();
    }

    [Fact]
    public async Task DossierContainsExactPrivateProfileAndAllOrderedHistoricalSnapshots()
    {
        var owner = await Owner();
        var id = await Seed(owner.Id, "+12025550101", true);
        var response = await owner.Client.GetAsync(Route + id);
        response.EnsureSuccessStatusCode();
        Assert.Null(response.Headers.ETag);
        Assert.True(response.Headers.CacheControl!.NoStore);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(new[] { "appointmentHistory", "email", "id", "isPhoneValid", "name", "normalizedPhone", "notes" }, json.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal("private-secret", json.GetProperty("notes").GetString());
        Assert.Equal("original@example.com", json.GetProperty("email").GetString());
        Assert.Equal(id, json.GetProperty("id").GetGuid());
        var history = json.GetProperty("appointmentHistory").EnumerateArray().ToArray();
        Assert.Equal(4, history.Length);
        Assert.Equal(new[] { "Cancelled", "Completed", "Pending", "Confirmed" }, history.Select(a => a.GetProperty("status").GetString()).ToArray());
        foreach (var a in history)
        {
            Assert.Equal(new[] { "id", "serviceNameSnapshot", "servicePriceSnapshot", "startTimeUtc", "status" }, a.EnumerateObject().Select(p => p.Name).Order().ToArray());
            Assert.Equal("Historical service", a.GetProperty("serviceNameSnapshot").GetString());
            Assert.Equal(12.34m, a.GetProperty("servicePriceSnapshot").GetDecimal());
            Assert.EndsWith("Z", a.GetProperty("startTimeUtc").GetString());
        }
        var directory = await owner.Client.GetStringAsync("/api/v1/customers");
        Assert.DoesNotContain("notes", directory, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("private-secret", directory);
        output.WriteLine("All four lifecycle statuses; newest first, tied IDs ascending; old name/12.34 snapshots survive catalog change to Current catalog/99; directory excludes notes.");
    }

    [Fact]
    public async Task EmptyHistoryAndReplacementClearingAndPutReturnsCompleteDossier()
    {
        var owner = await Owner();
        var id = await Seed(owner.Id, "+12025550101", true, false);
        var response = await Put(owner.Client, id, new { name = "Updated", phone = "+1 (202) 555-0101", notes = "new notes", email = "new@example.com" });
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal(body, await owner.Client.GetStringAsync(Route + id));
        var json = JsonDocument.Parse(body).RootElement;
        Assert.Equal("new notes", json.GetProperty("notes").GetString());
        Assert.Equal("+12025550101", json.GetProperty("normalizedPhone").GetString());
        Assert.Empty(json.GetProperty("appointmentHistory").EnumerateArray());
        var stored = await Stored(id);
        Assert.Equal("Updated", stored.Name);
        Assert.Equal("new@example.com", stored.Email);
        Assert.Equal("new notes", stored.Notes);
        foreach (var payload in new object[] { new { name = "Clear", phone = "+12025550101" }, new { name = "Clear", phone = "+12025550101", email = (string?)null, notes = (string?)null } })
        {
            (await Put(owner.Client, id, payload)).EnsureSuccessStatusCode();
            var cleared = await owner.Client.GetFromJsonAsync<JsonElement>(Route + id);
            Assert.Equal(JsonValueKind.Null, cleared.GetProperty("email").ValueKind);
            Assert.Equal(JsonValueKind.Null, cleared.GetProperty("notes").ValueKind);
            Assert.Null((await Stored(id)).Email);
            Assert.Null((await Stored(id)).Notes);
        }
    }

    [Theory]
    [InlineData("202-555-0102", "us", "+12025550102", true)]
    [InlineData("202-555-0102", "US", "+12025550102", true)]
    [InlineData("202-555-0102", null, "2025550102", false)]
    [InlineData("abc-123", null, "ABC123", false)]
    [InlineData("+1 (202) 555-0101", null, "+12025550101", true)]
    public async Task RegionNormalizationAndUnchangedPhone(string phone, string? phoneRegion, string expected, bool valid)
    {
        var owner = await Owner();
        var id = await Seed(owner.Id, "+12025550101", true);
        var before = await Stored(id);
        var response = await Put(owner.Client, id, new { name = "Region", phone, phoneRegion, notes = "region notes" });
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(expected, json.GetProperty("normalizedPhone").GetString());
        Assert.Equal(valid, json.GetProperty("isPhoneValid").GetBoolean());
        Assert.Equal(4, json.GetProperty("appointmentHistory").GetArrayLength());
        Assert.Equal(await response.Content.ReadAsStringAsync(), await owner.Client.GetStringAsync(Route + id));
        Assert.Equal(before.Links, (await Stored(id)).Links);
        Assert.Equal(before.BusinessId, (await Stored(id)).BusinessId);
    }

    [Theory]
    [InlineData("name", null)]
    [InlineData("name", "")]
    [InlineData("name", " ")]
    [InlineData("name", "LONG")]
    [InlineData("phone", null)]
    [InlineData("phone", "")]
    [InlineData("phone", "---")]
    [InlineData("phone", "LONG")]
    [InlineData("phone", "+12025550101 ext 2")]
    [InlineData("email", "invalid")]
    [InlineData("email", "")]
    [InlineData("email", "LONG")]
    [InlineData("notes", "LONG")]
    [InlineData("phoneRegion", "")]
    [InlineData("phoneRegion", "USA")]
    [InlineData("phoneRegion", "ZZ")]
    public async Task ValidationIsAtomicAndFieldLevel(string field, string? value)
    {
        var owner = await Owner();
        var id = await Seed(owner.Id, "+12025550101", true);
        var before = await Stored(id);
        if (value == "LONG") value = new string('a', field switch { "name" => 101, "phone" => 51, "email" => 257, _ => 2001 });
        var body = new Dictionary<string, object?> { ["name"] = "Changed", ["phone"] = "+12025550102", ["email"] = "changed@example.com", ["notes"] = "changed", [field] = value };
        var response = await Put(owner.Client, id, body);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("errors").TryGetProperty(field, out _));
        Assert.Equal(before, await Stored(id));
    }

    [Fact]
    public async Task RequiredFieldsCannotBeOmittedAndBoundaryLengthsAreAccepted()
    {
        var owner = await Owner();
        var id = await Seed(owner.Id, "+12025550101", true, false);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(owner.Client, id, new { phone = "+12025550101" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(owner.Client, id, new { name = "Name" })).StatusCode);
        (await Put(owner.Client, id, new { name = new string('n', 100), phone = "abc", notes = new string('n', 2000) })).EnsureSuccessStatusCode();
    }

    [Theory]
    [InlineData("+12025550102", true, "+1 (202) 555-0102")]
    [InlineData("ABC123", false, "abc-123")]
    public async Task MandatoryCollisionRejectsAllChangesWithoutMerging(string phone, bool valid, string input)
    {
        var owner = await Owner();
        var first = await Seed(owner.Id, "+12025550101", true);
        var second = await Seed(owner.Id, phone, valid);
        var before1 = await Stored(first);
        var before2 = await Stored(second);
        var response = await Put(owner.Client, first, new { name = "Must not save", phone = input, email = "changed@example.com", notes = "Must not save" });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(before1, await Stored(first));
        Assert.Equal(before2, await Stored(second));
        output.WriteLine($"Mandatory collision ({valid}): HTTP 409; both complete customer records and all eight appointment links/snapshots unchanged; no merge.");
    }

    [Fact]
    public async Task SamePhoneIdentityIsAllowedAcrossBusinesses()
    {
        var a = await Owner();
        var b = await Owner();
        var first = await Seed(a.Id, "+12025550101", true);
        await Seed(b.Id, "+12025550102", true);
        (await Put(a.Client, first, new { name = "Same", phone = "+12025550102" })).EnsureSuccessStatusCode();
        Assert.Equal("+12025550102", (await Stored(first)).Phone);
        await Seed(b.Id, "ABC123", false);
        (await Put(a.Client, first, new { name = "Same", phone = "abc-123" })).EnsureSuccessStatusCode();
        Assert.Equal("ABC123", (await Stored(first)).Phone);
    }

    [Theory]
    [InlineData("+12025550103", true)]
    [InlineData("abc-123", false)]
    public async Task ConcurrentCollisionReachesUniqueIndexAndLoserRollsBack(string phone, bool valid)
    {
        var owner = await Owner();
        var first = await Seed(owner.Id, "+12025550101", true);
        var second = await Seed(owner.Id, "+12025550102", true);
        var before = new Dictionary<Guid, StoredCustomer> { [first] = await Stored(first), [second] = await Stored(second) };
        // Warm authenticated antiforgery before parallel requests.
        (await Put(owner.Client, first, new { name = "Customer", phone = "+12025550101", email = "original@example.com", notes = "private-secret" })).EnsureSuccessStatusCode();
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrivals = 0;
        factory.Commands.BeforeReader = async command =>
        {
            if (!command.CommandText.Contains("UPDATE [Customers]")) return;
            if (Interlocked.Increment(ref arrivals) == 2) both.TrySetResult();
            await both.Task.WaitAsync(TimeSpan.FromSeconds(20));
        };
        var ids = new[] { first, second };
        var responses = await Task.WhenAll(ids.Select(id => Put(owner.Client, id, new { name = "Winner", phone, email = "winner@example.com", notes = "winner notes" })));
        factory.Commands.BeforeReader = null;
        Assert.Equal(2, arrivals);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        for (var i = 0; i < 2; i++)
        {
            var stored = await Stored(ids[i]);
            if (responses[i].StatusCode == HttpStatusCode.Conflict) Assert.Equal(before[ids[i]], stored);
            else
            {
                Assert.Equal("Winner", stored.Name);
                Assert.Equal("winner notes", stored.Notes);
                Assert.Equal(valid, stored.Valid);
                Assert.Equal(before[ids[i]].Links, stored.Links);
                Assert.Equal(before[ids[i]].BusinessId, stored.BusinessId);
            }
        }
        output.WriteLine($"Both requests passed prechecks and reached SQL UPDATE ({valid}): exactly one 200, one 409; losing complete profile unchanged; both identities and histories preserved.");
    }

    [Fact]
    public async Task TenantIsolationAndClientTenantIdentifiers()
    {
        var owner = await Owner();
        var other = await Owner();
        var id = await Seed(owner.Id, "+12025550101", true);
        var before = await Stored(id);
        foreach (var target in new[] { id, Guid.NewGuid() })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await other.Client.GetAsync(Route + target)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Put(other.Client, target, new { name = "Changed", phone = "+12025550102" })).StatusCode);
        }
        foreach (var key in new[] { "businessId", "tenantId", "ownerId" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.Client.GetAsync(Route + id + "?" + key + "=" + other.Id)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.Client.PutAsJsonAsync(Route + id + "?" + key + "=" + other.Id, new { name = "Changed", phone = "+12025550102" })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await Put(owner.Client, id, new Dictionary<string, object> { ["name"] = "Changed", ["phone"] = "+12025550102", [key] = other.Id })).StatusCode);
        }
        Assert.Equal(before, await Stored(id));
    }

    [Fact]
    public async Task InactiveOwnerReadAllowedWriteDeniedAndCsrfEnforced()
    {
        var owner = await Owner();
        var id = await Seed(owner.Id, "+12025550101", true);
        var before = await Stored(id);
        using var request = new HttpRequestMessage(HttpMethod.Put, Route + id) { Content = JsonContent.Create(new { name = "Changed", phone = "+12025550102" }) };
        request.Headers.Add("X-Test-Raw-Csrf", "true");
        request.Headers.Add("Origin", "http://localhost:3000");
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Client.SendAsync(request)).StatusCode);
        using var origin = new HttpRequestMessage(HttpMethod.Put, Route + id) { Content = JsonContent.Create(new { name = "Changed", phone = "+12025550102" }) };
        origin.Headers.Add("Origin", "https://untrusted.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.Client.SendAsync(origin)).StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        (await db.Businesses.SingleAsync(b => b.Id == owner.Id)).IsActive = false;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.OK, (await owner.Client.GetAsync(Route + id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(owner.Client, id, new { name = "Changed", phone = "+12025550102" })).StatusCode);
        Assert.Equal(before, await Stored(id));
    }

    [Fact]
    public async Task AnonymousAndAdminRejectedForBothEndpoints()
    {
        var owner = await Owner();
        var id = await Seed(owner.Id, "+12025550101", true);
        using var anonymous = factory.CreateDefaultClient(new TestCsrfClientHandler());
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Route + id)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Put(anonymous, id, new { name = "Changed", phone = "abc" })).StatusCode);
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roles.RoleExistsAsync("Admin")) Assert.True((await roles.CreateAsync(new IdentityRole("Admin"))).Succeeded);
        var email = $"t43admin-{Guid.NewGuid():N}@example.com";
        var admin = new ApplicationUser { Email = email, UserName = email };
        Assert.True((await users.CreateAsync(admin, "SecurePassword123!")).Succeeded);
        Assert.True((await users.AddToRoleAsync(admin, "Admin")).Succeeded);
        using var client = factory.CreateDefaultClient(new TestCsrfClientHandler());
        await Login(client, email);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Route + id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(client, id, new { name = "Changed", phone = "abc" })).StatusCode);
    }

    private static Task<HttpResponseMessage> Put(HttpClient client, Guid id, object body) => client.PutAsJsonAsync(Route + id, body);

    private async Task<(HttpClient Client, Guid Id)> Owner()
    {
        var client = factory.CreateDefaultClient(new TestCsrfClientHandler());
        clients.Add(client);
        var number = Interlocked.Increment(ref ip);
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, $"10.103.{number / 250 + 1}.{number % 250 + 1}");
        var email = $"t43_{Guid.NewGuid():N}@example.com";
        (await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest { Email = email, Password = "SecurePassword123!", BusinessName = "Details" })).EnsureSuccessStatusCode();
        await Login(client, email);
        var me = await client.GetFromJsonAsync<AuthMeResponse>("/api/v1/auth/me");
        return (client, me!.BusinessId!.Value);
    }

    private static async Task Login(HttpClient client, string email)
    {
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = "SecurePassword123!" });
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Add("Cookie", login.Headers.GetValues("Set-Cookie").First(s => s.StartsWith(".AspNetCore.Identity.Application=", StringComparison.Ordinal)).Split(';')[0]);
    }

    private async Task<Guid> Seed(Guid businessId, string phone, bool valid, bool history = true)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var customer = new Customer { Id = Guid.NewGuid(), BusinessId = businessId, Name = "Customer", NormalizedPhone = phone,
            IsPhoneValid = valid, Email = "original@example.com", Notes = "private-secret" };
        db.Customers.Add(customer);
        if (history)
        {
            var service = new Service { Id = Guid.NewGuid(), BusinessId = businessId, Name = "Historical service", DurationMinutes = 45, Price = 12.34m };
            foreach (var status in Enum.GetValues<AppointmentStatus>())
            {
                var start = new DateTime(2020, 1, 1, 10, 0, 0, DateTimeKind.Utc).AddDays(status is AppointmentStatus.Pending or AppointmentStatus.Confirmed ? 0 : (int)status);
                db.Appointments.Add(new Appointment { Id = Guid.Parse($"{(int)status + 1:D8}-0000-0000-0000-{customer.Id.ToString("N")[..12]}"), BusinessId = businessId,
                    Customer = customer, Service = service, ReferenceCode = Guid.NewGuid().ToString("N"), StartTime = start, EndTime = start.AddMinutes(45),
                    Status = status, ServiceNameSnapshot = service.Name, ServicePriceSnapshot = service.Price, ServiceDurationSnapshot = service.DurationMinutes });
            }
            await db.SaveChangesAsync();
            service.Name = "Current catalog";
            service.Price = 99;
            service.DurationMinutes = 30;
        }
        await db.SaveChangesAsync();
        return customer.Id;
    }

    private sealed record StoredCustomer(Guid Id, Guid BusinessId, string Name, string Phone, bool Valid, string? Email, string? Notes, string Links);
    private async Task<StoredCustomer> Stored(Guid id)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var c = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == id);
        var appointments = await db.Appointments.AsNoTracking().Where(a => a.CustomerId == id).OrderBy(a => a.Id).ToArrayAsync();
        // Compare every stored appointment field, including rowversion, to detect any reassignment or snapshot write.
        var links = JsonSerializer.Serialize(appointments.Select(a => new { a.Id, a.BusinessId, a.CustomerId, a.ServiceId, a.ReferenceCode, a.StartTime, a.EndTime,
            a.Status, a.ServiceNameSnapshot, a.ServicePriceSnapshot, a.ServiceDurationSnapshot, a.RowVersion }));
        return new(c.Id, c.BusinessId, c.Name, c.NormalizedPhone, c.IsPhoneValid, c.Email, c.Notes, links);
    }
}
