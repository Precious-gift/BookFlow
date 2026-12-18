using System.Data.Common;
using System.Reflection;
using Microsoft.Data.SqlClient;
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

public class AppointmentReschedulingTests(AvailabilityTestFactory factory)
    : IClassFixture<AvailabilityTestFactory>, IDisposable
{
    private const string Route = "/api/v1/appointments/";
    private static int ip;
    private readonly List<HttpClient> clients = [];
    public void Dispose()
    {
        factory.Commands.BeforeReader = null;
        factory.Commands.AfterReader = null;
        foreach (var client in clients) client.Dispose();
    }
    private static DateTime Utc(int hour, int minute = 0) => new(2030, 6, 16, hour, minute, 0, DateTimeKind.Utc);
    private static object Body(int hour, int minute = 0) => new { startTimeUtc = Utc(hour, minute).ToString("O") };
    private async Task Edit(Func<BookFlowDbContext, Task> edit)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        await edit(db);
        await db.SaveChangesAsync();
    }

    [Theory]
    [InlineData(AppointmentStatus.Pending)]
    [InlineData(AppointmentStatus.Confirmed)]
    public async Task MandatoryReleaseRebookAndHistoricalIntegrity(AppointmentStatus status)
    {
        var owner = await Owner();
        var id = await Seed(owner.Id, status);
        var before = await Persisted(id);
        string slug = "";
        await Edit(async db => {
            var s = await db.Services.FindAsync(before.ServiceId);
            s!.DurationMinutes = 15; s.Price = 999; s.Name = "Changed catalog";
            slug = (await db.Businesses.FindAsync(owner.Id))!.Slug;
        });
        var response = await Put(owner.Client, id, before.Version, Body(11));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var after = await Persisted(id);
        Assert.Equal(before with { Start = Utc(11), End = Utc(11, 45), Version = after.Version }, after);
        Assert.NotEqual(before.Version, after.Version);
        Assert.Equal(after.Version, response.Headers.ETag!.Tag);
        var raw = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("notes", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("private-secret", raw);
        Assert.Equal(await (await owner.Client.GetAsync(Route + id)).Content.ReadAsStringAsync(), raw);
        var path = $"/api/v1/public/b/{slug}/services/{before.ServiceId}/availability?startDate=2030-06-16&endDate=2030-06-16";
        var available = await owner.Client.GetFromJsonAsync<JsonElement>(path);
        var starts = available.GetProperty("days").EnumerateArray().SelectMany(d => d.GetProperty("slots").EnumerateArray())
            .Select(s => s.GetProperty("startTimeUtc").GetDateTime()).ToArray();
        Assert.Contains(Utc(9), starts);
        Assert.DoesNotContain(Utc(11), starts);
        var booking = await owner.Client.PostAsJsonAsync($"/api/v1/public/b/{slug}/bookings", new {
            serviceId = before.ServiceId, startTimeUtc = Utc(9).ToString("O"), customerName = "New customer", customerPhone = "new-guest" });
        Assert.Equal(HttpStatusCode.Created, booking.StatusCode);
        Assert.Equal(after, await Persisted(id));
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Put(owner.Client, id, before.Version, Body(12))).StatusCode);
    }

    [Theory]
    [InlineData(AppointmentStatus.Completed)]
    [InlineData(AppointmentStatus.Cancelled)]
    [Trait("Category", "Concurrency")]
    public async Task TerminalRejectionAndStalePrecedence(AppointmentStatus status)
    {
        var owner = await Owner(); var id = await Seed(owner.Id, status); var before = await Persisted(id);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(owner.Client, id, before.Version, Body(11))).StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Put(owner.Client, id, "\"0x0000000000000000\"", new { startTimeUtc = "invalid" })).StatusCode);
        Assert.Equal(before, await Persisted(id));
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task SameSlotSelfExclusionInactiveCatalogAndPastAppointment()
    {
        var owner = await Owner(); var id = await Seed(owner.Id, AppointmentStatus.Pending); var before = await Persisted(id);
        await Edit(async db => (await db.Services.FindAsync(before.ServiceId))!.IsActive = false);
        var same = await Put(owner.Client, id, before.Version, Body(9));
        Assert.Equal(HttpStatusCode.OK, same.StatusCode); Assert.Equal(before.Version, same.Headers.ETag!.Tag);
        // Partially overlap the old interval: it must be excluded, even when service is inactive.
        Assert.Equal(HttpStatusCode.OK, (await Put(owner.Client, id, before.Version, Body(9, 15))).StatusCode);
        await Edit(async db => { var a = await db.Appointments.FindAsync(id); a!.StartTime = Utc(9).AddDays(-7); a.EndTime = Utc(9, 45).AddDays(-7); });
        Assert.Equal(HttpStatusCode.OK, (await Put(owner.Client, id, (await Persisted(id)).Version, Body(11))).StatusCode);
    }

    [Theory]
    [InlineData("2030-06-16T09:00:00+00:00", 400)]
    [InlineData("2030-06-16T09:00:00", 400)]
    [InlineData("2030-06-16T09:00Z", 400)]
    [InlineData("2030-06-16T09:00:00.12345678Z", 400)]
    [InlineData("2030-06-16T09:00:00z", 400)]
    [InlineData(null, 400)]
    [InlineData("", 400)]
    [InlineData("0001-01-01T00:00:00Z", 400)]
    [InlineData("9999-12-31T23:45:00Z", 400)]
    [InlineData("2030-06-15T11:00:00Z", 400)]
    [InlineData("2030-06-16T08:45:00Z", 409)]
    [InlineData("2030-06-16T16:30:00Z", 409)]
    [InlineData("2030-06-16T10:01:00Z", 409)]
    public async Task InvalidTimePreservesOriginal(string? startTimeUtc, int code)
    {
        var owner = await Owner(); var id = await Seed(owner.Id, AppointmentStatus.Pending); var before = await Persisted(id);
        Assert.Equal(code, (int)(await Put(owner.Client, id, before.Version, new { startTimeUtc })).StatusCode);
        Assert.Equal(before, await Persisted(id));
    }

    [Theory]
    [InlineData(null, 428)]
    [InlineData("*", 400)]
    [InlineData("W/\"0x0000000000000001\"", 400)]
    [InlineData("\"0x0000000000000001\", \"0x0000000000000002\"", 400)]
    [InlineData("\"0x000000000000000g\"", 400)]
    [InlineData("\"0x0000000000000000\"", 412)]
    public async Task Preconditions(string? tag, int code)
    {
        var owner = await Owner(); var id = await Seed(owner.Id, AppointmentStatus.Pending); var before = await Persisted(id);
        Assert.Equal(code, (int)(await Put(owner.Client, id, tag, Body(11))).StatusCode);
        Assert.Equal(before, await Persisted(id));
    }

    [Theory]
    [InlineData("appointment", 409)]
    [InlineData("cancelled", 200)]
    [InlineData("adjacent", 200)]
    [InlineData("block", 409)]
    [InlineData("split", 409)]
    [Trait("Category", "Concurrency")]
    public async Task EntireIntervalAcrossServicesAndBoundaries(string scenario, int code)
    {
        var owner = await Owner(); var id = await Seed(owner.Id, AppointmentStatus.Confirmed); var before = await Persisted(id);
        await Edit(async db => {
            if (scenario == "block") db.UnavailablePeriods.Add(new UnavailablePeriod { BusinessId = owner.Id, StartDateTime = Utc(11, 30), EndDateTime = Utc(12) });
            else if (scenario == "split") {
                var shift = await db.WorkingPeriods.SingleAsync(p => p.BusinessId == owner.Id); shift.EndTime = new(11, 30);
                db.WorkingPeriods.Add(new WorkingPeriod { BusinessId = owner.Id, DayOfWeek = DayOfWeek.Sunday, StartTime = new(12, 0), EndTime = new(17, 0) });
            } else {
                var a = await db.Appointments.AsNoTracking().SingleAsync(a => a.Id == id);
                var other = new Service { BusinessId = owner.Id, Name = "Other", Price = 5, DurationMinutes = 30 };
                db.Appointments.Add(new Appointment { BusinessId = owner.Id, CustomerId = a.CustomerId, Service = other,
                    ReferenceCode = Guid.NewGuid().ToString("N"), StartTime = Utc(11, scenario == "adjacent" ? 45 : 30), EndTime = Utc(12, 30),
                    Status = scenario == "cancelled" ? AppointmentStatus.Cancelled : AppointmentStatus.Completed,
                    ServiceNameSnapshot = "Other", ServiceDurationSnapshot = 60, ServicePriceSnapshot = 5 });
            }
        });
        Assert.Equal(code, (int)(await Put(owner.Client, id, before.Version, Body(11))).StatusCode);
        if (code != 200) Assert.Equal(before, await Persisted(id));
    }

    [Theory]
    [InlineData("same")]
    [InlineData("different")]
    [InlineData("booking")]
    [Trait("Category", "Concurrency")]
    public async Task CompetingSqlTransactionsCannotDoubleBook(string scenario)
    {
        var owner = await Owner(); var id = await Seed(owner.Id, AppointmentStatus.Pending); var before = await Persisted(id);
        Guid secondId = id;
        if (scenario == "different") await Edit(async db => {
            var a = await db.Appointments.AsNoTracking().SingleAsync(a => a.Id == id);
            secondId = Guid.NewGuid();
            db.Appointments.Add(new Appointment { Id = secondId, BusinessId = owner.Id, CustomerId = a.CustomerId, ServiceId = a.ServiceId,
                ReferenceCode = Guid.NewGuid().ToString("N"), StartTime = Utc(13), EndTime = Utc(13,45), Status = AppointmentStatus.Confirmed,
                ServiceNameSnapshot = a.ServiceNameSnapshot, ServicePriceSnapshot = a.ServicePriceSnapshot, ServiceDurationSnapshot = 45 });
        });
        var second = await Persisted(secondId);
        string slug = ""; await Edit(async db => slug = (await db.Businesses.FindAsync(owner.Id))!.Slug);
        // Warm up the client's CSRF state before concurrent sends.
        (await Put(owner.Client, id, before.Version, Body(9))).EnsureSuccessStatusCode();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var arrivals = 0;
        var connections = new System.Collections.Concurrent.ConcurrentBag<Guid>();
        factory.Commands.BeforeReader = async c => {
            if (!c.CommandText.Contains("WITH (UPDLOCK, HOLDLOCK)")) return;
            connections.Add(((Microsoft.Data.SqlClient.SqlConnection)c.Connection!).ClientConnectionId);
            if (Interlocked.Increment(ref arrivals) == 2) gate.TrySetResult();
            await gate.Task.WaitAsync(TimeSpan.FromSeconds(20));
        };
        HttpResponseMessage[] responses;
        try {
            var first = Put(owner.Client, id, before.Version, Body(11));
            var other = scenario == "booking"
                ? owner.Client.PostAsJsonAsync($"/api/v1/public/b/{slug}/bookings", new { serviceId = before.ServiceId, startTimeUtc = Utc(11).ToString("O"), customerName = "Competitor", customerPhone = "competing" })
                : Put(owner.Client, secondId, second.Version, Body(scenario == "same" ? 12 : 11));
            responses = await Task.WhenAll(first, other);
        } finally { factory.Commands.BeforeReader = null; gate.TrySetResult(); }
        Assert.True(connections.Distinct().Count() >= 2);
        Assert.Single(responses, r => r.IsSuccessStatusCode);
        Assert.Single(responses, r => (int)r.StatusCode == (scenario == "same" ? 412 : 409));
        await Edit(async db => Assert.Equal(1, await db.Appointments.CountAsync(a => a.BusinessId == owner.Id && a.StartTime >= Utc(11, 0) && a.StartTime < Utc(13, 0))));
        if (scenario != "same" && responses[0].StatusCode != HttpStatusCode.OK) Assert.Equal(before, await Persisted(id));
    }

    [Fact]
    public async Task TenantActivationCsrfAndProtectedFields()
    {
        var owner = await Owner(); var other = await Owner(); var id = await Seed(owner.Id, AppointmentStatus.Pending); var before = await Persisted(id);
        foreach (var target in new[] { id, Guid.NewGuid() })
            Assert.Equal(HttpStatusCode.NotFound, (await Put(other.Client, target, before.Version, Body(11))).StatusCode);
        foreach (var field in new[] { "businessId", "tenantId", "ownerId", "customerId", "serviceId", "status", "serviceDurationSnapshot", "endTimeUtc" })
            Assert.Equal(HttpStatusCode.BadRequest, (await Put(owner.Client, id, before.Version, new Dictionary<string, object> { ["startTimeUtc"] = Utc(11).ToString("O"), [field] = "injected" })).StatusCode);
        using var raw = new HttpRequestMessage(HttpMethod.Put, Route + id + "/reschedule") { Content = JsonContent.Create(Body(11)) };
        raw.Headers.Add("X-Test-Raw-Csrf", "true"); raw.Headers.Add("Origin", "http://localhost:3000"); raw.Headers.TryAddWithoutValidation("If-Match", before.Version);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Client.SendAsync(raw)).StatusCode);
        using var origin = new HttpRequestMessage(HttpMethod.Put, Route + id + "/reschedule") { Content = JsonContent.Create(Body(11)) };
        origin.Headers.Add("Origin", "https://untrusted.example"); origin.Headers.TryAddWithoutValidation("If-Match", before.Version);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.Client.SendAsync(origin)).StatusCode);
        using var anonymous = factory.CreateDefaultClient(new TestCsrfClientHandler());
        Assert.Equal(HttpStatusCode.Unauthorized, (await Put(anonymous, id, before.Version, Body(11))).StatusCode);
        await Edit(async db => (await db.Businesses.FindAsync(owner.Id))!.IsActive = false);
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(owner.Client, id, before.Version, Body(11))).StatusCode);
        Assert.Equal(before, await Persisted(id));
    }

    [Theory]
    [InlineData("2030-11-03T05:00:00Z", 409)]
    [InlineData("2030-11-03T06:00:00Z", 200)]
    [InlineData("2031-03-09T06:30:00Z", 200)]
    [InlineData("2031-03-09T07:00:00Z", 200)]
    public async Task DstUsesAuthoritativeCalculator(string startTimeUtc, int code)
    {
        var owner = await Owner(); var id = await Seed(owner.Id, AppointmentStatus.Pending); var before = await Persisted(id);
        await Edit(async db => {
            (await db.Businesses.FindAsync(owner.Id))!.TimeZoneId = "America/New_York";
            var shift = await db.WorkingPeriods.SingleAsync(p => p.BusinessId == owner.Id); shift.StartTime = new(0, 0); shift.EndTime = new(5, 0);
        });
        Assert.Equal(code, (int)(await Put(owner.Client, id, before.Version, new { startTimeUtc })).StatusCode);
        if (code == 200) Assert.Equal(TimeSpan.FromMinutes(45), (await Persisted(id)).End - (await Persisted(id)).Start);
        else Assert.Equal(before, await Persisted(id));
    }

    [Theory]
    [InlineData(true, 200)]
    [InlineData(false, 409)]
    [Trait("Category", "Concurrency")]
    public async Task EntireIntervalAcrossMidnight(bool adjacentCoverage, int code)
    {
        var owner = await Owner(); var id = await Seed(owner.Id, AppointmentStatus.Pending); var before = await Persisted(id);
        await Edit(db => {
            db.WorkingPeriods.Add(new WorkingPeriod { BusinessId = owner.Id, DayOfWeek = DayOfWeek.Sunday, StartTime = new(23, 0), EndTime = new(0, 0), EndsAtMidnight = true });
            if (adjacentCoverage) db.WorkingPeriods.Add(new WorkingPeriod { BusinessId = owner.Id, DayOfWeek = DayOfWeek.Monday, StartTime = new(0, 0), EndTime = new(1, 0) });
            return Task.CompletedTask;
        });
        Assert.Equal(code, (int)(await Put(owner.Client, id, before.Version, Body(23, 30))).StatusCode);
        if (code == 200) Assert.Equal(Utc(0, 15).AddDays(1), (await Persisted(id)).End);
        else Assert.Equal(before, await Persisted(id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "Concurrency")]
    public async Task ActualSqlDeadlockReplaysWholeOperationWithOriginalToken(bool competingStatus)
    {
        var owner = await Owner(); var id = await Seed(owner.Id, AppointmentStatus.Pending); var before = await Persisted(id);
        (await Put(owner.Client, id, before.Version, Body(9))).EnsureSuccessStatusCode();
        await using var peer = new Microsoft.Data.SqlClient.SqlConnection(factory.ConnectionString);
        await peer.OpenAsync();
        await using var tx = (Microsoft.Data.SqlClient.SqlTransaction)await peer.BeginTransactionAsync();
        async Task Peer(string sql) {
            await using var c = new Microsoft.Data.SqlClient.SqlCommand(sql, peer, tx);
            c.Parameters.AddWithValue("@business", owner.Id); c.Parameters.AddWithValue("@id", id);
            await c.ExecuteNonQueryAsync();
        }
        // Deliberate inverse ordering in the test peer creates a real server lock cycle.
        await Peer(competingStatus ? "UPDATE dbo.Appointments SET Status = 'Cancelled' WHERE Id = @id"
            : "UPDATE dbo.WorkingPeriods SET StartTime = StartTime WHERE BusinessId = @business");
        var blocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var attempts = 0;
        factory.Commands.BeforeReader = async c => {
            if (c.CommandText.Contains("WITH (UPDLOCK, HOLDLOCK)")) {
                Interlocked.Increment(ref attempts);
                await using var priority = c.Connection!.CreateCommand(); priority.Transaction = c.Transaction;
                priority.CommandText = "SET DEADLOCK_PRIORITY LOW"; await priority.ExecuteNonQueryAsync();
            }
            if (c.CommandText.Contains(competingStatus ? "FROM [Appointments]" : "FROM [WorkingPeriods]")) blocked.TrySetResult();
        };
        try {
            var pending = Put(owner.Client, id, before.Version, Body(11));
            await blocked.Task.WaitAsync(TimeSpan.FromSeconds(20));
            await Peer("UPDATE dbo.Businesses SET Name = Name WHERE Id = @business");
            await tx.CommitAsync();
            var response = await pending.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal(competingStatus ? HttpStatusCode.PreconditionFailed : HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(2, attempts);
        } finally { factory.Commands.BeforeReader = null; }
        var after = await Persisted(id);
        Assert.Equal(competingStatus ? AppointmentStatus.Cancelled : AppointmentStatus.Pending, after.Status);
        Assert.Equal(competingStatus ? before.Start : Utc(11), after.Start);
        Assert.Equal(before.CustomerId, after.CustomerId);
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task ConcurrentStatusAndRescheduleUseSqlOriginalRowVersion()
    {
        var owner = await Owner(); var id = await Seed(owner.Id, AppointmentStatus.Pending); var before = await Persisted(id);
        (await Put(owner.Client, id, before.Version, Body(9))).EnsureSuccessStatusCode();
        var reachedWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        factory.Commands.BeforeReader = async c => {
            if (!c.CommandText.Contains("UPDATE [Appointments]")) return;
            Assert.Contains("OUTPUT INSERTED.[RowVersion]", c.CommandText);
            Assert.Matches(@"WHERE \[Id\] = @\w+ AND \[RowVersion\] = @\w+", c.CommandText);
            Assert.Contains(c.Parameters.Cast<DbParameter>(), p => p.Value is byte[] b && AvailabilityETag.Format(b) == before.Version);
            if (c.CommandText.Contains("[StartTime] =")) {
                Assert.DoesNotContain("[Status] =", c.CommandText); Assert.DoesNotContain("[CustomerId] =", c.CommandText);
                reachedWrite.TrySetResult(); await release.Task.WaitAsync(TimeSpan.FromSeconds(20));
            }
        };
        try {
            var move = Put(owner.Client, id, before.Version, Body(11));
            await reachedWrite.Task.WaitAsync(TimeSpan.FromSeconds(20));
            using var statusRequest = new HttpRequestMessage(HttpMethod.Put, Route + id + "/status") { Content = JsonContent.Create(new { status = "Cancelled" }) };
            statusRequest.Headers.TryAddWithoutValidation("If-Match", before.Version);
            var cancel = owner.Client.SendAsync(statusRequest);
            release.TrySetResult();
            var results = await Task.WhenAll(move, cancel);
            Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
            Assert.Single(results, r => r.StatusCode == HttpStatusCode.PreconditionFailed);
        } finally { release.TrySetResult(); factory.Commands.BeforeReader = null; }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "Concurrency")]
    public async Task WrappedDeadlockAfterSqlWriteRollsBackAndHasBoundedReplay(bool exhaust)
    {
        var owner = await Owner(); var id = await Seed(owner.Id, AppointmentStatus.Pending); var before = await Persisted(id);
        var writes = 0;
        factory.Commands.AfterReader = c => {
            if (!c.CommandText.Contains("UPDATE [Appointments]")) return;
            writes++;
            if (exhaust || writes == 1) throw new DbUpdateException("simulated wrapped deadlock after SQL update", SqlError(1205));
        };
        try {
            var response = await Put(owner.Client, id, before.Version, Body(11));
            Assert.Equal(exhaust ? HttpStatusCode.InternalServerError : HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(exhaust ? 4 : 2, writes);
        } finally { factory.Commands.AfterReader = null; }
        var after = await Persisted(id);
        if (exhaust) Assert.Equal(before, after);
        else Assert.Equal(before with { Start = Utc(11), End = Utc(11, 45), Version = after.Version }, after);
    }

    [Fact]
    public async Task SameSlotStillRevalidatesAvailability()
    {
        var owner = await Owner(); var id = await Seed(owner.Id, AppointmentStatus.Pending); var before = await Persisted(id);
        await Edit(db => { db.UnavailablePeriods.Add(new UnavailablePeriod { BusinessId = owner.Id, StartDateTime = Utc(9, 15), EndDateTime = Utc(10) }); return Task.CompletedTask; });
        Assert.Equal(HttpStatusCode.Conflict, (await Put(owner.Client, id, before.Version, Body(9))).StatusCode);
        Assert.Equal(before, await Persisted(id));
    }

    private static string SlotsPath(Guid id) => Route + id + "/reschedule-availability?startDate=2030-06-16&endDate=2030-06-16";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RescheduleAvailabilityHistoricalDurationSelfExclusionAndInactiveService(bool inactive)
    {
        var owner = await Owner(); var id = await Seed(owner.Id, AppointmentStatus.Pending); var before = await Persisted(id);
        await Edit(async db => { var service = await db.Services.FindAsync(before.ServiceId); service!.DurationMinutes = 15; service.IsActive = !inactive; });
        var response = await owner.Client.GetAsync(SlotsPath(id));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("UTC", body.GetProperty("timeZoneId").GetString());
        var slots = body.GetProperty("days")[0].GetProperty("slots").EnumerateArray().ToArray();
        Assert.Contains(slots, slot => slot.GetProperty("startTimeUtc").GetDateTime() == Utc(9));
        Assert.Contains(slots, slot => slot.GetProperty("startTimeUtc").GetDateTime() == Utc(9, 15));
        Assert.All(slots, slot => Assert.Equal(TimeSpan.FromMinutes(45), slot.GetProperty("endTimeUtc").GetDateTime() - slot.GetProperty("startTimeUtc").GetDateTime()));
        Assert.DoesNotContain(slots, slot => slot.GetProperty("startTimeUtc").GetDateTime() == Utc(16, 30));
        Assert.Equal(HttpStatusCode.OK, (await Put(owner.Client, id, before.Version, Body(9, 15))).StatusCode);
    }

    [Theory]
    [InlineData(AppointmentStatus.Completed)]
    [InlineData(AppointmentStatus.Cancelled)]
    public async Task RescheduleAvailabilityRejectsTerminalStatuses(AppointmentStatus status)
    {
        var owner = await Owner(); var id = await Seed(owner.Id, status);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Client.GetAsync(SlotsPath(id))).StatusCode);
    }

    [Fact]
    public async Task RescheduleAvailabilityExcludesOnlySelfAndMatchesPutValidation()
    {
        var owner = await Owner(); var id = await Seed(owner.Id, AppointmentStatus.Confirmed); var before = await Persisted(id);
        await Edit(async db => {
            var source = await db.Appointments.AsNoTracking().SingleAsync(a => a.Id == id);
            db.Appointments.Add(new Appointment { BusinessId = owner.Id, CustomerId = source.CustomerId, ServiceId = source.ServiceId,
                ReferenceCode = Guid.NewGuid().ToString("N"), StartTime = Utc(11, 30), EndTime = Utc(12), Status = AppointmentStatus.Confirmed,
                ServiceNameSnapshot = "Other", ServiceDurationSnapshot = 30, ServicePriceSnapshot = 5 });
            db.UnavailablePeriods.Add(new UnavailablePeriod { BusinessId = owner.Id, StartDateTime = Utc(13), EndDateTime = Utc(14) });
        });
        var body = await owner.Client.GetFromJsonAsync<JsonElement>(SlotsPath(id));
        var starts = body.GetProperty("days")[0].GetProperty("slots").EnumerateArray().Select(s => s.GetProperty("startTimeUtc").GetDateTime()).ToArray();
        Assert.Contains(Utc(9, 15), starts); Assert.Contains(Utc(12), starts);
        Assert.DoesNotContain(Utc(11), starts); Assert.DoesNotContain(Utc(13), starts);
        Assert.Equal(HttpStatusCode.Conflict, (await Put(owner.Client, id, before.Version, Body(11))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Put(owner.Client, id, before.Version, Body(13))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Put(owner.Client, id, before.Version, Body(12))).StatusCode);
    }

    [Fact]
    public async Task RescheduleAvailabilityTenantAuthorizationActivationAndDateValidation()
    {
        var owner = await Owner(); var other = await Owner(); var id = await Seed(owner.Id, AppointmentStatus.Pending);
        Assert.Equal(HttpStatusCode.NotFound, (await other.Client.GetAsync(SlotsPath(id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.Client.GetAsync(SlotsPath(Guid.NewGuid()))).StatusCode);
        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(SlotsPath(id))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Client.GetAsync(SlotsPath(id) + "&tenantId=" + other.Id)).StatusCode);
        foreach (var query in new[] { "", "?startDate=&endDate=2030-06-16", "?startDate=2030-06-14&endDate=2030-06-16", "?startDate=2030-06-16&endDate=2030-07-17" })
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.Client.GetAsync(Route + id + "/reschedule-availability" + query)).StatusCode);
        await Edit(async db => (await db.Businesses.FindAsync(owner.Id))!.IsActive = false);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.Client.GetAsync(SlotsPath(id))).StatusCode);
    }

    // This creates a simulated provider exception; it is not an actual SQL Server deadlock.
    private static SqlException SqlError(int number)
    {
        var errorConstructor = typeof(SqlError).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance)
            .First(c => c.GetParameters().Length == 8);
        var error = (SqlError)errorConstructor.Invoke([number, (byte)0, (byte)13, "test", "Simulated SQL failure", "test", 1, null]);
        var collection = (SqlErrorCollection)Activator.CreateInstance(typeof(SqlErrorCollection), true)!;
        typeof(SqlErrorCollection).GetMethod("Add", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(collection, [error]);
        return (SqlException)typeof(SqlException).GetMethod("CreateException", BindingFlags.NonPublic | BindingFlags.Static,
            null, [typeof(SqlErrorCollection), typeof(string)], null)!.Invoke(null, [collection, "test"])!;
    }
    [Fact]
    public async Task AdminAndClientTenantQueryAreRejected()
    {
        var owner = await Owner(); var id = await Seed(owner.Id, AppointmentStatus.Pending); var before = await Persisted(id);
        foreach (var key in new[] { "businessId", "tenantId", "ownerId" }) {
            using var request = new HttpRequestMessage(HttpMethod.Put, Route + id + "/reschedule?" + key + "=" + Guid.NewGuid()) { Content = JsonContent.Create(Body(11)) };
            request.Headers.TryAddWithoutValidation("If-Match", before.Version);
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.Client.SendAsync(request)).StatusCode);
        }
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roles.RoleExistsAsync("Admin")) Assert.True((await roles.CreateAsync(new IdentityRole("Admin"))).Succeeded);
        var email = $"t39admin-{Guid.NewGuid():N}@example.com";
        var admin = new ApplicationUser { Email = email, UserName = email };
        Assert.True((await users.CreateAsync(admin, "SecurePassword123!")).Succeeded);
        Assert.True((await users.AddToRoleAsync(admin, "Admin")).Succeeded);
        using var client = factory.CreateDefaultClient(new TestCsrfClientHandler());
        await Login(client, email);
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(client, id, before.Version, Body(11))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(SlotsPath(id))).StatusCode);
        Assert.Equal(before, await Persisted(id));
    }

    private static Task<HttpResponseMessage> Put(HttpClient client, Guid id, string? tag, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, Route + id + "/reschedule") { Content = JsonContent.Create(body) };
        if (tag is not null) request.Headers.TryAddWithoutValidation("If-Match", tag);
        return client.SendAsync(request);
    }

    private async Task<(HttpClient Client, Guid Id)> Owner()
    {
        var client = factory.CreateDefaultClient(new TestCsrfClientHandler());
        clients.Add(client);
        var number = Interlocked.Increment(ref ip);
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, $"10.99.{number / 250 + 1}.{number % 250 + 1}");
        var email = $"t39_{Guid.NewGuid():N}@example.com";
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
        var business = await db.Businesses.SingleAsync(b => b.Id == businessId);
        business.TimeZoneId = "UTC";
        business.WorkingPeriods.Add(new WorkingPeriod { DayOfWeek = DayOfWeek.Sunday, StartTime = new(9, 0), EndTime = new(17, 0) });
        var appointment = new Appointment { Id = Guid.NewGuid(), BusinessId = businessId, Customer = customer, Service = service,
            ReferenceCode = Guid.NewGuid().ToString("N"), StartTime = Utc(9),
            EndTime = Utc(9, 45), Status = status,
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
