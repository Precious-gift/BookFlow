using Serilog.Events;
using Serilog.Formatting;
using Serilog.Formatting.Display;

namespace BookFlow.Api.Logging;

/// <summary>
/// Serilog text formatter that applies SensitiveDataRedactor to the rendered output text
/// and sanitizes any sensitive properties, ensuring that no sensitive secrets, tokens, passwords,
/// or cookies are written to log sinks.
/// </summary>
public class RedactingTextFormatter : ITextFormatter
{
    private readonly MessageTemplateTextFormatter _innerFormatter;

    public RedactingTextFormatter(string outputTemplate, IFormatProvider? formatProvider = null)
    {
        _innerFormatter = new MessageTemplateTextFormatter(outputTemplate, formatProvider);
    }

    public void Format(LogEvent logEvent, TextWriter output)
    {
        var propertiesToSanitize = new List<LogEventProperty>();

        foreach (var property in logEvent.Properties)
        {
            if (IsSensitiveKey(property.Key) && property.Value is ScalarValue scalar && scalar.Value != null)
            {
                var stringVal = scalar.Value.ToString();
                if (stringVal != SensitiveDataRedactor.RedactedPlaceholder)
                {
                    propertiesToSanitize.Add(new LogEventProperty(property.Key, new ScalarValue(SensitiveDataRedactor.RedactedPlaceholder)));
                }
            }
        }

        var eventToFormat = logEvent;
        if (propertiesToSanitize.Count > 0)
        {
            var propertyDict = new Dictionary<string, LogEventPropertyValue>();
            foreach (var prop in logEvent.Properties)
            {
                propertyDict[prop.Key] = prop.Value;
            }

            foreach (var rep in propertiesToSanitize)
            {
                propertyDict[rep.Name] = rep.Value;
            }

            eventToFormat = new LogEvent(
                logEvent.Timestamp,
                logEvent.Level,
                logEvent.Exception,
                logEvent.MessageTemplate,
                propertyDict.Select(kv => new LogEventProperty(kv.Key, kv.Value)));
        }

        using var sw = new StringWriter();
        _innerFormatter.Format(eventToFormat, sw);
        var raw = sw.ToString();
        var redacted = SensitiveDataRedactor.Redact(raw);
        output.Write(redacted);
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
