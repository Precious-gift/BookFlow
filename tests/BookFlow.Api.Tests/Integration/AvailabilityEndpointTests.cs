using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookFlow.Api.Formatting;
using BookFlow.Api.Tests.TestDoubles;
using BookFlow.Application.Models.Auth;
using BookFlow.Application.Models.Availability;
using BookFlow.Domain.Entities;
using BookFlow.Infrastructure.Persistence;
using BookFlow.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookFlow.Api.Tests.Integration;

public class AvailabilityEndpointTests(AvailabilityTestFactory factory, Xunit.Abstractions.ITestOutputHelper output)
    : IClassFixture<AvailabilityTestFactory>, IDisposable
{
    private const string Route = "/api/v1/availability";
    private static int _ip;
    private readonly List<HttpClient> _clients = [];

    public void Dispose()
    {
        factory.Commands.BeforeReader = null;
        factory.Commands.AfterReader = null;
        foreach (var client in _clients)
            client.Dispose();
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task ConcurrentPutsWithSameETag_CommitOnlyTheWinner()
    {
        var owner = await OwnerAsync();
        var other = await OwnerAsync();
        var otherInitial = await ReadAsync(other.Client);
        var history = await SeedProtectedAsync(owner.Id);
        var empty = await ReadAsync(owner.Client);
        (await Put(owner.Client, empty.Tag, Schedule(3))).EnsureSuccessStatusCode();
        var initial = await ReadAsync(owner.Client);
        var initialBusiness = await BusinessFieldsAsync(owner.Id);
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrivals = 0;
        factory.Commands.BeforeReader = async command =>
        {
            if (!IsParentUpdate(command)) return;
            Assert.Contains("OUTPUT INSERTED.[RowVersion]", command.CommandText);
            Assert.Matches(@"WHERE \[Id\] = @\w+ AND \[RowVersion\] = @\w+", command.CommandText);
            Assert.Contains(command.Parameters.Cast<DbParameter>(), p =>
                p.Value is byte[] bytes && AvailabilityETag.Format(bytes) == initial.Tag);
            if (Interlocked.Increment(ref arrivals) == 2) both.TrySetResult();
            await both.Task.WaitAsync(TimeSpan.FromSeconds(15));
        };
        var payloads = new[] { Schedule(1), Schedule(2) };
        var results = await Task.WhenAll(payloads.Select(payload => Put(owner.Client, initial.Tag, payload)));
        var winner = Array.FindIndex(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.InRange(winner, 0, 1);
        Assert.Equal(HttpStatusCode.PreconditionFailed, results[1 - winner].StatusCode);
        output.WriteLine($"Request {winner + 1} committed (200), request {2 - winner} lost (412).");
        Assert.Equal(2, arrivals);
        var final = await ReadAsync(owner.Client);
        Assert.NotEqual(initial.Tag, final.Tag);
        Assert.Equal(results[winner].Headers.ETag!.Tag, final.Tag);
        var winningPayload = payloads[winner];
        Assert.Equal(winner + 1, (int)Assert.Single(final.Data.WorkingPeriods).DayOfWeek);
        Assert.Equal(3, final.Data.UnavailablePeriods.Length);
        Assert.Equal(history, final.Data.UnavailablePeriods.Take(2).Select(p => p.Id));
        Assert.Equal($"future {winner + 1}", final.Data.UnavailablePeriods.Last().Reason);
        Assert.Equal(winner + 1, (int)Assert.Single(final.Data.WorkingPeriods).DayOfWeek);
        Assert.Equal("22:00:00.0000001", Assert.Single(final.Data.WorkingPeriods).StartTime.ToString("HH:mm:ss.fffffff"));
        Assert.Equal("00:00:00", Assert.Single(final.Data.WorkingPeriods).EndTime.ToString("HH:mm:ss"));
        Assert.True(Assert.Single(final.Data.WorkingPeriods).EndsAtMidnight);
        Assert.Equal(new DateTime(2099, 6, 1, 8, 0, 0, DateTimeKind.Utc).AddTicks(1), final.Data.UnavailablePeriods.Last().StartDateTime);
        Assert.Equal(new DateTime(2099, 6, 2, 12, 0, 0, DateTimeKind.Utc), final.Data.UnavailablePeriods.Last().EndDateTime);
        Assert.Equal($"future {winner + 1}", final.Data.UnavailablePeriods.Last().Reason);
        Assert.DoesNotContain($"future {2 - winner}", final.Json);
        var winningJson = JsonSerializer.Serialize(winningPayload, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Contains($"\"dayOfWeek\":{winner + 1}", winningJson);
        Assert.Contains("\"startTime\":\"22:00:00.0000001\"", winningJson);
        Assert.Contains("\"endTime\":\"00:00:00\"", winningJson);
        Assert.Contains("\"endsAtMidnight\":true", winningJson);
        Assert.Contains("2099-06-01T08:00:00.0000001Z", winningJson);
        Assert.Contains("2099-06-02T12:00:00Z", winningJson);
        Assert.Contains($"future {winner + 1}", winningJson);
        Assert.Equal(initialBusiness, await BusinessFieldsAsync(owner.Id));
        Assert.Equal(otherInitial, await ReadAsync(other.Client));
        await AssertPersistedAsync(owner.Id, final);
        Assert.Equal(final.Json, await results[winner].Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ReadDuringReplacement_ReturnsScheduleAndVersionFromOneCommit()
    {
        var owner = await OwnerAsync();
        var initial = await ReadAsync(owner.Client);
        var startedRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var startedWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        factory.Commands.BeforeReader = async command =>
        {
            if (IsParentUpdate(command)) startedWrite.TrySetResult();
            if (command.CommandText.Contains("FROM [WorkingPeriods]") && startedRead.TrySetResult())
                await startedWrite.Task.WaitAsync(TimeSpan.FromSeconds(15));
        };
        var read = ReadAsync(owner.Client);
        await startedRead.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var write = Put(owner.Client, initial.Tag, Schedule(2));
        Assert.Equal(initial, await read);
        Assert.Equal(HttpStatusCode.OK, (await write).StatusCode);
        var after = await ReadAsync(owner.Client);
        Assert.NotEqual(initial.Tag, after.Tag);
        Assert.Equal(DayOfWeek.Tuesday, Assert.Single(after.Data.WorkingPeriods).DayOfWeek);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "Concurrency")]
    public async Task PersistenceFailureAfterSql_RollsBackParentAndAllChildren(bool afterChildSql)
    {
        var owner = await OwnerAsync();
        await SeedProtectedAsync(owner.Id);
        var initial = await ReadAsync(owner.Client);
        var seed = await Put(owner.Client, initial.Tag, Schedule(1));
        seed.EnsureSuccessStatusCode();
        var before = await ReadAsync(owner.Client);
        var fired = false;
        factory.Commands.AfterReader = command =>
        {
            if (afterChildSql ? command.CommandText.Contains("DELETE FROM [") : IsParentUpdate(command))
            {
                fired = true;
                throw new InvalidOperationException("Injected persistence failure.");
            }
        };
        var failed = await Put(owner.Client, before.Tag, Schedule(2));
        Assert.True(fired);
        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        await AssertPersistedAsync(owner.Id, before);
        await AssertNoOrphanedScheduleChildrenAsync(owner.Id, before);
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task Replacements_AdvanceVersionAndStalePutLeavesCommittedDataIntact()
    {
        var owner = await OwnerAsync();
        var empty = await ReadAsync(owner.Client);
        var emptyResult = await Put(owner.Client, empty.Tag, new { workingPeriods = Array.Empty<object>(), unavailablePeriods = Array.Empty<object>() });
        emptyResult.EnsureSuccessStatusCode();
        Assert.NotEqual(empty.Tag, emptyResult.Headers.ETag!.Tag);
        Assert.Empty(empty.Data.WorkingPeriods);
        Assert.Empty(empty.Data.UnavailablePeriods);
        var saved = await Put(owner.Client, emptyResult.Headers.ETag.Tag, Schedule(2));
        saved.EnsureSuccessStatusCode();
        var before = await ReadAsync(owner.Client);
        var identical = await Put(owner.Client, before.Tag, before.Data);
        identical.EnsureSuccessStatusCode();
        Assert.NotEqual(before.Tag, identical.Headers.ETag!.Tag);
        Assert.Equal(before.Json, (await ReadAsync(owner.Client)).Json);
        var stale = await Put(owner.Client, empty.Tag, Schedule(3));
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        await AssertPersistedAsync(owner.Id, before with { Tag = identical.Headers.ETag.Tag });
    }

    [Fact]
    public async Task HistoricalAndOngoingPeriods_AreImmutableAtBoundariesAndSurviveClearing()
    {
        var owner = await OwnerAsync();
        await SeedProtectedAsync(owner.Id);
        var initial = await ReadAsync(owner.Client);
        foreach (var p in initial.Data.UnavailablePeriods)
        {
            var edit = await Put(owner.Client, initial.Tag, new { unavailablePeriods = new[] { p with { Reason = "edited" } } });
            Assert.Equal(HttpStatusCode.BadRequest, edit.StatusCode);
        }
        var past = await Put(owner.Client, initial.Tag, new { unavailablePeriods = new[] { new { startDateTime = "2000-01-01T00:00:00Z", endDateTime = "2000-01-02T00:00:00Z" } } });
        Assert.Equal(HttpStatusCode.BadRequest, past.StatusCode);
        var overlap = await Put(owner.Client, initial.Tag, new { unavailablePeriods = new[] { new { startDateTime = factory.ReferenceUtc.AddMinutes(10), endDateTime = factory.ReferenceUtc.AddHours(2) } } });
        Assert.Equal(HttpStatusCode.BadRequest, overlap.StatusCode);
        var future = await Put(owner.Client, initial.Tag, Schedule(1));
        future.EnsureSuccessStatusCode();
        var current = await ReadAsync(owner.Client);
        var clear = await Put(owner.Client, current.Tag, new { unavailablePeriods = Array.Empty<object>() });
        clear.EnsureSuccessStatusCode();
        var cleared = await ReadAsync(owner.Client);
        Assert.Equal(initial.Data.UnavailablePeriods, cleared.Data.UnavailablePeriods);
        Assert.Equal(current.Data.WorkingPeriods, cleared.Data.WorkingPeriods);
        var unchanged = await Put(owner.Client, cleared.Tag, cleared.Data);
        unchanged.EnsureSuccessStatusCode();
        Assert.Equal(cleared.Json, (await ReadAsync(owner.Client)).Json);
    }

    [Fact]
    public async Task InvalidBodiesAndHeaders_LeaveBothCollectionsAndVersionIntact()
    {
        var owner = await OwnerAsync();
        var initial = await ReadAsync(owner.Client);
        (await Put(owner.Client, initial.Tag, Schedule(1))).EnsureSuccessStatusCode();
        var before = await ReadAsync(owner.Client);
        var missing = await Put(owner.Client, null, new { });
        Assert.Equal((HttpStatusCode)428, missing.StatusCode);
        foreach (var badHeader in new[] { "*", "W/" + before.Tag, before.Tag + ", " + before.Tag, "bad" })
            Assert.Equal(HttpStatusCode.BadRequest, (await Put(owner.Client, badHeader, new { })).StatusCode);

        var block = new { startDateTime = "2099-01-01T00:00:00Z", endDateTime = "2099-01-02T00:00:00Z" };
        object[] invalid =
        [
            new { workingPeriods = (object?)null }, new { unavailablePeriods = (object?)null },
            new { workingPeriods = new object?[] { null } }, new { unavailablePeriods = new object?[] { null } },
            new { workingPeriods = new[] { new { endTime = "12:00:00" } } },
            new { workingPeriods = new[] { new { dayOfWeek = 1, startTime = "12:00:00" } } },
            new { workingPeriods = new[] { new { dayOfWeek = 7, startTime = "08:00:00", endTime = "12:00:00" } } },
            new { workingPeriods = new[] { new { dayOfWeek = 1, startTime = "08:00:00", endTime = "12:00:00", endsAtMidnight = true } } },
            new { workingPeriods = new[] { Shift(1), Shift(1) } },
            new { workingPeriods = new[] { Local(1, "08:00:00", "08:00:00") } },
            new { workingPeriods = new[] { Local(1, "22:00:00", "02:00:00") } },
            new { workingPeriods = new[] { Local(1, "08:00:00", "12:00:00"), Local(1, "11:00:00", "16:00:00") } },
            new { workingPeriods = new[] { Shift(3) }, unavailablePeriods = new[] { block, block } },
            new { unavailablePeriods = new[] { new { startDateTime = block.startDateTime, endDateTime = block.startDateTime } } },
            new { unavailablePeriods = new[] { new { startDateTime = block.endDateTime, endDateTime = block.startDateTime } } },
            new { unavailablePeriods = new[] { new { block.startDateTime, block.endDateTime, reason = new string('a', 501) } } },
            new { businessId = owner.Id }, new { ownerId = "other" }, new { rowVersion = "bad" }
        ];
        foreach (var body in invalid)
        {
            var response = await Put(owner.Client, before.Tag, body);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        }
        foreach (var timestamp in new string?[] { null, "bad", "2099-01-01T00:00:00", "2099-01-01T00:00:00+00:00", "2099-01-01T01:00:00+01:00", "2099-01-01T00:00:00.12345678Z", "0001-01-01T00:00:00Z" })
        {
            var response = await Put(owner.Client, before.Tag, new { workingPeriods = Array.Empty<object>(), unavailablePeriods = new[] { new { startDateTime = timestamp, block.endDateTime } } });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("unavailablePeriods[0].startDateTime", await response.Content.ReadAsStringAsync());
        }
        await AssertPersistedAsync(owner.Id, before);
    }

    [Fact]
    public async Task OwnershipActivationAndCsrf_AreEnforcedByAvailabilityRoutes()
    {
        using var anonymous = factory.CreateDefaultClient(new TestCsrfClientHandler());
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Route)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Put(anonymous, null, new { })).StatusCode);
        var a = await OwnerAsync();
        var b = await OwnerAsync();
        var first = await ReadAsync(a.Client);
        var second = await ReadAsync(b.Client);
        var writes = await Task.WhenAll(Put(a.Client, first.Tag, Schedule(1)), Put(b.Client, second.Tag, Schedule(2)));
        Assert.All(writes, r => r.EnsureSuccessStatusCode());
        var own = await ReadAsync(a.Client);
        var other = await ReadAsync(b.Client);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(a.Client, own.Tag, other.Data)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(a.Client, own.Tag, new { unavailablePeriods = other.Data.UnavailablePeriods })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(a.Client, own.Tag, new { workingPeriods = new[] { own.Data.WorkingPeriods[0], own.Data.WorkingPeriods[0] } })).StatusCode);
        using var raw = new HttpRequestMessage(HttpMethod.Put, Route) { Content = JsonContent.Create(new { }) };
        raw.Headers.Add("If-Match", own.Tag);
        raw.Headers.Add("Origin", "http://localhost:3000");
        raw.Headers.Add("X-Test-Raw-Csrf", "1");
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Client.SendAsync(raw)).StatusCode);
        await AssertPersistedAsync(a.Id, own);
        await AssertPersistedAsync(b.Id, other);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        await db.Businesses.Where(row => row.Id == a.Id).ExecuteUpdateAsync(set => set.SetProperty(row => row.IsActive, false));
        var deactivated = await ReadAsync(a.Client);
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(a.Client, deactivated.Tag, Schedule(4))).StatusCode);
    }

    [Fact]
    public async Task SplitShiftsAndAdjacentBlocks_RoundTripAndEditableIdsRemainStable()
    {
        var owner = await OwnerAsync();
        var initial = await ReadAsync(owner.Client);
        var rows = new[] {
            Local(1, "08:00:00", "12:00:00"), Local(1, "12:00:00", "16:00:00"), Shift(1),
            Local(2, "00:00:00", "02:00:00"), Local(3, "00:00:00", "00:00:00", true)
        };
        var payload = new {
            workingPeriods = rows,
            unavailablePeriods = new[] {
                new { startDateTime = "2099-01-01T23:00:00.0000001Z", endDateTime = "2099-01-02T03:00:00Z" },
                new { startDateTime = "2099-01-02T03:00:00Z", endDateTime = "2099-01-02T08:00:00Z" }
            }
        };
        (await Put(owner.Client, initial.Tag, payload)).EnsureSuccessStatusCode();
        var saved = await ReadAsync(owner.Client);
        Assert.Equal(5, saved.Data.WorkingPeriods.Length);
        Assert.True(saved.Data.WorkingPeriods[2].EndsAtMidnight);
        Assert.Equal(1, saved.Data.WorkingPeriods[2].StartTime.Ticks % TimeSpan.TicksPerSecond);
        Assert.Contains("2099-01-01T23:00:00.0000001Z", saved.Json);
        var editing = new {
            workingPeriods = new[] { saved.Data.WorkingPeriods[0] with { DayOfWeek = DayOfWeek.Friday } },
            unavailablePeriods = new[] { saved.Data.UnavailablePeriods[0] with { Reason = "edited future" } }
        };
        (await Put(owner.Client, saved.Tag, editing)).EnsureSuccessStatusCode();
        var edited = await ReadAsync(owner.Client);
        Assert.Equal(editing.workingPeriods, edited.Data.WorkingPeriods);
        Assert.Equal(editing.unavailablePeriods, edited.Data.UnavailablePeriods);
        (await Put(owner.Client, edited.Tag, new { workingPeriods = Array.Empty<object>() })).EnsureSuccessStatusCode();
        var cleared = await ReadAsync(owner.Client);
        Assert.Empty(cleared.Data.WorkingPeriods);
        Assert.Equal(edited.Data.UnavailablePeriods, cleared.Data.UnavailablePeriods);
    }

    [Fact]
    public async Task BusinessProfileEdit_InvalidatesScheduleETag()
    {
        var owner = await OwnerAsync();
        var initial = await ReadAsync(owner.Client);
        var profile = new { name = "Edited owner profile", slug = $"edit-{Guid.NewGuid():N}", timeZoneId = "Africa/Lagos", currencyCode = "NGN", currencySymbol = "₦" };
        (await owner.Client.PutAsJsonAsync("/api/v1/business-profile", profile)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.PreconditionFailed, (await Put(owner.Client, initial.Tag, Schedule(1))).StatusCode);
        var current = await ReadAsync(owner.Client);
        Assert.Equal(initial.Json, current.Json);
        Assert.NotEqual(initial.Tag, current.Tag);
        Assert.Contains(profile.name, await owner.Client.GetStringAsync("/api/v1/business-profile"));
    }

    [Fact]
    public async Task ScheduleReplacementPreservesExistingAppointmentCustomerAndService()
    {
        var owner = await OwnerAsync();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var customer = new Customer { BusinessId = owner.Id, Name = "Booked customer", NormalizedPhone = "+15550001234" };
        var service = new Service { BusinessId = owner.Id, Name = "Consultation", Price = 20, DurationMinutes = 30 };
        var booking = new Appointment
        {
            BusinessId = owner.Id, Customer = customer, Service = service, ReferenceCode = "AVAIL-TEST",
            StartTime = factory.ReferenceUtc, EndTime = factory.ReferenceUtc.AddMinutes(30),
            ServiceNameSnapshot = service.Name, ServicePriceSnapshot = service.Price, ServiceDurationSnapshot = service.DurationMinutes
        };
        db.Appointments.Add(booking);
        await db.SaveChangesAsync();
        var initial = await ReadAsync(owner.Client);
        (await Put(owner.Client, initial.Tag, Schedule(1))).EnsureSuccessStatusCode();
        db.ChangeTracker.Clear();
        var stored = await db.Appointments.Include(a => a.Customer).Include(a => a.Service).SingleAsync(a => a.Id == booking.Id);
        Assert.Equal(booking.RowVersion, stored.RowVersion);
        Assert.Equal(customer.Name, stored.Customer.Name);
        Assert.Equal(service.Id, stored.Service.Id);
        Assert.Equal(service.Price, stored.Service.Price);
        Assert.True(stored.Service.IsActive);
    }

    [Fact]
    public async Task AdministratorCannotReadOrWriteAnOwnerSchedule()
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roles.RoleExistsAsync("Admin"))
            Assert.True((await roles.CreateAsync(new IdentityRole("Admin"))).Succeeded);
        var email = $"admin-{Guid.NewGuid():N}@example.com";
        var admin = new ApplicationUser { Email = email, UserName = email };
        const string password = "SecurePassword123!";
        Assert.True((await users.CreateAsync(admin, password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(admin, "Admin")).Succeeded);
        using var client = factory.CreateDefaultClient(new TestCsrfClientHandler());
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Add("Cookie", login.Headers.GetValues("Set-Cookie")
            .Single(c => c.StartsWith(".AspNetCore.Identity.Application=")).Split(';')[0]);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Route)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(client, null, new { })).StatusCode);
    }

    private static bool IsParentUpdate(DbCommand command) => command.CommandText.Contains("UPDATE [Businesses]");
    private static object Local(int dayOfWeek, string startTime, string endTime, bool endsAtMidnight = false)
        => new { dayOfWeek, startTime, endTime, endsAtMidnight };
    private static object Shift(int day) => new { dayOfWeek = day, startTime = "22:00:00.0000001", endTime = "00:00:00", endsAtMidnight = true };
    private static object Schedule(int day) => new
    {
        workingPeriods = new[] { Shift(day) },
        unavailablePeriods = new[] { new { startDateTime = "2099-06-01T08:00:00.0000001Z", endDateTime = "2099-06-02T12:00:00Z", reason = $"  future {day}  " } }
    };

    private async Task<(HttpClient Client, Guid Id)> OwnerAsync()
    {
        var client = factory.CreateDefaultClient(new TestCsrfClientHandler());
        _clients.Add(client);
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, $"10.90.1.{Interlocked.Increment(ref _ip)}");
        var name = $"Owner {Guid.NewGuid():N}";
        var email = $"av{Guid.NewGuid():N}@example.com";
        const string password = "SecurePassword123!";
        (await client.PostAsJsonAsync("/api/v1/auth/register", new { email, password, businessName = name })).EnsureSuccessStatusCode();
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        login.EnsureSuccessStatusCode();
        var cookie = login.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(".AspNetCore.Identity.Application=")).Split(';')[0];
        client.DefaultRequestHeaders.Add("Cookie", cookie);
        var me = await client.GetFromJsonAsync<AuthMeResponse>("/api/v1/auth/me");
        return (client, me!.BusinessId!.Value);
    }

    private async Task<Guid[]> SeedProtectedAsync(Guid id)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var now = factory.ReferenceUtc;
        var rows = new[] {
            new UnavailablePeriod { BusinessId = id, StartDateTime = now.AddHours(-2), EndDateTime = now, Reason = "history" },
            new UnavailablePeriod { BusinessId = id, StartDateTime = now, EndDateTime = now.AddHours(1), Reason = "ongoing" }
        };
        db.AddRange(rows);
        await db.SaveChangesAsync();
        return rows.Select(p => p.Id).ToArray();
    }

    private async Task<string> BusinessFieldsAsync(Guid id)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var business = await db.Businesses.SingleAsync(b => b.Id == id);
        return JsonSerializer.Serialize(db.Entry(business).Properties.Where(p => p.Metadata.Name != "RowVersion")
            .ToDictionary(p => p.Metadata.Name, p => p.CurrentValue));
    }

    private static async Task<HttpResponseMessage> Put(HttpClient client, string? tag, object payload)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, Route) { Content = JsonContent.Create(payload) };
        if (tag != null) request.Headers.TryAddWithoutValidation("If-Match", tag);
        return await client.SendAsync(request);
    }

    private sealed record Snapshot(string Tag, string Json)
    {
        public AvailabilityResponse Data => JsonSerializer.Deserialize<AvailabilityResponse>(Json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    private static async Task<Snapshot> ReadAsync(HttpClient client)
    {
        var get = await client.GetAsync(Route);
        get.EnsureSuccessStatusCode();
        return new Snapshot(get.Headers.ETag!.Tag, await get.Content.ReadAsStringAsync());
    }

    private async Task AssertPersistedAsync(Guid id, Snapshot expected)
    {
        await using var db = new BookFlowDbContext(new DbContextOptionsBuilder<BookFlowDbContext>().UseSqlServer(factory.ConnectionString).Options);
        Assert.Equal(expected.Tag, AvailabilityETag.Format(await db.Businesses.Where(b => b.Id == id).Select(b => b.RowVersion).SingleAsync()));
        var working = await db.WorkingPeriods.Where(p => p.BusinessId == id).OrderBy(p => p.DayOfWeek).ThenBy(p => p.StartTime)
            .Select(p => new WorkingPeriodResponse(p.Id, p.DayOfWeek, p.StartTime, p.EndTime, p.EndsAtMidnight)).ToArrayAsync();
        var unavailable = await db.UnavailablePeriods.Where(p => p.BusinessId == id).OrderBy(p => p.StartDateTime)
            .Select(p => new UnavailablePeriodResponse(p.Id, p.StartDateTime, p.EndDateTime, p.Reason)).ToArrayAsync();
        Assert.Equal(expected.Data.WorkingPeriods, working);
        Assert.Equal(expected.Data.UnavailablePeriods, unavailable);
    }

    private async Task AssertNoOrphanedScheduleChildrenAsync(Guid id, Snapshot expected)
    {
        await using var db = new BookFlowDbContext(new DbContextOptionsBuilder<BookFlowDbContext>().UseSqlServer(factory.ConnectionString).Options);
        Assert.Equal(expected.Tag, AvailabilityETag.Format(await db.Businesses.Where(b => b.Id == id).Select(b => b.RowVersion).SingleAsync()));
        Assert.Equal(expected.Data.WorkingPeriods.Length, await db.WorkingPeriods.CountAsync(p => p.BusinessId == id));
        Assert.Equal(expected.Data.UnavailablePeriods.Length, await db.UnavailablePeriods.CountAsync(p => p.BusinessId == id));
        Assert.Equal(0, await db.WorkingPeriods.CountAsync(p => !db.Businesses.Any(b => b.Id == p.BusinessId)));
        Assert.Equal(0, await db.UnavailablePeriods.CountAsync(p => !db.Businesses.Any(b => b.Id == p.BusinessId)));
    }
}
