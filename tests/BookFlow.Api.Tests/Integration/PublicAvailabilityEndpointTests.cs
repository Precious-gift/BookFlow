using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookFlow.Application.Interfaces;
using BookFlow.Application.Models.Availability;
using BookFlow.Domain.Entities;
using BookFlow.Domain.Enums;
using BookFlow.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using static BookFlow.Api.Tests.Integration.PublicBookingEndpointTests;

namespace BookFlow.Api.Tests.Integration;

public sealed class PublicAvailabilityEndpointTests(AvailabilityTestFactory factory) : IClassFixture<AvailabilityTestFactory>
{
    private const string Valid = "?startDate=2030-06-16&endDate=2030-06-17";
    private static string Path(string slug, Guid serviceId) => $"/api/v1/public/b/{slug}/services/{serviceId}/availability";
    private static DateTime Utc(int day, int hour, int minute = 0) => new(2030, 6, day, hour, minute, 0, DateTimeKind.Utc);

    private async Task AssertProblem(string route, HttpStatusCode expected, string? key = null)
    {
        using var client = factory.CreateDefaultClient();
        using var response = await client.GetAsync(route);
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((int)expected, json.GetProperty("status").GetInt32());
        if (key != null) Assert.True(json.GetProperty("errors").TryGetProperty(key, out _));
    }

    [Fact]
    public async Task UnknownBusinessSlug_Returns404()
    {
        var route = Path("missing-studio", Guid.NewGuid());
        await AssertProblem(route + Valid, HttpStatusCode.NotFound);
        await AssertProblem(route + "?startDate=bad", HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task DeactivatedBusiness_Returns404ForAvailability()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var business = NewBusiness(db);
        var service = AddService(business, "Consultation");
        AddShift(business, 9, 12);
        await db.SaveChangesAsync();
        var route = Path(business.Slug, service.Id);
        using var client = factory.CreateDefaultClient();
        Assert.NotEmpty((await client.GetFromJsonAsync<JsonElement>(route + Valid)).GetProperty("days")[0].GetProperty("slots").EnumerateArray());
        business.IsActive = false;
        await db.SaveChangesAsync();
        await AssertProblem(route + Valid, HttpStatusCode.NotFound);
        await AssertProblem(route, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task UnknownServiceId_Returns404()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var business = NewBusiness(db);
        await db.SaveChangesAsync();
        await AssertProblem(Path(business.Slug, Guid.NewGuid()) + Valid, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ServiceBelongingToAnotherBusiness_Returns404()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var target = NewBusiness(db);
        var service = AddService(NewBusiness(db), "Other consultation");
        await db.SaveChangesAsync();
        var route = Path(target.Slug, service.Id);
        await AssertProblem(route + Valid, HttpStatusCode.NotFound);
        service.IsActive = false;
        await db.SaveChangesAsync();
        await AssertProblem(route + Valid, HttpStatusCode.NotFound);
        await AssertProblem(route + "?startDate=bad", HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task InactiveServiceBelongingToRequestedBusiness_Returns400()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var business = NewBusiness(db);
        var service = AddService(business, "Retired");
        await db.SaveChangesAsync();
        service.IsActive = false;
        await db.SaveChangesAsync();
        await AssertProblem(Path(business.Slug, service.Id) + Valid, HttpStatusCode.BadRequest, "serviceId");
    }

    private static void AddShift(Business business, int start, int end) =>
        business.WorkingPeriods.Add(new WorkingPeriod { DayOfWeek = DayOfWeek.Sunday, StartTime = new(start, 0), EndTime = new(end, 0) });

    private static void AddBlock(Business business, DateTime start, DateTime end) =>
        business.UnavailablePeriods.Add(new UnavailablePeriod { StartDateTime = start, EndDateTime = end, Reason = "Private reason" });

    private static void AddAppointment(Business business, Service service, AppointmentStatus status, DateTime start, DateTime end)
    {
        var customer = new Customer { Name = "Private customer", NormalizedPhone = Guid.NewGuid().ToString("N")[..12] };
        business.Customers.Add(customer);
        business.Appointments.Add(new Appointment { Customer = customer, Service = service,
            StartTime = start, EndTime = end, Status = status, ReferenceCode = Guid.NewGuid().ToString("N"),
            ServiceNameSnapshot = "Private snapshot", ServiceDurationSnapshot = 20 });
    }

    private static void Fields(JsonElement element, params string[] fields) =>
        Assert.Equal(fields.Order(), element.EnumerateObject().Select(p => p.Name).Order());

    [Theory]
    [Trait("Category", "Concurrency")]
    [InlineData("America/New_York", "2031-03-09", "01:30", "03:30", "2031-03-09T06:30:00Z")]
    [InlineData("America/New_York", "2031-11-02", "01:15", "02:15", "2031-11-02T06:15:00Z")]
    [InlineData("Asia/Kathmandu", "2031-03-09", "09:00", "10:00", "2031-03-09T03:15:00Z")]
    public async Task SqlAvailabilityHonorsTimezoneTransitionBoundaries(string zone, string date, string start, string end, string expected)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var business = NewBusiness(db);
        business.TimeZoneId = zone;
        var service = AddService(business, "Timezone fixture");
        service.DurationMinutes = 60;
        business.WorkingPeriods.Add(new WorkingPeriod { DayOfWeek = DateOnly.Parse(date).DayOfWeek,
            StartTime = TimeOnly.Parse(start), EndTime = TimeOnly.Parse(end) });
        await db.SaveChangesAsync();
        using var client = factory.CreateDefaultClient();
        var json = await client.GetFromJsonAsync<JsonElement>(Path(business.Slug, service.Id) + $"?startDate={date}&endDate={date}");
        var slot = Assert.Single(json.GetProperty("days")[0].GetProperty("slots").EnumerateArray());
        Assert.Equal(expected, slot.GetProperty("startTimeUtc").GetString());
        Assert.Equal(DateTimeOffset.Parse(expected).AddHours(1), slot.GetProperty("endTimeUtc").GetDateTimeOffset());
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task SqlAvailabilityHonorsSplitShiftsAndMidnightCoverage()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var business = NewBusiness(db);
        business.TimeZoneId = "Asia/Kathmandu";
        var service = AddService(business, "Overnight fixture");
        service.DurationMinutes = 60;
        business.WorkingPeriods.Add(new WorkingPeriod { DayOfWeek = DayOfWeek.Sunday, StartTime = new(9, 0), EndTime = new(10, 0) });
        business.WorkingPeriods.Add(new WorkingPeriod { DayOfWeek = DayOfWeek.Sunday, StartTime = new(11, 0), EndTime = new(12, 0) });
        business.WorkingPeriods.Add(new WorkingPeriod { DayOfWeek = DayOfWeek.Sunday, StartTime = new(23, 0), EndTime = TimeOnly.MinValue, EndsAtMidnight = true });
        business.WorkingPeriods.Add(new WorkingPeriod { DayOfWeek = DayOfWeek.Monday, StartTime = TimeOnly.MinValue, EndTime = new(1, 0) });
        await db.SaveChangesAsync();
        using var client = factory.CreateDefaultClient();
        var json = await client.GetFromJsonAsync<JsonElement>(Path(business.Slug, service.Id) + "?startDate=2031-03-09&endDate=2031-03-10");
        var days = json.GetProperty("days");
        var slots = days[0].GetProperty("slots").EnumerateArray().ToArray();
        Assert.Equal(new[] { "2031-03-09T03:15:00Z", "2031-03-09T05:15:00Z", "2031-03-09T17:15:00Z", "2031-03-09T17:30:00Z", "2031-03-09T17:45:00Z", "2031-03-09T18:00:00Z" }, slots.Select(s => s.GetProperty("startTimeUtc").GetString()));
        Assert.All(slots, s => Assert.Equal(s.GetProperty("startTimeUtc").GetDateTimeOffset().AddHours(1), s.GetProperty("endTimeUtc").GetDateTimeOffset()));
        var next = Assert.Single(days[1].GetProperty("slots").EnumerateArray());
        Assert.Equal("2031-03-09T18:15:00Z", next.GetProperty("startTimeUtc").GetString());
        Assert.Equal("2031-03-09T19:15:00Z", next.GetProperty("endTimeUtc").GetString());
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task ValidAvailabilityRequest_ReturnsAccurateUtcSlots()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var business = NewBusiness(db);
        var service = AddService(business, "Consultation");
        service.DurationMinutes = 60;
        var otherService = AddService(business, "Other service");
        AddShift(business, 9, 12);
        AddShift(business, 13, 15);
        AddBlock(business, Utc(16, 8, 30), Utc(16, 9, 15));
        AddAppointment(business, service, AppointmentStatus.Pending, Utc(16, 10, 15), Utc(16, 11));
        AddAppointment(business, otherService, AppointmentStatus.Confirmed, Utc(16, 12), Utc(16, 12, 30));
        AddAppointment(business, otherService, AppointmentStatus.Completed, Utc(16, 13, 30), Utc(16, 14));
        AddAppointment(business, service, AppointmentStatus.Cancelled, Utc(16, 12, 30), Utc(16, 13, 30));
        var other = NewBusiness(db);
        AddBlock(other, Utc(15, 0), Utc(18, 0));
        AddAppointment(other, AddService(other, "Unrelated"), AppointmentStatus.Pending, Utc(16, 0), Utc(17, 0));
        await db.SaveChangesAsync();
        var version = business.RowVersion.ToArray();

        using var client = factory.CreateDefaultClient();
        var json = await client.GetFromJsonAsync<JsonElement>(Path(business.Slug, service.Id) + Valid + $"&businessId={other.Id}&durationMinutes=5");
        Fields(json, "timeZoneId", "days");
        Assert.Equal("Africa/Lagos", json.GetProperty("timeZoneId").GetString());
        var days = json.GetProperty("days").EnumerateArray().ToArray();
        Assert.Equal(2, days.Length);
        Assert.All(days, day => Fields(day, "date", "slots"));
        Assert.Equal("2030-06-16", days[0].GetProperty("date").GetString());
        var slots = days[0].GetProperty("slots").EnumerateArray().ToArray();
        Assert.All(slots, slot => Fields(slot, "startTimeUtc", "endTimeUtc"));
        Assert.Equal(new[] { "2030-06-16T09:15:00Z", "2030-06-16T12:30:00Z" }, slots.Select(s => s.GetProperty("startTimeUtc").GetString()));
        Assert.Equal(new[] { "2030-06-16T10:15:00Z", "2030-06-16T13:30:00Z" }, slots.Select(s => s.GetProperty("endTimeUtc").GetString()));
        Assert.Equal("2030-06-17", days[1].GetProperty("date").GetString());
        Assert.Empty(days[1].GetProperty("slots").EnumerateArray());
        await db.Entry(business).ReloadAsync();
        Assert.Equal(version, business.RowVersion);
    }

    [Fact]
    public async Task ConcurrentScheduleReplacementReturnsOneCommittedSchedule()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var business = NewBusiness(db);
        var service = AddService(business, "Active");
        service.DurationMinutes = 60;
        AddShift(business, 9, 10);
        await db.SaveChangesAsync();
        var enteredRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var enteredWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        factory.Commands.BeforeReader = async command =>
        {
            if (command.CommandText.Contains("UPDATE [Businesses]")) enteredWrite.TrySetResult();
            if (command.CommandText.Contains("FROM [WorkingPeriods]") && enteredRead.TrySetResult())
                await enteredWrite.Task.WaitAsync(TimeSpan.FromSeconds(15));
        };

        try
        {
            using var client = factory.CreateDefaultClient();
            var route = Path(business.Slug, service.Id) + Valid;
            var firstRead = client.GetFromJsonAsync<JsonElement>(route);
            await enteredRead.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var writer = scope.ServiceProvider.GetRequiredService<IAvailabilityService>();
            var update = writer.ReplaceAsync(business.Id, new UpdateAvailabilityRequest
            {
                WorkingPeriods = [new(null, DayOfWeek.Sunday, new(13, 0), new(14, 0))],
                UnavailablePeriods = [new(null, "2030-06-16T08:00:00Z", "2030-06-16T09:00:00Z", null)]
            }, business.RowVersion, CancellationToken.None);
            await Task.WhenAll(firstRead, update);
            static string? Start(JsonElement json) =>
                Assert.Single(json.GetProperty("days")[0].GetProperty("slots").EnumerateArray()).GetProperty("startTimeUtc").GetString();
            Assert.Equal("2030-06-16T08:00:00Z", Start(await firstRead));
            Assert.Equal("2030-06-16T12:00:00Z", Start(await client.GetFromJsonAsync<JsonElement>(route)));
        }
        finally
        {
            factory.Commands.BeforeReader = null;
        }
    }

    [Theory]
    [InlineData("?endDate=2030-06-17", "startDate")]
    [InlineData("?startDate=2030-06-17", "endDate")]
    [InlineData("?startDate=06/16/2030&endDate=2030-06-17", "startDate")]
    [InlineData("?startDate=2030-6-16&endDate=2030-06-17", "startDate")]
    [InlineData("?startDate=2030-02-30&endDate=2030-06-17", "startDate")]
    [InlineData("?startDate=2030-06-17&endDate=2030-06-16", "endDate")]
    [InlineData("?startDate=2030-06-14&endDate=2030-06-16", "startDate")]
    [InlineData("?startDate=2030-06-16&endDate=2030-07-17", "endDate")]
    public async Task InvalidDateRangeReturnsFieldError(string query, string key)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var business = NewBusiness(db);
        var service = AddService(business, "Active");
        await db.SaveChangesAsync();
        await AssertProblem(Path(business.Slug, service.Id) + query, HttpStatusCode.BadRequest, key);
    }

    [Theory]
    [InlineData("2030-06-15", "2030-07-15", 31)]
    [InlineData("2032-02-29", "2032-02-29", 1)]
    [InlineData("9999-12-31", "9999-12-31", 1)]
    public async Task ValidCalendarRangesIncludeEveryEmptyDate(string start, string end, int count)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var business = NewBusiness(db);
        var service = AddService(business, "Active");
        await db.SaveChangesAsync();
        using var client = factory.CreateDefaultClient();
        var json = await client.GetFromJsonAsync<JsonElement>(Path(business.Slug, service.Id) + $"?startDate={start}&endDate={end}");
        var days = json.GetProperty("days").EnumerateArray().ToArray();
        Assert.Equal(count, days.Length);
        for (int index = 0; index < count; index++)
        {
            Assert.Equal(DateOnly.Parse(start).AddDays(index), days[index].GetProperty("date").Deserialize<DateOnly>());
            Assert.Empty(days[index].GetProperty("slots").EnumerateArray());
        }
    }

    [Fact]
    public async Task TodayUsesBusinessZoneAndCurrentInstant()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var business = NewBusiness(db);
        business.TimeZoneId = "Pacific/Kiritimati"; // Fixed clock is June 15 12:00Z = June 16 02:00.
        var service = AddService(business, "Active");
        service.DurationMinutes = 60;
        AddShift(business, 1, 3);
        await db.SaveChangesAsync();
        var route = Path(business.Slug, service.Id);
        await AssertProblem(route + "?startDate=2030-06-15&endDate=2030-06-16", HttpStatusCode.BadRequest, "startDate");
        using var client = factory.CreateDefaultClient();
        var json = await client.GetFromJsonAsync<JsonElement>(route + Valid);
        var slot = Assert.Single(json.GetProperty("days")[0].GetProperty("slots").EnumerateArray());
        Assert.Equal("2030-06-15T12:00:00Z", slot.GetProperty("startTimeUtc").GetString());
    }

    [Theory]
    [InlineData("unavailable")]
    [InlineData("appointment")]
    [InlineData("duration")]
    public async Task NoBookableTimeReturnsEmptySlots(string cause)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        var business = NewBusiness(db);
        var service = AddService(business, "Active");
        AddShift(business, 9, 10);
        if (cause == "unavailable") AddBlock(business, Utc(1, 0), Utc(30, 0));
        if (cause == "appointment") AddAppointment(business, service, AppointmentStatus.Confirmed, Utc(1, 0), Utc(30, 0));
        if (cause == "duration") service.DurationMinutes = 61;
        await db.SaveChangesAsync();
        using var client = factory.CreateDefaultClient();
        var json = await client.GetFromJsonAsync<JsonElement>(Path(business.Slug, service.Id) + Valid);
        Assert.All(json.GetProperty("days").EnumerateArray(), d => Assert.Empty(d.GetProperty("slots").EnumerateArray()));
    }
}
