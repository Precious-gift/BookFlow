using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BookFlow.Api.Tests.Integration;

public class GlobalExceptionHandlingTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public GlobalExceptionHandlingTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
    }

    [Fact]
    public async Task UnhandledException_Returns500ProblemDetails_WithGenericMessage()
    {
        // Act
        var response = await _client.GetAsync("/api/v1/diagnostics/internal-error");

        // Assert Status Code
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);

        // Assert Content-Type header is application/problem+json
        Assert.NotNull(response.Content.Headers.ContentType);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType.MediaType);

        // Read body
        var content = await response.Content.ReadAsStringAsync();
        Assert.NotEmpty(content);

        // Parse as ProblemDetails
        var problem = JsonSerializer.Deserialize<ProblemDetails>(content, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        Assert.NotNull(problem);
        Assert.Equal(500, problem.Status);
        Assert.Equal("An unexpected error occurred.", problem.Title);
        Assert.Equal("An unexpected error occurred while processing your request.", problem.Detail);
        Assert.Equal("https://tools.ietf.org/html/rfc9110#section-15.6.1", problem.Type);
        Assert.Equal("/api/v1/diagnostics/internal-error", problem.Instance);

        // Verify traceId extension exists
        Assert.True(problem.Extensions.ContainsKey("traceId"));
        Assert.NotNull(problem.Extensions["traceId"]);

        // CRITICAL SECURITY ASSERTIONS:
        // Must NEVER expose SQL exceptions, connection strings, passwords, or stack traces
        Assert.DoesNotContain("SQL", content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SuperSecretDbPassword123!", content);
        Assert.DoesNotContain("SqlConnection", content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("BookFlowDb", content);
        Assert.DoesNotContain("stack trace", content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("at Microsoft.Data.SqlClient", content);
        Assert.DoesNotContain("InvalidOperationException", content);
    }
}
