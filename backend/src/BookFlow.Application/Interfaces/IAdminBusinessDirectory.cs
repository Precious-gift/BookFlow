namespace BookFlow.Application.Interfaces;

public sealed record AdminBusinessItem(Guid Id, string Name, string Slug, bool IsActive,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.Never)] string? OwnerEmail);
public sealed record AdminBusinessDirectoryResponse(AdminBusinessItem[] Items, int TotalCount, int Page, int PageSize);
public sealed record AdminBusinessOwner(string Id, string? Email);
public sealed record AdminBusinessMetrics(int TotalCustomers, int TotalAppointments);
public sealed record AdminBusinessDetails(Guid Id, string Name, string Slug, bool IsActive, string TimeZoneId, AdminBusinessOwner Owner, AdminBusinessMetrics Metrics);
public sealed record VersionedAdminBusiness(AdminBusinessDetails Business, byte[] RowVersion);
public sealed record UpdateBusinessStatusRequest(bool? IsActive);
public interface IAdminBusinessDirectory
{
    Task<AdminBusinessDirectoryResponse> ListAsync(string? search, bool? active, int page, int pageSize, CancellationToken cancellationToken);
    Task<VersionedAdminBusiness> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<VersionedAdminBusiness> UpdateStatusAsync(VersionedAdminBusiness current, bool active, CancellationToken cancellationToken);
}
