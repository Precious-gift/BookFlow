using System.Net;
using System.Text.Json;
using BookFlow.Api.Logging;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Serilog;

namespace BookFlow.Api.Tests.Integration;

public class SerilogLoggingInfrastructureTests : IDisposable
{
    private readonly string _testLogDirectory;

    public SerilogLoggingInfrastructureTests()
    {
        _testLogDirectory = Path.Combine(Path.GetTempPath(), "BookFlow_LogTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_testLogDirectory);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_testLogDirectory))
            {
                Directory.Delete(_testLogDirectory, recursive: true);
            }
        }
        catch
        {
            // Suppress cleanup issues on Windows file locks
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public void DirectSerilogConfiguration_CreatesDailyRollingAndErrorFiles_WithRedaction()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Serilog:LogDirectory"] = _testLogDirectory,
            ["Serilog:MinimumLevel:Default"] = "Information"
        }).Build();

        var env = new HostingEnvironment
        {
            EnvironmentName = "Development",
            ContentRootPath = _testLogDirectory
        };

        var lc = new LoggerConfiguration();
        SerilogConfiguration.ConfigureLogger(lc, config, env);
        using var logger = lc.CreateLogger();

        logger.Information("Application startup event at path /swagger/v1/swagger.json");
        logger.Error(new InvalidOperationException("Failed database connection: Server=db;Password=Secret123!;"), "Application failure");

        var allLogFiles = Directory.GetFiles(_testLogDirectory, "bookflow-*.log")
            .Where(f => !Path.GetFileName(f).StartsWith("bookflow-errors-", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var errorLogFiles = Directory.GetFiles(_testLogDirectory, "bookflow-errors-*.log").ToList();

        Assert.NotEmpty(allLogFiles);
        Assert.NotEmpty(errorLogFiles);

        var generalContent = ReadSharedFile(allLogFiles.First());
        var errorContent = ReadSharedFile(errorLogFiles.First());

        Assert.Contains("Password=[REDACTED];", generalContent);
        Assert.Contains("Password=[REDACTED];", errorContent);
        Assert.DoesNotContain("Secret123!", generalContent);
        Assert.DoesNotContain("Secret123!", errorContent);
        Assert.Contains("[ERR]", errorContent);
        Assert.Contains("InvalidOperationException", errorContent);
    }

    [Fact]
    public async Task Serilog_WritesDailyRollingLogsAndErrorLogs_WithRedactionAndFullDiagnosticContext()
    {
        using var factory = new WebApplicationFactory<Program>();
        var client = factory.CreateClient();

        // 1. Act: Generate a normal request
        var normalResponse = await client.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.OK, normalResponse.StatusCode);

        // 2. Act: Generate a controlled test exception via development diagnostic endpoint
        var errorResponse = await client.GetAsync("/api/v1/diagnostics/internal-error");
        Assert.Equal(HttpStatusCode.InternalServerError, errorResponse.StatusCode);

        // Verify ProblemDetails response contract (RFC 7807) preserves client security
        var problemJson = await errorResponse.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<ProblemDetails>(problemJson, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        });

        Assert.NotNull(problem);
        Assert.Equal(StatusCodes.Status500InternalServerError, problem.Status);
        Assert.Equal("An unexpected error occurred.", problem.Title);
        Assert.DoesNotContain("SuperSecretDbPassword123!", problemJson);
        Assert.DoesNotContain("InvalidOperationException", problemJson);

        var logDirectory = SerilogConfiguration.ResolveLogDirectory(
            factory.Services.GetRequiredService<IConfiguration>(),
            factory.Services.GetRequiredService<IHostEnvironment>().ContentRootPath);

        // 3. Assert: Verify daily rolling files exist
        var allLogFiles = Directory.GetFiles(logDirectory, "bookflow-*.log")
            .Where(f => !Path.GetFileName(f).StartsWith("bookflow-errors-", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var errorLogFiles = Directory.GetFiles(logDirectory, "bookflow-errors-*.log").ToList();

        Assert.NotEmpty(allLogFiles);
        Assert.NotEmpty(errorLogFiles);

        var generalLogContent = string.Join("\n", allLogFiles.Select(ReadSharedFile));
        var errorLogContent = string.Join("\n", errorLogFiles.Select(ReadSharedFile));

        // 4. Assert: Normal request logged with method, path, status, and duration
        Assert.Contains("HTTP GET /swagger/v1/swagger.json responded 200", generalLogContent);

        // 5. Assert: Error request logged in general log and error log
        Assert.Contains("HTTP GET /api/v1/diagnostics/internal-error responded 500", generalLogContent);
        Assert.Contains("HTTP GET /api/v1/diagnostics/internal-error responded 500", errorLogContent);

        // 6. Assert: Unhandled exception details and stack traces are captured
        Assert.Contains("InvalidOperationException", errorLogContent);
        Assert.Contains("DiagnosticsEndpoints.cs", errorLogContent);
        Assert.Contains("[ERR]", errorLogContent);

        // 7. Assert: Secrets are completely redacted in log files
        Assert.DoesNotContain("SuperSecretDbPassword123!", generalLogContent);
        Assert.DoesNotContain("SuperSecretDbPassword123!", errorLogContent);
        Assert.Contains("Password=[REDACTED];", generalLogContent);
        Assert.Contains("Password=[REDACTED];", errorLogContent);

        // Preserves non-sensitive database diagnostic context
        Assert.Contains("Server=db.production;", errorLogContent);
        Assert.Contains("Database=BookFlowDb;", errorLogContent);
        Assert.Contains("User Id=sa;", errorLogContent);
    }

    [Fact]
    public async Task ExceptionHandling_MapsStatusCodesProperly_AndDoesNotLog4xxAs500Errors()
    {
        using var factory = new WebApplicationFactory<Program>();
        var client = factory.CreateClient();

        var logDirectory = SerilogConfiguration.ResolveLogDirectory(
            factory.Services.GetRequiredService<IConfiguration>(),
            factory.Services.GetRequiredService<IHostEnvironment>().ContentRootPath);

        var errorLogFiles = Directory.GetFiles(logDirectory, "bookflow-errors-*.log").OrderByDescending(f => f).ToList();
        var initialErrorLength = errorLogFiles.Any() ? new FileInfo(errorLogFiles.First()).Length : 0L;

        // 1. UnauthorizedException -> 401
        var unauthResponse = await client.GetAsync("/api/v1/diagnostics/unauthorized");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthResponse.StatusCode);

        // 2. NotFoundException -> 404
        var notFoundResponse = await client.GetAsync("/api/v1/diagnostics/not-found");
        Assert.Equal(HttpStatusCode.NotFound, notFoundResponse.StatusCode);

        // 3. ConflictException -> 409
        var conflictResponse = await client.GetAsync("/api/v1/diagnostics/conflict");
        Assert.Equal(HttpStatusCode.Conflict, conflictResponse.StatusCode);

        // 4. ValidationException -> 400
        var validationResponse = await client.GetAsync("/api/v1/diagnostics/validation-exception");
        Assert.Equal(HttpStatusCode.BadRequest, validationResponse.StatusCode);

        // 5. Oversized payload -> 413
        var oversizedChunkedContent = new StringContent(new string('X', 1024 * 1024 + 2048), System.Text.Encoding.UTF8, "application/json");
        var payloadResponse = await client.PostAsync("/api/v1/diagnostics/echo-payload", oversizedChunkedContent);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, payloadResponse.StatusCode);

        // 6. Unexpected Exception -> 500
        var internalErrorResponse = await client.GetAsync("/api/v1/diagnostics/internal-error");
        Assert.Equal(HttpStatusCode.InternalServerError, internalErrorResponse.StatusCode);

        var allLogFiles = Directory.GetFiles(logDirectory, "bookflow-*.log")
            .Where(f => !Path.GetFileName(f).StartsWith("bookflow-errors-", StringComparison.OrdinalIgnoreCase))
            .ToList();
        errorLogFiles = Directory.GetFiles(logDirectory, "bookflow-errors-*.log").OrderByDescending(f => f).ToList();

        Assert.NotEmpty(allLogFiles);
        Assert.NotEmpty(errorLogFiles);

        var generalLogContent = string.Join("\n", allLogFiles.Select(ReadSharedFile));
        var newErrorContent = ReadNewAppendedContent(errorLogFiles.First(), initialErrorLength);

        // Check General Log contains 4xx responses as Warnings with correct status codes
        Assert.Contains("responded 401", generalLogContent);
        Assert.Contains("responded 404", generalLogContent);
        Assert.Contains("responded 409", generalLogContent);
        Assert.Contains("responded 400", generalLogContent);
        Assert.Contains("responded 413", generalLogContent);
        Assert.Contains("responded 500", generalLogContent);

        // Check Error Log for this test execution:
        // 1. None of the 4xx exceptions should be in error log as HTTP 500
        Assert.DoesNotContain("responded 401", newErrorContent);
        Assert.DoesNotContain("responded 404", newErrorContent);
        Assert.DoesNotContain("responded 409", newErrorContent);
        Assert.DoesNotContain("responded 400", newErrorContent);
        Assert.DoesNotContain("responded 413", newErrorContent);
        Assert.DoesNotContain("UnauthorizedException", newErrorContent);
        Assert.DoesNotContain("NotFoundException", newErrorContent);
        Assert.DoesNotContain("ConflictException", newErrorContent);
        Assert.DoesNotContain("ValidationException", newErrorContent);

        // 2. The genuine 500 error MUST be in the error log with stack trace
        Assert.Contains("responded 500", newErrorContent);
        Assert.Contains("InvalidOperationException", newErrorContent);
        Assert.Contains("DiagnosticsEndpoints.cs", newErrorContent);
    }

    [Fact]
    public async Task ParallelTestFactories_PreserveRespectiveEnvironmentLabels()
    {
        using var devFactory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(b =>
            {
                b.UseEnvironment("Development");
            });

        using var prodFactory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(b =>
            {
                b.UseEnvironment("Production");
            });

        var devClient = devFactory.CreateClient();
        var prodClient = prodFactory.CreateClient();

        // Run requests concurrently
        var devTask = Task.Run(async () =>
        {
            for (int i = 0; i < 5; i++)
            {
                await devClient.GetAsync("/swagger/v1/swagger.json");
                await Task.Delay(10);
            }
        });

        var prodTask = Task.Run(async () =>
        {
            for (int i = 0; i < 5; i++)
            {
                await prodClient.GetAsync("/api/v1/unmapped-non-existent-route");
                await Task.Delay(10);
            }
        });

        await Task.WhenAll(devTask, prodTask);

        var logDirectory = SerilogConfiguration.ResolveLogDirectory(
            devFactory.Services.GetRequiredService<IConfiguration>(),
            devFactory.Services.GetRequiredService<IHostEnvironment>().ContentRootPath);

        var allLogFiles = Directory.GetFiles(logDirectory, "bookflow-*.log")
            .Where(f => !Path.GetFileName(f).StartsWith("bookflow-errors-", StringComparison.OrdinalIgnoreCase))
            .ToList();

        var generalLogContent = string.Join("\n", allLogFiles.Select(ReadSharedFile));

        // Dev requests must have [Env: Development]
        Assert.Contains("[Env: Development] HTTP GET /swagger/v1/swagger.json responded 200", generalLogContent);
        Assert.DoesNotContain("[Env: Production] HTTP GET /swagger/v1/swagger.json responded 200", generalLogContent);

        // Prod requests must have [Env: Production]
        Assert.Contains("[Env: Production] HTTP GET /api/v1/unmapped-non-existent-route responded 404", generalLogContent);
        Assert.DoesNotContain("[Env: Development] HTTP GET /api/v1/unmapped-non-existent-route responded 404", generalLogContent);
    }

    private static string ReadSharedFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string ReadNewAppendedContent(string path, long fromOffset)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (fromOffset < stream.Length)
        {
            stream.Seek(fromOffset, SeekOrigin.Begin);
        }
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
