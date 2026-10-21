using System.Diagnostics;
using BookFlow.Api.Logging;
using Microsoft.AspNetCore.WebUtilities;

namespace BookFlow.Api.Middleware;

public class SafeLoggingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<SafeLoggingMiddleware> _logger;

    public SafeLoggingMiddleware(RequestDelegate next, ILogger<SafeLoggingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var stopwatch = Stopwatch.StartNew();
        var traceId = Activity.Current?.Id ?? context.TraceIdentifier;
        var method = context.Request.Method;
        var path = context.Request.Path;
        var sanitizedQuery = SanitizeQueryString(context.Request.QueryString);

        _logger.LogInformation("HTTP {Method} {Path}{Query} started (TraceId: {TraceId})",
            method, path, sanitizedQuery, traceId);

        try
        {
            await _next(context);
        }
        finally
        {
            stopwatch.Stop();
            var statusCode = context.Response.StatusCode;

            _logger.LogInformation(
                "HTTP {Method} {Path} responded {StatusCode} in {ElapsedMilliseconds}ms (TraceId: {TraceId})",
                method, path, statusCode, stopwatch.ElapsedMilliseconds, traceId);
        }
    }

    public static string SanitizeQueryString(QueryString queryString)
    {
        if (!queryString.HasValue || string.IsNullOrEmpty(queryString.Value))
        {
            return string.Empty;
        }

        var parsed = QueryHelpers.ParseQuery(queryString.Value);
        var sanitizedPairs = parsed.Select(kvp =>
        {
            var key = kvp.Key;
            if (IsSensitiveKey(key))
            {
                return $"{key}={SensitiveDataRedactor.RedactedPlaceholder}";
            }

            var safeValue = SensitiveDataRedactor.Redact(kvp.Value.ToString());
            return $"{key}={safeValue}";
        });

        return "?" + string.Join("&", sanitizedPairs);
    }

    private static bool IsSensitiveKey(string key)
    {
        var lower = key.ToLowerInvariant();
        return lower.Contains("password") ||
               lower.Contains("secret") ||
               lower.Contains("token") ||
               lower.Contains("pwd") ||
               lower.Contains("key") ||
               lower.Contains("code");
    }
}
