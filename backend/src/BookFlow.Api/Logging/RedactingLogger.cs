namespace BookFlow.Api.Logging;

public class RedactingLogger : ILogger
{
    private readonly ILogger _innerLogger;

    public RedactingLogger(ILogger innerLogger)
    {
        _innerLogger = innerLogger;
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull
    {
        var (sanitized, _) = RedactState(state);
        return _innerLogger.BeginScope(sanitized);
    }

    public bool IsEnabled(LogLevel logLevel)
    {
        return _innerLogger.IsEnabled(logLevel);
    }

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
        {
            return;
        }

        // 1. Redact structured arguments / state and track sensitive values
        var (sanitizedState, sensitiveValues) = RedactState(state);

        // 2. Redact formatted message
        string RedactedFormatter(object? s, Exception? ex)
        {
            var raw = formatter(state, exception);
            raw = SensitiveDataRedactor.Redact(raw);

            foreach (var secret in sensitiveValues)
            {
                if (!string.IsNullOrEmpty(secret))
                {
                    raw = raw.Replace(secret, SensitiveDataRedactor.RedactedPlaceholder, StringComparison.Ordinal);
                }
            }

            return raw;
        }

        // 3. Redact exception object
        Exception? sanitizedException = exception != null ? new RedactedException(exception) : null;

        _innerLogger.Log(logLevel, eventId, sanitizedState, sanitizedException, RedactedFormatter);
    }

    private static (object SanitizedState, HashSet<string> SensitiveValues) RedactState<TState>(TState state)
    {
        var sensitiveValues = new HashSet<string>(StringComparer.Ordinal);

        if (state == null)
        {
            return (string.Empty, sensitiveValues);
        }

        if (state is string s)
        {
            var redacted = SensitiveDataRedactor.Redact(s);
            return (redacted, sensitiveValues);
        }

        if (state is IEnumerable<KeyValuePair<string, object?>> kvpList)
        {
            var list = new List<KeyValuePair<string, object?>>();
            foreach (var kvp in kvpList)
            {
                var key = kvp.Key;
                var val = kvp.Value;

                if (IsSensitiveKey(key) && val != null)
                {
                    if (val is string str && !string.IsNullOrEmpty(str))
                    {
                        sensitiveValues.Add(str);
                    }
                    val = SensitiveDataRedactor.RedactedPlaceholder;
                }
                else if (val is string strVal)
                {
                    val = SensitiveDataRedactor.Redact(strVal);
                }

                list.Add(new KeyValuePair<string, object?>(key, val));
            }

            var formatted = SensitiveDataRedactor.Redact(state.ToString() ?? string.Empty);
            foreach (var secret in sensitiveValues)
            {
                if (!string.IsNullOrEmpty(secret))
                {
                    formatted = formatted.Replace(secret, SensitiveDataRedactor.RedactedPlaceholder, StringComparison.Ordinal);
                }
            }

            return (new RedactedState(list, formatted), sensitiveValues);
        }

        return (state, sensitiveValues);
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

    private sealed class RedactedState : IReadOnlyList<KeyValuePair<string, object?>>
    {
        private readonly IReadOnlyList<KeyValuePair<string, object?>> _items;
        private readonly string _formatted;

        public RedactedState(IReadOnlyList<KeyValuePair<string, object?>> items, string formatted)
        {
            _items = items;
            _formatted = formatted;
        }

        public int Count => _items.Count;
        public KeyValuePair<string, object?> this[int index] => _items[index];
        public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => _items.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _items.GetEnumerator();
        public override string ToString() => _formatted;
    }
}
