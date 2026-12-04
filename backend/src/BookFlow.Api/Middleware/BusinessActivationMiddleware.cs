using System.Diagnostics;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using BookFlow.Api.Controllers;
using BookFlow.Api.Security;
using BookFlow.Application.Interfaces;
using BookFlow.Infrastructure.Persistence;
using BookFlow.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.EntityFrameworkCore;

namespace BookFlow.Api.Middleware;

/// <summary>
/// Pipeline middleware providing pervasive activation enforcement across all HTTP endpoints.
/// Ensures that deactivated businesses are immediately blocked from executing mutating operations
/// at the API boundary, preventing bypass via alternative routes or request paths.
/// Implements ADR-0004 §2 and §3.
/// </summary>
public class BusinessActivationMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<BusinessActivationMiddleware> _logger;

    public BusinessActivationMiddleware(
        RequestDelegate next,
        ILogger<BusinessActivationMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(
        HttpContext context,
        BookFlowDbContext dbContext,
        ITenantContext tenantContext)
    {
        var method = context.Request.Method;

        // 1. Only mutating HTTP verbs are evaluated (POST, PUT, DELETE, PATCH). Safe/read-only requests proceed.
        if (!IsMutatingMethod(method))
        {
            await _next(context);
            return;
        }

        // 2. Already verified in the current scoped request
        if (context.Items.TryGetValue(BusinessActivationFilter.ActivationVerifiedItemKey, out var verified) && verified is true)
        {
            await _next(context);
            return;
        }

        // 3. Check for explicit exemptions via endpoint metadata or exact normalized exempt paths (ADR-0004 §1)
        if (IsExempt(context))
        {
            await _next(context);
            return;
        }

        var endpoint = context.GetEndpoint();

        // 4. Activation enforcement applies exclusively to Owner-scoped endpoints (OwnerControllerBase or Owner role metadata)
        if (!IsOwnerEndpoint(endpoint))
        {
            await _next(context);
            return;
        }

        var user = context.User;

        // 5. Platform administrators have platform-wide scope (ADR-0004 §6); they are exempt from owner activation checks
        if (user.IsInRole(AuthService.AdminRole))
        {
            await _next(context);
            return;
        }

        // 6. Must be an authenticated owner; unauthenticated or non-owner requests pass downstream to authorization
        if (user?.Identity?.IsAuthenticated != true || !user.IsInRole(AuthService.OwnerRole))
        {
            await _next(context);
            return;
        }

        // 7. Resolve BusinessId from ITenantContext or fallback to ClaimsPrincipal
        Guid businessId;
        if (tenantContext.HasResolvedTenant)
        {
            businessId = tenantContext.BusinessId;
        }
        else
        {
            var businessIdClaim = user.FindFirst(TenantActionFilter.BusinessIdClaimType)?.Value;
            if (string.IsNullOrWhiteSpace(businessIdClaim) ||
                !Guid.TryParse(businessIdClaim, out businessId) ||
                businessId == Guid.Empty)
            {
                _logger.LogWarning("Middleware activation check failed: missing or invalid businessId claim for user {UserId}",
                    user.FindFirstValue(ClaimTypes.NameIdentifier));

                // ADR-0004 §4: Missing tenant context returns 404 Not Found
                await WriteProblemDetailsResponseAsync(
                    context,
                    StatusCodes.Status404NotFound,
                    "Not Found",
                    "The business associated with this owner account was not found.",
                    "https://tools.ietf.org/html/rfc9110#section-15.5.5");
                return;
            }
        }

        // 8. Authoritative dynamic database query checking Business.IsActive directly from SQL Server (ADR-0004 §2)
        var businessState = await dbContext.Businesses
            .AsNoTracking()
            .Where(b => b.Id == businessId)
            .Select(b => new { b.IsActive })
            .FirstOrDefaultAsync(context.RequestAborted);

        if (businessState == null)
        {
            _logger.LogWarning("Middleware activation check failed: Business {BusinessId} not found in database for user {UserId}",
                businessId, user.FindFirstValue(ClaimTypes.NameIdentifier));

            // ADR-0004 §4: Orphaned principal returns 404 Not Found
            await WriteProblemDetailsResponseAsync(
                context,
                StatusCodes.Status404NotFound,
                "Not Found",
                "The business associated with this owner account was not found.",
                "https://tools.ietf.org/html/rfc9110#section-15.5.5");
            return;
        }

        // 9. Reject mutation if business is deactivated
        if (!businessState.IsActive)
        {
            _logger.LogWarning("Middleware mutating request {Method} {Path} rejected: Business {BusinessId} is deactivated",
                method, context.Request.Path, businessId);

            await WriteProblemDetailsResponseAsync(
                context,
                StatusCodes.Status403Forbidden,
                "Forbidden",
                BusinessActivationFilter.DeactivatedBusinessDetail,
                "https://tools.ietf.org/html/rfc9110#section-15.5.4");
            return;
        }

        // Mark as verified for this request pipeline
        context.Items[BusinessActivationFilter.ActivationVerifiedItemKey] = true;

        await _next(context);
    }

    private static bool IsMutatingMethod(string method)
    {
        return HttpMethods.IsPost(method) ||
               HttpMethods.IsPut(method) ||
               HttpMethods.IsDelete(method) ||
               HttpMethods.IsPatch(method);
    }

    private static bool IsExempt(HttpContext context)
    {
        var endpoint = context.GetEndpoint();

        // 1. Authoritative check: Endpoint metadata has AllowInactiveBusinessAttribute
        if (endpoint?.Metadata.GetMetadata<AllowInactiveBusinessAttribute>() != null)
        {
            return true;
        }

        // 2. Fallback check: Exact normalized path comparison (ADR-0004 §1)
        var path = context.Request.Path.Value;
        if (!string.IsNullOrEmpty(path))
        {
            var normalizedPath = path.TrimEnd('/');
            if (string.Equals(normalizedPath, "/api/v1/auth/logout", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalizedPath, "/api/v1/auth/change-password", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsOwnerEndpoint(Endpoint? endpoint)
    {
        if (endpoint == null)
        {
            return false;
        }

        // 1. Controller actions inheriting OwnerControllerBase
        var cad = endpoint.Metadata.GetMetadata<ControllerActionDescriptor>();
        if (cad != null && typeof(OwnerControllerBase).IsAssignableFrom(cad.ControllerTypeInfo))
        {
            return true;
        }

        // 2. Endpoints requiring the Owner role (including any Minimal API endpoints)
        var authorizeData = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
        if (authorizeData != null && authorizeData.Any(a =>
            a.Roles?.Split(',').Select(r => r.Trim()).Contains(AuthService.OwnerRole, StringComparer.OrdinalIgnoreCase) == true))
        {
            return true;
        }

        return false;
    }

    private static async Task WriteProblemDetailsResponseAsync(
        HttpContext context,
        int statusCode,
        string title,
        string detail,
        string type)
    {
        if (context.Response.HasStarted)
        {
            return;
        }

        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/problem+json";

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

        await JsonSerializer.SerializeAsync(
            context.Response.Body,
            problem,
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                DictionaryKeyPolicy = JsonNamingPolicy.CamelCase,
                DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
            },
            context.RequestAborted);
    }
}
