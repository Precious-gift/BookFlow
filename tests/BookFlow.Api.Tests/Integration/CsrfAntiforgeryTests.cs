using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookFlow.Api.Tests.TestDoubles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BookFlow.Api.Tests.Integration;

public class CsrfAntiforgeryTests : IClassFixture<BookFlowAuthTestFactory>
{
    private readonly BookFlowAuthTestFactory _factory;

    public CsrfAntiforgeryTests(BookFlowAuthTestFactory factory)
    {
        _factory = factory;
    }

    private static int _ipCounter = 1;

    private HttpClient CreateRawClient()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        var octet = Interlocked.Increment(ref _ipCounter) % 250 + 1;
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, $"192.168.10.{octet}");
        return client;
    }

    private static (string? AntiforgeryCookie, string? XsrfToken) ExtractCookies(HttpResponseMessage response)
    {
        string? antiforgeryCookie = null;
        string? xsrfToken = null;

        if (response.Headers.TryGetValues("Set-Cookie", out var setCookies))
        {
            foreach (var cookieHeader in setCookies)
            {
                var parts = cookieHeader.Split(';');
                var nameValue = parts[0].Split('=', 2);
                if (nameValue.Length == 2)
                {
                    var name = nameValue[0].Trim();
                    var val = nameValue[1].Trim();

                    if (name.StartsWith(".AspNetCore.Antiforgery", StringComparison.OrdinalIgnoreCase))
                    {
                        antiforgeryCookie = $"{name}={val}";
                    }
                    else if (name.Equals("XSRF-TOKEN", StringComparison.OrdinalIgnoreCase))
                    {
                        xsrfToken = val;
                    }
                }
            }
        }

        return (antiforgeryCookie, xsrfToken);
    }

    [Fact]
    public async Task GetCsrf_Returns200_AndIssuesBothCookiesWithCorrectAttributes()
    {
        // Arrange
        var client = CreateRawClient();

        // Act
        var response = await client.GetAsync("/api/v1/auth/csrf");

        // Assert HTTP 200 OK
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.True(response.Headers.TryGetValues("Set-Cookie", out var setCookies));
        var cookiesList = setCookies.ToList();

        // 1. Framework-managed antiforgery cookie
        var afCookie = cookiesList.FirstOrDefault(c => c.StartsWith(".AspNetCore.Antiforgery", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(afCookie);
        Assert.Contains("httponly", afCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", afCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", afCookie, StringComparison.OrdinalIgnoreCase);

        // 2. JavaScript-readable XSRF-TOKEN cookie
        var xsrfCookie = cookiesList.FirstOrDefault(c => c.StartsWith("XSRF-TOKEN=", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(xsrfCookie);
        Assert.DoesNotContain("httponly", xsrfCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", xsrfCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", xsrfCookie, StringComparison.OrdinalIgnoreCase);

        // 3. Response body does not expose raw token secret
        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(xsrfCookie.Split(';')[0].Split('=')[1], json);
    }

    [Fact]
    public async Task UnsafeRequest_WithoutXsrfTokenHeader_IsRejectedWith400BadRequest()
    {
        // Arrange: bootstrap real CSRF cookie but omit request header
        var client = CreateRawClient();
        var csrfResponse = await client.GetAsync("/api/v1/auth/csrf");
        var (afCookie, _) = ExtractCookies(csrfResponse);
        Assert.NotNull(afCookie);

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new { email = "test@example.com", password = "Password123!" })
        };
        request.Headers.Add("Origin", "http://localhost:3000");
        request.Headers.Add("Cookie", afCookie);
        // Explicitly omitting X-XSRF-TOKEN header

        // Act
        var response = await client.SendAsync(request);

        // Assert 400 Bad Request
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull(response.Content.Headers.ContentType);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType.MediaType);

        var body = await response.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<ProblemDetails>(body, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
    }

    [Fact]
    public async Task UnsafeRequest_WithInvalidXsrfTokenHeader_IsRejectedWith400BadRequest()
    {
        // Arrange: bootstrap real CSRF cookie but provide tampered token header
        var client = CreateRawClient();
        var csrfResponse = await client.GetAsync("/api/v1/auth/csrf");
        var (afCookie, _) = ExtractCookies(csrfResponse);
        Assert.NotNull(afCookie);

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new { email = "test@example.com", password = "Password123!" })
        };
        request.Headers.Add("Origin", "http://localhost:3000");
        request.Headers.Add("Cookie", afCookie);
        request.Headers.Add("X-XSRF-TOKEN", "tampered_fake_antiforgery_token_value");

        // Act
        var response = await client.SendAsync(request);

        // Assert 400 Bad Request
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull(response.Content.Headers.ContentType);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType.MediaType);
    }

    [Fact]
    public async Task UnsafeRequest_WithMismatchedOrigin_IsRejectedWith403Forbidden()
    {
        // Arrange
        var client = CreateRawClient();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new { email = "test@example.com", password = "Password123!" })
        };
        request.Headers.Add("Origin", "http://evil-attacker.com");
        request.Headers.Add("X-XSRF-TOKEN", "some-token");

        // Act
        var response = await client.SendAsync(request);

        // Assert 403 Forbidden
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.NotNull(response.Content.Headers.ContentType);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType.MediaType);

        var body = await response.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<ProblemDetails>(body, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.NotNull(problem);
        Assert.Equal(403, problem.Status);
        Assert.Contains("not permitted", problem.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task UnsafeRequest_WithMissingOriginAndReferer_IsRejectedWith403Forbidden()
    {
        // Arrange: no Origin and no Referer headers
        var client = CreateRawClient();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new { email = "test@example.com", password = "Password123!" })
        };
        request.Headers.Add("X-XSRF-TOKEN", "some-token");

        // Act
        var response = await client.SendAsync(request);

        // Assert 403 Forbidden
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.NotNull(response.Content.Headers.ContentType);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType.MediaType);

        var body = await response.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<ProblemDetails>(body, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.NotNull(problem);
        Assert.Equal(403, problem.Status);
        Assert.Contains("missing", problem.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SafeRequest_Get_DoesNotRequireOriginOrCsrfToken()
    {
        // Arrange: GET request without Origin or CSRF token
        var client = CreateRawClient();

        // Act
        var response = await client.GetAsync("/api/v1/auth/csrf");

        // Assert OK
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task UnsafeRequest_WithValidOriginAndValidToken_PassesCsrfSecurityChecks()
    {
        // Arrange: obtain legitimate token and cookie
        var client = CreateRawClient();
        var csrfResponse = await client.GetAsync("/api/v1/auth/csrf");
        var (afCookie, xsrfToken) = ExtractCookies(csrfResponse);

        Assert.NotNull(afCookie);
        Assert.NotNull(xsrfToken);

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new { email = "nonexistent@example.com", password = "Password123!" })
        };
        request.Headers.Add("Origin", "http://localhost:3000");
        request.Headers.Add("Cookie", $"{afCookie}; XSRF-TOKEN={xsrfToken}");
        request.Headers.Add("X-XSRF-TOKEN", xsrfToken);

        // Act
        var response = await client.SendAsync(request);

        // Assert: Request passed Origin and Antiforgery checks!
        // It reaches AuthController.Login, which returns 401 Unauthorized because user does not exist.
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task UnsafeRequest_WithDevelopmentHttpsSwaggerOrigin_PassesOriginCheck()
    {
        // Arrange: obtain legitimate token and cookie
        var client = CreateRawClient();
        var csrfResponse = await client.GetAsync("/api/v1/auth/csrf");
        var (afCookie, xsrfToken) = ExtractCookies(csrfResponse);

        Assert.NotNull(afCookie);
        Assert.NotNull(xsrfToken);

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new { email = "nonexistent@example.com", password = "Password123!" })
        };
        request.Headers.Add("Origin", "https://localhost:7293");
        request.Headers.Add("Cookie", $"{afCookie}; XSRF-TOKEN={xsrfToken}");
        request.Headers.Add("X-XSRF-TOKEN", xsrfToken);

        // Act
        var response = await client.SendAsync(request);

        // Assert: Passes Origin check (not 403 Forbidden) and reaches AuthController (401 Unauthorized)
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task UnsafeRequest_WithDevelopmentHttpSwaggerOrigin_PassesOriginCheck()
    {
        // Arrange: obtain legitimate token and cookie
        var client = CreateRawClient();
        var csrfResponse = await client.GetAsync("/api/v1/auth/csrf");
        var (afCookie, xsrfToken) = ExtractCookies(csrfResponse);

        Assert.NotNull(afCookie);
        Assert.NotNull(xsrfToken);

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new { email = "nonexistent@example.com", password = "Password123!" })
        };
        request.Headers.Add("Origin", "http://localhost:5079");
        request.Headers.Add("Cookie", $"{afCookie}; XSRF-TOKEN={xsrfToken}");
        request.Headers.Add("X-XSRF-TOKEN", xsrfToken);

        // Act
        var response = await client.SendAsync(request);

        // Assert: Passes Origin check (not 403 Forbidden) and reaches AuthController (401 Unauthorized)
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
