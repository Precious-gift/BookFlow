using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;

namespace BookFlow.Api.Middleware;

/// <summary>
/// Enforces a strict 1 MB (1,048,576 bytes) JSON payload limit on all POST, PUT, and PATCH endpoints
/// in compliance with ADR-0006. Rejects oversized payloads with HTTP 413 (Payload Too Large) and RFC 7807 Problem Details.
/// </summary>
public class RequestPayloadSizeLimitMiddleware
{
    public const long MaxPayloadSizeBytes = 1024 * 1024; // 1 MB

    private readonly RequestDelegate _next;
    private readonly ILogger<RequestPayloadSizeLimitMiddleware> _logger;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public RequestPayloadSizeLimitMiddleware(
        RequestDelegate next,
        ILogger<RequestPayloadSizeLimitMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var method = context.Request.Method;
        var isMutatingMethod = HttpMethods.IsPost(method) ||
                               HttpMethods.IsPut(method) ||
                               HttpMethods.IsPatch(method) ||
                               HttpMethods.IsDelete(method);

        if (isMutatingMethod)
        {
            // Fast-path: Check Content-Length header if present
            if (context.Request.ContentLength.HasValue &&
                context.Request.ContentLength.Value > MaxPayloadSizeBytes)
            {
                _logger.LogWarning(
                    "Request Content-Length {ContentLength} exceeded 1 MB limit for {Method} {Path}",
                    context.Request.ContentLength.Value,
                    context.Request.Method,
                    context.Request.Path);

                await WritePayloadTooLargeResponseAsync(context);
                return;
            }

            // Configure Kestrel feature if present and mutable
            var maxRequestBodySizeFeature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (maxRequestBodySizeFeature is { IsReadOnly: false })
            {
                maxRequestBodySizeFeature.MaxRequestBodySize = MaxPayloadSizeBytes;
            }

            // Enable buffering so mutating request bodies can be rewound and inspected safely (e.g. for forbidden parameter checks)
            if (context.Request.Body != null && context.Request.Body.CanRead)
            {
                context.Request.EnableBuffering();
                context.Request.Body = new MaxPayloadSizeStream(context.Request.Body, MaxPayloadSizeBytes);
            }
        }

        await _next(context);
    }

    private static async Task WritePayloadTooLargeResponseAsync(HttpContext context)
    {
        var traceId = Activity.Current?.Id ?? context.TraceIdentifier;

        var problem = new ProblemDetails
        {
            Type = "https://tools.ietf.org/html/rfc9110#section-15.5.14",
            Title = "Payload Too Large",
            Status = StatusCodes.Status413PayloadTooLarge,
            Detail = "The request payload exceeds the maximum allowed size of 1 MB.",
            Instance = context.Request.Path
        };
        problem.Extensions["traceId"] = traceId;

        context.Response.Clear();
        context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
        context.Response.ContentType = "application/problem+json";

        await JsonSerializer.SerializeAsync(
            context.Response.Body,
            problem,
            problem.GetType(),
            JsonOptions);
    }
}
