using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookFlow.Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
public class CsrfController : ControllerBase
{
    private readonly IAntiforgery _antiforgery;
    private readonly IWebHostEnvironment _env;

    public CsrfController(IAntiforgery antiforgery, IWebHostEnvironment env)
    {
        _antiforgery = antiforgery;
        _env = env;
    }

    /// <summary>
    /// Anonymous bootstrap endpoint for CSRF synchronizer tokens (ADR-0003 §2).
    /// Issues the framework-managed HttpOnly cookie and exposes the request token
    /// via the JavaScript-readable XSRF-TOKEN cookie.
    /// Does not expose raw token values in the response body.
    /// </summary>
    [HttpGet("csrf")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public IActionResult GetCsrfToken()
    {
        var tokens = _antiforgery.GetAndStoreTokens(HttpContext);

        if (!string.IsNullOrEmpty(tokens.RequestToken))
        {
            Response.Cookies.Append("XSRF-TOKEN", tokens.RequestToken, new CookieOptions
            {
                HttpOnly = false, // Must be JavaScript-readable per ADR-0003 §2
                SameSite = SameSiteMode.Lax,
                Secure = !_env.IsDevelopment(),
                Path = "/"
            });
        }

        return Ok(new { success = true });
    }
}
