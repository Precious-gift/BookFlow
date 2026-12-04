namespace BookFlow.Api.Middleware;

/// <summary>
/// Extension methods for configuring the <see cref="BusinessActivationMiddleware"/> in the HTTP pipeline.
/// </summary>
public static class BusinessActivationMiddlewareExtensions
{
    /// <summary>
    /// Adds the <see cref="BusinessActivationMiddleware"/> to the application pipeline to enforce
    /// immediate blocking of mutating requests for deactivated businesses (ADR-0004 §2).
    /// </summary>
    public static IApplicationBuilder UseBusinessActivation(this IApplicationBuilder app)
    {
        return app.UseMiddleware<BusinessActivationMiddleware>();
    }
}

