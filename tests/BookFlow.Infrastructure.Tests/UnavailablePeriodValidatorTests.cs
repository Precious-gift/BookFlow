using BookFlow.Application.Validation;
using BookFlow.Domain.Entities;

namespace BookFlow.Infrastructure.Tests;

public class UnavailablePeriodValidatorTests
{
    private static readonly DateTime December15 = new(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc);

    private static UnavailablePeriod Period(int startHour, int endHour) => new()
    {
        StartDateTime = December15.AddHours(startHour),
        EndDateTime = December15.AddHours(endHour)
    };

    [Theory]
    [InlineData(9)]
    [InlineData(8)]
    public void Validate_StartAtOrAfterEnd_RejectsEndDateTime(int endHour)
    {
        var error = Assert.Single(UnavailablePeriodValidator.Validate(Period(9, endHour)));
        Assert.Equal("endDateTime", error.Key);
        Assert.Contains("later than start", Assert.Single(error.Value));
    }

    [Theory]
    [InlineData(DateTimeKind.Local, true)]
    [InlineData(DateTimeKind.Local, false)]
    [InlineData(DateTimeKind.Unspecified, true)]
    [InlineData(DateTimeKind.Unspecified, false)]
    public void Validate_NonUtcBound_RejectsTimestamp(DateTimeKind kind, bool changeStart)
    {
        var period = Period(9, 8);
        if (changeStart)
            period.StartDateTime = DateTime.SpecifyKind(period.StartDateTime, kind);
        else
            period.EndDateTime = DateTime.SpecifyKind(period.EndDateTime, kind);

        var error = Assert.Single(UnavailablePeriodValidator.Validate(period));
        Assert.Equal(changeStart ? "startDateTime" : "endDateTime", error.Key);
        Assert.Contains("UTC", Assert.Single(error.Value));
    }

    [Fact]
    public void Validate_DefaultBounds_ReportBothRequiredFields()
    {
        var period = new UnavailablePeriod { EndDateTime = DateTime.SpecifyKind(default, DateTimeKind.Utc) };
        var errors = UnavailablePeriodValidator.Validate(period);
        Assert.Contains("non-default", Assert.Single(errors["startDateTime"]));
        Assert.Contains("non-default", Assert.Single(errors["endDateTime"]));
    }

    [Fact]
    public void Validate_OneTickHistoricalPeriod_RemainsValid()
    {
        var start = December15.AddYears(-50).AddTicks(1);
        var period = new UnavailablePeriod { StartDateTime = start, EndDateTime = start.AddTicks(1) };
        Assert.Empty(UnavailablePeriodValidator.Validate(period));
        Assert.Empty(UnavailablePeriodValidator.ValidateSchedule([period]));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData(" \t ", null)]
    [InlineData("  Holiday closure  ", "Holiday closure")]
    public void Validate_OptionalReason_UsesNormalizedValueWithoutMutation(string? input, string? normalized)
    {
        var period = Period(9, 12);
        period.Reason = input;
        Assert.Empty(UnavailablePeriodValidator.Validate(period));
        Assert.Equal(normalized, UnavailablePeriodValidator.NormalizeReason(input));
        Assert.Equal(input, period.Reason);
    }

    [Fact]
    public void Validate_ReasonLimit_AppliesAfterTrimming()
    {
        var period = Period(9, 12);
        period.Reason = " " + new string('a', 500) + " ";
        Assert.Empty(UnavailablePeriodValidator.Validate(period));
        period.Reason = new string('a', 501);
        var error = Assert.Single(UnavailablePeriodValidator.Validate(period));
        Assert.Equal("reason", error.Key);
        Assert.Contains("500", Assert.Single(error.Value));
    }

    [Fact]
    public void ValidateSchedule_December15NineToNoonAndElevenToTwo_RejectsOverlap()
    {
        var error = Assert.Single(UnavailablePeriodValidator.ValidateSchedule([Period(9, 12), Period(11, 14)]));
        Assert.Equal("unavailablePeriods[1]", error.Key);
        Assert.Contains("overlaps unavailablePeriods[0]", Assert.Single(error.Value));
    }

    [Theory]
    [InlineData(9, 12, 9, 12, "duplicates")]
    [InlineData(9, 12, 9, 11, "overlaps")]
    [InlineData(9, 12, 10, 12, "overlaps")]
    [InlineData(22, 27, 24, 28, "overlaps")]
    [InlineData(0, 96, 30, 60, "overlaps")]
    public void ValidateSchedule_IntersectingRanges_RejectsEitherOrder(
        int firstStart, int firstEnd, int secondStart, int secondEnd, string expected)
    {
        var first = Period(firstStart, firstEnd);
        var second = Period(secondStart, secondEnd);
        second.Reason = "Different reason";
        foreach (var order in new[] { new[] { first, second }, new[] { second, first } })
        {
            var error = Assert.Single(UnavailablePeriodValidator.ValidateSchedule(order));
            Assert.Contains(expected, Assert.Single(error.Value));
        }
    }

    [Theory]
    [InlineData(11, 30)]
    [InlineData(12, 31)]
    public void ValidateSchedule_AcrossCalendarBoundary_AcceptsOneBlockAndRejectsIntersection(int month, int day)
    {
        var start = new DateTime(2026, month, day, 22, 0, 0, DateTimeKind.Utc);
        var block = new UnavailablePeriod { StartDateTime = start, EndDateTime = start.AddDays(2) };
        var nested = new UnavailablePeriod { StartDateTime = start.AddDays(1), EndDateTime = start.AddDays(2) };
        Assert.Empty(UnavailablePeriodValidator.ValidateSchedule([block]));
        var errors = UnavailablePeriodValidator.ValidateSchedule([nested, block]);
        Assert.Contains("overlaps unavailablePeriods[1]", Assert.Single(errors["unavailablePeriods[0]"]));
    }

    [Fact]
    public void ValidateSchedule_NestedAndDuplicateRanges_KeepContainingIntervalAndOriginalIndices()
    {
        var periods = new[] { Period(13, 14), Period(10, 11), Period(9, 17), Period(10, 11) };
        var original = periods.ToArray();
        var errors = UnavailablePeriodValidator.ValidateSchedule(periods);
        Assert.Equal(3, errors.Count);
        Assert.Contains("overlaps unavailablePeriods[2]", Assert.Single(errors["unavailablePeriods[0]"]));
        Assert.Contains("overlaps unavailablePeriods[2]", Assert.Single(errors["unavailablePeriods[1]"]));
        Assert.Contains("duplicates unavailablePeriods[1]", Assert.Single(errors["unavailablePeriods[3]"]));
        Assert.Equal(original, periods);
    }

    [Fact]
    public void ValidateSchedule_UnsortedAdjacentAndSeparateRanges_AreValidPerBusiness()
    {
        var otherTenant = Period(9, 12);
        otherTenant.BusinessId = Guid.NewGuid();
        Assert.Empty(UnavailablePeriodValidator.ValidateSchedule(
            [Period(22, 50), Period(12, 15), otherTenant, Period(9, 12)]));
    }

    [Fact]
    public void ValidateSchedule_MissingCollectionIsInvalidAndEmptyIsValid()
    {
        Assert.Contains("unavailablePeriods", UnavailablePeriodValidator.ValidateSchedule(null).Keys);
        Assert.Empty(UnavailablePeriodValidator.ValidateSchedule([]));
    }

    [Fact]
    public void ValidateSchedule_InvalidRows_AccumulateIndexedErrorsAndSkipUnusableIntervals()
    {
        var invalid = Period(9, 12);
        invalid.StartDateTime = DateTime.SpecifyKind(invalid.StartDateTime, DateTimeKind.Unspecified);
        invalid.Reason = new string('x', 501);
        var errors = UnavailablePeriodValidator.ValidateSchedule([null, Period(15, 8), invalid, Period(9, 12)]);
        Assert.Equal(4, errors.Count);
        Assert.Contains("required", Assert.Single(errors["unavailablePeriods[0]"]));
        Assert.Contains("later", Assert.Single(errors["unavailablePeriods[1].endDateTime"]));
        Assert.Contains("UTC", Assert.Single(errors["unavailablePeriods[2].startDateTime"]));
        Assert.Contains("500", Assert.Single(errors["unavailablePeriods[2].reason"]));
    }
}
