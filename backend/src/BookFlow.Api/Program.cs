using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using BookFlow.Api.Formatting;
using BookFlow.Api.Logging;
using BookFlow.Api.Middleware;
using BookFlow.Api.TestEndpoints;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

// Register Problem Details
builder.Services.AddProblemDetails();

// Register Safe Logging
builder.Logging.AddSafeLogging();

// Register Controllers with custom RFC 7807 validation problem details and camelCase options
builder.Services.AddControllers()
    .ConfigureApplicationPartManager(manager =>
    {
        manager.FeatureProviders.Add(
            new BookFlow.Api.Diagnostics.DevelopmentOnlyControllerFeatureProvider(builder.Environment.IsDevelopment()));
    })
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = context =>
        {
            var problemDetails = new ValidationProblemDetails
            {
                Type = "https://tools.ietf.org/html/rfc9110#section-15.5.1",
                Title = "One or more validation errors occurred.",
                Status = StatusCodes.Status400BadRequest,
                Instance = context.HttpContext.Request.Path
            };

            foreach (var key in context.ModelState.Keys)
            {
                var entry = context.ModelState[key];
                if (entry != null && entry.Errors.Count > 0)
                {
                    var camelKey = CamelCasePathConverter.ToCamelCasePath(key);
                    var errors = entry.Errors.Select(e => e.ErrorMessage).ToArray();
                    problemDetails.Errors[camelKey] = errors;
                }
            }

            problemDetails.Extensions["traceId"] = Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;

            var result = new ObjectResult(problemDetails)
            {
                StatusCode = StatusCodes.Status400BadRequest
            };
            result.ContentTypes.Add("application/problem+json");

            return result;
        };
    })
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.JsonSerializerOptions.DictionaryKeyPolicy = JsonNamingPolicy.CamelCase;
        options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
    });

// OpenAPI / Swagger configuration for /api/v1/
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "BookFlow API",
        Version = "v1",
        Description = "BookFlow Modular Monolith REST API v1"
    });
});

var app = builder.Build();

// Global Exception Handling Middleware (must be first in pipeline to catch all downstream exceptions)
app.UseMiddleware<ExceptionHandlingMiddleware>();

// Safe Logging Middleware
app.UseMiddleware<SafeLoggingMiddleware>();

// Status Code Pages for standard RFC 7807 responses on non-exception error statuses (e.g. 404 Not Found)
app.UseStatusCodePages(async statusCodeContext =>
{
    var httpContext = statusCodeContext.HttpContext;
    if (httpContext.Response.HasStarted)
    {
        return;
    }

    var statusCode = httpContext.Response.StatusCode;
    httpContext.Response.ContentType = "application/problem+json";

    var traceId = Activity.Current?.Id ?? httpContext.TraceIdentifier;

    var (type, title, detail) = statusCode switch
    {
        StatusCodes.Status400BadRequest => (
            "https://tools.ietf.org/html/rfc9110#section-15.5.1",
            "Bad Request",
            "The request could not be processed due to invalid syntax or parameters."
        ),
        StatusCodes.Status404NotFound => (
            "https://tools.ietf.org/html/rfc9110#section-15.5.5",
            "Not Found",
            "The requested resource was not found."
        ),
        StatusCodes.Status409Conflict => (
            "https://tools.ietf.org/html/rfc9110#section-15.5.10",
            "Conflict",
            "A conflict occurred with the current state of the resource."
        ),
        _ => (
            $"https://tools.ietf.org/html/rfc9110#section-15.{(statusCode >= 500 ? "6" : "5")}",
            ReasonPhrases.GetReasonPhrase(statusCode) ?? "Error",
            "An error occurred while processing your request."
        )
    };

    var problem = new ProblemDetails
    {
        Type = type,
        Title = title,
        Status = statusCode,
        Detail = detail,
        Instance = httpContext.Request.Path
    };
    problem.Extensions["traceId"] = traceId;

    await JsonSerializer.SerializeAsync(
        httpContext.Response.Body,
        problem,
        new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DictionaryKeyPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        });
});

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "BookFlow API v1");
        options.RoutePrefix = "swagger";
    });

    app.MapDiagnosticEndpoints();
}

app.UseHttpsRedirection();

app.MapControllers();

app.Run();

public partial class Program { }
