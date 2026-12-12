using System.Globalization;
using BookFlow.Application.Models.PublicBooking;
using BookFlow.Application.Services;
using BookFlow.Domain.Entities;

namespace BookFlow.Infrastructure.Tests;

public class AvailabilityCalculatorTests
{
    private static DateTime Utc(string text) => DateTime.Parse(text, CultureInfo.InvariantCulture,
        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    private static WorkingPeriod Shift(DayOfWeek weekday, string start, string end) => new()
    {
        DayOfWeek = weekday, StartTime = TimeOnly.Parse(start, CultureInfo.InvariantCulture),
        EndTime = TimeOnly.Parse(end, CultureInfo.InvariantCulture), EndsAtMidnight = end == "00:00"
    };

    private static IReadOnlyList<PublicAvailabilityDay> Days(string start, string end, string zone, int minutes,
        WorkingPeriod[] shifts, AvailabilityUtcInterval[]? blocks = null, DateTime? now = null) =>
        AvailabilityCalculator.Calculate(AvailabilityDateRange.Parse(start, end, new(2026, 1, 1)),
            TimeZoneInfo.FindSystemTimeZoneById(zone), now ?? Utc("2026-01-01"), minutes, shifts, blocks ?? []);

    private static IEnumerable<DateTime> Grid(string utcStart, int count) =>
        Enumerable.Range(0, count).Select(i => Utc(utcStart).AddMinutes(i * 15));

    private static void AssertSlots(PublicAvailabilityDay day, int minutes, IEnumerable<DateTime> expected)
    {
        Assert.Equal(expected.Select(t => new PublicAvailabilitySlot(t, t.AddMinutes(minutes))), day.Slots);
        Assert.All(day.Slots, slot =>
        {
            Assert.Equal(DateTimeKind.Utc, slot.StartTimeUtc.Kind);
            Assert.Equal(DateTimeKind.Utc, slot.EndTimeUtc.Kind);
        });
    }

    [Fact]
    public void SpringForward_OmitsNonexistentLocalSlotStarts()
    {
        var days = Days("2027-03-14", "2027-03-14", "America/New_York", 60, [Shift(DayOfWeek.Sunday, "00:00", "05:00")]);
        AssertSlots(Assert.Single(days), 60, Grid("2027-03-14T05:00Z", 13));
    }

    [Fact]
    public void FallBack_HandlesRepeatedLocalTimesAccordingToApprovedPolicy()
    {
        var days = Days("2027-11-07", "2027-11-07", "America/New_York", 60, [Shift(DayOfWeek.Sunday, "00:00", "04:00")]);
        AssertSlots(Assert.Single(days), 60, Grid("2027-11-07T04:00Z", 4).Concat(Grid("2027-11-07T06:00Z", 9)));
    }

    [Fact]
    public void SlotCrossingDstTransition_PreservesApprovedServiceDuration()
    {
        var days = Days("2027-03-14", "2027-03-14", "America/New_York", 60, [Shift(DayOfWeek.Sunday, "01:30", "03:30")]);
        AssertSlots(Assert.Single(days), 60, [Utc("2027-03-14T06:30Z")]);
    }

    [Theory]
    [InlineData("2027-03-14", "2027-03-14T05:00Z", 89)]
    [InlineData("2027-11-07", "2027-11-07T04:00Z", 97)]
    public void FullLocalDayUsesActualDstCoverage(string date, string first, int gridCount)
    {
        var day = Days(date, date, "America/New_York", 60, [Shift(DayOfWeek.Sunday, "00:00", "00:00")]).Single();
        var expected = Grid(first, gridCount);
        if (date == "2027-11-07")
            expected = expected.Except(Grid("2027-11-07T05:00Z", 4));
        AssertSlots(day, 60, expected);
    }

    [Theory]
    [InlineData("02:35", "04:20", "2027-03-14T07:05Z", 4)]
    [InlineData("00:45", "02:25", "2027-03-14T05:45Z", 4)]
    public void BoundaryInsideSpringGapPreservesValidCoverageAndGrid(string start, string end, string first, int count)
    {
        var day = Days("2027-03-14", "2027-03-14", "America/New_York", 30, [Shift(DayOfWeek.Sunday, start, end)]).Single();
        AssertSlots(day, 30, Grid(first, count));
    }

    [Fact]
    public void RepeatedHourPartialShiftDoesNotBridgeUncoveredTime()
    {
        var partial = Days("2027-11-07", "2027-11-07", "America/New_York", 30, [Shift(DayOfWeek.Sunday, "01:15", "01:45")]);
        AssertSlots(partial.Single(), 30, [Utc("2027-11-07T06:15Z")]);
        var disjoint = Days("2027-11-07", "2027-11-07", "America/New_York", 45, [Shift(DayOfWeek.Sunday, "00:45", "01:15")]);
        Assert.Empty(disjoint.Single().Slots);
    }

    [Fact]
    public void LordHowe_HalfHourGapKeepsElapsedBounds()
    {
        var day = Days("2027-10-03", "2027-10-03", "Australia/Lord_Howe", 30, [Shift(DayOfWeek.Sunday, "01:30", "03:30")]).Single();
        AssertSlots(day, 30, Grid("2027-10-02T15:00Z", 5));
    }

    [Fact]
    public void Kathmandu_FractionalOffsetExactFit()
    {
        var day = Days("2027-10-03", "2027-10-03", "Asia/Kathmandu", 60, [Shift(DayOfWeek.Sunday, "09:00", "10:00")]).Single();
        AssertSlots(day, 60, [Utc("2027-10-03T03:15Z")]);
    }

    [Fact]
    public void SaturdayMidnightContinuesAcrossMonthYearAndQueryBoundary()
    {
        var saturday = Shift(DayOfWeek.Saturday, "23:37", "00:00");
        var sunday = Shift(DayOfWeek.Sunday, "00:00", "01:07");
        var days = Days("2033-12-31", "2034-01-01", "UTC", 60, [sunday, saturday]);
        AssertSlots(days[0], 60, Grid("2033-12-31T23:37Z", 2));
        AssertSlots(days[1], 60, [Utc("2034-01-01T00:00Z")]);
        var lastDay = Days("2033-12-31", "2033-12-31", "UTC", 60, [saturday, sunday]).Single();
        Assert.Equal(days[0].Slots.ToArray(), lastDay.Slots.ToArray());
        var block = new AvailabilityUtcInterval(Utc("2034-01-01T00:37Z"), Utc("2034-01-02"));
        AssertSlots(Days("2033-12-31", "2033-12-31", "UTC", 60, [saturday, sunday], [block]).Single(),
            60, [Utc("2033-12-31T23:37Z")]);
    }

    [Fact]
    public void TouchingShiftsKeepBothAnchorsAndOneTickGapBreaksCoverage()
    {
        var early = Shift(DayOfWeek.Sunday, "09:05", "09:22");
        var late = Shift(DayOfWeek.Sunday, "09:22", "10:00");
        var day = Days("2027-10-03", "2027-10-03", "UTC", 30, [early, late]).Single();
        AssertSlots(day, 30, [Utc("2027-10-03T09:05Z"), Utc("2027-10-03T09:20Z"), Utc("2027-10-03T09:22Z")]);
        late.StartTime = late.StartTime.Add(TimeSpan.FromTicks(1));
        var gap = Days("2027-10-03", "2027-10-03", "UTC", 30, [early, late]).Single();
        AssertSlots(gap, 30, [Utc("2027-10-03T09:22Z").AddTicks(1)]);
    }

    [Fact]
    public void ExactNowAndTouchingBlockAreEligible_OneTickOverlapIsRejected()
    {
        var now = Utc("2027-10-03T09:15Z");
        var block = new AvailabilityUtcInterval(now.AddMinutes(60), now.AddMinutes(90));
        var shifts = new[] { Shift(DayOfWeek.Sunday, "09:00", "11:00") };
        var day = Days("2027-10-03", "2027-10-03", "UTC", 60, shifts, [block], now).Single();
        AssertSlots(day, 60, [now]);
        Assert.Empty(Days("2027-10-03", "2027-10-03", "UTC", 60, shifts, [block], now.AddTicks(1)).Single().Slots);
        Assert.Empty(Days("2027-10-03", "2027-10-03", "UTC", 60, shifts,
            [block with { StartUtc = block.StartUtc.AddTicks(-1) }], now).Single().Slots);
    }

    [Fact]
    public void UnsortedSchedulesAndOverlappingBlocksMatchIndependentQuarterHourOracle()
    {
        var start = Utc("2027-10-03");
        var shifts = new[] { Shift(DayOfWeek.Sunday, "13:00", "17:00"), Shift(DayOfWeek.Sunday, "09:00", "12:00") };
        var random = new Random(28);
        for (var scenario = 0; scenario < 32; scenario++)
        {
            var minutes = random.Next(5, 91);
            var blocks = Enumerable.Range(0, 5).Select(_ =>
            {
                var time = start.AddMinutes(random.Next(480, 1020)).AddTicks(random.Next(2));
                return new AvailabilityUtcInterval(time, time.AddMinutes(random.Next(1, 61)));
            }).ToArray();
            var expected = Grid("2027-10-03T09:00Z", 32).Where(t =>
                ((t < start.AddHours(12) && t.AddMinutes(minutes) <= start.AddHours(12)) ||
                 (t >= start.AddHours(13) && t.AddMinutes(minutes) <= start.AddHours(17))) &&
                blocks.All(b => t >= b.EndUtc || t.AddMinutes(minutes) <= b.StartUtc)).ToArray();
            var original = blocks.ToArray();
            AssertSlots(Days("2027-10-03", "2027-10-03", "UTC", minutes, shifts, blocks).Single(), minutes, expected);
            AssertSlots(Days("2027-10-03", "2027-10-03", "UTC", minutes, shifts.Reverse().ToArray(),
                blocks.Reverse().ToArray()).Single(), minutes, expected);
            Assert.Equal(original, blocks);
        }
    }
}
