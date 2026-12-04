using System.Diagnostics;
using BookFlow.Api.Middleware;
using Serilog;
using Serilog.AspNetCore;
using Serilog.Events;

namespace BookFlow.Api.Logging;

public static class SerilogConfiguration
{
    public const string DefaultFileTemplate =
        "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz}] [{Level:u3}] [{SourceContext}] [TraceId: {TraceId}] [Env: {Environment}] {Message:lj}{NewLine}{Exception}";

    public const string DefaultConsoleTemplate =
        "[{Timestamp:HH:mm:ss}] [{Level:u3}] [{SourceContext}] {Message:lj}{NewLine}{Exception}";

    public static readonly AsyncLocal<string?> CustomLogDirectory = new();

    public static string ResolveLogDirectory(IConfiguration configuration, string contentRootPath)
    {
        if (!string.IsNullOrWhiteSpace(CustomLogDirectory.Value))
        {
            var customDir = Path.GetFullPath(CustomLogDirectory.Value);
            Directory.CreateDirectory(customDir);
            return customDir;
        }

        var configuredDir = configuration["Serilog:LogDirectory"] ?? "logs";

        if (Path.IsPathRooted(configuredDir))
        {
            Directory.CreateDirectory(configuredDir);
            return configuredDir;
        }

        // If running from backend/src/BookFlow.Api, resolve to backend/logs
        var candidateFromApi = Path.GetFullPath(Path.Combine(contentRootPath, "..", "..", configuredDir));
        var backendDir = Path.GetFullPath(Path.Combine(contentRootPath, "..", ".."));
        if (File.Exists(Path.Combine(backendDir, "BookFlow.sln")) || Directory.Exists(Path.Combine(backendDir, "src")))
        {
            Directory.CreateDirectory(candidateFromApi);
            return candidateFromApi;
        }

        // If running from workspace root where backend/ exists
        var repoBackendDir = Path.Combine(Directory.GetCurrentDirectory(), "backend", configuredDir);
        if (Directory.Exists(Path.Combine(Directory.GetCurrentDirectory(), "backend")))
        {
            var fullPath = Path.GetFullPath(repoBackendDir);
            Directory.CreateDirectory(fullPath);
            return fullPath;
        }

        var fallbackPath = Path.GetFullPath(Path.Combine(contentRootPath, configuredDir));
        Directory.CreateDirectory(fallbackPath);
        return fallbackPath;
    }

    public static void ConfigureLogger(
        LoggerConfiguration loggerConfig,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var logDirectory = ResolveLogDirectory(configuration, environment.ContentRootPath);
        var retainedCount = configuration.GetValue("Serilog:RetainedFileCountLimit", 30);
        var fileSizeLimit = configuration.GetValue("Serilog:FileSizeLimitBytes", 31457280L); // 30 MB

        loggerConfig
            .ReadFrom.Configuration(configuration)
            .Enrich.FromLogContext()
            .Enrich.WithMachineName()
            .Enrich.WithThreadId()
            .Enrich.WithProperty("Application", "BookFlow")
            .Enrich.With<TraceIdEnricher>()
            .Enrich.With<SensitiveDataEnricher>()
            .Enrich.With(new EnvironmentFallbackEnricher(environment.EnvironmentName))
            // 1. Console Sink with redaction
            .WriteTo.Console(new RedactingTextFormatter(DefaultConsoleTemplate))
            // 2. Daily Rolling File Sink (All Events) with redaction
            .WriteTo.File(
                formatter: new RedactingTextFormatter(DefaultFileTemplate),
                path: Path.Combine(logDirectory, "bookflow-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: retainedCount,
                fileSizeLimitBytes: fileSizeLimit,
                rollOnFileSizeLimit: true,
                shared: true)
            // 3. Daily Rolling File Sink (Errors Only) with redaction
            .WriteTo.File(
                formatter: new RedactingTextFormatter(DefaultFileTemplate),
                path: Path.Combine(logDirectory, "bookflow-errors-.log"),
                restrictedToMinimumLevel: LogEventLevel.Error,
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: retainedCount,
                fileSizeLimitBytes: fileSizeLimit,
                rollOnFileSizeLimit: true,
                shared: true);
    }

    public static void ConfigureRequestLogging(RequestLoggingOptions options)
    {
        options.MessageTemplate = "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0000} ms";

        options.GetLevel = (httpContext, elapsed, ex) =>
        {
            if (ex != null || httpContext.Response.StatusCode >= 500)
            {
                return LogEventLevel.Error;
            }

            if (httpContext.Response.StatusCode >= 400)
            {
                return LogEventLevel.Warning;
            }

            return LogEventLevel.Information;
        };

        options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
        {
            var hostEnv = httpContext.RequestServices.GetService<IHostEnvironment>();
            if (hostEnv != null)
            {
                diagnosticContext.Set("Environment", hostEnv.EnvironmentName);
            }

            var traceId = Activity.Current?.Id ?? httpContext.TraceIdentifier;
            diagnosticContext.Set("TraceId", traceId);
            diagnosticContext.Set("ClientIp", httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown");
            diagnosticContext.Set("Protocol", httpContext.Request.Protocol);
            diagnosticContext.Set("Scheme", httpContext.Request.Scheme);
            diagnosticContext.Set("Host", httpContext.Request.Host.Value);

            if (httpContext.Request.QueryString.HasValue)
            {
                diagnosticContext.Set("QueryString", SafeLoggingMiddleware.SanitizeQueryString(httpContext.Request.QueryString));
            }

            var endpoint = httpContext.GetEndpoint();
            if (endpoint != null)
            {
                diagnosticContext.Set("EndpointName", endpoint.DisplayName);
            }
        };
    }

    public sealed class EnvironmentFallbackEnricher : Serilog.Core.ILogEventEnricher
    {
        private readonly string _defaultEnvironment;

        public EnvironmentFallbackEnricher(string defaultEnvironment)
        {
            _defaultEnvironment = string.IsNullOrWhiteSpace(defaultEnvironment) ? "Development" : defaultEnvironment;
        }

        public void Enrich(LogEvent logEvent, Serilog.Core.ILogEventPropertyFactory propertyFactory)
        {
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("Environment", _defaultEnvironment));
        }
    }
}
