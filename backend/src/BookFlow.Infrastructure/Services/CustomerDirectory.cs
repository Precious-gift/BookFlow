using System.Data;
using BookFlow.Application.Interfaces;
using BookFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BookFlow.Infrastructure.Services;

public sealed class CustomerDirectory(BookFlowDbContext db) : ICustomerDirectory
{
    public async Task<CustomerDirectoryResponse> ListAsync(Guid businessId, int page, int pageSize, CancellationToken cancellationToken, string? search = null)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var query = db.Customers.AsNoTracking().Where(c => c.BusinessId == businessId);
        search = search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            // Contains translates to SQL literal substring matching (including SQL wildcard characters).
            // Explicit collation makes the contract independent of the database default.
            var phoneLike = search.Any(c => c is >= '0' and <= '9') &&
                search.All(c => c is >= '0' and <= '9' or '+' or ' ' or '(' or ')' or '-' or '.');
            var digits = phoneLike ? new string(search.Where(c => c is >= '0' and <= '9').ToArray()) : null;
            query = query.Where(c =>
                EF.Functions.Collate(c.Name, "Latin1_General_100_CI_AS").Contains(search) ||
                (c.Email != null && EF.Functions.Collate(c.Email, "Latin1_General_100_CI_AS").Contains(search)) ||
                c.NormalizedPhone.Contains(search) ||
                (digits != null && c.NormalizedPhone.Replace("+", "").Replace(" ", "").Replace("(", "")
                    .Replace(")", "").Replace("-", "").Replace(".", "").Contains(digits)));
        }
        var count = await query.CountAsync(cancellationToken);
        var offset = ((long)page - 1) * pageSize;
        var items = offset > int.MaxValue ? [] : await query.OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Skip((int)offset).Take(pageSize)
            .Select(c => new CustomerDirectoryItem(c.Id, c.Name, c.NormalizedPhone, c.IsPhoneValid, c.Email))
            .ToArrayAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(items, count, page, pageSize);
    }
}
