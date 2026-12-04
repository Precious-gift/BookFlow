using System.Security.Claims;
using System.Text;
using System.Text.Json;
using BookFlow.Api.Security;
using BookFlow.Domain.Entities;
using BookFlow.Infrastructure.Identity;
using BookFlow.Infrastructure.Persistence;
using BookFlow.Infrastructure.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BookFlow.Api.Tests.Unit;

public class TenantActionFilterTests : IAsyncLifetime
{
    private readonly string _dbName = $"BookFlow_TenantFilterUnit_{Guid.NewGuid():N}";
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

    private static (ActionExecutingContext Context, TenantContext TenantContext, bool NextCalled) CreateTestContext(
        ClaimsPrincipal? principal = null,
        Dictionary<string, string>? queryParams = null,
        Dictionary<string, object>? routeValues = null,
        string? jsonBody = null,
        Dictionary<string, object?>? actionArguments = null)
    {
        var httpContext = new DefaultHttpContext();

        if (principal != null)
        {
            httpContext.User = principal;
        }

        if (queryParams != null)
        {
            var queryString = new QueryString();
            foreach (var kv in queryParams)
            {
                queryString = queryString.Add(kv.Key, kv.Value);
            }
            httpContext.Request.QueryString = queryString;
        }

        var routeData = new RouteData();
        if (routeValues != null)
        {
            foreach (var kv in routeValues)
            {
                routeData.Values.Add(kv.Key, kv.Value);
            }
        }

        if (jsonBody != null)
        {
            var bytes = Encoding.UTF8.GetBytes(jsonBody);
            var memoryStream = new MemoryStream(bytes);
            httpContext.Request.Body = memoryStream;
            httpContext.Request.ContentType = "application/json";
            httpContext.Request.ContentLength = bytes.Length;
        }

        var actionContext = new ActionContext(httpContext, routeData, new ActionDescriptor());
        var actionArgs = actionArguments ?? new Dictionary<string, object?>();

        var executingContext = new ActionExecutingContext(
            actionContext,
            new List<IFilterMetadata>(),
            actionArgs,
            controller: new object());

        var tenantContext = new TenantContext();
        return (executingContext, tenantContext, false);
    }

    [Fact]
    public void TenantContext_UnresolvedAccess_ThrowsInvalidOperationException()
    {
        var context = new TenantContext();
        Assert.False(context.HasResolvedTenant);
        Assert.Throws<InvalidOperationException>(() => context.BusinessId);
        Assert.Throws<InvalidOperationException>(() => context.OwnerId);
    }

    [Fact]
    public void TenantContext_SetTenant_ValidatesInputsAndSetsValues()
    {
        var context = new TenantContext();
        var businessId = Guid.NewGuid();
        const string ownerId = "test-owner-123";

        context.SetTenant(businessId, ownerId);

        Assert.True(context.HasResolvedTenant);
        Assert.Equal(businessId, context.BusinessId);
        Assert.Equal(ownerId, context.OwnerId);

        // Idempotent re-assignment with identical values succeeds
        context.SetTenant(businessId, ownerId);

        // Attempting to overwrite with different tenant throws
        Assert.Throws<InvalidOperationException>(() => context.SetTenant(Guid.NewGuid(), "other-owner"));
    }

    [Fact]
    public void TenantContext_SetTenant_RejectsInvalidArguments()
    {
        var context = new TenantContext();
        Assert.Throws<ArgumentException>(() => context.SetTenant(Guid.Empty, "valid-owner"));
        Assert.Throws<ArgumentException>(() => context.SetTenant(Guid.NewGuid(), "   "));
    }

    [Fact]
    public async Task QueryString_WithBusinessId_Returns400BadRequest()
    {
        // Arrange
        var (context, tenantContext, _) = CreateTestContext(
            queryParams: new Dictionary<string, string> { ["businessId"] = Guid.NewGuid().ToString() });

        var filter = new TenantActionFilter(tenantContext, _dbContext, NullLogger<TenantActionFilter>.Instance);
        var nextCalled = false;

        // Act
        await filter.OnActionExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult<ActionExecutedContext>(null!);
        });

        // Assert: 400 Bad Request
        Assert.False(nextCalled);
        var badRequest = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badRequest.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(badRequest.Value);
        Assert.Equal("Client-supplied businessId is prohibited.", problem.Detail);
    }

    [Fact]
    public async Task RouteParameter_WithBusinessId_Returns400BadRequest()
    {
        // Arrange
        var (context, tenantContext, _) = CreateTestContext(
            routeValues: new Dictionary<string, object> { ["businessId"] = Guid.NewGuid().ToString() });

        var filter = new TenantActionFilter(tenantContext, _dbContext, NullLogger<TenantActionFilter>.Instance);
        var nextCalled = false;

        // Act
        await filter.OnActionExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult<ActionExecutedContext>(null!);
        });

        // Assert: 400 Bad Request
        Assert.False(nextCalled);
        var badRequest = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badRequest.StatusCode);
    }

    [Fact]
    public async Task JsonBody_WithTopLevelBusinessId_Returns400BadRequest()
    {
        // Arrange
        var json = JsonSerializer.Serialize(new { businessId = Guid.NewGuid().ToString(), name = "Malicious Payload" });
        var (context, tenantContext, _) = CreateTestContext(jsonBody: json);

        var filter = new TenantActionFilter(tenantContext, _dbContext, NullLogger<TenantActionFilter>.Instance);
        var nextCalled = false;

        // Act
        await filter.OnActionExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult<ActionExecutedContext>(null!);
        });

        // Assert: 400 Bad Request
        Assert.False(nextCalled);
        var badRequest = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badRequest.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(badRequest.Value);
        Assert.Equal("Client-supplied businessId is prohibited.", problem.Detail);
    }

    [Fact]
    public async Task JsonBody_WithNestedBusinessId_Returns400BadRequest()
    {
        // Arrange
        var json = JsonSerializer.Serialize(new
        {
            name = "Safe Name",
            details = new { businessId = Guid.NewGuid().ToString(), info = "nested attack" }
        });
        var (context, tenantContext, _) = CreateTestContext(jsonBody: json);

        var filter = new TenantActionFilter(tenantContext, _dbContext, NullLogger<TenantActionFilter>.Instance);
        var nextCalled = false;

        // Act
        await filter.OnActionExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult<ActionExecutedContext>(null!);
        });

        // Assert: 400 Bad Request
        Assert.False(nextCalled);
        var badRequest = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badRequest.StatusCode);
    }

    [Fact]
    public async Task FormData_WithBusinessId_Returns400BadRequest()
    {
        // Arrange
        var (context, tenantContext, _) = CreateTestContext();
        var formFields = new Dictionary<string, Microsoft.Extensions.Primitives.StringValues>
        {
            ["name"] = "Form Submission",
            ["businessId"] = Guid.NewGuid().ToString()
        };
        context.HttpContext.Request.ContentType = "application/x-www-form-urlencoded";
        context.HttpContext.Request.Form = new FormCollection(formFields);

        var filter = new TenantActionFilter(tenantContext, _dbContext, NullLogger<TenantActionFilter>.Instance);
        var nextCalled = false;

        // Act
        await filter.OnActionExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult<ActionExecutedContext>(null!);
        });

        // Assert: 400 Bad Request
        Assert.False(nextCalled);
        var badRequest = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badRequest.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(badRequest.Value);
        Assert.Equal("Client-supplied businessId is prohibited.", problem.Detail);
    }

    [Fact]
    public async Task DeleteRequest_WithJsonBodyBusinessId_Returns400BadRequest()
    {
        // Arrange
        var json = JsonSerializer.Serialize(new { name = "Delete Item", businessId = Guid.NewGuid().ToString() });
        var (context, tenantContext, _) = CreateTestContext(jsonBody: json);
        context.HttpContext.Request.Method = "DELETE";

        var filter = new TenantActionFilter(tenantContext, _dbContext, NullLogger<TenantActionFilter>.Instance);
        var nextCalled = false;

        // Act
        await filter.OnActionExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult<ActionExecutedContext>(null!);
        });

        // Assert: 400 Bad Request
        Assert.False(nextCalled);
        var badRequest = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badRequest.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(badRequest.Value);
        Assert.Equal("Client-supplied businessId is prohibited.", problem.Detail);
    }

    [Fact]
    public async Task ActionArguments_WithCollectionContainingBusinessId_Returns400BadRequest()
    {
        // Arrange
        var items = new List<object>
        {
            new { Name = "Valid Item" },
            new { Name = "Attack Item", BusinessId = Guid.NewGuid() }
        };

        var actionArgs = new Dictionary<string, object?>
        {
            ["items"] = items
        };

        var (context, tenantContext, _) = CreateTestContext(actionArguments: actionArgs);

        var filter = new TenantActionFilter(tenantContext, _dbContext, NullLogger<TenantActionFilter>.Instance);
        var nextCalled = false;

        // Act
        await filter.OnActionExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult<ActionExecutedContext>(null!);
        });

        // Assert: 400 Bad Request
        Assert.False(nextCalled);
        var badRequest = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(StatusCodes.Status400BadRequest, badRequest.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(badRequest.Value);
        Assert.Equal("Client-supplied businessId is prohibited.", problem.Detail);
    }

    [Fact]
    public async Task UnauthenticatedUser_Returns401Unauthorized()
    {
        // Arrange
        var (context, tenantContext, _) = CreateTestContext(principal: new ClaimsPrincipal(new ClaimsIdentity()));

        var filter = new TenantActionFilter(tenantContext, _dbContext, NullLogger<TenantActionFilter>.Instance);
        var nextCalled = false;

        // Act
        await filter.OnActionExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult<ActionExecutedContext>(null!);
        });

        // Assert: 401 Unauthorized
        Assert.False(nextCalled);
        var unauthorized = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(StatusCodes.Status401Unauthorized, unauthorized.StatusCode);
    }

    [Fact]
    public async Task NonOwnerRole_AdminUser_Returns403Forbidden()
    {
        // Arrange
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "admin-user-id"),
            new Claim(ClaimTypes.Role, AuthService.AdminRole)
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
        var (context, tenantContext, _) = CreateTestContext(principal: principal);

        var filter = new TenantActionFilter(tenantContext, _dbContext, NullLogger<TenantActionFilter>.Instance);
        var nextCalled = false;

        // Act
        await filter.OnActionExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult<ActionExecutedContext>(null!);
        });

        // Assert: 403 Forbidden
        Assert.False(nextCalled);
        var forbidden = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task MissingBusinessIdClaim_Returns404NotFound()
    {
        // Arrange: Owner role without businessId claim
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "owner-user-id"),
            new Claim(ClaimTypes.Role, AuthService.OwnerRole)
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
        var (context, tenantContext, _) = CreateTestContext(principal: principal);

        var filter = new TenantActionFilter(tenantContext, _dbContext, NullLogger<TenantActionFilter>.Instance);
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
    }

    [Fact]
    public async Task MalformedBusinessIdClaim_Returns404NotFound()
    {
        // Arrange: Invalid GUID
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, "owner-user-id"),
            new Claim(ClaimTypes.Role, AuthService.OwnerRole),
            new Claim("businessId", "not-a-valid-guid")
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
        var (context, tenantContext, _) = CreateTestContext(principal: principal);

        var filter = new TenantActionFilter(tenantContext, _dbContext, NullLogger<TenantActionFilter>.Instance);
        var nextCalled = false;

        // Act
        await filter.OnActionExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult<ActionExecutedContext>(null!);
        });

        // Assert: 404 Not Found
        Assert.False(nextCalled);
        var notFound = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(StatusCodes.Status404NotFound, notFound.StatusCode);
    }

    [Fact]
    public async Task OrphanedPrincipal_BusinessNotInDatabase_Returns404NotFound()
    {
        // Arrange: Valid claims, but business does not exist in DB
        var ownerId = Guid.NewGuid().ToString("N");
        var businessId = Guid.NewGuid();

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, ownerId),
            new Claim(ClaimTypes.Role, AuthService.OwnerRole),
            new Claim("businessId", businessId.ToString())
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
        var (context, tenantContext, _) = CreateTestContext(principal: principal);

        var filter = new TenantActionFilter(tenantContext, _dbContext, NullLogger<TenantActionFilter>.Instance);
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
    }

    [Fact]
    public async Task ValidOwnerWithMatchingDatabaseBusiness_SetsTenantContext_AndCallsNext()
    {
        // Arrange: Create owner user and business in database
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
            Name = "Unit Test Business",
            Slug = $"unit-test-biz-{Guid.NewGuid():N}",
            IsActive = true,
            TimeZoneId = "UTC",
            CurrencyCode = "USD",
            CurrencySymbol = "$"
        };
        _dbContext.Businesses.Add(business);
        await _dbContext.SaveChangesAsync();

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, ownerId),
            new Claim(ClaimTypes.Role, AuthService.OwnerRole),
            new Claim("businessId", businessId.ToString())
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
        var (context, tenantContext, _) = CreateTestContext(principal: principal);

        var filter = new TenantActionFilter(tenantContext, _dbContext, NullLogger<TenantActionFilter>.Instance);
        var nextCalled = false;

        // Act
        await filter.OnActionExecutionAsync(context, () =>
        {
            nextCalled = true;
            return Task.FromResult<ActionExecutedContext>(null!);
        });

        // Assert: Filter allowed request through and set ITenantContext
        Assert.True(nextCalled);
        Assert.Null(context.Result);
        Assert.True(tenantContext.HasResolvedTenant);
        Assert.Equal(businessId, tenantContext.BusinessId);
        Assert.Equal(ownerId, tenantContext.OwnerId);
    }
}

