using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using BookFlow.Api.Controllers;
using BookFlow.Api.Middleware;
using BookFlow.Api.Security;
using BookFlow.Api.TestEndpoints;
using BookFlow.Domain.Entities;
using BookFlow.Infrastructure.Identity;
using BookFlow.Infrastructure.Persistence;
using BookFlow.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookFlow.Api.Tests.Unit;

public class BusinessActivationMiddlewareTests : IAsyncLifetime
{
    private readonly string _dbName = $"BookFlow_ActivationMiddlewareUnit_{Guid.NewGuid():N}";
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

    private static Endpoint CreateOwnerEndpoint(Type? controllerType = null)
    {
        var typeInfo = (controllerType ?? typeof(TenantTestController)).GetTypeInfo();
        return new Endpoint(
            null,
            new EndpointMetadataCollection(new ControllerActionDescriptor { ControllerTypeInfo = typeInfo }),
            "OwnerEndpoint");
    }

    private static Endpoint CreateMinimalApiOwnerEndpoint()
    {
        return new Endpoint(
            null,
            new EndpointMetadataCollection(new AuthorizeAttribute { Roles = AuthService.OwnerRole }),
            "MinimalApiOwnerEndpoint");
    }

    private static Endpoint CreatePublicEndpoint()
    {
        return new Endpoint(
            null,
            new EndpointMetadataCollection(),
            "PublicEndpoint");
    }

    private static (DefaultHttpContext Context, TenantContext TenantContext, MemoryStream ResponseBody) CreateTestContext(
        string httpMethod = "POST",
        string path = "/api/v1/test/tenant/resource",
        ClaimsPrincipal? principal = null,
        Endpoint? endpoint = null)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Method = httpMethod;
        httpContext.Request.Path = path;

        var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;

        if (principal != null)
        {
            httpContext.User = principal;
        }

        httpContext.SetEndpoint(endpoint ?? CreateOwnerEndpoint());

        var tenantContext = new TenantContext();
        return (httpContext, tenantContext, responseBody);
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
            Name = "Unit Test Middleware Business",
            Slug = $"biz-mw-{Guid.NewGuid():N}",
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

    private static async Task<ProblemDetails?> ReadProblemDetailsAsync(MemoryStream stream)
    {
        stream.Seek(0, SeekOrigin.Begin);
        return await JsonSerializer.DeserializeAsync<ProblemDetails>(stream, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    [InlineData("OPTIONS")]
    [InlineData("TRACE")]
    public async Task SafeMethods_AllowRequestWithoutDbQuery(string method)
    {
        var (context, tenantContext, _) = CreateTestContext(httpMethod: method);
        var nextCalled = false;
        var middleware = new BusinessActivationMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        }, NullLogger<BusinessActivationMiddleware>.Instance);

        await middleware.InvokeAsync(context, _dbContext, tenantContext);

        Assert.True(nextCalled);
    }

    [Fact]
    public async Task AlreadyVerified_AllowsRequestWithoutDbQuery()
    {
        var (context, tenantContext, _) = CreateTestContext(httpMethod: "POST");
        context.Items[BusinessActivationFilter.ActivationVerifiedItemKey] = true;

        var nextCalled = false;
        var middleware = new BusinessActivationMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        }, NullLogger<BusinessActivationMiddleware>.Instance);

        await middleware.InvokeAsync(context, _dbContext, tenantContext);

        Assert.True(nextCalled);
    }

    [Fact]
    public async Task EndpointWithAllowInactiveBusinessAttribute_AllowsMutatingRequest()
    {
        var (ownerId, businessId) = await SeedBusinessAsync(isActive: false);
        var principal = CreateOwnerPrincipal(ownerId, businessId);
        var endpoint = new Endpoint(null, new EndpointMetadataCollection(
            new ControllerActionDescriptor { ControllerTypeInfo = typeof(TenantTestController).GetTypeInfo() },
            new AllowInactiveBusinessAttribute()), "Exempt");

        var (context, tenantContext, _) = CreateTestContext(
            httpMethod: "POST",
            path: "/api/v1/test/custom-action",
            principal: principal,
            endpoint: endpoint);
        tenantContext.SetTenant(businessId, ownerId);

        var nextCalled = false;
        var middleware = new BusinessActivationMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        }, NullLogger<BusinessActivationMiddleware>.Instance);

        await middleware.InvokeAsync(context, _dbContext, tenantContext);

        Assert.True(nextCalled);
    }

    [Fact]
    public async Task LogoutEndpoint_ExplicitlyExempt_AllowsMutatingRequestEvenIfDeactivated()
    {
        var (ownerId, businessId) = await SeedBusinessAsync(isActive: false);
        var principal = CreateOwnerPrincipal(ownerId, businessId);

        var (context, tenantContext, _) = CreateTestContext(
            httpMethod: "POST",
            path: "/api/v1/auth/logout",
            principal: principal);
        tenantContext.SetTenant(businessId, ownerId);

        var nextCalled = false;
        var middleware = new BusinessActivationMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        }, NullLogger<BusinessActivationMiddleware>.Instance);

        await middleware.InvokeAsync(context, _dbContext, tenantContext);

        Assert.True(nextCalled);
    }

    [Fact]
    public async Task ChangePasswordEndpoint_ExplicitlyExempt_AllowsMutatingRequestEvenIfDeactivated()
    {
        var (ownerId, businessId) = await SeedBusinessAsync(isActive: false);
        var principal = CreateOwnerPrincipal(ownerId, businessId);

        var (context, tenantContext, _) = CreateTestContext(
            httpMethod: "POST",
            path: "/api/v1/auth/change-password",
            principal: principal);
        tenantContext.SetTenant(businessId, ownerId);

        var nextCalled = false;
        var middleware = new BusinessActivationMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        }, NullLogger<BusinessActivationMiddleware>.Instance);

        await middleware.InvokeAsync(context, _dbContext, tenantContext);

        Assert.True(nextCalled);
    }

    [Fact]
    public async Task LogoutEndpointWithTrailingSlash_IsExempt()
    {
        var (ownerId, businessId) = await SeedBusinessAsync(isActive: false);
        var principal = CreateOwnerPrincipal(ownerId, businessId);

        var (context, tenantContext, _) = CreateTestContext(
            httpMethod: "POST",
            path: "/api/v1/auth/logout/",
            principal: principal);
        tenantContext.SetTenant(businessId, ownerId);

        var nextCalled = false;
        var middleware = new BusinessActivationMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        }, NullLogger<BusinessActivationMiddleware>.Instance);

        await middleware.InvokeAsync(context, _dbContext, tenantContext);

        Assert.True(nextCalled);
    }

    [Fact]
    public async Task SiblingRoute_NotMatchingExactPath_IsNotExemptByPath()
    {
        var (ownerId, businessId) = await SeedBusinessAsync(isActive: false);
        var principal = CreateOwnerPrincipal(ownerId, businessId);

        var (context, tenantContext, responseBody) = CreateTestContext(
            httpMethod: "POST",
            path: "/api/v1/auth/logout-other",
            principal: principal);
        tenantContext.SetTenant(businessId, ownerId);

        var nextCalled = false;
        var middleware = new BusinessActivationMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        }, NullLogger<BusinessActivationMiddleware>.Instance);

        await middleware.InvokeAsync(context, _dbContext, tenantContext);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
    }

    [Fact]
    public async Task NonOwnerEndpoint_AllowsMutatingRequest_EvenIfCallerIsOwnerOfDeactivatedBusiness()
    {
        // Arrange: Authenticated owner of deactivated business calls a public endpoint (e.g. login/register/public booking)
        var (ownerId, businessId) = await SeedBusinessAsync(isActive: false);
        var principal = CreateOwnerPrincipal(ownerId, businessId);

        var publicEndpoint = CreatePublicEndpoint();

        var (context, tenantContext, _) = CreateTestContext(
            httpMethod: "POST",
            path: "/api/v1/public/bookings",
            principal: principal,
            endpoint: publicEndpoint);

        var nextCalled = false;
        var middleware = new BusinessActivationMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        }, NullLogger<BusinessActivationMiddleware>.Instance);

        // Act
        await middleware.InvokeAsync(context, _dbContext, tenantContext);

        // Assert: Public endpoint mutation is not blocked by caller's deactivated business
        Assert.True(nextCalled);
    }

    [Fact]
    public async Task AdminRole_AllowsMutatingRequestEvenIfDeactivated()
    {
        var adminClaims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "admin-user-id"),
            new Claim(ClaimTypes.Role, AuthService.AdminRole)
        };
        var adminPrincipal = new ClaimsPrincipal(new ClaimsIdentity(adminClaims, "TestAuth"));

        var (context, tenantContext, _) = CreateTestContext(
            httpMethod: "POST",
            path: "/api/v1/admin/toggle",
            principal: adminPrincipal);

        var nextCalled = false;
        var middleware = new BusinessActivationMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        }, NullLogger<BusinessActivationMiddleware>.Instance);

        await middleware.InvokeAsync(context, _dbContext, tenantContext);

        Assert.True(nextCalled);
    }

    [Fact]
    public async Task UnauthenticatedUser_PassesDownstream()
    {
        var (context, tenantContext, _) = CreateTestContext(httpMethod: "POST", principal: null);

        var nextCalled = false;
        var middleware = new BusinessActivationMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        }, NullLogger<BusinessActivationMiddleware>.Instance);

        await middleware.InvokeAsync(context, _dbContext, tenantContext);

        Assert.True(nextCalled);
    }

    [Fact]
    public async Task NonOwnerRole_PassesDownstream()
    {
        var customerClaims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "cust-id"),
            new Claim(ClaimTypes.Role, "Customer")
        };
        var customerPrincipal = new ClaimsPrincipal(new ClaimsIdentity(customerClaims, "TestAuth"));

        var (context, tenantContext, _) = CreateTestContext(
            httpMethod: "POST",
            principal: customerPrincipal);

        var nextCalled = false;
        var middleware = new BusinessActivationMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        }, NullLogger<BusinessActivationMiddleware>.Instance);

        await middleware.InvokeAsync(context, _dbContext, tenantContext);

        Assert.True(nextCalled);
    }

    [Fact]
    public async Task MissingOrInvalidBusinessIdClaim_Writes404ProblemDetails()
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "owner-id"),
            new Claim(ClaimTypes.Role, AuthService.OwnerRole),
            new Claim(TenantActionFilter.BusinessIdClaimType, "not-a-guid")
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));

        var (context, tenantContext, responseBody) = CreateTestContext(httpMethod: "POST", principal: principal);

        var nextCalled = false;
        var middleware = new BusinessActivationMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        }, NullLogger<BusinessActivationMiddleware>.Instance);

        await middleware.InvokeAsync(context, _dbContext, tenantContext);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);

        var problem = await ReadProblemDetailsAsync(responseBody);
        Assert.NotNull(problem);
        Assert.Equal("The business associated with this owner account was not found.", problem.Detail);
    }

    [Fact]
    public async Task OrphanedBusiness_NotInDatabase_Writes404ProblemDetails()
    {
        var nonExistentBusinessId = Guid.NewGuid();
        var ownerId = Guid.NewGuid().ToString("N");
        var principal = CreateOwnerPrincipal(ownerId, nonExistentBusinessId);

        var (context, tenantContext, responseBody) = CreateTestContext(httpMethod: "POST", principal: principal);
        tenantContext.SetTenant(nonExistentBusinessId, ownerId);

        var nextCalled = false;
        var middleware = new BusinessActivationMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        }, NullLogger<BusinessActivationMiddleware>.Instance);

        await middleware.InvokeAsync(context, _dbContext, tenantContext);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);

        var problem = await ReadProblemDetailsAsync(responseBody);
        Assert.NotNull(problem);
        Assert.Equal("The business associated with this owner account was not found.", problem.Detail);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    [InlineData("PATCH")]
    public async Task MutatingRequest_OnDeactivatedBusiness_Writes403ProblemDetails(string method)
    {
        var (ownerId, businessId) = await SeedBusinessAsync(isActive: false);
        var principal = CreateOwnerPrincipal(ownerId, businessId);

        var (context, tenantContext, responseBody) = CreateTestContext(
            httpMethod: method,
            path: $"/api/v1/test/tenant/resource/{Guid.NewGuid()}",
            principal: principal);
        tenantContext.SetTenant(businessId, ownerId);

        var nextCalled = false;
        var middleware = new BusinessActivationMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        }, NullLogger<BusinessActivationMiddleware>.Instance);

        await middleware.InvokeAsync(context, _dbContext, tenantContext);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);

        var problem = await ReadProblemDetailsAsync(responseBody);
        Assert.NotNull(problem);
        Assert.Equal("Forbidden", problem.Title);
        Assert.Equal(403, problem.Status);
        Assert.Equal(BusinessActivationFilter.DeactivatedBusinessDetail, problem.Detail);
        Assert.Equal("https://tools.ietf.org/html/rfc9110#section-15.5.4", problem.Type);
    }

    [Fact]
    public async Task MinimalApiOwnerEndpoint_OnDeactivatedBusiness_Writes403ProblemDetails()
    {
        var (ownerId, businessId) = await SeedBusinessAsync(isActive: false);
        var principal = CreateOwnerPrincipal(ownerId, businessId);

        var minimalApiEndpoint = CreateMinimalApiOwnerEndpoint();

        var (context, tenantContext, responseBody) = CreateTestContext(
            httpMethod: "POST",
            path: "/api/v1/minimal/owner-mutation",
            principal: principal,
            endpoint: minimalApiEndpoint);
        tenantContext.SetTenant(businessId, ownerId);

        var nextCalled = false;
        var middleware = new BusinessActivationMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        }, NullLogger<BusinessActivationMiddleware>.Instance);

        await middleware.InvokeAsync(context, _dbContext, tenantContext);

        Assert.False(nextCalled);
        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);

        var problem = await ReadProblemDetailsAsync(responseBody);
        Assert.NotNull(problem);
        Assert.Equal(BusinessActivationFilter.DeactivatedBusinessDetail, problem.Detail);
    }

    [Fact]
    public async Task MutatingRequest_OnActiveBusiness_CallsNext_AndSetsVerifiedItem()
    {
        var (ownerId, businessId) = await SeedBusinessAsync(isActive: true);
        var principal = CreateOwnerPrincipal(ownerId, businessId);

        var (context, tenantContext, _) = CreateTestContext(
            httpMethod: "POST",
            path: "/api/v1/test/tenant/resource",
            principal: principal);
        tenantContext.SetTenant(businessId, ownerId);

        var nextCalled = false;
        var middleware = new BusinessActivationMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        }, NullLogger<BusinessActivationMiddleware>.Instance);

        await middleware.InvokeAsync(context, _dbContext, tenantContext);

        Assert.True(nextCalled);
        Assert.True(context.Items.TryGetValue(BusinessActivationFilter.ActivationVerifiedItemKey, out var val) && val is true);
    }
}
