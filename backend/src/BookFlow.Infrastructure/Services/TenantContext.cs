using BookFlow.Application.Interfaces;

namespace BookFlow.Infrastructure.Services;

/// <summary>
/// Scoped implementation of <see cref="ITenantContext"/>.
/// Stores the resolved business and owner identifiers for the lifetime of a single request.
/// </summary>
public class TenantContext : ITenantContext
{
    private Guid? _businessId;
    private string? _ownerId;

    public Guid BusinessId =>
        _businessId ?? throw new InvalidOperationException("Tenant context has not been resolved for the current request.");

    public string OwnerId =>
        _ownerId ?? throw new InvalidOperationException("Tenant context has not been resolved for the current request.");

    public bool HasResolvedTenant => _businessId.HasValue && !string.IsNullOrWhiteSpace(_ownerId);

    public void SetTenant(Guid businessId, string ownerId)
    {
        if (businessId == Guid.Empty)
        {
            throw new ArgumentException("BusinessId cannot be empty.", nameof(businessId));
        }

        if (string.IsNullOrWhiteSpace(ownerId))
        {
            throw new ArgumentException("OwnerId cannot be null or whitespace.", nameof(ownerId));
        }

        if (HasResolvedTenant)
        {
            if (_businessId == businessId && _ownerId == ownerId)
            {
                return; // Idempotent same-assignment
            }

            throw new InvalidOperationException("Tenant context has already been resolved for the current request scope and cannot be altered.");
        }

        _businessId = businessId;
        _ownerId = ownerId;
    }
}

