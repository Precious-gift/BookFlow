using System.Net;
using System.Text.Json;
using BookFlow.Api.Tests.TestDoubles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace BookFlow.Api.Tests.Integration;

public class RateLimitingTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public RateLimitingTests(WebApplicationFactory<Program> factory)
    {
        _factory = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<IStartupFilter, TestClientIpStartupFilter>();
            });
        });
    }

    [Fact]
    public async Task SixthConsecutiveRequest_ToRateLimitedEndpoint_Returns429TooManyRequests()
    {
        // Arrange: use distinct client IP to avoid state interference
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, "192.168.1.100");

        // Act: send 5 permitted requests
        for (var i = 1; i <= 5; i++)
        {
            var response = await client.PostAsync("/api/v1/diagnostics/rate-limit/login", null);
            Assert.True(
                response.IsSuccessStatusCode,
                $"Request {i} failed unexpectedly with status {response.StatusCode}");
        }

        // Act: 6th request exceeds limit of 5 req/min
        var rateLimitedResponse = await client.PostAsync("/api/v1/diagnostics/rate-limit/login", null);

        // Assert Status Code
        Assert.Equal(HttpStatusCode.TooManyRequests, rateLimitedResponse.StatusCode);

        // Assert Content-Type
        Assert.NotNull(rateLimitedResponse.Content.Headers.ContentType);
        Assert.Equal("application/problem+json", rateLimitedResponse.Content.Headers.ContentType.MediaType);

        // Assert RFC 7807 ProblemDetails body
        var content = await rateLimitedResponse.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<ProblemDetails>(content, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        Assert.NotNull(problem);
        Assert.Equal(429, problem.Status);
        Assert.Equal("Too Many Requests", problem.Title);
        Assert.Equal("Too many requests. Please try again later.", problem.Detail);
        Assert.Equal("https://tools.ietf.org/html/rfc9110#section-15.5.30", problem.Type);
        Assert.Equal("/api/v1/diagnostics/rate-limit/login", problem.Instance);
        Assert.True(problem.Extensions.ContainsKey("traceId"));
        Assert.NotNull(rateLimitedResponse.Headers.RetryAfter);
    }

    [Fact]
    public async Task RegistrationPolicy_PermitsFiveRequests_AndBlocksSixth()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, "192.168.1.101");

        for (var i = 1; i <= 5; i++)
        {
            var ok = await client.PostAsync("/api/v1/diagnostics/rate-limit/registration", null);
            Assert.True(ok.IsSuccessStatusCode, $"Registration request {i} was rejected unexpectedly.");
        }

        var blocked = await client.PostAsync("/api/v1/diagnostics/rate-limit/registration", null);
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
    }

    [Fact]
    public async Task BookingCreationPolicy_PermitsTenRequests_AndBlocksEleventh()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        client.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, "192.168.1.102");

        for (var i = 1; i <= 10; i++)
        {
            var ok = await client.PostAsync("/api/v1/diagnostics/rate-limit/booking", null);
            Assert.True(ok.IsSuccessStatusCode, $"Booking request {i} was rejected unexpectedly.");
        }

        var blocked = await client.PostAsync("/api/v1/diagnostics/rate-limit/booking", null);
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
    }

    [Fact]
    public async Task SeparateClientIps_AreHandledIndependently()
    {
        var clientA = _factory.CreateClient();
        clientA.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, "10.0.0.10");

        var clientB = _factory.CreateClient();
        clientB.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, "10.0.0.20");

        // Exhaust quota for client A (5 requests)
        for (var i = 1; i <= 5; i++)
        {
            var resA = await clientA.PostAsync("/api/v1/diagnostics/rate-limit/login", null);
            Assert.True(resA.IsSuccessStatusCode);
        }

        // Client A's 6th request is throttled
        var throttledA = await clientA.PostAsync("/api/v1/diagnostics/rate-limit/login", null);
        Assert.Equal(HttpStatusCode.TooManyRequests, throttledA.StatusCode);

        // Client B is on a separate IP and must NOT be throttled
        var resB = await clientB.PostAsync("/api/v1/diagnostics/rate-limit/login", null);
        Assert.Equal(HttpStatusCode.OK, resB.StatusCode);
    }

    [Fact]
    public async Task ForwardedHeaders_CannotBeSpoofedByUntrustedClients()
    {
        var untrustedClient = _factory.CreateClient();
        // Socket connection is from an untrusted remote IP (not loopback 127.0.0.1)
        untrustedClient.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, "198.51.100.55");

        // Send 5 requests pretending to be IP 203.0.113.1
        for (var i = 1; i <= 5; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/diagnostics/rate-limit/login");
            req.Headers.Add("X-Forwarded-For", "203.0.113.1");
            var res = await untrustedClient.SendAsync(req);
            Assert.True(res.IsSuccessStatusCode);
        }

        // On the 6th request, attacker tries to spoof a different client IP to evade rate limit
        using var spoofedReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/diagnostics/rate-limit/login");
        spoofedReq.Headers.Add("X-Forwarded-For", "203.0.113.99");
        var spoofedRes = await untrustedClient.SendAsync(spoofedReq);

        // ForwardedHeadersMiddleware must refuse to trust X-Forwarded-For from 198.51.100.55,
        // so the request is throttled under the real socket IP 198.51.100.55!
        Assert.Equal(HttpStatusCode.TooManyRequests, spoofedRes.StatusCode);
    }

    [Fact]
    public async Task TrustedProxy_CorrectlyExtractsClientIp()
    {
        var trustedProxyClient = _factory.CreateClient();
        // Socket connection is from trusted loopback proxy 127.0.0.1
        trustedProxyClient.DefaultRequestHeaders.Add(TestClientIpStartupFilter.RemoteIpHeader, "127.0.0.1");

        // Forwarded client X: 5 requests
        for (var i = 1; i <= 5; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/diagnostics/rate-limit/login");
            req.Headers.Add("X-Forwarded-For", "203.0.113.77");
            var res = await trustedProxyClient.SendAsync(req);
            Assert.True(res.IsSuccessStatusCode);
        }

        // Forwarded client X: 6th request throttled
        using (var reqX6 = new HttpRequestMessage(HttpMethod.Post, "/api/v1/diagnostics/rate-limit/login"))
        {
            reqX6.Headers.Add("X-Forwarded-For", "203.0.113.77");
            var throttledX = await trustedProxyClient.SendAsync(reqX6);
            Assert.Equal(HttpStatusCode.TooManyRequests, throttledX.StatusCode);
        }

        // Forwarded client Y through the same trusted proxy is NOT throttled
        using (var reqY = new HttpRequestMessage(HttpMethod.Post, "/api/v1/diagnostics/rate-limit/login"))
        {
            reqY.Headers.Add("X-Forwarded-For", "203.0.113.88");
            var okY = await trustedProxyClient.SendAsync(reqY);
            Assert.Equal(HttpStatusCode.OK, okY.StatusCode);
        }
    }
}
