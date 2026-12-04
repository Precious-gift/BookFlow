namespace BookFlow.Application.Interfaces;

/// <summary>
/// Represents the tenant context for the current scoped HTTP request.
/// Derives tenant identity strictly from authenticated claims and authoritative database state.
/// </summary>
public interface ITenantContext
{
    /// <summary>
    /// Gets the unique identifier of the resolved business tenant.
    /// Throws <see cref="System.InvalidOperationException"/> if accessed before the tenant is resolved.
    /// </summary>
    Guid BusinessId { get; }

    /// <summary>
    /// Gets the user identifier of the business owner.
    /// Throws <see cref="System.InvalidOperationException"/> if accessed before the tenant is resolved.
    /// </summary>
    string OwnerId { get; }

    /// <summary>
    /// Gets a value indicating whether a valid tenant has been resolved for the current request scope.
    /// </summary>
    bool HasResolvedTenant { get; }

    /// <summary>
    /// Sets the resolved tenant identity for the current request scope.
    /// Can only be called once per scoped request.
    /// </summary>
    /// <param name="businessId">The validated business identifier.</param>
    /// <param name="ownerId">The validated owner identifier.</param>
    void SetTenant(Guid businessId, string ownerId);
}

