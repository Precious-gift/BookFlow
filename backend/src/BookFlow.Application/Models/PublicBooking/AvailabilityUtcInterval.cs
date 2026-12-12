namespace BookFlow.Application.Models.PublicBooking;

public readonly record struct AvailabilityUtcInterval(DateTime StartUtc, DateTime EndUtc)
{
    public static AvailabilityUtcInterval QueryHorizon(AvailabilityDateRange dates, int durationMinutes)
    {
        // TimeZoneInfo supports offsets from -14h to +14h. A last-day start
        // can occupy time beyond local midnight by up to one service duration.
        const long offsetLimit = 14 * TimeSpan.TicksPerHour;
        var start = dates.Start.ToDateTime(TimeOnly.MinValue).Ticks - offsetLimit;
        var end = dates.End.ToDateTime(TimeOnly.MinValue).Ticks + TimeSpan.TicksPerDay
            + offsetLimit + durationMinutes * TimeSpan.TicksPerMinute;
        return new(new DateTime(Math.Max(0, start), DateTimeKind.Utc),
            new DateTime(Math.Min(DateTime.MaxValue.Ticks, end), DateTimeKind.Utc));
    }
}
