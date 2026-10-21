using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BookFlow.Api.Tests.Integration;

public class ProductionEnvironmentRestrictionsTests
{
    [Fact]
    public async Task DevelopmentEnvironment_EnablesDiagnosticsAndSwagger()
    {
        using var devFactory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
            });

        var client = devFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        // 1. Diagnostic controller is active and responds with 400 on invalid payload
        var controllerResponse = await client.PostAsJsonAsync("/api/v1/diagnostics-controller/validate", new { });
        Assert.Equal(HttpStatusCode.BadRequest, controllerResponse.StatusCode);

        // 2. Diagnostic minimal endpoints are active
        var internalErrorResponse = await client.GetAsync("/api/v1/diagnostics/internal-error");
        Assert.Equal(HttpStatusCode.InternalServerError, internalErrorResponse.StatusCode);

        // 3. Swagger UI and JSON are active
        var swaggerJsonResponse = await client.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.OK, swaggerJsonResponse.StatusCode);

        var swaggerUiResponse = await client.GetAsync("/swagger/index.html");
        Assert.Equal(HttpStatusCode.OK, swaggerUiResponse.StatusCode);
    }

    [Fact]
    public async Task ProductionEnvironment_RestrictsDiagnosticsAndSwagger()
    {
        using var prodFactory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");
            });

        var client = prodFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        // 1. Diagnostics Controller MUST NOT be mapped in Production -> returns 404
        var controllerResponse = await client.PostAsJsonAsync("/api/v1/diagnostics-controller/validate", new { });
        Assert.Equal(HttpStatusCode.NotFound, controllerResponse.StatusCode);
        Assert.Equal("application/problem+json", controllerResponse.Content.Headers.ContentType?.MediaType);

        // 2. Minimal diagnostic endpoints MUST NOT be mapped in Production -> returns 404
        var internalErrorResponse = await client.GetAsync("/api/v1/diagnostics/internal-error");
        Assert.Equal(HttpStatusCode.NotFound, internalErrorResponse.StatusCode);
        Assert.Equal("application/problem+json", internalErrorResponse.Content.Headers.ContentType?.MediaType);

        var notFoundDiagResponse = await client.GetAsync("/api/v1/diagnostics/not-found");
        Assert.Equal(HttpStatusCode.NotFound, notFoundDiagResponse.StatusCode);

        var conflictDiagResponse = await client.GetAsync("/api/v1/diagnostics/conflict");
        Assert.Equal(HttpStatusCode.NotFound, conflictDiagResponse.StatusCode);

        var rateLimitDiagResponse = await client.PostAsync("/api/v1/diagnostics/rate-limit/login", null);
        Assert.Equal(HttpStatusCode.NotFound, rateLimitDiagResponse.StatusCode);

        var payloadDiagResponse = await client.PostAsync("/api/v1/diagnostics/echo-payload", null);
        Assert.Equal(HttpStatusCode.NotFound, payloadDiagResponse.StatusCode);

        // 3. Swagger UI and JSON MUST NOT be accessible in Production -> returns 404
        var swaggerJsonResponse = await client.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.NotFound, swaggerJsonResponse.StatusCode);

        var swaggerUiResponse = await client.GetAsync("/swagger/index.html");
        Assert.Equal(HttpStatusCode.NotFound, swaggerUiResponse.StatusCode);
    }

    [Fact]
    public async Task ProductionEnvironment_ReturnsProblemDetailsOnUnknownRoutes()
    {
        using var prodFactory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");
            });

        var client = prodFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var response = await client.GetAsync("/api/v1/unmapped-endpoint");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<ProblemDetails>(body, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        Assert.NotNull(problem);
        Assert.Equal(404, problem.Status);
        Assert.Equal("Not Found", problem.Title);
    }
}
