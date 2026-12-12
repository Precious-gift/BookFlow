using BookFlow.Domain.Entities;

namespace BookFlow.Application.Validation;

public static class UnavailablePeriodValidator
{
    public const int ReasonMaxLength = 500;

    public static string? NormalizeReason(string? reason) => BusinessProfileValidation.NormalizeOptional(reason);

    public static IDictionary<string, string[]> Validate(UnavailablePeriod period)
    {
        ArgumentNullException.ThrowIfNull(period);
        var errors = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        ValidateFields(period, string.Empty, errors);
        return errors;
    }

    public static IDictionary<string, string[]> ValidateSchedule(IEnumerable<UnavailablePeriod?>? unavailablePeriods)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        if (unavailablePeriods is null)
        {
            errors["unavailablePeriods"] = ["Supply an unavailable period collection."];
            return errors;
        }

        var valid = new List<(UnavailablePeriod Period, int Index)>();
        foreach (var (period, index) in unavailablePeriods.Select((period, index) => (period, index)))
        {
            var key = $"unavailablePeriods[{index}]";
            if (period is null)
            {
                errors[key] = ["An unavailable period is required."];
                continue;
            }

            var errorCount = errors.Count;
            ValidateFields(period, key + ".", errors);
            if (errors.Count == errorCount)
                valid.Add((period, index));
        }

        foreach (var business in valid.GroupBy(item => item.Period.BusinessId))
        {
            var sorted = business.OrderBy(item => item.Period.StartDateTime)
                .ThenBy(item => item.Period.EndDateTime).ToArray();
            var furthest = sorted[0];
            for (var i = 1; i < sorted.Length; i++)
            {
                var current = sorted[i];
                var previous = sorted[i - 1];
                var key = $"unavailablePeriods[{current.Index}]";
                if (current.Period.StartDateTime == previous.Period.StartDateTime &&
                    current.Period.EndDateTime == previous.Period.EndDateTime)
                    errors[key] = [$"This period duplicates unavailablePeriods[{previous.Index}]."];
                else if (current.Period.StartDateTime < furthest.Period.EndDateTime)
                    errors[key] = [$"This period overlaps unavailablePeriods[{furthest.Index}]."];

                // Keep the containing interval active across shorter nested periods.
                if (current.Period.EndDateTime > furthest.Period.EndDateTime)
                    furthest = current;
            }
        }
        return errors;
    }

    private static void ValidateFields(UnavailablePeriod period, string prefix, IDictionary<string, string[]> errors)
    {
        var validStart = ValidateTimestamp(period.StartDateTime, prefix + "startDateTime", errors);
        var validEnd = ValidateTimestamp(period.EndDateTime, prefix + "endDateTime", errors);
        if (validStart && validEnd && period.StartDateTime >= period.EndDateTime)
            errors[prefix + "endDateTime"] = ["End time must be later than start time."];

        if (NormalizeReason(period.Reason)?.Length > ReasonMaxLength)
            errors[prefix + "reason"] = [$"Reason must not exceed {ReasonMaxLength} characters."];
    }

    private static bool ValidateTimestamp(DateTime value, string key, IDictionary<string, string[]> errors)
    {
        if (value == default)
            errors[key] = ["Supply a non-default UTC timestamp."];
        else if (value.Kind != DateTimeKind.Utc)
            errors[key] = ["Supply a UTC timestamp. Local and unspecified times are ambiguous here."];
        else
            return true;

        return false;
    }
}
