namespace BookFlow.Application.Interfaces;

public interface ICustomerDirectory
{
    Task<CustomerDirectoryResponse> ListAsync(Guid businessId, int page, int pageSize, CancellationToken cancellationToken, string? search = null);
}

public sealed record CustomerDirectoryItem(Guid Id, string Name, string NormalizedPhone, bool IsPhoneValid, [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.Never)] string? Email);
public sealed record CustomerDirectoryResponse(CustomerDirectoryItem[] Items, int TotalCount, int Page, int PageSize);
