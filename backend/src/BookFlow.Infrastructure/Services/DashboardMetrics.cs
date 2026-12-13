using BookFlow.Application.Exceptions;
using BookFlow.Application.Interfaces;
using BookFlow.Domain.Enums;
using BookFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BookFlow.Infrastructure.Services;

public sealed class DashboardMetrics(BookFlowDbContext db, TimeProvider clock) : IDashboardMetrics
{
    public async Task<DashboardMetricsResponse> GetAsync(Guid businessId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var zoneId = await db.Businesses.AsNoTracking().Where(b => b.Id == businessId)
            .Select(b => b.TimeZoneId).SingleOrDefaultAsync(cancellationToken) ?? throw new NotFoundException("Business not found.");
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, zone));
        var start = LocalDateBoundary.ToUtc(today, zone);
        var end = LocalDateBoundary.ToUtc(today.AddDays(1), zone);
        var appointments = db.Appointments.AsNoTracking().Where(a => a.BusinessId == businessId);
        var todayCount = await appointments.CountAsync(a => a.StartTime >= start && a.StartTime < end && a.Status != AppointmentStatus.Cancelled, cancellationToken);
        var upcoming = await appointments.CountAsync(a => a.StartTime > now && (a.Status == AppointmentStatus.Pending || a.Status == AppointmentStatus.Confirmed), cancellationToken);
        var customers = await db.Customers.AsNoTracking().CountAsync(c => c.BusinessId == businessId, cancellationToken);
        var completed = await appointments.CountAsync(a => a.Status == AppointmentStatus.Completed, cancellationToken);
        return new(todayCount, upcoming, customers, completed);
    }
}
