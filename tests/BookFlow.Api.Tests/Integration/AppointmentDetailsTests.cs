using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookFlow.Api.Formatting;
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

public class AppointmentDetailsTests(AvailabilityTestFactory factory, Xunit.Abstractions.ITestOutputHelper output)
    : IClassFixture<AvailabilityTestFactory>, IDisposable
{
    private const string Route = "/api/v1/appointments/";
    private static int ip;
    private readonly List<HttpClient> clients = [];
    public void Dispose()
    {
        factory.Commands.BeforeReader = null;
        foreach (var client in clients) client.Dispose();
    }

    [Theory]
    [MemberData(nameof(Unit.AppointmentLifecycleTests.Matrix), MemberType = typeof(Unit.AppointmentLifecycleTests))]
    public async Task AllTransitionsAndIdempotency(AppointmentStatus current, AppointmentStatus next, bool allowed)
    {
        var owner = await Owner();
        var id = await Seed(owner.Id, current);
        var before = await Persisted(id);
        var tag = (await owner.Client.GetAsync(Route + id)).Headers.ETag!.Tag;
        var response = await Put(owner.Client, id, tag, new { status = next.ToString() });
        Assert.Equal(allowed ? HttpStatusCode.OK : HttpStatusCode.BadRequest, response.StatusCode);
        var after = await Persisted(id);
        Assert.Equal(allowed ? next : current, after.Status);
        Assert.Equal(before with { Status = after.Status, Version = after.Version }, after);
        if (allowed && current != next) Assert.NotEqual(before.Version, after.Version);
        else Assert.Equal(before.Version, after.Version);
        if (allowed)
        {
            Assert.Equal(after.Version, response.Headers.ETag!.Tag);
            Assert.Equal(await (await owner.Client.GetAsync(Route + id)).Content.ReadAsStringAsync(), await response.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task CancellationRemainsTerminalWithFreshETag()
    {
        var owner = await Owner();
        var id = await Seed(owner.Id, AppointmentStatus.Pending);
        var tag = (await owner.Client.GetAsync(Route + id)).Headers.ETag!.Tag;
        var cancelled = await Put(owner.Client, id, tag, new { status = "Cancelled" });
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        var persisted = await Persisted(id);
        Assert.Equal(AppointmentStatus.Cancelled, persisted.Status);
        Assert.NotEqual(tag, cancelled.Headers.ETag!.Tag);
        Assert.Equal(persisted.Version, cancelled.Headers.ETag.Tag);
        var forbidden = await Put(owner.Client, id, cancelled.Headers.ETag.Tag, new { status = "Confirmed" });
        Assert.Equal(HttpStatusCode.BadRequest, forbidden.StatusCode);
        Assert.Equal(persisted, await Persisted(id));
        output.WriteLine("Pending -> Cancelled: 200, persisted Cancelled; fresh-ETag Cancelled -> Confirmed: 400, persisted row unchanged.");
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task ConcurrentWritesReachSqlWithSameOriginalTokenAndOnlyOneCommits()
    {
        var owner = await Owner();
        var id = await Seed(owner.Id, AppointmentStatus.Pending);
        // Warm the CSRF handler before issuing parallel requests.
        var tag = (await owner.Client.GetAsync(Route + id)).Headers.ETag!.Tag;
        (await Put(owner.Client, id, tag, new { status = "Pending" })).EnsureSuccessStatusCode();
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrivals = 0;
        factory.Commands.BeforeReader = async command =>
        {
            if (!command.CommandText.Contains("UPDATE [Appointments]")) return;
            Assert.Contains("OUTPUT INSERTED.[RowVersion]", command.CommandText);
            Assert.Matches(@"WHERE \[Id\] = @\w+ AND \[RowVersion\] = @\w+", command.CommandText);
            Assert.Contains(command.Parameters.Cast<DbParameter>(), p => p.Value is byte[] bytes && AvailabilityETag.Format(bytes) == tag);
            Assert.DoesNotContain("[StartTime] =", command.CommandText);
            if (Interlocked.Increment(ref arrivals) == 2) both.TrySetResult();
            await both.Task.WaitAsync(TimeSpan.FromSeconds(20));
        };
        var responses = await Task.WhenAll(Put(owner.Client, id, tag, new { status = "Confirmed" }),
            Put(owner.Client, id, tag, new { status = "Cancelled" }));
        factory.Commands.BeforeReader = null;
        Assert.Equal(2, arrivals);
        var winner = Assert.Single(responses.Where(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Single(responses.Where(r => r.StatusCode == HttpStatusCode.PreconditionFailed));
        var persisted = await Persisted(id);
        Assert.Equal(winner.Headers.ETag!.Tag, persisted.Version);
        Assert.NotEqual(tag, persisted.Version);
        Assert.Equal((await winner.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString(), persisted.Status.ToString());
        output.WriteLine("Both SQL UPDATEs used the original RowVersion: exactly one 200, one 412; winner's fresh ETag matches persisted RowVersion.");
    }

    [Fact]
    public async Task DetailsHaveExactContractAndHistoricalSnapshotsWithoutPrivateNotes()
    {
        var owner = await Owner();
        var id = await Seed(owner.Id, AppointmentStatus.Pending);
        var response = await owner.Client.GetAsync(Route + id);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((await Persisted(id)).Version, response.Headers.ETag!.Tag);
        var raw = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("notes", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("private-secret", raw);
        var json = JsonDocument.Parse(raw).RootElement;
        Assert.Equal(new[] { "customer", "endTimeUtc", "id", "referenceCode", "serviceDurationSnapshot", "serviceNameSnapshot", "servicePriceSnapshot", "startTimeUtc", "status" }, json.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal(new[] { "email", "id", "isPhoneValid", "name", "normalizedPhone" }, json.GetProperty("customer").EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal("Historical service", json.GetProperty("serviceNameSnapshot").GetString());
        Assert.Equal(12.34m, json.GetProperty("servicePriceSnapshot").GetDecimal());
        Assert.Equal(45, json.GetProperty("serviceDurationSnapshot").GetInt32());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("customer").GetProperty("email").ValueKind);
        Assert.EndsWith("Z", json.GetProperty("startTimeUtc").GetString());
    }

    [Theory]
    [InlineData(null, 428)]
    [InlineData("\"\"", 400)]
    [InlineData("*", 400)]
    [InlineData("W/\"0x0000000000000001\"", 400)]
    [InlineData("0x0000000000000001", 400)]
    [InlineData("\"0x0000000000000001\", \"0x0000000000000002\"", 400)]
    [InlineData("\"0x000000000000000g\"", 400)]
    public async Task Preconditions(string? tag, int expected)
    {
        var owner = await Owner();
        var id = await Seed(owner.Id, AppointmentStatus.Pending);
        var before = await Persisted(id);
        Assert.Equal(expected, (int)(await Put(owner.Client, id, tag, new { status = "Confirmed" })).StatusCode);
        Assert.Equal(before, await Persisted(id));
    }

    [Fact]
    public async Task SeparateHeaderValuesAreRejected()
    {
        var owner = await Owner();
        var id = await Seed(owner.Id, AppointmentStatus.Pending);
        using var request = new HttpRequestMessage(HttpMethod.Put, Route + id + "/status") { Content = JsonContent.Create(new { status = "Confirmed" }) };
        request.Headers.TryAddWithoutValidation("If-Match", new[] { "\"0x0000000000000001\"", "\"0x0000000000000002\"" });
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Client.SendAsync(request)).StatusCode);
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task StaleTokenFailsBeforeSameStatusOrTransitionValidation()
    {
        var owner = await Owner();
        var id = await Seed(owner.Id, AppointmentStatus.Pending);
        var stale = (await owner.Client.GetAsync(Route + id)).Headers.ETag!.Tag;
        (await Put(owner.Client, id, stale, new { status = "Confirmed" })).EnsureSuccessStatusCode();
        var before = await Persisted(id);
        foreach (var status in new[] { "Confirmed", "Cancelled", "Pending", "Unknown" })
            Assert.Equal(HttpStatusCode.PreconditionFailed, (await Put(owner.Client, id, stale, new { status })).StatusCode);
        Assert.Equal(before, await Persisted(id));
    }

    [Theory]
    [InlineData("Unknown")]
    [InlineData("1")]
    [InlineData("confirmed")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("Pending, Confirmed")]
    public async Task UnsupportedValues(string? status)
    {
        var owner = await Owner();
        var id = await Seed(owner.Id, AppointmentStatus.Pending);
        var tag = (await Persisted(id)).Version;
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(owner.Client, id, tag, new { status })).StatusCode);
        Assert.Equal(tag, (await Persisted(id)).Version);
    }

    [Fact]
    public async Task TenantIsolationAndProhibitedInput()
    {
        var owner = await Owner();
        var other = await Owner();
        var id = await Seed(owner.Id, AppointmentStatus.Pending);
        var before = await Persisted(id);
        foreach (var target in new[] { id, Guid.NewGuid() })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await other.Client.GetAsync(Route + target)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Put(other.Client, target, before.Version, new { status = "Cancelled" })).StatusCode);
        }
        foreach (var key in new[] { "businessId", "tenantId", "ownerId" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.Client.GetAsync(Route + id + "?" + key + "=" + other.Id)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await Put(owner.Client, id, before.Version, new Dictionary<string, object> { [key] = other.Id, ["status"] = "Confirmed" })).StatusCode);
            using var request = new HttpRequestMessage(HttpMethod.Put, Route + id + "/status?" + key + "=" + other.Id) { Content = JsonContent.Create(new { status = "Confirmed" }) };
            request.Headers.TryAddWithoutValidation("If-Match", before.Version);
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.Client.SendAsync(request)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(owner.Client, id, before.Version, new { status = "Confirmed", startTimeUtc = "2030-01-01T00:00:00Z" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(owner.Client, id, before.Version, new { status = 1 })).StatusCode);
        Assert.Equal(before, await Persisted(id));
    }

    [Fact]
    public async Task InactiveOwnerCanReadButCannotWriteAndCsrfIsEnforced()
    {
        var owner = await Owner();
        var id = await Seed(owner.Id, AppointmentStatus.Pending);
        var before = await Persisted(id);
        using var raw = new HttpRequestMessage(HttpMethod.Put, Route + id + "/status") { Content = JsonContent.Create(new { status = "Confirmed" }) };
        raw.Headers.Add("X-Test-Raw-Csrf", "true");
        raw.Headers.Add("Origin", "http://localhost:3000");
        raw.Headers.TryAddWithoutValidation("If-Match", before.Version);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Client.SendAsync(raw)).StatusCode);
        using var origin = new HttpRequestMessage(HttpMethod.Put, Route + id + "/status") { Content = JsonContent.Create(new { status = "Confirmed" }) };
        origin.Headers.Add("Origin", "https://untrusted.example");
        origin.Headers.TryAddWithoutValidation("If-Match", before.Version);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.Client.SendAsync(origin)).StatusCode);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        (await db.Businesses.SingleAsync(b => b.Id == owner.Id)).IsActive = false;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.OK, (await owner.Client.GetAsync(Route + id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(owner.Client, id, before.Version, new { status = "Confirmed" })).StatusCode);
        Assert.Equal(before, await Persisted(id));
    }

    [Fact]
    public async Task AnonymousAndAdminAreRejectedOnBothEndpoints()
    {
        var owner = await Owner();
        var id = await Seed(owner.Id, AppointmentStatus.Pending);
        var tag = (await Persisted(id)).Version;
        using var anonymous = factory.CreateDefaultClient(new TestCsrfClientHandler());
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Route + id)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Put(anonymous, id, tag, new { status = "Confirmed" })).StatusCode);
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roles.RoleExistsAsync("Admin")) Assert.True((await roles.CreateAsync(new IdentityRole("Admin"))).Succeeded);
        var email = $"t37admin-{Guid.NewGuid():N}@example.com";
        var admin = new ApplicationUser { Email = email, UserName = email };
        Assert.True((await users.CreateAsync(admin, "SecurePassword123!")).Succeeded);
        Assert.True((await users.AddToRoleAsync(admin, "Admin")).Succeeded);
        using var client = factory.CreateDefaultClient(new TestCsrfClientHandler());
        await Login(client, email);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Route + id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(client, id, tag, new { status = "Confirmed" })).StatusCode);
    }

    private static Task<HttpResponseMessage> Put(HttpClient client, Guid id, string? tag, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, Route + id + "/status") { Content = JsonContent.Create(body) };
        if (tag is not null) request.Headers.TryAddWithoutValidation("If-Match", tag);
        return client.SendAsync(request);
    }

    private async Task<(HttpClient Client, Guid Id)> Owner()
    {
        var client = factory.CreateDefaultClient(new TestCsrfClientHandler());
        clients.Add(client);
        var number = Interlocked.Increment(ref ip);
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, $"10.97.{number / 250 + 1}.{number % 250 + 1}");
        var email = $"t37_{Guid.NewGuid():N}@example.com";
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

    private async Task<Guid> Seed(Guid businessId, AppointmentStatus status)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var customer = new Customer { Id = Guid.NewGuid(), BusinessId = businessId, Name = "Customer", NormalizedPhone = "+15551234567", IsPhoneValid = true, Notes = "private-secret" };
        var service = new Service { Id = Guid.NewGuid(), BusinessId = businessId, Name = "Current catalog", DurationMinutes = 30, Price = 99 };
        var appointment = new Appointment { Id = Guid.NewGuid(), BusinessId = businessId, Customer = customer, Service = service,
            ReferenceCode = Guid.NewGuid().ToString("N"), StartTime = new DateTime(2020, 1, 1, 10, 0, 0, DateTimeKind.Utc),
            EndTime = new DateTime(2020, 1, 1, 10, 45, 0, DateTimeKind.Utc), Status = status,
            ServiceNameSnapshot = "Historical service", ServicePriceSnapshot = 12.34m, ServiceDurationSnapshot = 45 };
        db.Appointments.Add(appointment);
        await db.SaveChangesAsync();
        return appointment.Id;
    }

    private sealed record Stored(Guid BusinessId, Guid CustomerId, Guid ServiceId, string ReferenceCode, DateTime Start,
        DateTime End, string Name, decimal Price, int Duration, AppointmentStatus Status, string Version);
    private async Task<Stored> Persisted(Guid id)
    {
        using var scope = factory.Services.CreateScope();
        var a = await scope.ServiceProvider.GetRequiredService<BookFlowDbContext>().Appointments.AsNoTracking().SingleAsync(a => a.Id == id);
        return new(a.BusinessId, a.CustomerId, a.ServiceId, a.ReferenceCode, a.StartTime, a.EndTime, a.ServiceNameSnapshot,
            a.ServicePriceSnapshot, a.ServiceDurationSnapshot, a.Status, AvailabilityETag.Format(a.RowVersion));
    }
}
