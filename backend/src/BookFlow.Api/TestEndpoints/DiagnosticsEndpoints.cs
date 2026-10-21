using BookFlow.Api.RateLimiting;
using BookFlow.Application.Exceptions;

namespace BookFlow.Api.TestEndpoints;

public static class DiagnosticsEndpoints
{
    public static void MapDiagnosticEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/diagnostics");

        group.MapGet("/internal-error", () =>
        {
            throw new InvalidOperationException(
                "Fatal SQL Server connection timeout: Server=db.production;Database=BookFlowDb;User Id=sa;Password=SuperSecretDbPassword123!; at Microsoft.Data.SqlClient.SqlConnection.Open()");
        });

        group.MapGet("/not-found", () =>
        {
            throw new NotFoundException("Business", "sample-slug");
        });

        group.MapGet("/conflict", () =>
        {
            throw new ConflictException("The requested time slot is no longer available. Please select another time.");
        });

        group.MapGet("/validation-exception", () =>
        {
            throw new ValidationException(new Dictionary<string, string[]>
            {
                ["CustomerName"] = new[] { "Customer name is required." },
                ["Customer.PhoneNumber"] = new[] { "Phone number is invalid." }
            });
        });

        // Diagnostic rate-limiting test endpoints (development only)
        var rateLimitGroup = group.MapGroup("/rate-limit");

        rateLimitGroup.MapPost("/login", () => Results.Ok(new { status = "success", message = "Login request processed" }))
            .RequireRateLimiting(RateLimitPolicies.Login);

        rateLimitGroup.MapPost("/registration", () => Results.Ok(new { status = "success", message = "Registration request processed" }))
            .RequireRateLimiting(RateLimitPolicies.Registration);

        rateLimitGroup.MapPost("/booking", () => Results.Ok(new { status = "success", message = "Booking creation request processed" }))
            .RequireRateLimiting(RateLimitPolicies.BookingCreation);

        // Diagnostic payload size test endpoints (development only)
        group.MapPost("/echo-payload", async (HttpRequest request) =>
        {
            using var reader = new StreamReader(request.Body);
            var body = await reader.ReadToEndAsync();
            return Results.Ok(new { receivedBytes = body.Length });
        });

        group.MapPut("/echo-payload-put", async (HttpRequest request) =>
        {
            using var reader = new StreamReader(request.Body);
            var body = await reader.ReadToEndAsync();
            return Results.Ok(new { receivedBytes = body.Length });
        });
    }
}
