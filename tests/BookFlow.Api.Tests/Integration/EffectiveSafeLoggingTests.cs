using System.Net;
using BookFlow.Api.Tests.TestDoubles;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BookFlow.Api.Tests.Integration;

public class EffectiveSafeLoggingTests
{
    [Fact]
    public void EmittedLog_RedactsStructuredSensitiveProperties()
    {
        var testSink = new TestSinkLoggerProvider();
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureLogging(logging => logging.AddProvider(testSink));
            });

        var logger = factory.Services.GetRequiredService<ILogger<EffectiveSafeLoggingTests>>();

        // Act: Log structured message with sensitive parameters
        logger.LogInformation(
            "User {UserId} attempted login with password {Password} and token {Token}",
            42,
            "MyTopSecretPassword999!",
            "eySecretJwtToken12345");

        // Assert
        var entry = Assert.Single(testSink.Entries, e => e.Category == typeof(EffectiveSafeLoggingTests).FullName);

        // 1. Formatted message must not contain raw secrets
        Assert.DoesNotContain("MyTopSecretPassword999!", entry.FormattedMessage);
        Assert.DoesNotContain("eySecretJwtToken12345", entry.FormattedMessage);
        Assert.Contains("[REDACTED]", entry.FormattedMessage);

        // 2. Structured properties must have redacted values
        Assert.True(entry.StructuredProperties.ContainsKey("Password"));
        Assert.Equal("[REDACTED]", entry.StructuredProperties["Password"]?.ToString());

        Assert.True(entry.StructuredProperties.ContainsKey("Token"));
        Assert.Equal("[REDACTED]", entry.StructuredProperties["Token"]?.ToString());

        // 3. Non-sensitive operational metadata must be preserved
        Assert.True(entry.StructuredProperties.ContainsKey("UserId"));
        Assert.Equal(42, Convert.ToInt32(entry.StructuredProperties["UserId"]));
        Assert.Contains("User 42", entry.FormattedMessage);
    }

    [Fact]
    public void EmittedLog_RedactsExceptionMessageAndToString()
    {
        var testSink = new TestSinkLoggerProvider();
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureLogging(logging => logging.AddProvider(testSink));
            });

        var logger = factory.Services.GetRequiredService<ILogger<EffectiveSafeLoggingTests>>();

        var rawException = new InvalidOperationException(
            "SQL connection error: Server=db.production;User Id=sa;Password=SuperSecretDbPassword123!;Database=BookFlow;");

        // Act
        logger.LogError(rawException, "Database connection failed during startup");

        // Assert
        var entry = Assert.Single(testSink.Entries, e => e.Category == typeof(EffectiveSafeLoggingTests).FullName);

        Assert.NotNull(entry.Exception);
        Assert.NotNull(entry.ExceptionMessage);
        Assert.NotNull(entry.ExceptionToString);

        // Secret password MUST NOT appear in the exception message or ToString
        Assert.DoesNotContain("SuperSecretDbPassword123!", entry.ExceptionMessage);
        Assert.DoesNotContain("SuperSecretDbPassword123!", entry.ExceptionToString);

        // Password MUST be redacted
        Assert.Contains("Password=[REDACTED];", entry.ExceptionMessage);
        Assert.Contains("Password=[REDACTED];", entry.ExceptionToString);

        // Diagnostic information must be preserved
        Assert.Contains("Server=db.production;", entry.ExceptionMessage);
        Assert.Contains("Database=BookFlow;", entry.ExceptionMessage);
        Assert.Contains("System.InvalidOperationException", entry.ExceptionToString);
    }

    [Fact]
    public async Task ExceptionHandlingMiddleware_EmitsRedactedExceptionToSinks()
    {
        var testSink = new TestSinkLoggerProvider();
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureLogging(logging => logging.AddProvider(testSink));
            });

        var client = factory.CreateClient();

        // Act: trigger endpoint throwing exception with connection string containing secret password
        var response = await client.GetAsync("/api/v1/diagnostics/internal-error");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);

        // Assert: find log entry from ExceptionHandlingMiddleware
        var middlewareLog = Assert.Single(testSink.Entries, e =>
            e.Category == "BookFlow.Api.Middleware.ExceptionHandlingMiddleware" &&
            e.Level == LogLevel.Error);

        Assert.NotNull(middlewareLog.ExceptionMessage);
        Assert.NotNull(middlewareLog.ExceptionToString);

        // Verify the raw secret password does NOT appear in the sink
        Assert.DoesNotContain("SuperSecretDbPassword123!", middlewareLog.ExceptionMessage);
        Assert.DoesNotContain("SuperSecretDbPassword123!", middlewareLog.ExceptionToString);
        Assert.DoesNotContain("SuperSecretDbPassword123!", middlewareLog.FormattedMessage);

        // Verify password was redacted
        Assert.Contains("Password=[REDACTED];", middlewareLog.ExceptionMessage);

        // Verify diagnostic route and exception type are preserved
        Assert.Contains("/api/v1/diagnostics/internal-error", middlewareLog.FormattedMessage);
        Assert.Contains("System.InvalidOperationException", middlewareLog.ExceptionToString);
    }
}
