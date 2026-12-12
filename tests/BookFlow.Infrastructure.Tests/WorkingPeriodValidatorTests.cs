using BookFlow.Application.Exceptions;
using BookFlow.Application.Validation;
using BookFlow.Domain.Entities;

namespace BookFlow.Infrastructure.Tests;

public class WorkingPeriodValidatorTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void DefinedWeekday_AcceptsLocalMorningPeriod(int day)
    {
        Assert.Empty(WorkingPeriodValidator.Validate(Period(0, 6, (DayOfWeek)day)));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(7)]
    [InlineData(100)]
    public void UndefinedWeekday_ReturnsFieldError(int day)
    {
        var errors = WorkingPeriodValidator.Validate(Period(9, 17, (DayOfWeek)day));
        Assert.Contains("0 (Sunday)", Assert.Single(errors["dayOfWeek"]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    public void EqualTimes_ReturnZeroDurationError(int hour)
    {
        var errors = WorkingPeriodValidator.Validate(Period(hour, hour));
        Assert.Contains("zero duration", Assert.Single(errors["endTime"]));
    }

    [Fact]
    public void SingleOvernightPeriod_2200To0200_IsRejected()
    {
        var errors = WorkingPeriodValidator.Validate(Period(22, 2));
        Assert.Contains("overnight", Assert.Single(errors["endTime"]));
    }

    [Fact]
    public void MidnightEnd_DoesNotRepresentEndOfDay()
    {
        Assert.Contains("endTime", WorkingPeriodValidator.Validate(Period(22, 0)).Keys);
    }

    [Fact]
    public void AdjacentLocalTimes_PreserveTickPrecision()
    {
        var first = Period(23, 0);
        first.EndTime = TimeOnly.MaxValue.Add(TimeSpan.FromTicks(-1));
        var last = new WorkingPeriod
        {
            DayOfWeek = first.DayOfWeek,
            StartTime = first.EndTime,
            EndTime = TimeOnly.MaxValue
        };
        Assert.Empty(WorkingPeriodValidator.ValidateSchedule([last, first]));
        last.StartTime = last.StartTime.Add(TimeSpan.FromTicks(-1));
        Assert.Contains("overlaps", Assert.Single(WorkingPeriodValidator.ValidateSchedule([last, first])["workingPeriods[0]"]));
    }

    [Fact]
    public void EmptyAndSinglePeriodSchedules_AreAccepted()
    {
        Assert.Empty(WorkingPeriodValidator.ValidateSchedule([]));
        Assert.Empty(WorkingPeriodValidator.ValidateSchedule([Period(9, 17)]));
    }

    [Fact]
    public void NullSchedule_ReturnsCollectionError()
    {
        Assert.Contains("workingPeriods", WorkingPeriodValidator.ValidateSchedule(null).Keys);
    }

    [Fact]
    public void UnsortedSplitShifts_WithGapsAndAdjacentEndpoints_PreserveInput()
    {
        var afternoon = Period(13, 17);
        var morning = Period(9, 12);
        var early = Period(7, 9);
        WorkingPeriod[] schedule = [afternoon, morning, early];
        Assert.Empty(WorkingPeriodValidator.ValidateSchedule([morning, afternoon]));
        Assert.Empty(WorkingPeriodValidator.ValidateSchedule(schedule));
        Assert.Equal(new[] { afternoon, morning, early }, schedule);
        Assert.Equal(new[] { (13, 17), (9, 12), (7, 9) }, schedule.Select(p => (p.StartTime.Hour, p.EndTime.Hour)));
    }

    [Fact]
    public void IdenticalTimes_OnDifferentWeekdaysOrForDifferentBusinesses_AreIndependent()
    {
        var monday = Period(9, 17);
        var tuesday = Period(9, 17, DayOfWeek.Tuesday);
        var otherBusiness = Period(9, 17);
        otherBusiness.BusinessId = Guid.NewGuid();
        Assert.Empty(WorkingPeriodValidator.ValidateSchedule([tuesday, otherBusiness, monday]));
    }

    [Theory]
    [InlineData("America/New_York")]
    [InlineData("Africa/Lagos")]
    public void RecurringSundayHours_AreValidatedAsLocalClockValues(string zone)
    {
        var period = Period(2, 3, DayOfWeek.Sunday);
        period.Business = new Business { TimeZoneId = zone };
        Assert.Empty(WorkingPeriodValidator.ValidateSchedule([period]));
    }

    [Fact]
    public void MondayPeriods_0900To1200_And1100To1400_AreRejectedAsOverlapping()
    {
        var errors = WorkingPeriodValidator.ValidateSchedule([Period(9, 12), Period(11, 14)]);
        Assert.Equal("This Monday period overlaps workingPeriods[0].", Assert.Single(errors["workingPeriods[1]"]));
    }

    [Theory]
    [InlineData(11, 12, 9, 17)]
    [InlineData(9, 14, 9, 12)]
    [InlineData(13, 17, 9, 17)]
    [InlineData(11, 14, 9, 12)]
    public void OverlappingRanges_AreRejectedInEitherOrder(int startA, int endA, int startB, int endB)
    {
        var a = Period(startA, endA);
        var b = Period(startB, endB);
        var forward = WorkingPeriodValidator.ValidateSchedule([a, b]);
        var reverse = WorkingPeriodValidator.ValidateSchedule([b, a]);
        Assert.Contains("overlaps", Assert.Single(forward["workingPeriods[0]"]));
        Assert.Contains("overlaps", Assert.Single(reverse["workingPeriods[1]"]));
    }

    [Fact]
    public void NestedIntervalsAndDuplicates_ReportOriginalIndicesWithinTheAffectedDay()
    {
        var errors = WorkingPeriodValidator.ValidateSchedule([
            Period(13, 14), Period(9, 17, DayOfWeek.Tuesday), Period(10, 11), Period(9, 17), Period(10, 11)
        ]);
        Assert.Equal(3, errors.Count);
        Assert.Contains("overlaps workingPeriods[3]", Assert.Single(errors["workingPeriods[0]"]));
        Assert.Contains("overlaps workingPeriods[3]", Assert.Single(errors["workingPeriods[2]"]));
        Assert.Contains("duplicates workingPeriods[2]", Assert.Single(errors["workingPeriods[4]"]));
    }

    [Fact]
    public void InvalidRowsAndIndependentConflicts_ProduceOneValidationErrorDictionary()
    {
        var errors = WorkingPeriodValidator.ValidateSchedule([
            Period(22, 2, (DayOfWeek)7), null, Period(12, 14), Period(9, 13)
        ]);
        var failure = new ValidationException(errors);
        Assert.Equal(4, failure.Errors.Count);
        Assert.Contains("workingPeriods[0].dayOfWeek", failure.Errors.Keys);
        Assert.Contains("overnight", Assert.Single(failure.Errors["workingPeriods[0].endTime"]));
        Assert.Contains("required", Assert.Single(failure.Errors["workingPeriods[1]"]));
        Assert.Contains("overlaps workingPeriods[3]", Assert.Single(failure.Errors["workingPeriods[2]"]));
    }

    [Theory]
    [InlineData(22, 2, 0)]
    [InlineData(9, 17, 0)]
    [InlineData(22, 0, 1)]
    public void NonzeroFlaggedEnd_ReturnsIndexedFieldErrorAndPreservesInput(int start, int end, int extraTicks)
    {
        var flagged = UntilMidnight(start);
        var stored = new TimeOnly(end, 0).Add(TimeSpan.FromTicks(extraTicks));
        flagged.EndTime = stored;
        WorkingPeriod[] schedule = [Period(9, 12), flagged];
        var errors = WorkingPeriodValidator.ValidateSchedule(schedule);
        Assert.Contains("endsAtMidnight", Assert.Single(errors["workingPeriods[1].endTime"]));
        Assert.Same(flagged, schedule[1]);
        Assert.True(flagged.EndsAtMidnight);
        Assert.Equal(stored, flagged.EndTime);
    }

    [Fact]
    public void FlaggedPeriod_StillRequiresDefinedWeekday()
    {
        Assert.Contains("dayOfWeek", WorkingPeriodValidator.Validate(UntilMidnight(22, (DayOfWeek)7)).Keys);
    }

    [Fact]
    public void MondayNightAndTuesdayMorning_FormFourContinuousLocalHours()
    {
        var monday = UntilMidnight(22);
        var tuesday = Period(0, 2, DayOfWeek.Tuesday);
        Assert.Empty(WorkingPeriodValidator.ValidateSchedule([tuesday, monday]));
        long mondayDuration = monday.GetEffectiveEndTicks() - monday.StartTime.Ticks;
        long tuesdayDuration = tuesday.GetEffectiveEndTicks() - tuesday.StartTime.Ticks;
        Assert.Equal(2 * TimeSpan.TicksPerHour, mondayDuration);
        Assert.Equal(2 * TimeSpan.TicksPerHour, tuesdayDuration);
        Assert.Equal(4 * TimeSpan.TicksPerHour, mondayDuration + tuesdayDuration);
        Assert.Equal(TimeSpan.TicksPerDay + tuesday.StartTime.Ticks, monday.GetEffectiveEndTicks());
    }

    [Fact]
    public void SaturdayMidnightAndSundayMorning_MeetAtWeeklyRollover()
    {
        var saturday = UntilMidnight(22, DayOfWeek.Saturday);
        var sunday = Period(0, 2, DayOfWeek.Sunday);
        Assert.Empty(WorkingPeriodValidator.ValidateSchedule([saturday, sunday]));
        Assert.Equal(0L, saturday.GetEffectiveEndTicks() % TimeSpan.TicksPerDay);
        Assert.Equal(0L, sunday.StartTime.Ticks);
    }

    [Fact]
    public void FlaggedMidnightStart_CoversFullDayAndConflictsWithAnySameDayShift()
    {
        var fullDay = UntilMidnight(0);
        Assert.Empty(WorkingPeriodValidator.Validate(fullDay));
        Assert.Equal(TimeSpan.TicksPerDay, fullDay.GetEffectiveEndTicks() - fullDay.StartTime.Ticks);
        var errors = WorkingPeriodValidator.ValidateSchedule([Period(9, 12), fullDay]);
        Assert.Contains("overlaps workingPeriods[1]", Assert.Single(errors["workingPeriods[0]"]));
    }

    [Theory]
    [InlineData(17)]
    [InlineData(22)]
    public void SeparatedOrAdjacentShiftBeforeMidnightEndingPeriod_IsValid(int end)
    {
        var evening = UntilMidnight(22);
        WorkingPeriod[] periods = [evening, Period(9, end)];
        Assert.Empty(WorkingPeriodValidator.ValidateSchedule(periods));
        Assert.Same(evening, periods[0]);
    }

    [Theory]
    [InlineData(20, 23, false, "overlaps")]
    [InlineData(21, 0, true, "overlaps")]
    [InlineData(22, 0, true, "duplicates")]
    [InlineData(22, 23, false, "overlaps")]
    public void MidnightConflicts_AreRejectedInEitherOrder(int start, int end, bool flagged, string expected)
    {
        var first = Period(start, end);
        first.EndsAtMidnight = flagged;
        var last = UntilMidnight(22);
        foreach (var periods in new[] { new[] { first, last }, new[] { last, first } })
        {
            var error = Assert.Single(WorkingPeriodValidator.ValidateSchedule(periods));
            Assert.Contains(expected, Assert.Single(error.Value));
        }
    }

    [Fact]
    public void NestedShiftsAfterShorterInterval_StillOverlapMidnightEndingPeriod()
    {
        var errors = WorkingPeriodValidator.ValidateSchedule([Period(22, 23), UntilMidnight(18), Period(19, 20)]);
        Assert.Equal(2, errors.Count);
        Assert.Contains("overlaps workingPeriods[1]", Assert.Single(errors["workingPeriods[0]"]));
        Assert.Contains("overlaps workingPeriods[1]", Assert.Single(errors["workingPeriods[2]"]));
    }

    [Fact]
    public void MidnightBoundaries_AreIndependentAcrossBusinessesAndWeekdays()
    {
        var other = UntilMidnight(22);
        other.BusinessId = Guid.NewGuid();
        Assert.Empty(WorkingPeriodValidator.ValidateSchedule([UntilMidnight(22), other, UntilMidnight(22, DayOfWeek.Tuesday)]));
    }

    [Fact]
    public void LastRepresentableTick_IsAValidAdjacentShiftUntilMidnight()
    {
        var previous = Period(23, 0);
        previous.EndTime = TimeOnly.MaxValue;
        var last = UntilMidnight(23);
        last.StartTime = TimeOnly.MaxValue;
        Assert.Equal(1L, last.GetEffectiveEndTicks() - last.StartTime.Ticks);
        Assert.Empty(WorkingPeriodValidator.ValidateSchedule([last, previous]));
        last.StartTime = last.StartTime.Add(TimeSpan.FromTicks(-1));
        var errors = WorkingPeriodValidator.ValidateSchedule([previous, last]);
        Assert.Contains("overlaps", Assert.Single(errors["workingPeriods[1]"]));
    }

    private static WorkingPeriod UntilMidnight(int startHour, DayOfWeek day = DayOfWeek.Monday)
    {
        var period = Period(startHour, 0, day);
        period.EndsAtMidnight = true;
        return period;
    }

    private static WorkingPeriod Period(int startHour, int endHour, DayOfWeek day = DayOfWeek.Monday) =>
        new() { DayOfWeek = day, StartTime = new TimeOnly(startHour, 0), EndTime = new TimeOnly(endHour, 0) };
}
