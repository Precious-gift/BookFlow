using System.Globalization;
using BookFlow.Application.Exceptions;

namespace BookFlow.Application.Models.PublicBooking;

public sealed class AvailabilityDateRange
{
    private AvailabilityDateRange(DateOnly start, DateOnly end) => (Start, End) = (start, end);

    public DateOnly Start { get; }
    public DateOnly End { get; }

    public static AvailabilityDateRange Parse(string? startDate, string? endDate, DateOnly businessToday)
    {
        var errors = new Dictionary<string, string[]>();
        const string format = "yyyy-MM-dd";
        var hasStart = DateOnly.TryParseExact(startDate, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var start);
        var hasEnd = DateOnly.TryParseExact(endDate, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var end);
        if (!hasStart)
            errors["startDate"] = ["Supply a calendar date in yyyy-MM-dd format."];
        else if (start < businessToday)
            errors["startDate"] = ["The start date must be today or later in the business timezone."];
        if (!hasEnd)
            errors["endDate"] = ["Supply a calendar date in yyyy-MM-dd format."];
        else if (hasStart && end < start)
            errors["endDate"] = ["The end date must be on or after the start date."];
        else if (hasStart && end.DayNumber - start.DayNumber + 1 > 31)
            errors["endDate"] = ["Request at most 31 calendar dates."];

        if (errors.Count != 0)
            throw new ValidationException(errors);
        return new AvailabilityDateRange(start, end);
    }
}
