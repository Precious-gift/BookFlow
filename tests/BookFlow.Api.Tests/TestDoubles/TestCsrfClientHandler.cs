using System.Net.Http.Headers;

namespace BookFlow.Api.Tests.TestDoubles;

/// <summary>
/// Test-only DelegatingHandler that simulates browser CSRF token bootstrapping and attachment.
/// Allows existing integration tests to execute realistically against the protected pipeline.
/// </summary>
public class TestCsrfClientHandler : DelegatingHandler
{
    private string? _antiforgeryCookie;
    private string? _xsrfToken;
    private string? _lastAuthCookie;

    public TestCsrfClientHandler()
    {
    }

    public TestCsrfClientHandler(HttpMessageHandler innerHandler) : base(innerHandler)
    {
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // Allow tests to bypass simulated browser CSRF attachment explicitly
        if (request.Headers.Contains("X-Test-Raw-Csrf"))
        {
            request.Headers.Remove("X-Test-Raw-Csrf");
            return await base.SendAsync(request, cancellationToken);
        }

        // Attach default allowed browser Origin if none provided
        if (!request.Headers.Contains("Origin") && !request.Headers.Contains("Referer"))
        {
            request.Headers.Add("Origin", "http://localhost:3000");
        }

        var method = request.Method.Method;
        var isUnsafe = HttpMethod.Post.Method.Equals(method, StringComparison.OrdinalIgnoreCase) ||
                       HttpMethod.Put.Method.Equals(method, StringComparison.OrdinalIgnoreCase) ||
                       HttpMethod.Delete.Method.Equals(method, StringComparison.OrdinalIgnoreCase) ||
                       HttpMethod.Patch.Method.Equals(method, StringComparison.OrdinalIgnoreCase);

        // Check if current request contains an auth cookie
        string? currentAuthCookie = null;
        if (request.Headers.TryGetValues("Cookie", out var requestCookies))
        {
            currentAuthCookie = requestCookies
                .SelectMany(c => c.Split(';'))
                .Select(c => c.Trim())
                .FirstOrDefault(c => c.StartsWith(".AspNetCore.Identity.Application=", StringComparison.OrdinalIgnoreCase));
        }

        // If auth state transitioned (e.g. anonymous -> logged-in, or user changed), invalidate cached tokens
        if (currentAuthCookie != _lastAuthCookie)
        {
            _xsrfToken = null;
            _antiforgeryCookie = null;
            _lastAuthCookie = currentAuthCookie;
        }

        if (isUnsafe && !request.Headers.Contains("X-XSRF-TOKEN"))
        {
            if (string.IsNullOrEmpty(_xsrfToken) || string.IsNullOrEmpty(_antiforgeryCookie))
            {
                var baseUri = request.RequestUri != null && request.RequestUri.IsAbsoluteUri
                    ? new Uri(request.RequestUri.GetLeftPart(UriPartial.Authority))
                    : new Uri("http://localhost");
                var csrfUri = new Uri(baseUri, "/api/v1/auth/csrf");
                var csrfRequest = new HttpRequestMessage(HttpMethod.Get, csrfUri);

                if (!string.IsNullOrEmpty(currentAuthCookie))
                {
                    csrfRequest.Headers.Add("Cookie", currentAuthCookie);
                }

                var csrfResponse = await base.SendAsync(csrfRequest, cancellationToken);

                if (csrfResponse.Headers.TryGetValues("Set-Cookie", out var setCookies))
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
                                _antiforgeryCookie = $"{name}={val}";
                            }
                            else if (name.Equals("XSRF-TOKEN", StringComparison.OrdinalIgnoreCase))
                            {
                                _xsrfToken = val;
                            }
                        }
                    }
                }
            }

            if (!string.IsNullOrEmpty(_xsrfToken))
            {
                request.Headers.Add("X-XSRF-TOKEN", _xsrfToken);
            }

            if (!string.IsNullOrEmpty(_antiforgeryCookie))
            {
                var existingCookie = request.Headers.Contains("Cookie")
                    ? string.Join("; ", request.Headers.GetValues("Cookie"))
                    : string.Empty;

                var cookiesToAdd = string.IsNullOrEmpty(_xsrfToken)
                    ? _antiforgeryCookie
                    : $"{_antiforgeryCookie}; XSRF-TOKEN={_xsrfToken}";

                var newCookieHeader = string.IsNullOrEmpty(existingCookie)
                    ? cookiesToAdd
                    : $"{existingCookie}; {cookiesToAdd}";

                request.Headers.Remove("Cookie");
                request.Headers.Add("Cookie", newCookieHeader);
            }
        }

        var response = await base.SendAsync(request, cancellationToken);

        // If response is a login or logout that altered an auth cookie, clear cached CSRF token
        if (response.Headers.TryGetValues("Set-Cookie", out var responseSetCookies))
        {
            if (responseSetCookies.Any(c => c.Contains(".AspNetCore.Identity.Application")))
            {
                _xsrfToken = null;
                _antiforgeryCookie = null;
                _lastAuthCookie = null;
            }
        }

        return response;
    }
}
