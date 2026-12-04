using BookFlow.Api.Logging;
using Serilog;
using Serilog.Events;
using Serilog.Parsing;

namespace BookFlow.Api.Tests.Unit;

public class SerilogRedactingFormatterTests
{
    private static readonly MessageTemplateParser Parser = new();

    [Fact]
    public void RedactingTextFormatter_RedactsRawSecretInMessage()
    {
        var template = Parser.Parse("User attempted authentication with password {Password}");
        var properties = new List<LogEventProperty>
        {
            new("Password", new ScalarValue("TopSecretP@ssw0rd!"))
        };
        var logEvent = new LogEvent(
            DateTimeOffset.UtcNow,
            LogEventLevel.Information,
            null,
            template,
            properties);

        var formatter = new RedactingTextFormatter(SerilogConfiguration.DefaultFileTemplate);
        using var writer = new StringWriter();
        formatter.Format(logEvent, writer);

        var output = writer.ToString();
        Assert.DoesNotContain("TopSecretP@ssw0rd!", output);
        Assert.Contains("[REDACTED]", output);
    }

    [Fact]
    public void RedactingTextFormatter_RedactsConnectionStringPasswordInException()
    {
        var template = Parser.Parse("Database operation failed");
        var ex = new InvalidOperationException("Failed to connect to Server=db.internal;Database=BookFlow;User Id=sa;Password=SuperSecretDbPassword999!;");
        var logEvent = new LogEvent(
            DateTimeOffset.UtcNow,
            LogEventLevel.Error,
            ex,
            template,
            Enumerable.Empty<LogEventProperty>());

        var formatter = new RedactingTextFormatter(SerilogConfiguration.DefaultFileTemplate);
        using var writer = new StringWriter();
        formatter.Format(logEvent, writer);

        var output = writer.ToString();
        Assert.DoesNotContain("SuperSecretDbPassword999!", output);
        Assert.Contains("Password=[REDACTED];", output);
        Assert.Contains("Server=db.internal;", output);
        Assert.Contains("Database=BookFlow;", output);
    }

    [Fact]
    public void RedactingTextFormatter_RedactsBearerTokenAndCookies()
    {
        var template = Parser.Parse("Request headers: Bearer eyJhbGciOiJIUzI1Ni.secret and Cookie: .AspNetCore.Identity.Application=secret_cookie_val; path=/");
        var logEvent = new LogEvent(
            DateTimeOffset.UtcNow,
            LogEventLevel.Information,
            null,
            template,
            Enumerable.Empty<LogEventProperty>());

        var formatter = new RedactingTextFormatter(SerilogConfiguration.DefaultConsoleTemplate);
        using var writer = new StringWriter();
        formatter.Format(logEvent, writer);

        var output = writer.ToString();
        Assert.DoesNotContain("eyJhbGciOiJIUzI1Ni.secret", output);
        Assert.DoesNotContain("secret_cookie_val", output);
        Assert.Contains("Bearer [REDACTED]", output);
        Assert.Contains(".AspNetCore.Identity.Application=[REDACTED];", output);
    }

    [Fact]
    public void SensitiveDataEnricher_RedactsSensitivePropertyKeys()
    {
        var template = Parser.Parse("Test message");
        var logEvent = new LogEvent(
            DateTimeOffset.UtcNow,
            LogEventLevel.Information,
            null,
            template,
            Enumerable.Empty<LogEventProperty>());

        logEvent.AddPropertyIfAbsent(new LogEventProperty("Password", new ScalarValue("PlainPassword123")));
        logEvent.AddPropertyIfAbsent(new LogEventProperty("SecretToken", new ScalarValue("MySecretToken")));
        logEvent.AddPropertyIfAbsent(new LogEventProperty("UserId", new ScalarValue(42)));

        var enricher = new SensitiveDataEnricher();
        enricher.Enrich(logEvent, new TestPropertyFactory());

        Assert.True(logEvent.Properties.ContainsKey("Password"));
        Assert.Equal("\"" + SensitiveDataRedactor.RedactedPlaceholder + "\"", logEvent.Properties["Password"].ToString());

        Assert.True(logEvent.Properties.ContainsKey("SecretToken"));
        Assert.Equal("\"" + SensitiveDataRedactor.RedactedPlaceholder + "\"", logEvent.Properties["SecretToken"].ToString());

        Assert.True(logEvent.Properties.ContainsKey("UserId"));
        Assert.Equal("42", logEvent.Properties["UserId"].ToString());
    }

    [Fact]
    public void LogContext_Environment_OverridesLoggerStaticProperty()
    {
        var lc = new LoggerConfiguration()
            .Enrich.FromLogContext()
            .Enrich.WithProperty("Environment", "DefaultStatic");

        LogEvent? capturedEvent = null;
        var logger = lc.WriteTo.Sink(new DelegatingSink(le => capturedEvent = le))
            .CreateLogger();

        using (Serilog.Context.LogContext.PushProperty("Environment", "DynamicProduction"))
        {
            logger.Information("Test event");
        }

        Assert.NotNull(capturedEvent);
        Assert.True(capturedEvent.Properties.ContainsKey("Environment"));
        Assert.Equal("\"DynamicProduction\"", capturedEvent.Properties["Environment"].ToString());
    }

    private sealed class DelegatingSink : Serilog.Core.ILogEventSink
    {
        private readonly Action<LogEvent> _onEmit;
        public DelegatingSink(Action<LogEvent> onEmit) => _onEmit = onEmit;
        public void Emit(LogEvent logEvent) => _onEmit(logEvent);
    }

    private sealed class TestPropertyFactory : Serilog.Core.ILogEventPropertyFactory
    {
        public LogEventProperty CreateProperty(string name, object? value, bool destructureObjects = false)
        {
            return new LogEventProperty(name, new ScalarValue(value));
        }
    }
}

