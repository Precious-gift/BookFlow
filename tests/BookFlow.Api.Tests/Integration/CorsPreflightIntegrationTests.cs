using System.Net;
using BookFlow.Api.Tests.TestDoubles;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace BookFlow.Api.Tests.Integration;

public class CorsPreflightIntegrationTests : IClassFixture<BookFlowAuthTestFactory>
{
    private readonly BookFlowAuthTestFactory _factory;
    private static int _ipCounter = 1;

    public CorsPreflightIntegrationTests(BookFlowAuthTestFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateRawClient()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        var octet = Interlocked.Increment(ref _ipCounter) % 250 + 1;
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, $"192.168.20.{octet}");
        return client;
    }

    [Fact]
    public async Task RegistrationEndpoint_CorsPreflight_ReturnsSuccessAndRequiredHeaders()
    {
        // Arrange
        var client = CreateRawClient();
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/v1/auth/register");
        request.Headers.Add("Origin", "http://localhost:3000");
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "content-type, x-xsrf-token");

        // Act
        var response = await client.SendAsync(request);

        // Assert: HTTP 200 OK or 204 No Content per W3C CORS specification
        Assert.True(response.StatusCode == HttpStatusCode.OK || response.StatusCode == HttpStatusCode.NoContent,
            $"Expected 200 OK or 204 NoContent, but received {(int)response.StatusCode} {response.StatusCode}");

        // Assert: Access-Control-Allow-Origin matches allowed origin (never wildcard '*')
        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowOriginValues));
        var allowOrigin = allowOriginValues.FirstOrDefault();
        Assert.Equal("http://localhost:3000", allowOrigin);

        // Assert: Access-Control-Allow-Credentials is true
        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Credentials", out var allowCredValues));
        var allowCred = allowCredValues.FirstOrDefault();
        Assert.Equal("true", allowCred);

        // Assert: Access-Control-Allow-Methods includes POST
        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Methods", out var allowMethodValues));
        var allowMethods = string.Join(", ", allowMethodValues);
        Assert.Contains("POST", allowMethods, StringComparison.OrdinalIgnoreCase);

        // Assert: Access-Control-Allow-Headers includes requested headers
        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Headers", out var allowHeaderValues));
        var allowHeaders = string.Join(", ", allowHeaderValues);
        Assert.Contains("content-type", allowHeaders, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("x-xsrf-token", allowHeaders, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RegistrationEndpoint_CorsPreflight_RejectsUntrustedOrigin()
    {
        // Arrange
        var client = CreateRawClient();
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/v1/auth/register");
        request.Headers.Add("Origin", "https://evil-attacker.com");
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "content-type, x-xsrf-token");

        // Act
        var response = await client.SendAsync(request);

        // Assert: Untrusted origin MUST NOT receive Access-Control-Allow-Origin header
        if (response.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowOriginValues))
        {
            var allowOrigin = allowOriginValues.FirstOrDefault();
            Assert.NotEqual("https://evil-attacker.com", allowOrigin);
        }
    }

    [Fact]
    public async Task LoginEndpoint_CorsPreflight_ReturnsSuccessAndRequiredHeaders()
    {
        // Arrange
        var client = CreateRawClient();
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/v1/auth/login");
        request.Headers.Add("Origin", "http://localhost:3000");
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "content-type, x-xsrf-token");

        // Act
        var response = await client.SendAsync(request);

        // Assert
        Assert.True(response.StatusCode == HttpStatusCode.OK || response.StatusCode == HttpStatusCode.NoContent);
        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowOriginValues));
        Assert.Equal("http://localhost:3000", allowOriginValues.FirstOrDefault());
        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Credentials", out var allowCredValues));
        Assert.Equal("true", allowCredValues.FirstOrDefault());
    }

    [Fact]
    public async Task CsrfEndpoint_CorsPreflight_ReturnsSuccessAndRequiredHeaders()
    {
        // Arrange
        var client = CreateRawClient();
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/v1/auth/csrf");
        request.Headers.Add("Origin", "http://localhost:3000");
        request.Headers.Add("Access-Control-Request-Method", "GET");

        // Act
        var response = await client.SendAsync(request);

        // Assert
        Assert.True(response.StatusCode == HttpStatusCode.OK || response.StatusCode == HttpStatusCode.NoContent);
        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowOriginValues));
        Assert.Equal("http://localhost:3000", allowOriginValues.FirstOrDefault());
        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Credentials", out var allowCredValues));
        Assert.Equal("true", allowCredValues.FirstOrDefault());
    }

    [Fact]
    public async Task CsrfGetRequest_FromFrontendOrigin_IncludesCorsHeaders()
    {
        // Arrange
        var client = CreateRawClient();
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/csrf");
        request.Headers.Add("Origin", "http://localhost:3000");

        // Act
        var response = await client.SendAsync(request);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowOriginValues));
        Assert.Equal("http://localhost:3000", allowOriginValues.FirstOrDefault());
        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Credentials", out var allowCredValues));
        Assert.Equal("true", allowCredValues.FirstOrDefault());
    }
}

