using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using BookFlow.Api.Tests.TestDoubles;
using BookFlow.Application.Interfaces;
using BookFlow.Application.Models.PublicBooking;
using BookFlow.Domain.Entities;
using BookFlow.Domain.Enums;
using BookFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static BookFlow.Api.Tests.Integration.PublicBookingEndpointTests;

namespace BookFlow.Api.Tests.Integration;

public sealed class BookingCreationTests(BookingCreationTestFactory factory) : IClassFixture<BookingCreationTestFactory>
{
    private static int ip;
    private static DateTime Utc(int hour, int minute = 0) => new(2030, 6, 16, hour, minute, 0, DateTimeKind.Utc);
    private static string Path(Business b) => $"/api/v1/public/b/{b.Slug}/bookings";
    private static CreateBookingRequest Request(Service s, int hour = 9, int minute = 0, string phone = "+16502530000") =>
        new(s.Id, Utc(hour, minute).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"), "Jane Doe", phone, "jane@example.com");
    private HttpClient Client(bool csrf = true)
    {
        var client = csrf ? factory.CreateDefaultClient(new TestCsrfClientHandler()) : factory.CreateDefaultClient();
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, $"198.51.{Interlocked.Increment(ref ip) / 250}.{ip % 250 + 1}");
        return client;
    }
    private async Task<(Business Business, Service Service)> Seed(string zone = "UTC")
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var b = NewBusiness(db); b.TimeZoneId = zone;
        var s = AddService(b, "Consultation"); s.DurationMinutes = 60;
        b.WorkingPeriods.Add(new WorkingPeriod { DayOfWeek = DayOfWeek.Sunday, StartTime = new(9, 0), EndTime = new(17, 0) });
        await db.SaveChangesAsync();
        return (b, s);
    }
    private async Task Inspect(Func<BookFlowDbContext, Task> action)
    {
        using var scope = factory.Services.CreateScope();
        await action(scope.ServiceProvider.GetRequiredService<BookFlowDbContext>());
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task TenSimultaneousHttpRequests_OneCreatedNineConflicts_NoOrphans()
    {
        var (b, s) = await Seed();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrived = 0;
        var connections = new System.Collections.Concurrent.ConcurrentBag<Guid>();
        factory.Commands.BeforeReader = async command =>
        {
            if (!command.CommandText.Contains("WITH (UPDLOCK, HOLDLOCK) WHERE Slug")) return;
            connections.Add(((SqlConnection)command.Connection!).ClientConnectionId);
            if (Interlocked.Increment(ref arrived) == 10) gate.TrySetResult();
            await gate.Task.WaitAsync(TimeSpan.FromSeconds(20));
        };
        try
        {
            var tasks = Enumerable.Range(0, 10).Select(async i =>
            {
                using var client = Client();
                using var response = await client.PostAsJsonAsync(Path(b), Request(s, phone: $"guest{i}"));
                return response.StatusCode;
            }).ToArray();
            var results = await Task.WhenAll(tasks);
            Assert.Equal(10, arrived);
            Assert.Equal(10, connections.Distinct().Count());
            Assert.Equal(1, results.Count(r => r == HttpStatusCode.Created));
            Assert.Equal(9, results.Count(r => r == HttpStatusCode.Conflict));
        }
        finally { factory.Commands.BeforeReader = null; gate.TrySetResult(); }
        await Inspect(async db =>
        {
            var appointment = await db.Appointments.SingleAsync(a => a.BusinessId == b.Id);
            var customer = await db.Customers.SingleAsync(c => c.BusinessId == b.Id);
            Assert.Equal(customer.Id, appointment.CustomerId);
        });
    }

    [Fact]
    public async Task CreatedSummary_SnapshotsPending_AdjacentReuseAndTenantSeparation()
    {
        var (b, s) = await Seed();
        using var client = Client();
        using var response = await client.PostAsJsonAsync(Path(b), Request(s) with { CustomerPhone = "650 253 0000", CustomerPhoneRegion = "us" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(new[] { "endTimeUtc", "referenceCode", "serviceNameSnapshot", "servicePriceSnapshot", "startTimeUtc", "status" }, json.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal("Pending", json.GetProperty("status").GetString());
        Assert.Equal("2030-06-16T09:00:00Z", json.GetProperty("startTimeUtc").GetString());
        Assert.Equal("2030-06-16T10:00:00Z", json.GetProperty("endTimeUtc").GetString());
        Assert.Equal(s.Name, json.GetProperty("serviceNameSnapshot").GetString());
        Assert.Equal(s.Price, json.GetProperty("servicePriceSnapshot").GetDecimal());
        Assert.Matches("^[A-Z0-9]{5}$", json.GetProperty("referenceCode").GetString()!);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(Path(b), Request(s, 10) with { CustomerName = "Updated" })).StatusCode);
        var (other, service) = await Seed();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(Path(other), Request(service))).StatusCode);
        await Inspect(async db =>
        {
            var appointments = await db.Appointments.Where(a => a.BusinessId == b.Id).ToArrayAsync();
            Assert.Equal(2, appointments.Length);
            Assert.All(appointments, a => { Assert.Equal(AppointmentStatus.Pending, a.Status); Assert.Equal(s.Price, a.ServicePriceSnapshot); Assert.Equal(60, a.ServiceDurationSnapshot); Assert.Equal(s.Name, a.ServiceNameSnapshot); });
            Assert.Single(appointments.Select(a => a.CustomerId).Distinct());
            var customer = await db.Customers.SingleAsync(c => c.BusinessId == b.Id);
            Assert.Equal("+16502530000", customer.NormalizedPhone); Assert.True(customer.IsPhoneValid); Assert.Equal("Updated", customer.Name);
            Assert.NotEqual(customer.Id, (await db.Customers.SingleAsync(c => c.BusinessId == other.Id)).Id);
        });
    }

    [Fact]
    public async Task DifferentServicesAndStarts_OverlapConflicts_CancelledDoesNotBlock()
    {
        var (b, s) = await Seed();
        Service other = null!;
        await Inspect(async db => { var business = await db.Businesses.FindAsync(b.Id); other = AddService(business!, "Other"); await db.SaveChangesAsync(); });
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); int arrived = 0;
        factory.Commands.BeforeReader = async c => { if (c.CommandText.Contains("WITH (UPDLOCK, HOLDLOCK) WHERE Slug")) { if (Interlocked.Increment(ref arrived) == 2) gate.TrySetResult(); await gate.Task.WaitAsync(TimeSpan.FromSeconds(20)); } };
        try
        {
            using var a = Client(); using var c = Client();
            var responses = await Task.WhenAll(a.PostAsJsonAsync(Path(b), Request(s)), c.PostAsJsonAsync(Path(b), Request(other, 9, 15, "second")));
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        }
        finally { factory.Commands.BeforeReader = null; gate.TrySetResult(); }
        await Inspect(async db => { var appt = await db.Appointments.SingleAsync(a => a.BusinessId == b.Id); appt.Status = AppointmentStatus.Cancelled; await db.SaveChangesAsync(); });
        using var client = Client();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(Path(b), Request(s))).StatusCode);
    }

    [Theory]
    [InlineData("business", 404)] [InlineData("inactiveBusiness", 404)]
    [InlineData("missingService", 404)] [InlineData("crossTenant", 404)] [InlineData("inactiveService", 400)]
    public async Task ResourceBoundaries(string condition, int status)
    {
        var (b, s) = await Seed();
        var request = Request(s); var path = Path(b);
        await Inspect(async db =>
        {
            if (condition == "business") path = "/api/v1/public/b/absent/bookings";
            if (condition == "inactiveBusiness") (await db.Businesses.FindAsync(b.Id))!.IsActive = false;
            if (condition == "missingService") request = request with { ServiceId = Guid.NewGuid() };
            if (condition == "inactiveService") (await db.Services.FindAsync(s.Id))!.IsActive = false;
            await db.SaveChangesAsync();
        });
        if (condition == "crossTenant") request = request with { ServiceId = (await Seed()).Service.Id };
        using var client = Client();
        Assert.Equal(status, (int)(await client.PostAsJsonAsync(path, request)).StatusCode);
        await Inspect(async db => Assert.False(await db.Customers.AnyAsync(c => c.BusinessId == b.Id)));
    }

    [Theory]
    [InlineData("startTimeUtc", "2030-06-16T09:00:00+00:00")]
    [InlineData("startTimeUtc", "2030-06-16T09:00:00")]
    [InlineData("startTimeUtc", "2030-06-16T09:00Z")]
    [InlineData("startTimeUtc", "bad")]
    [InlineData("startTimeUtc", "2030-06-16T09:00:00.Z")]
    [InlineData("startTimeUtc", "2030-06-14T09:00:00Z")]
    [InlineData("startTimeUtc", "9999-12-31T23:59:59Z")]
    [InlineData("customerName", " ")]
    [InlineData("customerName", "LONG")]
    [InlineData("customerPhone", null)]
    [InlineData("customerPhone", "---")]
    [InlineData("customerPhone", "+16502530000 ext 12")]
    [InlineData("customerPhone", "LONG")]
    [InlineData("customerEmail", "wrong")]
    [InlineData("customerEmail", "LONG")]
    [InlineData("customerPhoneRegion", "ZZ")]
    [InlineData("customerPhoneRegion", "USA")]
    [InlineData("customerPhoneRegion", "")]
    [InlineData("serviceId", "00000000-0000-0000-0000-000000000000")]
    public async Task InvalidInput_IsFieldValidation(string field, string? value)
    {
        var (b, s) = await Seed();
        var payload = JsonSerializer.Deserialize<Dictionary<string, object?>>(JsonSerializer.Serialize(Request(s), new JsonSerializerOptions(JsonSerializerDefaults.Web)))!;
        payload[field] = value == "LONG" ? new string('x', field == "customerName" ? 101 : field == "customerEmail" ? 257 : 51) : value;
        using var client = Client(); using var response = await client.PostAsJsonAsync(Path(b), payload);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("errors").TryGetProperty(field, out _));
    }

    [Theory]
    [InlineData("businessId")] [InlineData("price")] [InlineData("durationMinutes")] [InlineData("status")] [InlineData("endTimeUtc")]
    public async Task ClientAuthorityFieldsRejected(string field)
    {
        var (b, s) = await Seed(); using var client = Client();
        var json = JsonSerializer.SerializeToNode(Request(s), new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject(); json[field] = "untrusted";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Path(b), json)).StatusCode);
    }

    [Theory]
    [InlineData("schedule")] [InlineData("block")] [InlineData("appointment")]
    public async Task AdvisoryAvailabilityRevalidated(string change)
    {
        var (b, s) = await Seed(); using var client = Client();
        var route = $"/api/v1/public/b/{b.Slug}/services/{s.Id}/availability?startDate=2030-06-16&endDate=2030-06-16";
        var before = await client.GetFromJsonAsync<JsonElement>(route); Assert.NotEmpty(before.GetProperty("days")[0].GetProperty("slots").EnumerateArray());
        await Inspect(async db =>
        {
            if (change == "schedule") { var shift = await db.WorkingPeriods.SingleAsync(p => p.BusinessId == b.Id); shift.StartTime = new(11, 0); }
            if (change == "block") db.UnavailablePeriods.Add(new UnavailablePeriod { BusinessId = b.Id, StartDateTime = Utc(9), EndDateTime = Utc(10) });
            await db.SaveChangesAsync();
        });
        if (change == "appointment") Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(Path(b), Request(s))).StatusCode);
        using var response = await client.PostAsJsonAsync(Path(b), Request(s, phone: "loser"));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("urn:bookflow:booking:conflict", problem.GetProperty("type").GetString()); Assert.Equal("Time slot unavailable", problem.GetProperty("title").GetString());
        await Inspect(async db => Assert.False(await db.Customers.AnyAsync(c => c.BusinessId == b.Id && c.NormalizedPhone == "LOSER")));
    }

    [Theory]
    [InlineData(1, 201, 2)] [InlineData(4, 500, 4)] [InlineData(5, 500, 4)]
    [Trait("Category", "Concurrency")]
    public async Task SimulatedWrappedSql1205_ReplaysWholeTransactionWithFreshContexts(int failures, int status, int attempts)
    {
        var (b, s) = await Seed(); int reads = 0, inserts = 0;
        // Fail fast if the provider's test exception factory changes.
        Assert.Equal(1205, SqlError(1205).Number);
        factory.Diagnostics.AttemptContexts.Clear();
        factory.Commands.BeforeReader = command =>
        {
            if (command.CommandText.Contains("WITH (UPDLOCK, HOLDLOCK) WHERE Slug")) reads++;
            if (command.CommandText.Contains("INSERT INTO [Appointments]") && ++inserts <= failures)
                throw new DbUpdateException("Simulated SQL victim", SqlError(1205));
            return Task.CompletedTask;
        };
        try
        {
            using var client = Client(); using var response = await client.PostAsJsonAsync(Path(b), Request(s));
            Assert.Equal(status, (int)response.StatusCode); Assert.Equal(attempts, reads); Assert.Equal(attempts, inserts);
            Assert.Equal(attempts, factory.Diagnostics.AttemptContexts.Distinct().Count());
            if (status == 500) AssertNoSql1205Leak(await response.Content.ReadAsStringAsync());
        }
        finally { factory.Commands.BeforeReader = null; }
        await Inspect(async db => { Assert.Equal(status == 201 ? 1 : 0, await db.Appointments.CountAsync(a => a.BusinessId == b.Id)); Assert.Equal(status == 201 ? 1 : 0, await db.Customers.CountAsync(c => c.BusinessId == b.Id)); });
    }

    private static void AssertNoSql1205Leak(string response)
    {
        using var document = JsonDocument.Parse(response);
        var properties = document.RootElement.EnumerateObject().ToArray();
        var trace = Assert.Single(properties, p => p.NameEquals("traceId"));
        Assert.Equal(JsonValueKind.String, trace.Value.ValueKind);
        Assert.Matches("^00-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}$", trace.Value.GetString()!);
        foreach (var property in properties.Where(p => !p.NameEquals("traceId")))
        {
            Assert.DoesNotContain("1205", property.Name);
            Assert.DoesNotContain("1205", property.Value.GetRawText());
        }
    }

    [Fact]
    public void SqlLeakAssertion_AcceptsTraceIdContaining1205()
    {
        AssertNoSql1205Leak("""{"title":"An unexpected error occurred.","status":500,"traceId":"00-00000000000000000000000000001205-0000000000000001-01"}""");
    }

    [Theory]
    [InlineData("""{"detail":"SQL Server error 1205","traceId":"00-00000000000000000000000000001205-0000000000000001-01"}""")]
    [InlineData("""{"extensions":{"errorNumber":1205},"traceId":"00-00000000000000000000000000001205-0000000000000001-01"}""")]
    [InlineData("""{"traceId":"SQL Server error 1205"}""")]
    public void SqlLeakAssertion_RejectsSqlDetails(string response)
    {
        Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertNoSql1205Leak(response));
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task ActualSqlServerDeadlock_BookingIsVictimAndWholeTransactionRecovers()
    {
        var (b, s) = await Seed();
        await using var peer = new SqlConnection(factory.ConnectionString);
        await peer.OpenAsync();
        await using var peerTransaction = (SqlTransaction)await peer.BeginTransactionAsync();
        async Task PeerCommand(string sql)
        {
            await using var cmd = new SqlCommand(sql, peer, peerTransaction);
            cmd.Parameters.AddWithValue("@service", s.Id); cmd.Parameters.AddWithValue("@business", b.Id);
            await cmd.ExecuteNonQueryAsync();
        }
        // Hold service X first; booking holds business U first. The inverse order creates a real cycle.
        await PeerCommand("UPDATE dbo.Services SET Price = Price WHERE Id = @service");
        var serviceRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int attempts = 0;
        factory.Diagnostics.SqlFailures.Clear();
        factory.Diagnostics.Errors.Clear();
        factory.Commands.BeforeReader = async command =>
        {
            if (command.CommandText.Contains("WITH (UPDLOCK, HOLDLOCK) WHERE Slug"))
            {
                Interlocked.Increment(ref attempts);
                await using var priority = command.Connection!.CreateCommand();
                priority.Transaction = command.Transaction;
                priority.CommandText = "SET DEADLOCK_PRIORITY LOW";
                await priority.ExecuteNonQueryAsync();
            }
            if (command.CommandText.Contains("FROM [Services]")) serviceRead.TrySetResult();
        };
        try
        {
            using var client = Client();
            var booking = client.PostAsJsonAsync(Path(b), Request(s));
            await serviceRead.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await PeerCommand("UPDATE dbo.Businesses SET Name = Name WHERE Id = @business");
            await peerTransaction.CommitAsync();
            using var response = await booking.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.Equal(2, attempts);
            // A reader can fail while materializing, after CommandExecuted rather than CommandFailed.
            Assert.Contains(factory.Diagnostics.Errors, e => e.Contains("Error Number:1205"));
        }
        finally { factory.Commands.BeforeReader = null; }
        await Inspect(async db => { Assert.Equal(1, await db.Appointments.CountAsync(a => a.BusinessId == b.Id)); Assert.Equal(1, await db.Customers.CountAsync(c => c.BusinessId == b.Id)); });
    }

    [Theory]
    [InlineData("2030-11-03T05:00:00Z", 409)] // Earlier ambiguous start is excluded.
    [InlineData("2030-11-03T06:00:00Z", 201)]
    [InlineData("2031-03-09T06:30:00Z", 201)] // 01:30 to 03:30, one elapsed hour.
    [InlineData("2031-03-09T07:00:00Z", 201)]
    public async Task ReusesDstAvailabilityRules(string start, int status)
    {
        var (b, s) = await Seed("America/New_York");
        await Inspect(async db => { var shift = await db.WorkingPeriods.SingleAsync(p => p.BusinessId == b.Id); shift.StartTime = new(0, 0); shift.EndTime = new(5, 0); await db.SaveChangesAsync(); });
        using var client = Client();
        Assert.Equal(status, (int)(await client.PostAsJsonAsync(Path(b), Request(s) with { StartTimeUtc = start })).StatusCode);
    }

    [Fact]
    public async Task MidnightCoverageAndSplitShifts_AlignmentAndGaps()
    {
        var (b, s) = await Seed();
        await Inspect(async db =>
        {
            var shift = await db.WorkingPeriods.SingleAsync(p => p.BusinessId == b.Id);
            shift.EndTime = new(12, 0);
            db.WorkingPeriods.AddRange(new WorkingPeriod { BusinessId = b.Id, DayOfWeek = DayOfWeek.Sunday, StartTime = new(13, 0), EndTime = new(14, 0) },
                new WorkingPeriod { BusinessId = b.Id, DayOfWeek = DayOfWeek.Sunday, StartTime = new(23, 0), EndTime = new(0, 0), EndsAtMidnight = true },
                new WorkingPeriod { BusinessId = b.Id, DayOfWeek = DayOfWeek.Monday, StartTime = new(0, 0), EndTime = new(1, 0) });
            await db.SaveChangesAsync();
        });
        using var client = Client();
        foreach (var (hour, minute, status) in new[] { (9, 1, 409), (11, 30, 409), (13, 0, 201), (23, 30, 201) })
            Assert.Equal(status, (int)(await client.PostAsJsonAsync(Path(b), Request(s, hour, minute))).StatusCode);
    }

    [Theory]
    [InlineData(AppointmentStatus.Pending)] [InlineData(AppointmentStatus.Confirmed)] [InlineData(AppointmentStatus.Completed)]
    public async Task EveryNonCancelledStatusBlocks(AppointmentStatus status)
    {
        var (b, s) = await Seed(); using var client = Client();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(Path(b), Request(s))).StatusCode);
        await Inspect(async db => { var a = await db.Appointments.SingleAsync(a => a.BusinessId == b.Id); a.Status = status; await db.SaveChangesAsync(); });
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(Path(b), Request(s, 9, 15))).StatusCode);
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task ConcurrentAdjacentSlotsBothCommit()
    {
        var (b, s) = await Seed(); var arrived = 0;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        factory.Commands.BeforeReader = async c =>
        {
            if (!c.CommandText.Contains("WITH (UPDLOCK, HOLDLOCK) WHERE Slug")) return;
            if (Interlocked.Increment(ref arrived) == 2) gate.TrySetResult();
            await gate.Task.WaitAsync(TimeSpan.FromSeconds(20));
        };
        try
        {
            using var a = Client(); using var other = Client();
            var results = await Task.WhenAll(a.PostAsJsonAsync(Path(b), Request(s)), other.PostAsJsonAsync(Path(b), Request(s, 10, phone: "adjacent")));
            Assert.All(results, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        }
        finally { factory.Commands.BeforeReader = null; gate.TrySetResult(); }
        await Inspect(async db => Assert.Equal(2, await db.Appointments.CountAsync(a => a.BusinessId == b.Id)));
    }

    [Fact]
    public async Task ActualSqlQueriesHoldBusinessUpdateAndAppointmentKeyRangeLocks()
    {
        var (b, s) = await Seed();
        var locks = new List<(string Table, string Index, string Mode)>();
        string overlapSql = "";
        factory.Commands.BeforeReader = async c =>
        {
            if (c.CommandText.Contains("FROM [Appointments]")) overlapSql = c.CommandText;
            if (!c.CommandText.Contains("INSERT INTO [Appointments]")) return;
            await using var query = c.Connection!.CreateCommand(); query.Transaction = c.Transaction;
            query.CommandText = """
                SELECT OBJECT_NAME(p.object_id), i.name, l.request_mode
                FROM sys.dm_tran_locks AS l
                JOIN sys.partitions AS p ON p.hobt_id = l.resource_associated_entity_id
                JOIN sys.indexes AS i ON i.object_id = p.object_id AND i.index_id = p.index_id
                WHERE l.request_session_id = @@SPID AND l.resource_type = 'KEY'
                """;
            await using var reader = await query.ExecuteReaderAsync();
            while (await reader.ReadAsync()) locks.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
        };
        try { using var client = Client(); Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(Path(b), Request(s))).StatusCode); }
        finally { factory.Commands.BeforeReader = null; }
        Assert.Contains(locks, l => l.Table == "Businesses" && l.Mode is "U" or "RangeS-U");
        // SQL Server may choose a clustered scan for this small fixture. Safety must not depend on a forced plan.
        Assert.Contains(locks, l => l.Table == "Appointments" && l.Mode.StartsWith("RangeS"));
        Assert.Contains("[BusinessId]", overlapSql); Assert.Contains("[StartTime] <", overlapSql); Assert.Contains("[EndTime] >", overlapSql);
        Assert.Contains("Cancelled", overlapSql); Assert.DoesNotContain("[ServiceId]", overlapSql);
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task CollisionAndDeadlocksShareThreeRetryBudget()
    {
        var (b, s) = await Seed(); using var client = Client();
        factory.References.Values.Enqueue("MIXED");
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(Path(b), Request(s))).StatusCode);
        factory.References.Values.Enqueue("MIXED"); int inserts = 0;
        factory.Commands.BeforeReader = c =>
        {
            if (c.CommandText.Contains("INSERT INTO [Appointments]") && ++inserts > 1) throw SqlError(1205);
            return Task.CompletedTask;
        };
        try { Assert.Equal(HttpStatusCode.InternalServerError, (await client.PostAsJsonAsync(Path(b), Request(s, 10, phone: "rollback"))).StatusCode); Assert.Equal(4, inserts); }
        finally { factory.Commands.BeforeReader = null; factory.References.Values.Clear(); }
        await Inspect(async db => { Assert.Equal(1, await db.Appointments.CountAsync(a => a.BusinessId == b.Id)); Assert.Equal(1, await db.Customers.CountAsync(c => c.BusinessId == b.Id)); });
    }

    [Fact]
    public async Task RetryRevalidatesServiceState_AndCancellationStopsReplay()
    {
        var (b, s) = await Seed(); int reads = 0;
        factory.Commands.BeforeReader = async command =>
        {
            if (!command.CommandText.Contains("WITH (UPDLOCK, HOLDLOCK) WHERE Slug")) return;
            if (++reads != 1) return;
            // Before this attempt owns any resource lock; emulate a victim and a concurrent edit.
            factory.Commands.BeforeReader = null;
            await Inspect(async db => { (await db.Services.FindAsync(s.Id))!.IsActive = false; await db.SaveChangesAsync(); });
            throw SqlError(1205);
        };
        try { using var client = Client(); Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Path(b), Request(s))).StatusCode); }
        finally { factory.Commands.BeforeReader = null; }
        using var scope = factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IBookingCreationService>();
        using var cts = new CancellationTokenSource(); int attempts = 0;
        factory.Commands.BeforeReader = _ => { attempts++; cts.Cancel(); throw SqlError(1205); };
        try { await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.CreateAsync(b.Slug, Request(s), cts.Token)); Assert.Equal(1, attempts); }
        finally { factory.Commands.BeforeReader = null; }
    }

    [Theory]
    [InlineData(547)] [InlineData(2601)] [InlineData(-2)]
    public async Task OtherSqlErrorsAreNotRetried_ExistingCustomerChangesRollback(int number)
    {
        var (b, s) = await Seed(); using var client = Client();
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(Path(b), Request(s))).StatusCode);
        int inserts = 0;
        factory.Commands.BeforeReader = c => { if (c.CommandText.Contains("INSERT INTO [Appointments]")) { inserts++; throw new DbUpdateException("unrelated", SqlError(number)); } return Task.CompletedTask; };
        try { Assert.Equal(HttpStatusCode.InternalServerError, (await client.PostAsJsonAsync(Path(b), Request(s, 10) with { CustomerName = "Must rollback" })).StatusCode); }
        finally { factory.Commands.BeforeReader = null; }
        Assert.Equal(1, inserts);
        await Inspect(async db => { Assert.Equal("Jane Doe", (await db.Customers.SingleAsync(c => c.BusinessId == b.Id)).Name); Assert.Equal(1, await db.Appointments.CountAsync(a => a.BusinessId == b.Id)); });
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task RealReferenceUniqueViolations_RecoverOrExhaustWithoutPartialWrites(bool exhaust)
    {
        var (b, s) = await Seed(); using var client = Client();
        factory.References.Values.Enqueue("ABCDE");
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(Path(b), Request(s))).StatusCode);
        for (int i = 0; i < (exhaust ? 4 : 1); i++) factory.References.Values.Enqueue("ABCDE");
        if (!exhaust) factory.References.Values.Enqueue("XYZ12");
        int inserts = 0;
        factory.Commands.BeforeReader = c => { if (c.CommandText.Contains("INSERT INTO [Appointments]")) inserts++; return Task.CompletedTask; };
        try
        {
            using var response = await client.PostAsJsonAsync(Path(b), Request(s, 10, phone: "newcustomer"));
            Assert.Equal(exhaust ? HttpStatusCode.InternalServerError : HttpStatusCode.Created, response.StatusCode);
            Assert.Equal(exhaust ? 4 : 2, inserts);
        }
        finally { factory.Commands.BeforeReader = null; factory.References.Values.Clear(); }
        await Inspect(async db => { var count = exhaust ? 1 : 2; Assert.Equal(count, await db.Customers.CountAsync(c => c.BusinessId == b.Id)); Assert.Equal(count, await db.Appointments.CountAsync(a => a.BusinessId == b.Id)); Assert.Equal(count, await db.Appointments.Where(a => a.BusinessId == b.Id).Select(a => a.ReferenceCode).Distinct().CountAsync()); });
    }

    [Fact]
    public async Task CsrfOriginAndTenPerMinuteIpLimit_SpoofedForwardedHeaderDoesNotBypass()
    {
        var (b, s) = await Seed();
        using var raw = Client(false); raw.DefaultRequestHeaders.Add("Origin", "http://localhost:3000");
        Assert.Equal(HttpStatusCode.BadRequest, (await raw.PostAsJsonAsync(Path(b), Request(s))).StatusCode);
        using var badOrigin = Client(); badOrigin.DefaultRequestHeaders.Add("Origin", "https://evil.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await badOrigin.PostAsJsonAsync(Path(b), Request(s))).StatusCode);
        using var client = Client();
        for (int i = 0; i < 11; i++)
        {
            client.DefaultRequestHeaders.Remove("X-Forwarded-For"); client.DefaultRequestHeaders.Add("X-Forwarded-For", $"192.0.2.{i + 1}");
            using var response = await client.PostAsJsonAsync(Path(b), Request(s));
            Assert.Equal(i == 0 ? HttpStatusCode.Created : i < 10 ? HttpStatusCode.Conflict : HttpStatusCode.TooManyRequests, response.StatusCode);
            if (i == 10) Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }
        using var differentIp = Client();
        Assert.Equal(HttpStatusCode.Created, (await differentIp.PostAsJsonAsync(Path(b), Request(s, 10))).StatusCode);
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
}
