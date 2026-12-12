using BookFlow.Domain.Entities;

namespace BookFlow.Application.Validation;

public static class WorkingPeriodValidator
{
    public static IDictionary<string, string[]> Validate(WorkingPeriod period)
    {
        ArgumentNullException.ThrowIfNull(period);
        var errors = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        ValidateFields(period, string.Empty, errors);
        return errors;
    }

    /// <summary>Validates supplied local periods, comparing only rows with the same business and weekday.</summary>
    public static IDictionary<string, string[]> ValidateSchedule(IEnumerable<WorkingPeriod?>? workingPeriods)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        if (workingPeriods is null)
        {
            errors["workingPeriods"] = ["Supply a working period collection. Use an empty array to clear the schedule."];
            return errors;
        }

        var valid = new List<(WorkingPeriod Period, int Index)>();
        foreach (var (period, index) in workingPeriods.Select((period, index) => (period, index)))
        {
            var key = $"workingPeriods[{index}]";
            if (period is null)
            {
                errors[key] = ["A working period is required."];
                continue;
            }

            var errorCount = errors.Count;
            ValidateFields(period, key + ".", errors);
            if (errors.Count == errorCount)
                valid.Add((period, index));
        }

        foreach (var day in valid.GroupBy(item => (item.Period.BusinessId, item.Period.DayOfWeek)))
        {
            var sorted = day.OrderBy(item => item.Period.StartTime).ThenBy(item => item.Period.GetEffectiveEndTicks()).ToArray();
            var furthest = sorted[0];
            for (var i = 1; i < sorted.Length; i++)
            {
                var current = sorted[i];
                var previous = sorted[i - 1];
                var key = $"workingPeriods[{current.Index}]";
                if (current.Period.StartTime == previous.Period.StartTime && current.Period.GetEffectiveEndTicks() == previous.Period.GetEffectiveEndTicks())
                    errors[key] = [$"This {day.Key.DayOfWeek} period duplicates workingPeriods[{previous.Index}]."];
                else if (current.Period.StartTime.Ticks < furthest.Period.GetEffectiveEndTicks())
                    errors[key] = [$"This {day.Key.DayOfWeek} period overlaps workingPeriods[{furthest.Index}]."];

                // A containing period can still overlap later shifts after a shorter nested shift ends.
                if (current.Period.GetEffectiveEndTicks() > furthest.Period.GetEffectiveEndTicks())
                    furthest = current;
            }
        }
        return errors;
    }

    private static void ValidateFields(WorkingPeriod period, string prefix, IDictionary<string, string[]> errors)
    {
        if (!Enum.IsDefined(period.DayOfWeek))
            errors[prefix + "dayOfWeek"] = ["Day of week must be between 0 (Sunday) and 6 (Saturday)."];

        if (period.EndsAtMidnight && period.EndTime != TimeOnly.MinValue)
            errors[prefix + "endTime"] = ["End time must be exactly 00:00 when endsAtMidnight is true."];
        else if (period.StartTime.Ticks == period.GetEffectiveEndTicks())
            errors[prefix + "endTime"] = ["End time must be later than start time. This period has zero duration."];
        else if (period.StartTime.Ticks > period.GetEffectiveEndTicks())
            errors[prefix + "endTime"] = ["End time must be later than start time on the same day. A single period cannot span overnight."];
    }
}
