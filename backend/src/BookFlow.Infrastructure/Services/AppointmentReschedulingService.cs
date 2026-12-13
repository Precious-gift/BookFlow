using System.Data;
using BookFlow.Application.Models.PublicBooking;
using BookFlow.Application.Services;
using System.Security.Cryptography;
using BookFlow.Application.Exceptions;
using BookFlow.Application.Interfaces;
using BookFlow.Application.Models.Appointments;
using BookFlow.Application.Validation;
using BookFlow.Domain.Entities;
using BookFlow.Domain.Enums;
using BookFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookFlow.Infrastructure.Services;

public sealed class AppointmentReschedulingService(IServiceScopeFactory scopes, TimeProvider clock) : IAppointmentReschedulingService
{
    public async Task<PublicAvailabilityResponse?> GetAvailabilityAsync(Guid businessId, Guid id,
        string? startDate, string? endDate, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var business = await db.Businesses.AsNoTracking().SingleOrDefaultAsync(b => b.Id == businessId, ct)
                ?? throw new NotFoundException("Business not found.");
            var current = await scope.ServiceProvider.GetRequiredService<IAppointmentDetailsService>().GetAsync(businessId, id, ct);
            if (!business.IsActive) return null;
            if (current.Appointment.Status is not (nameof(AppointmentStatus.Pending) or nameof(AppointmentStatus.Confirmed)))
                throw new ValidationException("Only Pending and Confirmed appointments can be rescheduled.");
            var now = clock.GetUtcNow().UtcDateTime;
            var zone = TimeZoneInfo.FindSystemTimeZoneById(business.TimeZoneId);
            var dates = AvailabilityDateRange.Parse(startDate, endDate, DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, zone)));
            var duration = current.Appointment.ServiceDurationSnapshot;
            var horizon = AvailabilityUtcInterval.QueryHorizon(dates, duration);
            var shifts = await db.WorkingPeriods.AsNoTracking().Where(p => p.BusinessId == businessId).ToArrayAsync(ct);
            var blocks = await db.UnavailablePeriods.AsNoTracking().Where(p => p.BusinessId == businessId &&
                p.StartDateTime < horizon.EndUtc && p.EndDateTime > horizon.StartUtc)
                .Select(p => new AvailabilityUtcInterval(p.StartDateTime, p.EndDateTime)).ToListAsync(ct);
            var appointments = await db.Appointments.AsNoTracking().Where(a => a.BusinessId == businessId && a.Id != id &&
                a.Status != AppointmentStatus.Cancelled && a.StartTime < horizon.EndUtc && a.EndTime > horizon.StartUtc)
                .Select(a => new { a.StartTime, a.EndTime }).ToArrayAsync(ct);
            blocks.AddRange(appointments.Select(a => new AvailabilityUtcInterval(
                DateTime.SpecifyKind(a.StartTime, DateTimeKind.Utc), DateTime.SpecifyKind(a.EndTime, DateTimeKind.Utc))));
            await transaction.CommitAsync(ct);
            return new PublicAvailabilityResponse(business.TimeZoneId,
                AvailabilityCalculator.Calculate(dates, zone, now, duration, shifts, blocks, ct));
        }, cancellationToken);
    }

    public async Task<VersionedAppointment> RescheduleAsync(Guid businessId, Guid id, RescheduleAppointmentRequest request,
        byte[] rowVersion, CancellationToken cancellationToken)
    {
        var retries = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
                if (db.Database.CreateExecutionStrategy().RetriesOnFailure)
                    throw new InvalidOperationException("Rescheduling requires a non-retrying provider strategy.");
                await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
                // Same parent row and lock order as T-32 and schedule replacement, before appointment reads.
                var business = await db.Businesses.FromSqlInterpolated($"SELECT * FROM dbo.Businesses WITH (UPDLOCK, HOLDLOCK) WHERE Id = {businessId}")
                    .AsNoTracking().SingleOrDefaultAsync(cancellationToken)
                    ?? throw new NotFoundException("Business not found.");
                var current = await scope.ServiceProvider.GetRequiredService<IAppointmentDetailsService>().GetAsync(businessId, id, cancellationToken);
                if (!current.RowVersion.AsSpan().SequenceEqual(rowVersion)) throw new AppointmentChangedException();
                if (current.Appointment.Status is not (nameof(AppointmentStatus.Pending) or nameof(AppointmentStatus.Confirmed)))
                    throw new ValidationException("Only Pending and Confirmed appointments can be rescheduled.");
                if (!UtcTimestamp.TryParse(request.StartTimeUtc, out var start))
                    throw new ValidationException(new Dictionary<string, string[]> { ["startTimeUtc"] = ["Supply a UTC timestamp with seconds and a Z suffix."] });
                var end = await AppointmentSlotValidation.ValidateAsync(db, business, start,
                    current.Appointment.ServiceDurationSnapshot, clock.GetUtcNow().UtcDateTime, id, cancellationToken);
                // Same slot is idempotent only after all current availability rules have passed.
                if (start == current.Appointment.StartTimeUtc && end == current.Appointment.EndTimeUtc)
                {
                    await transaction.CommitAsync(cancellationToken);
                    return current;
                }
                var appointment = new Appointment { Id = id, BusinessId = businessId, StartTime = start, EndTime = end, RowVersion = rowVersion };
                var entry = db.Attach(appointment);
                entry.Property(a => a.StartTime).IsModified = true;
                entry.Property(a => a.EndTime).IsModified = true;
                entry.Property(a => a.RowVersion).OriginalValue = rowVersion;
                try { await db.SaveChangesAsync(cancellationToken); }
                catch (DbUpdateConcurrencyException ex) { throw new AppointmentChangedException(ex); }
                await transaction.CommitAsync(cancellationToken);
                return new(current.Appointment with { StartTimeUtc = start, EndTimeUtc = end }, appointment.RowVersion);
            }
            catch (Exception ex) when (BookingCreationService.SqlFailure(ex, 1205))
            {
                // Replay every read with a fresh context, keeping the original client token.
                if (retries++ >= 3) throw new InvalidOperationException("Rescheduling transaction deadlock retries exhausted.");
                await Task.Delay(TimeSpan.FromMilliseconds((50 << (retries - 1)) + RandomNumberGenerator.GetInt32(0, 51)), cancellationToken);
            }
        }
    }
}
