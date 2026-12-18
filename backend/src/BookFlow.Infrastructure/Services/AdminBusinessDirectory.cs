using System.Data;
using BookFlow.Application.Interfaces;
using BookFlow.Application.Exceptions;
using BookFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BookFlow.Infrastructure.Services;

public sealed class AdminBusinessDirectory(BookFlowDbContext db) : IAdminBusinessDirectory
{
    public async Task<VersionedAdminBusiness> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var row = await (from b in db.Businesses.AsNoTracking()
            join u in db.Users.AsNoTracking() on b.OwnerId equals u.Id
            where b.Id == id
            select new { b.Id, b.Name, b.Slug, b.IsActive, b.TimeZoneId, b.RowVersion,
                Owner = new AdminBusinessOwner(u.Id, u.Email),
                Metrics = new AdminBusinessMetrics(b.Customers.Count(), b.Appointments.Count()) })
            .SingleOrDefaultAsync(cancellationToken) ?? throw new NotFoundException("Business not found.");
        return new(new(row.Id, row.Name, row.Slug, row.IsActive, row.TimeZoneId, row.Owner, row.Metrics), row.RowVersion);
    }

    public async Task<VersionedAdminBusiness> UpdateStatusAsync(VersionedAdminBusiness current, bool active, CancellationToken cancellationToken)
    {
        if (current.Business.IsActive == active) return current;
        // Protect the representation predicates through the update and response read.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var snapshot = current.Business;
        var affected = await db.Businesses.Where(b => b.Id == snapshot.Id && b.RowVersion == current.RowVersion &&
            b.Customers.Count() == snapshot.Metrics.TotalCustomers && b.Appointments.Count() == snapshot.Metrics.TotalAppointments &&
            db.Users.Any(u => u.Id == b.OwnerId &&
                (u.Email == null && snapshot.Owner.Email == null || u.Email != null && snapshot.Owner.Email != null &&
                 EF.Functions.Collate(u.Email, "Latin1_General_100_BIN2") == snapshot.Owner.Email &&
                 EF.Functions.DataLength(u.Email) == EF.Functions.DataLength(snapshot.Owner.Email))))
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.IsActive, active), cancellationToken);
        if (affected != 1) throw new BusinessChangedException();
        var saved = await GetAsync(snapshot.Id, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return saved;
    }

    public async Task<AdminBusinessDirectoryResponse> ListAsync(string? search, bool? active, int page, int pageSize, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var query = db.Businesses.AsNoTracking();
        if (!string.IsNullOrEmpty(search))
            query = query.Where(b => EF.Functions.Collate(b.Name, "Latin1_General_100_CI_AS").Contains(search) ||
                                     EF.Functions.Collate(b.Slug, "Latin1_General_100_CI_AS").Contains(search));
        if (active.HasValue) query = query.Where(b => b.IsActive == active.Value);
        var count = await query.CountAsync(cancellationToken);
        var offset = ((long)page - 1) * pageSize;
        var items = offset > int.MaxValue ? [] : await (from b in query
            join u in db.Users.AsNoTracking() on b.OwnerId equals u.Id
            orderby b.Name, b.Id
            select new AdminBusinessItem(b.Id, b.Name, b.Slug, b.IsActive, u.Email))
            .Skip((int)offset).Take(pageSize).ToArrayAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(items, count, page, pageSize);
    }
}
