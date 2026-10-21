using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace BookFlow.Api.Tests.TestDoubles;

/// <summary>
/// Test-only startup filter that establishes simulated socket connection RemoteIpAddress in WebApplicationFactory TestServer.
/// Runs before ForwardedHeadersMiddleware to allow realistic testing of trusted proxies vs untrusted callers.
/// </summary>
public class TestClientIpStartupFilter : IStartupFilter
{
    public const string RemoteIpHeader = "X-Test-Connection-Remote-IP";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                if (context.Request.Headers.TryGetValue(RemoteIpHeader, out var customIp) &&
                    IPAddress.TryParse(customIp.ToString(), out var parsedIp))
                {
                    context.Connection.RemoteIpAddress = parsedIp;
                }
                else
                {
                    context.Connection.RemoteIpAddress ??= IPAddress.Loopback;
                }

                await nextMiddleware();
            });

            next(app);
        };
    }
}
