using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace BookFlow.Api.Security;

/// <summary>
/// Enforces strict Scheme + Hostname + Effective Port matching against an explicit allowlist
/// for all unsafe HTTP methods (POST, PUT, DELETE, PATCH) per ADR-0003 §3.
/// Fails closed with 403 Forbidden if both Origin and Referer are absent or mismatched.
/// </summary>
public class OriginValidationFilter : IAsyncAuthorizationFilter, IOrderedFilter
{
    private readonly OriginValidationOptions _options;
    private readonly HashSet<string> _allowedOrigins;

    public int Order => int.MinValue;

    public OriginValidationFilter(IOptions<OriginValidationOptions> options)
    {
        _options = options.Value ?? new OriginValidationOptions();
        _allowedOrigins = new HashSet<string>(
            _options.AllowedOrigins ?? new List<string>(),
            StringComparer.OrdinalIgnoreCase);
    }

    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var httpContext = context.HttpContext;
        var method = httpContext.Request.Method;

        // Origin/Referer validation only applies to unsafe operations (ADR-0003 §3)
        if (!HttpMethods.IsPost(method) &&
            !HttpMethods.IsPut(method) &&
            !HttpMethods.IsDelete(method) &&
            !HttpMethods.IsPatch(method))
        {
            return Task.CompletedTask;
        }

        // Allow actions explicitly marked with IgnoreAntiforgeryToken (e.g., diagnostic controllers)
        if (context.ActionDescriptor.EndpointMetadata.Any(m => m is IgnoreAntiforgeryTokenAttribute))
        {
            return Task.CompletedTask;
        }

        string? candidateOrigin = null;

        // 1. Try extracting Origin header
        if (httpContext.Request.Headers.TryGetValue("Origin", out var originHeader) &&
            !string.IsNullOrWhiteSpace(originHeader))
        {
            if (Uri.TryCreate(originHeader.ToString(), UriKind.Absolute, out var originUri))
            {
                candidateOrigin = originUri.GetLeftPart(UriPartial.Authority);
            }
        }

        // 2. Fall back to Referer header if Origin is absent
        if (candidateOrigin == null &&
            httpContext.Request.Headers.TryGetValue("Referer", out var refererHeader) &&
            !string.IsNullOrWhiteSpace(refererHeader))
        {
            if (Uri.TryCreate(refererHeader.ToString(), UriKind.Absolute, out var refererUri))
            {
                candidateOrigin = refererUri.GetLeftPart(UriPartial.Authority);
            }
        }

        // 3. Strict verification against allowlist
        if (candidateOrigin != null && _allowedOrigins.Contains(candidateOrigin))
        {
            return Task.CompletedTask;
        }

        // 4. Fail closed with HTTP 403 Forbidden RFC 7807 Problem Details
        var traceId = Activity.Current?.Id ?? httpContext.TraceIdentifier;
        var problem = new ProblemDetails
        {
            Type = "https://tools.ietf.org/html/rfc9110#section-15.5.4",
            Title = "Forbidden",
            Status = StatusCodes.Status403Forbidden,
            Detail = candidateOrigin == null
                ? "Request origin and referer headers are missing."
                : $"Origin '{candidateOrigin}' is not permitted.",
            Instance = httpContext.Request.Path
        };
        problem.Extensions["traceId"] = traceId;

        var result = new ObjectResult(problem)
        {
            StatusCode = StatusCodes.Status403Forbidden
        };
        result.ContentTypes.Add("application/problem+json");

        context.Result = result;
        return Task.CompletedTask;
    }
}
