using System.Text.Json.Serialization;

namespace BookFlow.Application.Models.PublicBooking;

public sealed record PublicBusinessProfileResponse(
    string Name,
    string Slug,
    string TimeZoneId,
    string CurrencyCode,
    string CurrencySymbol,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? Bio,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] string? LogoUrl);
