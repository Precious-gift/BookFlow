namespace BookFlow.Application.Models.BusinessProfile;

public sealed class BusinessProfileResponse
{
    public string Name { get; init; } = string.Empty;
    public string Slug { get; init; } = string.Empty;
    public string TimeZoneId { get; init; } = string.Empty;
    public string CurrencyCode { get; init; } = string.Empty;
    public string CurrencySymbol { get; init; } = string.Empty;
    public string? Bio { get; init; }
    public string? LogoUrl { get; init; }
    public string? Category { get; init; }
    public string? Address { get; init; }
    public string? Phone { get; init; }
    public string? Email { get; init; }
}
