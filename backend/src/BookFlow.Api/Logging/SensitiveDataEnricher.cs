using Serilog.Core;
using Serilog.Events;

namespace BookFlow.Api.Logging;

/// <summary>
/// Serilog enricher that redacts structured property values associated with sensitive keys.
/// </summary>
public class SensitiveDataEnricher : ILogEventEnricher
{
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        var sensitiveReplacements = new List<(string Key, string Value)>();

        foreach (var property in logEvent.Properties)
        {
            if (IsSensitiveKey(property.Key) && property.Value is ScalarValue scalar && scalar.Value != null)
            {
                var stringVal = scalar.Value.ToString();
                if (stringVal != SensitiveDataRedactor.RedactedPlaceholder)
                {
                    sensitiveReplacements.Add((property.Key, SensitiveDataRedactor.RedactedPlaceholder));
                }
            }
        }

        foreach (var (key, value) in sensitiveReplacements)
        {
            logEvent.AddOrUpdateProperty(propertyFactory.CreateProperty(key, value));
        }
    }

    private static bool IsSensitiveKey(string key)
    {
        var lower = key.ToLowerInvariant();
        return lower.Contains("password") ||
               lower.Contains("secret") ||
               lower.Contains("token") ||
               lower.Contains("pwd") ||
               lower.Contains("key");
    }
}

