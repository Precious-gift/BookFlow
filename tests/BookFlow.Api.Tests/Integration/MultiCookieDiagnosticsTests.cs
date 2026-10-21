using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BookFlow.Api.Tests.Integration;

public class MultiCookieDiagnosticsTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public MultiCookieDiagnosticsTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
    }

    [Fact]
    public async Task GetMultiCookie_Returns200WithMultipleIndependentSetCookieHeaders()
    {
        // Act
        var response = await _client.GetAsync("/api/v1/diagnostics/multi-cookie");

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.True(response.Headers.Contains("Set-Cookie"), "Response must contain Set-Cookie headers");
        var setCookies = response.Headers.GetValues("Set-Cookie").ToList();

        // Must emit multiple distinct Set-Cookie headers
        Assert.True(setCookies.Count >= 2, $"Expected at least 2 Set-Cookie headers, received {setCookies.Count}");
        Assert.Equal(3, setCookies.Count);

        // 1. Verify Identity Application session cookie
        var authCookie = setCookies.FirstOrDefault(c => c.StartsWith(".AspNetCore.Identity.Application="));
        Assert.NotNull(authCookie);
        Assert.Contains("httponly", authCookie.ToLowerInvariant());
        Assert.Contains("samesite=lax", authCookie.ToLowerInvariant());

        // 2. Verify XSRF-TOKEN cookie (JavaScript readable, NOT HttpOnly)
        var xsrfCookie = setCookies.FirstOrDefault(c => c.StartsWith("XSRF-TOKEN="));
        Assert.NotNull(xsrfCookie);
        Assert.Contains("samesite=lax", xsrfCookie.ToLowerInvariant());
        Assert.DoesNotContain("httponly", xsrfCookie.ToLowerInvariant());

        // 3. Verify Antiforgery Token cookie (HttpOnly, with expiration)
        var antiforgeryCookie = setCookies.FirstOrDefault(c => c.StartsWith(".AspNetCore.Antiforgery.Token="));
        Assert.NotNull(antiforgeryCookie);
        Assert.Contains("httponly", antiforgeryCookie.ToLowerInvariant());
        Assert.Contains("expires=", antiforgeryCookie.ToLowerInvariant());
    }
}
