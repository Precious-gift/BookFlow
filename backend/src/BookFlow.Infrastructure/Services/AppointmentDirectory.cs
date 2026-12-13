using System.Data;
using BookFlow.Application.Exceptions;
using BookFlow.Application.Interfaces;
using BookFlow.Application.Models.Appointments;
using BookFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BookFlow.Infrastructure.Services;

public sealed class AppointmentDirectory(BookFlowDbContext db, TimeProvider clock) : IAppointmentDirectory
{
    public async Task<AppointmentDirectoryResult> ListAsync(Guid businessId, AppointmentDirectoryRequest request, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var zoneId = await db.Businesses.AsNoTracking().Where(b => b.Id == businessId)
            .Select(b => b.TimeZoneId).SingleOrDefaultAsync(cancellationToken) ?? throw new NotFoundException("Business not found.");
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(clock.GetUtcNow().UtcDateTime, zone));
        var filter = AppointmentDirectoryFilter.Parse(request, today);
        var lower = Boundary(filter.Start, zone);
        DateTime? upper = filter.End == DateOnly.MaxValue ? null : Boundary(filter.End.AddDays(1), zone);
        var query = db.Appointments.AsNoTracking().Where(a => a.BusinessId == businessId && a.StartTime >= lower);
        if (upper is not null) query = query.Where(a => a.StartTime < upper.Value);
        if (filter.Status.Length > 0) query = query.Where(a => filter.Status.Contains(a.Status));
        var count = await query.CountAsync(cancellationToken);
        var offset = ((long)filter.Page - 1) * filter.PageSize;
        var rows = offset > int.MaxValue ? [] : await query.OrderBy(a => a.StartTime).ThenBy(a => a.Id)
            .Skip((int)offset).Take(filter.PageSize)
            .Select(a => new { a.Id, a.ReferenceCode, a.Status, a.StartTime, a.EndTime, a.ServiceNameSnapshot, a.ServicePriceSnapshot,
                Customer = new AppointmentDirectoryCustomer(a.Customer.Id, a.Customer.Name, a.Customer.NormalizedPhone, a.Customer.IsPhoneValid) })
            .ToArrayAsync(cancellationToken);
        var items = rows.Select(a => new AppointmentDirectoryItem(a.Id, a.ReferenceCode, a.Status.ToString(),
            DateTime.SpecifyKind(a.StartTime, DateTimeKind.Utc), DateTime.SpecifyKind(a.EndTime, DateTimeKind.Utc), a.ServiceNameSnapshot, a.ServicePriceSnapshot, a.Customer)).ToArray();
        await transaction.CommitAsync(cancellationToken);
        return new(new(items, count, filter.Page, filter.PageSize), filter.Normalized);
    }

    // The first real instant of a local date; folds choose the earlier occurrence.
    private static DateTime Boundary(DateOnly date, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(TimeOnly.MinValue);
        while (zone.IsInvalidTime(local)) local = local.AddMinutes(1);
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        var ticks = Math.Clamp(local.Ticks - offset.Ticks, DateTime.MinValue.Ticks, DateTime.MaxValue.Ticks);
        return new DateTime(ticks, DateTimeKind.Utc);
    }
}
