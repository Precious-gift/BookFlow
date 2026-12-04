using System.Diagnostics;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using BookFlow.Api.Middleware;
using BookFlow.Application.Interfaces;
using BookFlow.Infrastructure.Persistence;
using BookFlow.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace BookFlow.Api.Security;

/// <summary>
/// Enforces claims-based tenant isolation across owner-facing controllers.
/// Strictly extracts BusinessId and OwnerId from the authenticated ClaimsPrincipal,
/// verifies the Business record exists in SQL Server (ADR-0004 §4),
/// and populates <see cref="ITenantContext"/> for downstream request execution.
/// Mechanically rejects client attempts to supply a businessId in query strings, route values, or payloads.
/// </summary>
public class TenantActionFilter : IAsyncActionFilter
{
    public const string BusinessIdClaimType = "businessId";
    private const string ForbiddenBusinessIdParam = "businessId";

    private readonly ITenantContext _tenantContext;
    private readonly BookFlowDbContext _dbContext;
    private readonly ILogger<TenantActionFilter> _logger;

    public TenantActionFilter(
        ITenantContext tenantContext,
        BookFlowDbContext dbContext,
        ILogger<TenantActionFilter> logger)
    {
        _tenantContext = tenantContext;
        _dbContext = dbContext;
        _logger = logger;
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var httpContext = context.HttpContext;

        // 1. Guard against client-supplied businessId in query strings
        if (httpContext.Request.Query.Keys.Any(k => string.Equals(k, ForbiddenBusinessIdParam, StringComparison.OrdinalIgnoreCase)))
        {
            _logger.LogWarning("Forbidden client-supplied businessId detected in query string for {Path}", httpContext.Request.Path);
            context.Result = CreateProblemResult(
                httpContext,
                StatusCodes.Status400BadRequest,
                "Bad Request",
                "Client-supplied businessId is prohibited.",
                "https://tools.ietf.org/html/rfc9110#section-15.5.1");
            return;
        }

        // 2. Guard against client-supplied businessId in route parameters
        if (context.RouteData.Values.Keys.Any(k => string.Equals(k, ForbiddenBusinessIdParam, StringComparison.OrdinalIgnoreCase)))
        {
            _logger.LogWarning("Forbidden client-supplied businessId detected in route parameters for {Path}", httpContext.Request.Path);
            context.Result = CreateProblemResult(
                httpContext,
                StatusCodes.Status400BadRequest,
                "Bad Request",
                "Client-supplied businessId is prohibited.",
                "https://tools.ietf.org/html/rfc9110#section-15.5.1");
            return;
        }

        // 3. Guard against client-supplied businessId in Form data (application/x-www-form-urlencoded or multipart/form-data)
        if (httpContext.Request.HasFormContentType)
        {
            try
            {
                var form = await httpContext.Request.ReadFormAsync(httpContext.RequestAborted);
                if (form.Keys.Any(k => string.Equals(k, ForbiddenBusinessIdParam, StringComparison.OrdinalIgnoreCase)) ||
                    form.Files.Any(f => string.Equals(f.Name, ForbiddenBusinessIdParam, StringComparison.OrdinalIgnoreCase)))
                {
                    _logger.LogWarning("Forbidden client-supplied businessId detected in form data for {Path}", httpContext.Request.Path);
                    context.Result = CreateProblemResult(
                        httpContext,
                        StatusCodes.Status400BadRequest,
                        "Bad Request",
                        "Client-supplied businessId is prohibited.",
                        "https://tools.ietf.org/html/rfc9110#section-15.5.1");
                    return;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Form parsing error during businessId inspection for {Path}", httpContext.Request.Path);
            }
        }

        // 4. Guard against client-supplied businessId in JSON request body (safely inspecting seekable streams within payload limit)
        if (httpContext.Request.Body != null &&
            !httpContext.Request.Body.CanSeek &&
            (httpContext.Request.ContentLength > 0 || httpContext.Request.Headers.ContainsKey("Transfer-Encoding")))
        {
            httpContext.Request.EnableBuffering();
        }

        var bodyLength = httpContext.Request.Body?.CanSeek == true
            ? httpContext.Request.Body.Length
            : httpContext.Request.ContentLength;

        if (httpContext.Request.Body != null &&
            httpContext.Request.Body.CanSeek &&
            bodyLength.HasValue &&
            bodyLength.Value > 0 &&
            bodyLength.Value <= RequestPayloadSizeLimitMiddleware.MaxPayloadSizeBytes &&
            httpContext.Request.HasJsonContentType())
        {
            var originalPosition = httpContext.Request.Body.Position;
            try
            {
                httpContext.Request.Body.Position = 0;
                using var jsonDoc = await JsonDocument.ParseAsync(httpContext.Request.Body, cancellationToken: httpContext.RequestAborted);
                if (ContainsBusinessIdProperty(jsonDoc.RootElement))
                {
                    _logger.LogWarning("Forbidden client-supplied businessId detected in JSON payload for {Path}", httpContext.Request.Path);
                    context.Result = CreateProblemResult(
                        httpContext,
                        StatusCodes.Status400BadRequest,
                        "Bad Request",
                        "Client-supplied businessId is prohibited.",
                        "https://tools.ietf.org/html/rfc9110#section-15.5.1");
                    return;
                }
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "JSON parsing error during businessId inspection for {Path}", httpContext.Request.Path);
                // Let downstream model binding handle malformed JSON syntax errors
            }
            finally
            {
                httpContext.Request.Body.Position = originalPosition;
            }
        }

        // 5. Guard against client-supplied businessId in bound action arguments (DTO properties and collections)
        foreach (var argument in context.ActionArguments.Values)
        {
            if (ArgumentContainsBusinessId(argument))
            {
                _logger.LogWarning("Forbidden client-supplied businessId detected in bound action argument for {Path}", httpContext.Request.Path);
                context.Result = CreateProblemResult(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    "Bad Request",
                    "Client-supplied businessId is prohibited.",
                    "https://tools.ietf.org/html/rfc9110#section-15.5.1");
                return;
            }
        }

        // 6. Authentication check
        var user = httpContext.User;
        if (user?.Identity?.IsAuthenticated != true)
        {
            _logger.LogWarning("Unauthenticated request rejected by TenantActionFilter for {Path}", httpContext.Request.Path);
            context.Result = CreateProblemResult(
                httpContext,
                StatusCodes.Status401Unauthorized,
                "Unauthorized",
                "Authentication is required to access this resource.",
                "https://tools.ietf.org/html/rfc9110#section-15.5.2");
            return;
        }

        // 6. Role check: Must be an Owner
        if (!user.IsInRole(AuthService.OwnerRole))
        {
            _logger.LogWarning("Non-owner user {UserId} rejected by TenantActionFilter for {Path}", user.FindFirstValue(ClaimTypes.NameIdentifier), httpContext.Request.Path);
            context.Result = CreateProblemResult(
                httpContext,
                StatusCodes.Status403Forbidden,
                "Forbidden",
                "User lacks the required Owner role.",
                "https://tools.ietf.org/html/rfc9110#section-15.5.4");
            return;
        }

        // 7. Extract claims: OwnerId and BusinessId
        var ownerId = user.FindFirstValue(ClaimTypes.NameIdentifier);
        var businessIdClaim = user.FindFirst(BusinessIdClaimType)?.Value;

        if (string.IsNullOrWhiteSpace(ownerId) ||
            string.IsNullOrWhiteSpace(businessIdClaim) ||
            !Guid.TryParse(businessIdClaim, out var businessId) ||
            businessId == Guid.Empty)
        {
            _logger.LogWarning("Tenant resolution failed: missing or invalid tenant claims for user {UserId}", ownerId);
            // ADR-0004 §4: Missing tenant context returns 404 Not Found
            context.Result = CreateProblemResult(
                httpContext,
                StatusCodes.Status404NotFound,
                "Not Found",
                "The business associated with this owner account was not found.",
                "https://tools.ietf.org/html/rfc9110#section-15.5.5");
            return;
        }

        // 8. Authoritative database verification: Verify Business exists and belongs to Owner
        var businessExists = await _dbContext.Businesses
            .AsNoTracking()
            .AnyAsync(b => b.Id == businessId && b.OwnerId == ownerId, httpContext.RequestAborted);

        if (!businessExists)
        {
            _logger.LogWarning("Tenant resolution failed: Business {BusinessId} not found in database for owner {OwnerId}", businessId, ownerId);
            // ADR-0004 §4: Orphaned principal returns 404 Not Found
            context.Result = CreateProblemResult(
                httpContext,
                StatusCodes.Status404NotFound,
                "Not Found",
                "The business associated with this owner account was not found.",
                "https://tools.ietf.org/html/rfc9110#section-15.5.5");
            return;
        }

        // 9. Populate ITenantContext
        _tenantContext.SetTenant(businessId, ownerId);

        await next();
    }

    private static ObjectResult CreateProblemResult(HttpContext context, int statusCode, string title, string detail, string type)
    {
        var traceId = Activity.Current?.Id ?? context.TraceIdentifier;
        var problem = new ProblemDetails
        {
            Type = type,
            Title = title,
            Status = statusCode,
            Detail = detail,
            Instance = context.Request.Path
        };
        problem.Extensions["traceId"] = traceId;

        var result = new ObjectResult(problem)
        {
            StatusCode = statusCode
        };
        result.ContentTypes.Add("application/problem+json");
        return result;
    }

    private static bool ContainsBusinessIdProperty(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    if (string.Equals(property.Name, ForbiddenBusinessIdParam, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    if (ContainsBusinessIdProperty(property.Value))
                    {
                        return true;
                    }
                }
                break;

            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    if (ContainsBusinessIdProperty(item))
                    {
                        return true;
                    }
                }
                break;
        }

        return false;
    }

    private static bool ArgumentContainsBusinessId(object? obj, HashSet<object>? visited = null)
    {
        if (obj == null) return false;

        var type = obj.GetType();
        if (type.IsPrimitive || type == typeof(string) || type.IsValueType)
        {
            return false;
        }

        visited ??= new HashSet<object>(ReferenceEqualityComparer.Instance);
        if (!visited.Add(obj)) return false;

        // If the object itself is an enumerable collection (e.g. List<T>, Array, IEnumerable), inspect each element
        if (obj is System.Collections.IEnumerable enumerable)
        {
            foreach (var item in enumerable)
            {
                if (ArgumentContainsBusinessId(item, visited))
                {
                    return true;
                }
            }
            return false;
        }

        var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance);
        foreach (var prop in properties)
        {
            if (string.Equals(prop.Name, ForbiddenBusinessIdParam, StringComparison.OrdinalIgnoreCase))
            {
                var val = prop.GetValue(obj);
                if (val != null)
                {
                    if (val is Guid g && g != Guid.Empty) return true;
                    if (val is string s && !string.IsNullOrWhiteSpace(s)) return true;
                }
            }

            if (prop.PropertyType.IsClass && prop.PropertyType != typeof(string))
            {
                var nestedVal = prop.GetValue(obj);
                if (ArgumentContainsBusinessId(nestedVal, visited))
                {
                    return true;
                }
            }
        }

        return false;
    }
}

