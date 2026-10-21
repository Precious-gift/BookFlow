namespace BookFlow.Api.Middleware;

/// <summary>
/// Configuration for trusted proxies and networks used by ForwardedHeadersMiddleware.
/// In accordance with ADR-0001, ADR-0003, and ADR-0006, arbitrary forwarded headers are never trusted.
/// Loopback proxies (127.0.0.1, ::1) are trusted by default for local reverse proxy (Next.js rewrites).
/// Additional trusted proxies and networks can be configured here or via environment variables.
/// </summary>
public class ForwardedHeadersConfig
{
    public const string SectionName = "ForwardedHeaders";

    public List<string> KnownProxies { get; set; } = new();

    public List<string> KnownNetworks { get; set; } = new();

    public int ForwardLimit { get; set; } = 1;
}
