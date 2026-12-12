using System.Data;
using BookFlow.Application.Exceptions;
using BookFlow.Application.Interfaces;
using BookFlow.Application.Models.PublicBooking;
using BookFlow.Application.Services;
using BookFlow.Domain.Entities;
using BookFlow.Domain.Enums;
using BookFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BookFlow.Infrastructure.Services;

public sealed class AvailabilityCalculationService(BookFlowDbContext db, TimeProvider clock) : IAvailabilityCalculationService
{
    public async Task<PublicAvailabilityResponse> GetAsync(string slug, Guid serviceId, string? startDate,
        string? endDate, CancellationToken cancellationToken)
    {
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var inputs = await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            // Protect T-24 schedule replacements and appointment range phantoms.
            // Release transaction locks before expanding the recurring schedule.
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var business = await db.ActiveBusiness(slug).Select(b => new { b.Id, b.TimeZoneId })
                .SingleOrDefaultAsync(ct) ?? throw new NotFoundException(PublicBusinessQuery.NotFoundMessage);
            var service = await db.Services.AsNoTracking().Where(s => s.BusinessId == business.Id && s.Id == serviceId)
                .Select(s => new { s.IsActive, s.DurationMinutes }).SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException("The requested service was not found.");
            if (!service.IsActive)
                throw new ValidationException(new Dictionary<string, string[]> { ["serviceId"] = ["The selected service is unavailable."] });

            var zone = TimeZoneInfo.FindSystemTimeZoneById(business.TimeZoneId);
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone));
            var dates = AvailabilityDateRange.Parse(startDate, endDate, today);
            var horizon = AvailabilityUtcInterval.QueryHorizon(dates, service.DurationMinutes);
            var shifts = await db.WorkingPeriods.AsNoTracking().Where(p => p.BusinessId == business.Id)
                .Select(p => new WorkingPeriod { DayOfWeek = p.DayOfWeek, StartTime = p.StartTime,
                    EndTime = p.EndTime, EndsAtMidnight = p.EndsAtMidnight }).ToArrayAsync(ct);
            var blocks = await db.UnavailablePeriods.AsNoTracking().Where(p => p.BusinessId == business.Id
                    && p.StartDateTime < horizon.EndUtc && p.EndDateTime > horizon.StartUtc)
                .Select(p => new AvailabilityUtcInterval(p.StartDateTime, p.EndDateTime)).ToListAsync(ct);
            var appointments = await db.Appointments.AsNoTracking().Where(a => a.BusinessId == business.Id
                    && a.Status != AppointmentStatus.Cancelled && a.StartTime < horizon.EndUtc && a.EndTime > horizon.StartUtc)
                .Select(a => new { a.StartTime, a.EndTime }).ToArrayAsync(ct);
            await transaction.CommitAsync(ct);

            // SQL datetime2 stores UTC ticks without Kind metadata on appointments.
            blocks.AddRange(appointments.Select(a => new AvailabilityUtcInterval(
                DateTime.SpecifyKind(a.StartTime, DateTimeKind.Utc), DateTime.SpecifyKind(a.EndTime, DateTimeKind.Utc))));
            return new { business.TimeZoneId, Zone = zone, Dates = dates, service.DurationMinutes, Shifts = shifts, Blocks = blocks };
        }, cancellationToken);

        var days = AvailabilityCalculator.Calculate(inputs.Dates, inputs.Zone, nowUtc, inputs.DurationMinutes,
            inputs.Shifts, inputs.Blocks, cancellationToken);
        return new(inputs.TimeZoneId, days);
    }
}
