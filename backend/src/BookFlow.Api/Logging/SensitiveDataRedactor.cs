using System.Text.RegularExpressions;

namespace BookFlow.Api.Logging;

public static partial class SensitiveDataRedactor
{
    public const string RedactedPlaceholder = "[REDACTED]";

    [GeneratedRegex(
        @"""(?i:(?:new)?[pP]assword|currentPassword|confirmPassword|secret|client_secret|token|accessToken|refreshToken|apiKey)""\s*:\s*""[^""]*""",
        RegexOptions.Compiled)]
    private static partial Regex JsonSensitiveFieldRegex();

    [GeneratedRegex(
        @"(?i:(?:new)?[pP]assword|currentPassword|confirmPassword|pwd|secret|client_secret|access_token|refresh_token)\s*=\s*([^&;\s]+)",
        RegexOptions.Compiled)]
    private static partial Regex KeyValueSensitiveFieldRegex();

    [GeneratedRegex(
        @"(?i:\btoken\b)\s*=\s*([^&;\s]+)",
        RegexOptions.Compiled)]
    private static partial Regex TokenKeyValueRegex();

    [GeneratedRegex(
        @"(?i:(?:new)?[pP]assword|currentPassword|confirmPassword|secret|client_secret)\s*[:]\s*([^\s;]+)",
        RegexOptions.Compiled)]
    private static partial Regex ColonSensitiveFieldRegex();

    [GeneratedRegex(@"(?i:Bearer\s+)[a-zA-Z0-9_\-\.]+", RegexOptions.Compiled)]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(
        @"(?i:(\.AspNetCore\.[a-zA-Z0-9_\.\-]+|sessionid|connect\.sid|XSRF-TOKEN|__RequestVerificationToken))\s*=\s*([^;\r\n]+)",
        RegexOptions.Compiled)]
    private static partial Regex CookieSensitiveFieldRegex();

    public static string Redact(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return input ?? string.Empty;
        }

        var result = input;

        // 1. Redact JSON sensitive properties
        result = JsonSensitiveFieldRegex().Replace(result, match =>
        {
            var colonIndex = match.Value.IndexOf(':');
            if (colonIndex > 0)
            {
                var keyPart = match.Value[..(colonIndex + 1)];
                return $"{keyPart} \"{RedactedPlaceholder}\"";
            }
            return match.Value;
        });

        // 2. Redact key-value sensitive pairs
        result = KeyValueSensitiveFieldRegex().Replace(result, match =>
        {
            var equalIndex = match.Value.IndexOf('=');
            if (equalIndex > 0)
            {
                var keyPart = match.Value[..(equalIndex + 1)];
                return $"{keyPart}{RedactedPlaceholder}";
            }
            return match.Value;
        });

        // 3. Redact token key-values
        result = TokenKeyValueRegex().Replace(result, match =>
        {
            var equalIndex = match.Value.IndexOf('=');
            if (equalIndex > 0)
            {
                var keyPart = match.Value[..(equalIndex + 1)];
                return $"{keyPart}{RedactedPlaceholder}";
            }
            return match.Value;
        });

        // 4. Redact colon-separated sensitive fields
        result = ColonSensitiveFieldRegex().Replace(result, match =>
        {
            var colonIndex = match.Value.IndexOf(':');
            if (colonIndex > 0)
            {
                var keyPart = match.Value[..(colonIndex + 1)];
                return $"{keyPart} {RedactedPlaceholder}";
            }
            return match.Value;
        });

        // 5. Redact Bearer tokens
        result = BearerTokenRegex().Replace(result, $"Bearer {RedactedPlaceholder}");

        // 6. Redact auth cookies
        result = CookieSensitiveFieldRegex().Replace(result, match =>
        {
            var equalIndex = match.Value.IndexOf('=');
            if (equalIndex > 0)
            {
                var keyPart = match.Value[..(equalIndex + 1)];
                return $"{keyPart}{RedactedPlaceholder}";
            }
            return match.Value;
        });

        return result;
    }
}
