using System.Data;
using System.Globalization;
using BookFlow.Application.Exceptions;
using BookFlow.Application.Interfaces;
using BookFlow.Application.Models.Availability;
using BookFlow.Application.Validation;
using BookFlow.Domain.Entities;
using BookFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BookFlow.Infrastructure.Services;

public sealed class AvailabilityService(DbContextOptions<BookFlowDbContext> options, TimeProvider clock) : IAvailabilityService
{
    public async Task<VersionedAvailability> GetAsync(Guid businessId, CancellationToken cancellationToken)
    {
        await using var db = new BookFlowDbContext(options);
        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            // Hold the shared parent lock until both child reads finish. Every writer takes
            // its exclusive parent lock before touching either collection.
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
            var version = await db.Businesses.Where(b => b.Id == businessId).Select(b => b.RowVersion).SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException("Business not found.");
            var schedule = await ReadScheduleAsync(db, businessId, ct);
            await transaction.CommitAsync(ct);
            return new VersionedAvailability(schedule, version);
        }, cancellationToken);
    }

    public async Task<VersionedAvailability> ReplaceAsync(Guid businessId, UpdateAvailabilityRequest request,
        byte[] expectedVersion, CancellationToken cancellationToken)
    {
        var referenceUtc = clock.GetUtcNow().UtcDateTime;
        await using var db = new BookFlowDbContext(options);
        VersionedAvailability? saved = null;
        await db.Database.CreateExecutionStrategy().ExecuteInTransactionAsync(async ct =>
        {
            db.ChangeTracker.Clear();
            var parent = await db.Businesses.SingleOrDefaultAsync(b => b.Id == businessId, ct)
                ?? throw new NotFoundException("Business not found.");

            // Rewrite the loaded scalar unchanged. The original version predicate prevents
            // replaying an old scalar over a concurrent profile edit.
            db.Entry(parent).Property(b => b.RowVersion).OriginalValue = expectedVersion;
            db.Entry(parent).Property(b => b.Name).IsModified = true;
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException ex)
            {
                throw new AvailabilityChangedException(ex);
            }

            if (request.WorkingPeriods is { } working)
                await ReplaceWorkingAsync(db, businessId, working, ct);
            else
                EnsureValid(WorkingPeriodValidator.ValidateSchedule(await db.WorkingPeriods.AsNoTracking()
                    .Where(p => p.BusinessId == businessId).ToArrayAsync(ct)));
            if (request.UnavailablePeriods is { } unavailable)
                await ReplaceUnavailableAsync(db, businessId, unavailable, referenceUtc, ct);
            else
                EnsureValid(UnavailablePeriodValidator.ValidateSchedule(await db.UnavailablePeriods.AsNoTracking()
                    .Where(p => p.BusinessId == businessId).ToArrayAsync(ct)));

            await db.SaveChangesAsync(ct);
            saved = new VersionedAvailability(await ReadScheduleAsync(db, businessId, ct), parent.RowVersion);
        }, verifySucceeded: ct => db.Businesses.AsNoTracking().AnyAsync(
            b => b.Id == businessId && b.RowVersion == saved!.RowVersion, ct), cancellationToken);
        return saved!;
    }

    private static async Task<AvailabilityResponse> ReadScheduleAsync(BookFlowDbContext db, Guid businessId, CancellationToken ct)
    {
        var working = await db.WorkingPeriods.Where(p => p.BusinessId == businessId)
            .OrderBy(p => p.DayOfWeek).ThenBy(p => p.StartTime).ThenBy(p => p.Id)
            .Select(p => new WorkingPeriodResponse(p.Id, p.DayOfWeek, p.StartTime, p.EndTime, p.EndsAtMidnight))
            .ToArrayAsync(ct);
        var unavailable = await db.UnavailablePeriods.Where(p => p.BusinessId == businessId)
            .OrderBy(p => p.StartDateTime).ThenBy(p => p.Id)
            .Select(p => new UnavailablePeriodResponse(p.Id, p.StartDateTime, p.EndDateTime, p.Reason))
            .ToArrayAsync(ct);
        return new AvailabilityResponse(working, unavailable);
    }

    private static async Task ReplaceWorkingAsync(BookFlowDbContext db, Guid businessId, WorkingPeriodRequest?[] requests, CancellationToken ct)
    {
        var remaining = await db.WorkingPeriods.Where(p => p.BusinessId == businessId).ToDictionaryAsync(p => p.Id, ct);
        var submitted = new List<WorkingPeriod>();
        var ids = new HashSet<Guid>();
        for (var i = 0; i < requests.Length; i++)
        {
            var path = $"workingPeriods[{i}]";
            var item = requests[i] ?? throw Invalid(path, "Supply a working period.");
            var period = TakeExisting(item.Id, ids, remaining, path) ?? db.WorkingPeriods.Add(new WorkingPeriod { BusinessId = businessId }).Entity;
            period.DayOfWeek = item.DayOfWeek ?? throw Invalid(path + ".dayOfWeek", "Supply a weekday.");
            period.StartTime = item.StartTime ?? throw Invalid(path + ".startTime", "Supply a start time.");
            period.EndTime = item.EndTime ?? throw Invalid(path + ".endTime", "Supply an end time.");
            period.EndsAtMidnight = item.EndsAtMidnight;
            submitted.Add(period);
        }
        EnsureValid(WorkingPeriodValidator.ValidateSchedule(submitted));
        db.WorkingPeriods.RemoveRange(remaining.Values);
    }

    private static async Task ReplaceUnavailableAsync(BookFlowDbContext db, Guid businessId, UnavailablePeriodRequest?[] requests,
        DateTime referenceUtc, CancellationToken ct)
    {
        var remaining = await db.UnavailablePeriods.Where(p => p.BusinessId == businessId).ToDictionaryAsync(p => p.Id, ct);
        var resulting = new List<UnavailablePeriod>();
        var ids = new HashSet<Guid>();
        for (var i = 0; i < requests.Length; i++)
        {
            var path = $"unavailablePeriods[{i}]";
            var item = requests[i] ?? throw Invalid(path, "Supply an unavailable period.");
            var existing = TakeExisting(item.Id, ids, remaining, path);
            var start = ParseUtc(item.StartDateTime, path + ".startDateTime");
            var end = ParseUtc(item.EndDateTime, path + ".endDateTime");
            var reason = UnavailablePeriodValidator.NormalizeReason(item.Reason);
            if (existing != null && existing.StartDateTime <= referenceUtc)
            {
                if (start != existing.StartDateTime || end != existing.EndDateTime ||
                    reason != UnavailablePeriodValidator.NormalizeReason(existing.Reason))
                    throw Invalid(path, "A period that has started must remain unchanged.");
                resulting.Add(existing);
                continue;
            }
            if (start <= referenceUtc)
                throw Invalid(path + ".startDateTime", "New and rescheduled periods must start in the future.");

            var period = existing ?? db.UnavailablePeriods.Add(new UnavailablePeriod { BusinessId = businessId }).Entity;
            period.StartDateTime = start;
            period.EndDateTime = end;
            period.Reason = reason;
            resulting.Add(period);
        }
        resulting.AddRange(remaining.Values.Where(p => p.StartDateTime <= referenceUtc));
        EnsureValid(UnavailablePeriodValidator.ValidateSchedule(resulting));
        db.UnavailablePeriods.RemoveRange(remaining.Values.Where(p => p.StartDateTime > referenceUtc));
    }

    private static T? TakeExisting<T>(Guid? id, HashSet<Guid> ids, Dictionary<Guid, T> remaining, string path) where T : class
    {
        if (!id.HasValue)
            return null;
        if (!ids.Add(id.Value))
            throw Invalid(path + ".id", "Duplicate period ID.");
        if (!remaining.Remove(id.Value, out var period))
            throw new NotFoundException("Period not found.");
        return period;
    }

    private static DateTime ParseUtc(string? value, string path)
    {
        const string seconds = "yyyy-MM-dd'T'HH:mm:ss";
        string? format = value?.Length switch
        {
            20 => seconds + "'Z'",
            >= 22 and <= 28 => seconds + "." + new string('f', value.Length - 21) + "'Z'",
            _ => null
        };
        if (format == null || !DateTime.TryParseExact(value, format, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc))
            throw Invalid(path, "Supply a UTC timestamp ending in Z with up to seven fractional digits.");
        return utc;
    }

    private static ValidationException Invalid(string path, string detail) =>
        new(new Dictionary<string, string[]> { [path] = [detail] });

    private static void EnsureValid(IDictionary<string, string[]> errors)
    {
        if (errors.Count > 0)
            throw new ValidationException(errors);
    }
}
