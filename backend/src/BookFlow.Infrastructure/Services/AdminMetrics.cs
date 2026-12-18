using BookFlow.Application.Interfaces;
using BookFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BookFlow.Infrastructure.Services;

public sealed class AdminMetrics(BookFlowDbContext db) : IAdminMetrics
{
    public async Task<AdminMetricsResponse> GetAsync(CancellationToken cancellationToken)
    {
        var businesses = await db.Businesses.CountAsync(cancellationToken);
        var active = await db.Businesses.CountAsync(b => b.IsActive, cancellationToken);
        var customers = await db.Customers.CountAsync(cancellationToken);
        var appointments = await db.Appointments.CountAsync(cancellationToken);
        return new(businesses, active, customers, appointments);
    }
}
