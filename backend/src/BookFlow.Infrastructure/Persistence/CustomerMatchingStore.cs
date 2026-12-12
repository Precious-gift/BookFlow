using System.Data;
using BookFlow.Application.Interfaces;
using BookFlow.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace BookFlow.Infrastructure.Persistence;

public sealed class CustomerMatchingStore(BookFlowDbContext db) : ICustomerMatchingStore
{
    public Task<Customer?> FindForUpdateAsync(Guid businessId, string phone, bool isValid, CancellationToken cancellationToken)
    {
        var transaction = db.Database.CurrentTransaction ?? throw new InvalidOperationException("A caller-owned serializable transaction is required.");
        if (transaction.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
            throw new InvalidOperationException("A caller-owned serializable transaction is required.");
        return db.Customers.FromSqlInterpolated($"SELECT * FROM dbo.Customers WITH (UPDLOCK, HOLDLOCK) WHERE BusinessId = {businessId} AND NormalizedPhone = {phone} AND IsPhoneValid = {isValid}")
            .SingleOrDefaultAsync(cancellationToken);
    }

    public void Add(Customer customer) => db.Customers.Add(customer);
    public async Task SaveChangesAsync(CancellationToken cancellationToken) => await db.SaveChangesAsync(cancellationToken);
}
