using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using BookFlow.Api.Formatting;
using BookFlow.Application.Exceptions;
using Microsoft.AspNetCore.Mvc;

namespace BookFlow.Api.Middleware;

public class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            _logger.LogInformation("Request was cancelled by the client. Path: {Path}", context.Request.Path);
        }
        catch (Exception ex)
        {
            await HandleExceptionAsync(context, ex);
        }
    }

    private async Task HandleExceptionAsync(HttpContext context, Exception exception)
    {
        if (context.Response.HasStarted)
        {
            _logger.LogWarning("Response has already started; cannot write ProblemDetails for exception.");
            return;
        }

        var traceId = Activity.Current?.Id ?? context.TraceIdentifier;

        var (statusCode, problemDetails) = CreateProblemDetails(context, exception, traceId);

        if (statusCode >= StatusCodes.Status500InternalServerError)
        {
            var diagnosticContext = context.RequestServices.GetService<Serilog.IDiagnosticContext>();
            diagnosticContext?.SetException(exception);

            // Log full exception details and stack trace for genuine server crashes / unhandled 500 errors
            _logger.LogError(
                exception,
                "Unhandled exception occurred while processing HTTP {Method} {Path}. TraceId: {TraceId}",
                context.Request.Method,
                context.Request.Path,
                traceId);
        }
        else
        {
            // Expected client error (4xx: 400, 401, 404, 409, 413)
            // Log as a diagnostic warning without stack trace, and do not mark diagnosticContext with a server failure
            _logger.LogWarning(
                "Client error ({StatusCode} {Title}) occurred while processing HTTP {Method} {Path}: {Detail}. TraceId: {TraceId}",
                statusCode,
                problemDetails.Title ?? "Client Error",
                context.Request.Method,
                context.Request.Path,
                problemDetails.Detail ?? exception.Message,
                traceId);
        }

        context.Response.Clear();
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/problem+json";

        await JsonSerializer.SerializeAsync(context.Response.Body, problemDetails, problemDetails.GetType(), JsonOptions);
    }

    private static (int StatusCode, ProblemDetails Details) CreateProblemDetails(
        HttpContext context, Exception exception, string traceId)
    {
        switch (exception)
        {
            case ValidationException valEx:
            {
                var problem = new ValidationProblemDetails
                {
                    Type = "https://tools.ietf.org/html/rfc9110#section-15.5.1",
                    Title = "One or more validation errors occurred.",
                    Status = StatusCodes.Status400BadRequest,
                    Detail = valEx.Message,
                    Instance = context.Request.Path
                };

                foreach (var (key, errors) in valEx.Errors)
                {
                    var camelKey = CamelCasePathConverter.ToCamelCasePath(key);
                    problem.Errors[camelKey] = errors;
                }

                problem.Extensions["traceId"] = traceId;
                return (StatusCodes.Status400BadRequest, problem);
            }

            case NotFoundException notFoundEx:
            {
                var problem = new ProblemDetails
                {
                    Type = "https://tools.ietf.org/html/rfc9110#section-15.5.5",
                    Title = "Not Found",
                    Status = StatusCodes.Status404NotFound,
                    Detail = notFoundEx.Message,
                    Instance = context.Request.Path
                };
                problem.Extensions["traceId"] = traceId;
                return (StatusCodes.Status404NotFound, problem);
            }

            case ConflictException conflictEx:
            {
                var problem = new ProblemDetails
                {
                    Type = "urn:bookflow:booking:conflict",
                    Title = conflictEx is BookingSlotUnavailableException ? "Time slot unavailable" : "Conflict",
                    Status = StatusCodes.Status409Conflict,
                    Detail = conflictEx.Message,
                    Instance = context.Request.Path
                };
                problem.Extensions["traceId"] = traceId;
                return (StatusCodes.Status409Conflict, problem);
            }

            case UnauthorizedException unauthEx:
            {
                var problem = new ProblemDetails
                {
                    Type = "https://tools.ietf.org/html/rfc9110#section-15.5.2",
                    Title = "Unauthorized",
                    Status = StatusCodes.Status401Unauthorized,
                    Detail = unauthEx.Message,
                    Instance = context.Request.Path
                };
                problem.Extensions["traceId"] = traceId;
                return (StatusCodes.Status401Unauthorized, problem);
            }

            case BadHttpRequestException badHttpEx:
            {
                var statusCode = badHttpEx.StatusCode;
                var type = statusCode switch
                {
                    StatusCodes.Status413PayloadTooLarge => "https://tools.ietf.org/html/rfc9110#section-15.5.14",
                    StatusCodes.Status400BadRequest => "https://tools.ietf.org/html/rfc9110#section-15.5.1",
                    _ => $"https://tools.ietf.org/html/rfc9110#section-15.{(statusCode >= 500 ? "6" : "5")}"
                };
                var title = statusCode switch
                {
                    StatusCodes.Status413PayloadTooLarge => "Payload Too Large",
                    StatusCodes.Status400BadRequest => "Bad Request",
                    _ => Microsoft.AspNetCore.WebUtilities.ReasonPhrases.GetReasonPhrase(statusCode) ?? "Bad Request"
                };

                var problem = new ProblemDetails
                {
                    Type = type,
                    Title = title,
                    Status = statusCode,
                    Detail = badHttpEx.Message,
                    Instance = context.Request.Path
                };
                problem.Extensions["traceId"] = traceId;
                return (statusCode, problem);
            }

            default:
            {
                // Unhandled internal exception (500)
                // Strictly return generic Problem Details without leaking database details,
                // SQL exceptions, stack traces, connection strings, or internal messages.
                var problem = new ProblemDetails
                {
                    Type = "https://tools.ietf.org/html/rfc9110#section-15.6.1",
                    Title = "An unexpected error occurred.",
                    Status = StatusCodes.Status500InternalServerError,
                    Detail = "An unexpected error occurred while processing your request.",
                    Instance = context.Request.Path
                };
                problem.Extensions["traceId"] = traceId;
                return (StatusCodes.Status500InternalServerError, problem);
            }
        }
    }
}
