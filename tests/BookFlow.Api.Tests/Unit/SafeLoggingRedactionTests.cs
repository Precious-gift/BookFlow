using BookFlow.Api.Logging;
using BookFlow.Api.Middleware;
using Microsoft.AspNetCore.Http;

namespace BookFlow.Api.Tests.Unit;

public class SafeLoggingRedactionTests
{
    [Theory]
    [InlineData("{\"password\":\"Secret123!\"}", "{\"password\": \"[REDACTED]\"}")]
    [InlineData("{\"newPassword\":\"AnotherSecret!\"}", "{\"newPassword\": \"[REDACTED]\"}")]
    [InlineData("{\"currentPassword\":\"OldSecret!\"}", "{\"currentPassword\": \"[REDACTED]\"}")]
    [InlineData("{\"confirmPassword\":\"MatchSecret!\"}", "{\"confirmPassword\": \"[REDACTED]\"}")]
    [InlineData("{\"token\":\"ey1234567890\"}", "{\"token\": \"[REDACTED]\"}")]
    [InlineData("{\"apiKey\":\"my-api-key-999\"}", "{\"apiKey\": \"[REDACTED]\"}")]
    public void SensitiveDataRedactor_RedactsJsonFields(string input, string expected)
    {
        var redacted = SensitiveDataRedactor.Redact(input);
        Assert.Equal(expected, redacted);
    }

    [Fact]
    public void SensitiveDataRedactor_RedactsConnectionStringPassword()
    {
        var input = "Server=tcp:sqlserver.database.windows.net,1433;Initial Catalog=BookFlow;User ID=admin;Password=MySecretPassword123!;Encrypt=True;";
        var redacted = SensitiveDataRedactor.Redact(input);

        Assert.Contains("Password=[REDACTED];", redacted);
        Assert.DoesNotContain("MySecretPassword123!", redacted);
        // Preserves non-sensitive operational diagnostic metadata
        Assert.Contains("Initial Catalog=BookFlow;", redacted);
        Assert.Contains("User ID=admin;", redacted);
    }

    [Fact]
    public void SensitiveDataRedactor_RedactsBearerTokens()
    {
        var input = "Authorization header provided: Bearer eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.e30.t-IDcbyB5qghJa";
        var redacted = SensitiveDataRedactor.Redact(input);

        Assert.Contains("Bearer [REDACTED]", redacted);
        Assert.DoesNotContain("eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9", redacted);
    }

    [Fact]
    public void SensitiveDataRedactor_RedactsAuthCookies()
    {
        var input = "Received cookie: .AspNetCore.Identity.Application=CfDJ8N3xX...; path=/; HttpOnly";
        var redacted = SensitiveDataRedactor.Redact(input);

        Assert.Contains(".AspNetCore.Identity.Application=[REDACTED];", redacted);
        Assert.DoesNotContain("CfDJ8N3xX...", redacted);
    }

    [Fact]
    public void SensitiveDataRedactor_PreservesSafeDiagnosticContext()
    {
        var input = "User 42 executed operation UpdateAppointment for appointmentId 789 in 15ms";
        var redacted = SensitiveDataRedactor.Redact(input);

        Assert.Equal(input, redacted);
    }

    [Theory]
    [InlineData("?userId=123&token=super-secret-token", "?userId=123&token=[REDACTED]")]
    [InlineData("?password=mypassword&user=john", "?password=[REDACTED]&user=john")]
    [InlineData("?secret=topsecret&code=123456", "?secret=[REDACTED]&code=[REDACTED]")]
    [InlineData("?page=1&pageSize=50", "?page=1&pageSize=50")]
    public void SafeLoggingMiddleware_SanitizesQueryString(string input, string expected)
    {
        var queryString = new QueryString(input);
        var result = SafeLoggingMiddleware.SanitizeQueryString(queryString);

        Assert.Equal(expected, result);
    }
}
