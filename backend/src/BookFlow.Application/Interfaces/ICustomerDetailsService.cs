using System.Text.Json.Serialization;

namespace BookFlow.Application.Interfaces;

public interface ICustomerDetailsService
{
    Task<CustomerDetails> GetAsync(Guid businessId, Guid id, CancellationToken cancellationToken);
    Task<CustomerDetails> UpdateAsync(Guid businessId, Guid id, UpdateCustomerRequest request, CancellationToken cancellationToken);
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateCustomerRequest(string? Name, string? Phone, string? Email, string? Notes, string? PhoneRegion = null);

public sealed record CustomerDetails(Guid Id, string Name, string NormalizedPhone, bool IsPhoneValid,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Email,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Notes,
    CustomerAppointmentHistory[] AppointmentHistory);

public sealed record CustomerAppointmentHistory(Guid Id, DateTime StartTimeUtc, string Status,
    string ServiceNameSnapshot, decimal ServicePriceSnapshot);
