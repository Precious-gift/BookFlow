using BookFlow.Domain.Entities;

namespace BookFlow.Application.Interfaces;

public interface ICustomerMatchingStore
{
    Task<Customer?> FindForUpdateAsync(Guid businessId, string phone, bool isValid, CancellationToken cancellationToken);
    void Add(Customer customer);
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
