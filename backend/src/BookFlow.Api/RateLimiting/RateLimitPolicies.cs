namespace BookFlow.Api.RateLimiting;

/// <summary>
/// Authoritative rate-limiting policy names for BookFlow API.
/// </summary>
public static class RateLimitPolicies
{
    public const string Login = "login";
    public const string Registration = "registration";
    public const string BookingCreation = "booking-creation";
}
