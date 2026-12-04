using BookFlow.Api.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using Xunit;

namespace BookFlow.Api.Tests.Unit;

public class OriginValidationFilterTests
{
    private static AuthorizationFilterContext CreateContext(string method, string? origin = null, string? referer = null, bool ignoreAntiforgery = false)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Method = method;

        if (!string.IsNullOrEmpty(origin))
        {
            httpContext.Request.Headers["Origin"] = origin;
        }

        if (!string.IsNullOrEmpty(referer))
        {
            httpContext.Request.Headers["Referer"] = referer;
        }

        var actionDescriptor = new ActionDescriptor();
        if (ignoreAntiforgery)
        {
            actionDescriptor.EndpointMetadata = new List<object> { new IgnoreAntiforgeryTokenAttribute() };
        }

        var actionContext = new ActionContext(httpContext, new RouteData(), actionDescriptor);
        return new AuthorizationFilterContext(actionContext, new List<IFilterMetadata>());
    }

    [Fact]
    public async Task DevelopmentConfiguration_AllowsHttpsSwaggerOrigin()
    {
        // Arrange
        var options = Options.Create(new OriginValidationOptions
        {
            AllowedOrigins = new List<string>
            {
                "http://localhost:3000",
                "http://127.0.0.1:3000",
                "https://localhost:7293",
                "http://localhost:5079"
            }
        });
        var filter = new OriginValidationFilter(options);
        var context = CreateContext("POST", origin: "https://localhost:7293");

        // Act
        await filter.OnAuthorizationAsync(context);

        // Assert: context.Result is null when allowed
        Assert.Null(context.Result);
    }

    [Fact]
    public async Task DevelopmentConfiguration_AllowsHttpSwaggerOrigin()
    {
        // Arrange
        var options = Options.Create(new OriginValidationOptions
        {
            AllowedOrigins = new List<string>
            {
                "http://localhost:3000",
                "http://127.0.0.1:3000",
                "https://localhost:7293",
                "http://localhost:5079"
            }
        });
        var filter = new OriginValidationFilter(options);
        var context = CreateContext("POST", origin: "http://localhost:5079");

        // Act
        await filter.OnAuthorizationAsync(context);

        // Assert
        Assert.Null(context.Result);
    }

    [Fact]
    public async Task DevelopmentConfiguration_AllowsRefererFallbackWhenOriginAbsent()
    {
        // Arrange
        var options = Options.Create(new OriginValidationOptions
        {
            AllowedOrigins = new List<string>
            {
                "http://localhost:3000",
                "https://localhost:7293"
            }
        });
        var filter = new OriginValidationFilter(options);
        var context = CreateContext("POST", referer: "https://localhost:7293/swagger/index.html");

        // Act
        await filter.OnAuthorizationAsync(context);

        // Assert
        Assert.Null(context.Result);
    }

    [Fact]
    public async Task UntrustedOrigin_IsRejectedWith403Forbidden()
    {
        // Arrange
        var options = Options.Create(new OriginValidationOptions
        {
            AllowedOrigins = new List<string>
            {
                "http://localhost:3000",
                "https://localhost:7293"
            }
        });
        var filter = new OriginValidationFilter(options);
        var context = CreateContext("POST", origin: "https://evil-hacker.com");

        // Act
        await filter.OnAuthorizationAsync(context);

        // Assert
        Assert.NotNull(context.Result);
        var objectResult = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, objectResult.StatusCode);

        var problem = Assert.IsType<ProblemDetails>(objectResult.Value);
        Assert.Equal("Forbidden", problem.Title);
        Assert.Equal(403, problem.Status);
        Assert.Contains("https://evil-hacker.com", problem.Detail);
    }

    [Fact]
    public async Task ProductionConfiguration_RejectsSwaggerOrigins()
    {
        // Arrange: In production, only the frontend origin is permitted
        var options = Options.Create(new OriginValidationOptions
        {
            AllowedOrigins = new List<string>
            {
                "http://localhost:3000",
                "http://127.0.0.1:3000"
            }
        });
        var filter = new OriginValidationFilter(options);
        var context = CreateContext("POST", origin: "https://localhost:7293");

        // Act
        await filter.OnAuthorizationAsync(context);

        // Assert: Rejected because Swagger origins must not be permitted in production
        Assert.NotNull(context.Result);
        var objectResult = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, objectResult.StatusCode);

        var problem = Assert.IsType<ProblemDetails>(objectResult.Value);
        Assert.Contains("https://localhost:7293", problem.Detail);
    }

    [Fact]
    public async Task MissingOriginAndReferer_IsRejectedWith403Forbidden()
    {
        // Arrange
        var options = Options.Create(new OriginValidationOptions());
        var filter = new OriginValidationFilter(options);
        var context = CreateContext("POST");

        // Act
        await filter.OnAuthorizationAsync(context);

        // Assert
        Assert.NotNull(context.Result);
        var objectResult = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(StatusCodes.Status403Forbidden, objectResult.StatusCode);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    [InlineData("OPTIONS")]
    [InlineData("TRACE")]
    public async Task SafeMethods_BypassOriginValidation(string method)
    {
        // Arrange
        var options = Options.Create(new OriginValidationOptions());
        var filter = new OriginValidationFilter(options);
        var context = CreateContext(method, origin: "https://evil-hacker.com");

        // Act
        await filter.OnAuthorizationAsync(context);

        // Assert
        Assert.Null(context.Result);
    }

    [Fact]
    public async Task ActionWithIgnoreAntiforgery_BypassesOriginValidation()
    {
        // Arrange
        var options = Options.Create(new OriginValidationOptions());
        var filter = new OriginValidationFilter(options);
        var context = CreateContext("POST", origin: "https://evil-hacker.com", ignoreAntiforgery: true);

        // Act
        await filter.OnAuthorizationAsync(context);

        // Assert
        Assert.Null(context.Result);
    }
}
