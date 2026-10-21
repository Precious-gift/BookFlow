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
    }
}
