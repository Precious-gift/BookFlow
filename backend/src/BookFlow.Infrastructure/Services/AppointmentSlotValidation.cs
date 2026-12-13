using System.Globalization;
using BookFlow.Application.Exceptions;
using BookFlow.Application.Models.PublicBooking;
using BookFlow.Application.Services;
using BookFlow.Domain.Entities;
using BookFlow.Domain.Enums;
using BookFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BookFlow.Infrastructure.Services;

internal static class AppointmentSlotValidation
{
    // Caller owns the Serializable transaction and holds the business update lock first.
    internal static async Task<DateTime> ValidateAsync(BookFlowDbContext db, Business business, DateTime start,
        int duration, DateTime now, Guid? excludedAppointment, CancellationToken cancellationToken)
    {
        if (start < now || start.Ticks > DateTime.MaxValue.Ticks - duration * TimeSpan.TicksPerMinute)
            throw Invalid("startTimeUtc", "The booking time must be a valid current or future instant.");
        var end = start.AddMinutes(duration);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(business.TimeZoneId);
        // Avoid overflow when converting extreme instants into a business-local date.
        if (start.Year is < 2 or > 9998) throw Invalid("startTimeUtc", "The booking time is outside the supported calendar range.");
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(start, zone));
        var key = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var dates = AvailabilityDateRange.Parse(key, key, DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, zone)));
        var shifts = await db.WorkingPeriods.AsNoTracking().Where(p => p.BusinessId == business.Id).ToArrayAsync(cancellationToken);
        var blocks = await db.UnavailablePeriods.AsNoTracking().Where(p => p.BusinessId == business.Id && p.StartDateTime < end && p.EndDateTime > start)
            .Select(p => new AvailabilityUtcInterval(p.StartDateTime, p.EndDateTime)).ToListAsync(cancellationToken);
        // This business-wide predicate is protected by Serializable range locks even for an empty result.
        var overlaps = await db.Appointments.AsNoTracking().AnyAsync(a => a.BusinessId == business.Id &&
            a.Id != excludedAppointment && a.Status != AppointmentStatus.Cancelled && a.StartTime < end && a.EndTime > start, cancellationToken);
        if (overlaps || !AvailabilityCalculator.Calculate(dates, zone, now, duration, shifts, blocks, cancellationToken)
                .SelectMany(d => d.Slots).Any(s => s.StartTimeUtc == start && s.EndTimeUtc == end))
            throw new BookingSlotUnavailableException();
        return end;
    }

    private static ValidationException Invalid(string field, string message) => new(new Dictionary<string, string[]> { [field] = [message] });
}
