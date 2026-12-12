using BookFlow.Application.Models.PublicBooking;
using BookFlow.Domain.Entities;

namespace BookFlow.Application.Services;

public static class AvailabilityCalculator
{
    private const long Increment = 15 * TimeSpan.TicksPerMinute;
    private readonly record struct Interval(long Start, long End);
    private readonly record struct ZoneSegment(Interval Utc, long Offset);

    public static IReadOnlyList<PublicAvailabilityDay> Calculate(AvailabilityDateRange dates, TimeZoneInfo zone,
        DateTime nowUtc, int durationMinutes, IReadOnlyList<WorkingPeriod> shifts,
        IReadOnlyList<AvailabilityUtcInterval> blockers, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(durationMinutes);
        var duration = durationMinutes * TimeSpan.TicksPerMinute;
        var horizon = AvailabilityUtcInterval.QueryHorizon(dates, durationMinutes);
        var segments = GetZoneSegments(zone, horizon);
        var coverage = new List<Interval>();
        var starts = new SortedSet<long>();
        var byWeekday = shifts.ToLookup(s => s.DayOfWeek);

        // Map every portion with a constant offset separately. A fold can
        // turn a single local shift into two disjoint pieces of UTC coverage.
        foreach (var segment in segments)
        {
            var localStart = Math.Max(0, segment.Utc.Start + segment.Offset);
            var localEnd = Math.Min(DateTime.MaxValue.Ticks + 1, segment.Utc.End + segment.Offset);
            if (localStart >= localEnd)
                continue;
            var firstDay = (int)(localStart / TimeSpan.TicksPerDay);
            var lastDay = (int)((localEnd - 1) / TimeSpan.TicksPerDay);
            for (var number = firstDay; number <= lastDay; number++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var date = DateOnly.FromDayNumber(number);
                var midnight = number * TimeSpan.TicksPerDay;
                foreach (var shift in byWeekday[date.DayOfWeek])
                {
                    var anchor = midnight + shift.StartTime.Ticks;
                    var from = Math.Max(localStart, anchor);
                    var to = Math.Min(localEnd, midnight + shift.GetEffectiveEndTicks());
                    if (from >= to)
                        continue;
                    coverage.Add(new(from - segment.Offset, to - segment.Offset));
                    if (date < dates.Start || date > dates.End)
                        continue;

                    // A gap has no UTC segment, so nonexistent grid points never
                    // enter the candidate set. Keep the original local shift anchor.
                    var steps = (from - anchor + Increment - 1) / Increment;
                    for (var local = anchor + steps * Increment; local < to; local += Increment)
                    {
                        var utc = local - segment.Offset;
                        if (utc >= nowUtc.Ticks && !HasLaterOccurrence(local, utc, segments))
                            starts.Add(utc);
                    }
                }
            }
        }

        var working = Merge(coverage);
        var blocked = Merge(blockers.Select(b => new Interval(
            Math.Max(b.StartUtc.Ticks, horizon.StartUtc.Ticks), Math.Min(b.EndUtc.Ticks, horizon.EndUtc.Ticks))));
        var days = Enumerable.Range(dates.Start.DayNumber, dates.End.DayNumber - dates.Start.DayNumber + 1)
            .Select(_ => new List<PublicAvailabilitySlot>()).ToArray();
        int workIndex = 0, blockIndex = 0;
        foreach (var start in starts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var end = start + duration;
            while (workIndex < working.Count && working[workIndex].End <= start) workIndex++;
            while (blockIndex < blocked.Count && blocked[blockIndex].End <= start) blockIndex++;
            if (workIndex == working.Count || working[workIndex].Start > start || end > working[workIndex].End)
                continue;
            if (blockIndex < blocked.Count && blocked[blockIndex].Start < end)
                continue;

            var utc = new DateTime(start, DateTimeKind.Utc);
            var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, zone));
            days[date.DayNumber - dates.Start.DayNumber].Add(new(utc, new DateTime(end, DateTimeKind.Utc)));
        }
        return days.Select((slots, index) => new PublicAvailabilityDay(dates.Start.AddDays(index), slots)).ToArray();
    }

    private static bool HasLaterOccurrence(long local, long utc, List<ZoneSegment> segments)
    {
        foreach (var segment in segments)
        {
            var other = local - segment.Offset;
            if (other > utc && other >= segment.Utc.Start && other < segment.Utc.End)
                return true;
        }
        return false;
    }

    private static List<Interval> Merge(IEnumerable<Interval> intervals)
    {
        var merged = new List<Interval>();
        foreach (var next in intervals.Where(i => i.Start < i.End).OrderBy(i => i.Start))
        {
            if (merged.Count == 0 || merged[^1].End < next.Start)
                merged.Add(next);
            else if (next.End > merged[^1].End)
                merged[^1] = new(merged[^1].Start, next.End);
        }
        return merged;
    }

    private static List<ZoneSegment> GetZoneSegments(TimeZoneInfo zone, AvailabilityUtcInterval horizon)
    {
        long OffsetAt(long ticks) => zone.GetUtcOffset(new DateTime(ticks, DateTimeKind.Utc)).Ticks;

        var segments = new List<ZoneSegment>();
        var start = horizon.StartUtc.Ticks;
        var limit = horizon.EndUtc.Ticks;
        var offset = OffsetAt(start);
        // IANA transitions are separated by more than six hours. Probe UTC
        // (always unambiguous), then locate each offset change at tick precision.
        for (var probe = start; probe < limit - 1;)
        {
            var next = Math.Min(probe + 6 * TimeSpan.TicksPerHour, limit - 1);
            var nextOffset = OffsetAt(next);
            if (nextOffset != offset)
            {
                long low = probe, high = next;
                while (high - low > 1)
                {
                    var middle = low + (high - low) / 2;
                    if (OffsetAt(middle) == offset) low = middle;
                    else high = middle;
                }
                segments.Add(new(new(start, high), offset));
                start = high;
                offset = nextOffset;
            }
            probe = next;
        }
        segments.Add(new(new(start, limit), offset));
        return segments;
    }
}
