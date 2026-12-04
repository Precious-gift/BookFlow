using BookFlow.Api.Security;
using BookFlow.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookFlow.Api.Controllers;

/// <summary>
/// Abstract base controller for all authenticated owner-facing API controllers.
/// Strictly enforces the Owner authorization role, applies <see cref="TenantActionFilter"/> (Order 1)
/// to resolve and scope the request to the authenticated tenant, and applies <see cref="BusinessActivationFilter"/> (Order 2)
/// to immediately block mutating operations on deactivated businesses (ADR-0004 §2).
/// </summary>
[ApiController]
[Authorize(Roles = AuthService.OwnerRole)]
[ServiceFilter(typeof(TenantActionFilter), Order = 1)]
[ServiceFilter(typeof(BusinessActivationFilter), Order = 2)]
public abstract class OwnerControllerBase : ControllerBase
{
}

