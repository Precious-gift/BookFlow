using System.Diagnostics;
using System.Security.Claims;
using BookFlow.Application.Interfaces;
using BookFlow.Infrastructure.Persistence;
using BookFlow.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace BookFlow.Api.Security;

/// <summary>
/// Enforces dynamic database-driven business activation state verification on owner mutation requests.
/// Implements ADR-0004 §2 by querying SQL Server directly for <see cref="Domain.Entities.Business.IsActive"/>
/// on mutating HTTP verbs (POST, PUT, DELETE, PATCH) and returning HTTP 403 Forbidden if inactive.
/// 
/// Concurrency Limitation (ADR-0004 §3):
/// The BookFlow MVP accepts a microscopic concurrency race condition where an owner mutation that passes
/// its authoritative IsActive check immediately before an administrator deactivation transaction commits
/// may complete after deactivation. Absolute immediate serialization locking is avoided to preserve performance.
/// </summary>
public class BusinessActivationFilter : IAsyncActionFilter
{
    public const string ActivationVerifiedItemKey = "BusinessActivationVerified";
    public const string DeactivatedBusinessDetail = "Business is deactivated.";

    private readonly BookFlowDbContext _dbContext;
    private readonly ITenantContext _tenantContext;
    private readonly ILogger<BusinessActivationFilter> _logger;

    public BusinessActivationFilter(
        BookFlowDbContext dbContext,
        ITenantContext tenantContext,
        ILogger<BusinessActivationFilter> logger)
    {
        _dbContext = dbContext;
        _tenantContext = tenantContext;
        _logger = logger;
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var httpContext = context.HttpContext;
        var method = httpContext.Request.Method;

        // 1. Only mutating HTTP verbs are evaluated (POST, PUT, DELETE, PATCH). Safe/read-only requests proceed.
        if (!IsMutatingMethod(method))
        {
            await next();
            return;
        }

        // 2. Already verified in the current HTTP request pipeline (e.g. by BusinessActivationMiddleware)
        if (httpContext.Items.TryGetValue(ActivationVerifiedItemKey, out var verified) && verified is true)
        {
            await next();
            return;
        }

        // 3. Check for explicit exemptions via attribute or known exempt paths (ADR-0004 §1)
        if (IsExempt(context))
        {
            await next();
            return;
        }

        var user = httpContext.User;

        // 4. Platform administrators have platform-wide scope (ADR-0004 §6); they are exempt from owner activation checks
        if (user.IsInRole(AuthService.AdminRole))
        {
            await next();
            return;
        }

        // 5. Must be an authenticated owner; unauthenticated or non-owner requests pass to standard authorization
        if (user?.Identity?.IsAuthenticated != true || !user.IsInRole(AuthService.OwnerRole))
        {
            await next();
            return;
        }

        // 6. Resolve BusinessId from ITenantContext or fallback to ClaimsPrincipal
        Guid businessId;
        if (_tenantContext.HasResolvedTenant)
        {
            businessId = _tenantContext.BusinessId;
        }
        else
        {
            var businessIdClaim = user.FindFirst(TenantActionFilter.BusinessIdClaimType)?.Value;
            if (string.IsNullOrWhiteSpace(businessIdClaim) ||
                !Guid.TryParse(businessIdClaim, out businessId) ||
                businessId == Guid.Empty)
            {
                _logger.LogWarning("Activation check failed: missing or invalid businessId claim for user {UserId}",
                    user.FindFirstValue(ClaimTypes.NameIdentifier));

                // ADR-0004 §4: Missing tenant context returns 404 Not Found
                context.Result = CreateProblemResult(
                    httpContext,
                    StatusCodes.Status404NotFound,
                    "Not Found",
                    "The business associated with this owner account was not found.",
                    "https://tools.ietf.org/html/rfc9110#section-15.5.5");
                return;
            }
        }

        // 7. Authoritative dynamic database query checking Business.IsActive directly from SQL Server (ADR-0004 §2)
        var businessState = await _dbContext.Businesses
            .AsNoTracking()
            .Where(b => b.Id == businessId)
            .Select(b => new { b.IsActive })
            .FirstOrDefaultAsync(httpContext.RequestAborted);

        if (businessState == null)
        {
            _logger.LogWarning("Activation check failed: Business {BusinessId} not found in database for user {UserId}",
                businessId, user.FindFirstValue(ClaimTypes.NameIdentifier));

            // ADR-0004 §4: Orphaned principal returns 404 Not Found
            context.Result = CreateProblemResult(
                httpContext,
                StatusCodes.Status404NotFound,
                "Not Found",
                "The business associated with this owner account was not found.",
                "https://tools.ietf.org/html/rfc9110#section-15.5.5");
            return;
        }

        // 8. Reject mutation if business is deactivated
        if (!businessState.IsActive)
        {
            _logger.LogWarning("Mutating request {Method} {Path} rejected: Business {BusinessId} is deactivated",
                method, httpContext.Request.Path, businessId);

            context.Result = CreateProblemResult(
                httpContext,
                StatusCodes.Status403Forbidden,
                "Forbidden",
                DeactivatedBusinessDetail,
                "https://tools.ietf.org/html/rfc9110#section-15.5.4");
            return;
        }

        // Mark as verified for this request pipeline
        httpContext.Items[ActivationVerifiedItemKey] = true;

        await next();
    }

    private static bool IsMutatingMethod(string method)
    {
        return HttpMethods.IsPost(method) ||
               HttpMethods.IsPut(method) ||
               HttpMethods.IsDelete(method) ||
               HttpMethods.IsPatch(method);
    }

    private static bool IsExempt(ActionExecutingContext context)
    {
        // Check endpoint metadata for AllowInactiveBusinessAttribute
        var endpoint = context.HttpContext.GetEndpoint();
        if (endpoint?.Metadata.GetMetadata<AllowInactiveBusinessAttribute>() != null)
        {
            return true;
        }

        // Check action descriptor for controller/action level attributes
        if (context.ActionDescriptor is ControllerActionDescriptor cad)
        {
            if (cad.MethodInfo.GetCustomAttributes(typeof(AllowInactiveBusinessAttribute), true).Length > 0 ||
                cad.ControllerTypeInfo.GetCustomAttributes(typeof(AllowInactiveBusinessAttribute), true).Length > 0)
            {
                return true;
            }
        }

        // ADR-0004 §1: Fallback check: Exact normalized path comparison for logout and change-password
        var path = context.HttpContext.Request.Path.Value;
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
}

