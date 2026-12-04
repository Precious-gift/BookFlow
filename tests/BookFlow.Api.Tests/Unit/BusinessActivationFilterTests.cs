using System.Security.Claims;
using BookFlow.Api.Security;
using BookFlow.Domain.Entities;
using BookFlow.Infrastructure.Identity;
using BookFlow.Infrastructure.Persistence;
using BookFlow.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookFlow.Api.Tests.Unit;

public class BusinessActivationFilterTests : IAsyncLifetime
{
    private readonly string _dbName = $"BookFlow_ActivationFilterUnit_{Guid.NewGuid():N}";
    private string ConnectionString => $"Server=(localdb)\\mssqllocaldb;Database={_dbName};Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true";
    private BookFlowDbContext _dbContext = null!;

    public async Task InitializeAsync()
    {
        var options = new DbContextOptionsBuilder<BookFlowDbContext>()
            .UseSqlServer(ConnectionString)
            .Options;

        _dbContext = new BookFlowDbContext(options);
        await _dbContext.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        if (_dbContext != null)
        {
            await _dbContext.Database.EnsureDeletedAsync();
            await _dbContext.DisposeAsync();
        }
    }

    private static (ActionExecutingContext Context, TenantContext TenantContext) CreateTestContext(
        string httpMethod = "POST",
        string path = "/api/v1/test/tenant/resource",
        ClaimsPrincipal? principal = null,
        Endpoint? endpoint = null,
        ActionDescriptor? actionDescriptor = null)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Method = httpMethod;
        httpContext.Request.Path = path;

        if (principal != null)
        {
            httpContext.User = principal;
        }

        if (endpoint != null)
        {
            httpContext.SetEndpoint(endpoint);
        }

        var routeData = new RouteData();
        var actionContext = new ActionContext(httpContext, routeData, actionDescriptor ?? new ActionDescriptor());

        var executingContext = new ActionExecutingContext(
            actionContext,
            new List<IFilterMetadata>(),
            new Dictionary<string, object?>(),
            controller: new object());

        var tenantContext = new TenantContext();
        return (executingContext, tenantContext);
    }

    private async Task<(string OwnerId, Guid BusinessId)> SeedBusinessAsync(bool isActive)
    {
        var ownerId = Guid.NewGuid().ToString("N");
        var businessId = Guid.NewGuid();

        var user = new ApplicationUser
        {
            Id = ownerId,
            UserName = $"owner_{ownerId}@example.com",
            Email = $"owner_{ownerId}@example.com"
        };
        _dbContext.Users.Add(user);

        var business = new Business
        {
            Id = businessId,
            OwnerId = ownerId,
            Name = "Unit Test Activation Business",
            Slug = $"biz-{Guid.NewGuid():N}",
            IsActive = isActive,
            TimeZoneId = "UTC",
            CurrencyCode = "USD",
            CurrencySymbol = "$"
        };
        _dbContext.Businesses.Add(business);
        await _dbContext.SaveChangesAsync();

        return (ownerId, businessId);
    }

    private static ClaimsPrincipal CreateOwnerPrincipal(string ownerId, Guid businessId)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, ownerId),
            new Claim(ClaimTypes.Role, AuthService.OwnerRole),
            new Claim(TenantActionFilter.BusinessIdClaimType, businessId.ToString())
        };
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    [InlineData("OPTIONS")]
    [InlineData("TRACE")]
    public async Task SafeMethods_AllowRequestWithoutDbQuery(string safeMethod)
    {
        // Arrange
        var (context, tenantContext) = CreateTestContext(httpMethod: safeMethod);
        var filter = new BusinessActivationFilter(_dbContext, tenantContext, NullLogger<BusinessActivationFilter>.Instance);
        var nextCalled = false;

        // Act
        await filter.OnActionExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult<ActionExecutedContext>(null!);
        });

        // Assert: Safe methods always proceed without blocking
        Assert.True(nextCalled);
        Assert.Null(context.Result);
    }

    [Fact]
    public async Task AlreadyVerifiedInItems_AllowsRequestWithoutDbQuery()
    {
        // Arrange
        var (context, tenantContext) = CreateTestContext(httpMethod: "POST");
        context.HttpContext.Items[BusinessActivationFilter.ActivationVerifiedItemKey] = true;

        var filter = new BusinessActivationFilter(_dbContext, tenantContext, NullLogger<BusinessActivationFilter>.Instance);
        var nextCalled = false;

        // Act
        await filter.OnActionExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult<ActionExecutedContext>(null!);
        });

        // Assert
        Assert.True(nextCalled);
        Assert.Null(context.Result);
    }

    [Fact]
    public async Task EndpointWithAllowInactiveBusinessAttribute_AllowsMutatingRequest()
    {
        // Arrange
        var (ownerId, businessId) = await SeedBusinessAsync(isActive: false);
        var principal = CreateOwnerPrincipal(ownerId, businessId);

        var endpoint = new Endpoint(
            requestDelegate: null,
            metadata: new EndpointMetadataCollection(new AllowInactiveBusinessAttribute()),
            displayName: "TestExemptEndpoint");

        var (context, tenantContext) = CreateTestContext(
            httpMethod: "POST",
            path: "/api/v1/test/exempt-action",
            principal: principal,
            endpoint: endpoint);
        tenantContext.SetTenant(businessId, ownerId);

        var filter = new BusinessActivationFilter(_dbContext, tenantContext, NullLogger<BusinessActivationFilter>.Instance);
        var nextCalled = false;

        // Act
        await filter.OnActionExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult<ActionExecutedContext>(null!);
        });

        // Assert
        Assert.True(nextCalled);
        Assert.Null(context.Result);
    }

    [Fact]
    public async Task LogoutEndpoint_ExplicitlyExempt_AllowsMutatingRequestEvenIfBusinessDeactivated()
    {
        // Arrange: Inactive business per ADR-0004 §1
        var (ownerId, businessId) = await SeedBusinessAsync(isActive: false);
        var principal = CreateOwnerPrincipal(ownerId, businessId);

        var (context, tenantContext) = CreateTestContext(
            httpMethod: "POST",
            path: "/api/v1/auth/logout",
            principal: principal);
        tenantContext.SetTenant(businessId, ownerId);

        var filter = new BusinessActivationFilter(_dbContext, tenantContext, NullLogger<BusinessActivationFilter>.Instance);
        var nextCalled = false;

        // Act
        await filter.OnActionExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult<ActionExecutedContext>(null!);
        });

        // Assert
        Assert.True(nextCalled);
        Assert.Null(context.Result);
    }

    [Fact]
    public async Task ChangePasswordEndpoint_ExplicitlyExempt_AllowsMutatingRequestEvenIfBusinessDeactivated()
    {
        // Arrange: Inactive business per ADR-0004 §1
        var (ownerId, businessId) = await SeedBusinessAsync(isActive: false);
        var principal = CreateOwnerPrincipal(ownerId, businessId);

        var (context, tenantContext) = CreateTestContext(
            httpMethod: "POST",
            path: "/api/v1/auth/change-password",
            principal: principal);
        tenantContext.SetTenant(businessId, ownerId);

        var filter = new BusinessActivationFilter(_dbContext, tenantContext, NullLogger<BusinessActivationFilter>.Instance);
        var nextCalled = false;

        // Act
        await filter.OnActionExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult<ActionExecutedContext>(null!);
        });

        // Assert
        Assert.True(nextCalled);
        Assert.Null(context.Result);
    }

    [Fact]
    public async Task PlatformAdministrator_AllowsMutatingRequestEvenIfBusinessDeactivated()
    {
        // Arrange: ADR-0004 §6 - Admins have platform-wide scope
        var adminClaims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "admin-user-id"),
            new Claim(ClaimTypes.Role, AuthService.AdminRole)
        };
        var adminPrincipal = new ClaimsPrincipal(new ClaimsIdentity(adminClaims, "TestAuth"));

        var (context, tenantContext) = CreateTestContext(
            httpMethod: "POST",
            path: "/api/v1/admin/businesses/toggle-activation",
            principal: adminPrincipal);

        var filter = new BusinessActivationFilter(_dbContext, tenantContext, NullLogger<BusinessActivationFilter>.Instance);
        var nextCalled = false;

        // Act
        await filter.OnActionExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult<ActionExecutedContext>(null!);
        });

        // Assert
        Assert.True(nextCalled);
        Assert.Null(context.Result);
    }

    [Fact]
    public async Task UnauthenticatedUser_PassesDownstream()
    {
        // Arrange
        var (context, tenantContext) = CreateTestContext(httpMethod: "POST", principal: null);
        var filter = new BusinessActivationFilter(_dbContext, tenantContext, NullLogger<BusinessActivationFilter>.Instance);
        var nextCalled = false;

        // Act
        await filter.OnActionExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult<ActionExecutedContext>(null!);
        });

        // Assert
        Assert.True(nextCalled);
        Assert.Null(context.Result);
    }

    [Fact]
    public async Task MissingOrInvalidBusinessIdClaim_Returns404NotFound()
    {
        // Arrange: Owner with invalid businessId claim
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "owner-id"),
            new Claim(ClaimTypes.Role, AuthService.OwnerRole),
            new Claim(TenantActionFilter.BusinessIdClaimType, "invalid-guid")
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));

        var (context, tenantContext) = CreateTestContext(httpMethod: "POST", principal: principal);
        var filter = new BusinessActivationFilter(_dbContext, tenantContext, NullLogger<BusinessActivationFilter>.Instance);
        var nextCalled = false;

        // Act
        await filter.OnActionExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult<ActionExecutedContext>(null!);
        });

        // Assert: 404 Not Found (ADR-0004 §4)
        Assert.False(nextCalled);
        var notFound = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(StatusCodes.Status404NotFound, notFound.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(notFound.Value);
        Assert.Equal("The business associated with this owner account was not found.", problem.Detail);
    }

    [Fact]
    public async Task OrphanedBusiness_NotInDatabase_Returns404NotFound()
    {
        // Arrange: Business ID not present in DB
        var nonExistentBusinessId = Guid.NewGuid();
        var ownerId = Guid.NewGuid().ToString("N");
        var principal = CreateOwnerPrincipal(ownerId, nonExistentBusinessId);

        var (context, tenantContext) = CreateTestContext(httpMethod: "POST", principal: principal);
        tenantContext.SetTenant(nonExistentBusinessId, ownerId);

        var filter = new BusinessActivationFilter(_dbContext, tenantContext, NullLogger<BusinessActivationFilter>.Instance);
        var nextCalled = false;

        // Act
        await filter.OnActionExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult<ActionExecutedContext>(null!);
        });

        // Assert: 404 Not Found per ADR-0004 §4
        Assert.False(nextCalled);
        var notFound = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(StatusCodes.Status404NotFound, notFound.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(notFound.Value);
        Assert.Equal("The business associated with this owner account was not found.", problem.Detail);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    [InlineData("PATCH")]
    public async Task MutatingRequest_OnDeactivatedBusiness_Returns403ForbiddenWithProblemDetails(string method)
    {
        // Arrange: Seed deactivated business
        var (ownerId, businessId) = await SeedBusinessAsync(isActive: false);
        var principal = CreateOwnerPrincipal(ownerId, businessId);

        var (context, tenantContext) = CreateTestContext(
            httpMethod: method,
            path: $"/api/v1/test/tenant/resource/{Guid.NewGuid()}",
            principal: principal);
        tenantContext.SetTenant(businessId, ownerId);

        var filter = new BusinessActivationFilter(_dbContext, tenantContext, NullLogger<BusinessActivationFilter>.Instance);
        var nextCalled = false;

        // Act
        await filter.OnActionExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult<ActionExecutedContext>(null!);
        });

        // Assert: 403 Forbidden per T-16 Acceptance Criteria
        Assert.False(nextCalled);
        var forbidden = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);

        var problem = Assert.IsType<ProblemDetails>(forbidden.Value);
        Assert.Equal("Forbidden", problem.Title);
        Assert.Equal(403, problem.Status);
        Assert.Equal(BusinessActivationFilter.DeactivatedBusinessDetail, problem.Detail);
        Assert.Equal("https://tools.ietf.org/html/rfc9110#section-15.5.4", problem.Type);
    }

    [Fact]
    public async Task MutatingRequest_OnActiveBusiness_AllowsRequestAndSetsVerifiedItem()
    {
        // Arrange: Seed active business
        var (ownerId, businessId) = await SeedBusinessAsync(isActive: true);
        var principal = CreateOwnerPrincipal(ownerId, businessId);

        var (context, tenantContext) = CreateTestContext(
            httpMethod: "POST",
            path: "/api/v1/test/tenant/resource",
            principal: principal);
        tenantContext.SetTenant(businessId, ownerId);

        var filter = new BusinessActivationFilter(_dbContext, tenantContext, NullLogger<BusinessActivationFilter>.Instance);
        var nextCalled = false;

        // Act
        await filter.OnActionExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult<ActionExecutedContext>(null!);
        });

        // Assert: Allowed and marked as verified
        Assert.True(nextCalled);
        Assert.Null(context.Result);
        Assert.True(context.HttpContext.Items.TryGetValue(BusinessActivationFilter.ActivationVerifiedItemKey, out var val) && val is true);
    }
}

