namespace BookFlow.Api.RateLimiting;

/// <summary>
/// Configurable rate-limiting options adhering to ADR-0006.
/// Numeric limits are configurable, not hardcoded.
/// </summary>
public class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    /// <summary>
    /// Login policy: 5 requests per minute per IP by default.
    /// </summary>
    public RateLimitPolicyOptions Login { get; set; } = new()
    {
        PermitLimit = 5,
        WindowSeconds = 60,
        QueueLimit = 0
    };

    /// <summary>
    /// Registration policy: 5 requests per hour per IP by default.
    /// </summary>
    public RateLimitPolicyOptions Registration { get; set; } = new()
    {
        PermitLimit = 5,
        WindowSeconds = 3600,
        QueueLimit = 0
    };

    /// <summary>
    /// Public booking creation policy: 10 requests per minute per IP by default.
    /// </summary>
    public RateLimitPolicyOptions BookingCreation { get; set; } = new()
    {
        PermitLimit = 10,
        WindowSeconds = 60,
        QueueLimit = 0
    };
}

public class RateLimitPolicyOptions
{
    public int PermitLimit { get; set; }
    public int WindowSeconds { get; set; }
    public int QueueLimit { get; set; } = 0;
}
