using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using BookFlow.Application.Exceptions;
using BookFlow.Application.Interfaces;
using BookFlow.Application.Models.PublicBooking;
using BookFlow.Application.Services;
using BookFlow.Application.Validation;
using BookFlow.Domain.Entities;
using BookFlow.Domain.Enums;
using BookFlow.Domain.Services;
using BookFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BookFlow.Infrastructure.Services;

public sealed class BookingCreationService(IServiceScopeFactory scopes, TimeProvider clock,
    IBookingReferenceGenerator references, PhoneNormalizationService normalizer) : IBookingCreationService
{
    public async Task<BookingResponse> CreateAsync(string slug, CreateBookingRequest request, CancellationToken cancellationToken)
    {
        var start = BookingValidation.Validate(request, normalizer);
        // One shared replay budget: collisions and deadlocks cannot multiply attempts.
        int retries = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                // Every replay owns a new context, matching store, connection and transaction.
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<BookFlowDbContext>();
                if (db.Database.CreateExecutionStrategy().RetriesOnFailure)
                    throw new InvalidOperationException("Booking creation requires a non-retrying provider strategy.");
                await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
                if (slug.Length > BusinessProfileValidation.SlugMaxLength || !BusinessProfileValidation.HasValidSlugFormat(slug))
                    throw new NotFoundException(PublicBusinessQuery.NotFoundMessage);
                // SQL lock, not a process lock. All booking services share this business resource.
                // Schedule replacement also writes the parent first. HOLDLOCK retains range protection.
                var business = await db.Businesses.FromSqlInterpolated($"SELECT * FROM dbo.Businesses WITH (UPDLOCK, HOLDLOCK) WHERE Slug = {slug} AND IsActive = 1")
                    .AsNoTracking().SingleOrDefaultAsync(cancellationToken)
                    ?? throw new NotFoundException(PublicBusinessQuery.NotFoundMessage);
                var service = await db.Services.AsNoTracking().SingleOrDefaultAsync(s => s.BusinessId == business.Id && s.Id == request.ServiceId, cancellationToken)
                    ?? throw new NotFoundException("The requested service was not found.");
                if (!service.IsActive) throw Invalid("serviceId", "The selected service is unavailable.");
                var now = clock.GetUtcNow().UtcDateTime;
                if (start < now || start.Ticks > DateTime.MaxValue.Ticks - service.DurationMinutes * TimeSpan.TicksPerMinute)
                    throw Invalid("startTimeUtc", "The booking time must be a valid current or future instant.");
                var end = start.AddMinutes(service.DurationMinutes);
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
                    a.Status != AppointmentStatus.Cancelled && a.StartTime < end && a.EndTime > start, cancellationToken);
                if (overlaps || !AvailabilityCalculator.Calculate(dates, zone, now, service.DurationMinutes, shifts, blocks, cancellationToken)
                        .SelectMany(d => d.Slots).Any(s => s.StartTimeUtc == start && s.EndTimeUtc == end))
                    throw new BookingSlotUnavailableException();
                var customer = await scope.ServiceProvider.GetRequiredService<CustomerMatchingService>().MatchAsync(
                    business.Id, request.CustomerPhone!, request.CustomerName, request.CustomerEmail,
                    request.CustomerPhoneRegion?.ToUpperInvariant(), cancellationToken);
                var appointment = new Appointment { Id = Guid.NewGuid(), BusinessId = business.Id,
                    ServiceId = service.Id, CustomerId = customer.Id, ReferenceCode = references.Generate(),
                    StartTime = start, EndTime = end, Status = AppointmentStatus.Pending,
                    ServiceNameSnapshot = service.Name, ServicePriceSnapshot = service.Price, ServiceDurationSnapshot = service.DurationMinutes };
                db.Appointments.Add(appointment);
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return new(appointment.ReferenceCode, "Pending", start, end, service.Name, service.Price);
            }
            catch (Exception ex) when (SqlFailure(ex, 1205))
            {
                if (retries++ >= 3) throw new InvalidOperationException("Booking transaction deadlock retries exhausted.");
                await Task.Delay(TimeSpan.FromMilliseconds((50 << (retries - 1)) + RandomNumberGenerator.GetInt32(0, 51)), cancellationToken);
            }
            catch (DbUpdateException ex) when (IsReferenceCollision(ex))
            {
                // Roll back customer saves too; replay with fresh tracking and a new reference.
                if (retries++ >= 3) throw new InvalidOperationException("Booking reference retries exhausted.");
            }
        }
    }

    private static ValidationException Invalid(string field, string message) => new(new Dictionary<string, string[]> { [field] = [message] });

    private static bool SqlFailure(Exception exception, int number)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
            if (current is SqlException sql && sql.Number == number) return true;
        return false;
    }

    private static bool IsReferenceCollision(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
            if (current is SqlException sql && sql.Number is 2601 or 2627 &&
                sql.Message.Contains("'IX_Appointments_BusinessId_ReferenceCode'", StringComparison.Ordinal)) return true;
        return false;
    }
}
