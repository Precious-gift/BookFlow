using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace BookFlow.Api.Tests.TestDoubles;

public class TestSinkLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentBag<LogEntry> _entries = new();

    public IReadOnlyCollection<LogEntry> Entries => _entries;

    public ILogger CreateLogger(string categoryName)
    {
        return new TestSinkLogger(categoryName, this);
    }

    public void Clear()
    {
        _entries.Clear();
    }

    public void AddEntry(LogEntry entry)
    {
        _entries.Add(entry);
    }

    public void Dispose()
    {
        _entries.Clear();
        GC.SuppressFinalize(this);
    }

    private sealed class TestSinkLogger : ILogger
    {
        private readonly string _categoryName;
        private readonly TestSinkLoggerProvider _provider;

        public TestSinkLogger(string categoryName, TestSinkLoggerProvider provider)
        {
            _categoryName = categoryName;
            _provider = provider;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            return NullScope.Instance;
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var formatted = formatter(state, exception);
            var structuredProps = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

            if (state is IEnumerable<KeyValuePair<string, object?>> kvps)
            {
                foreach (var kvp in kvps)
                {
                    structuredProps[kvp.Key] = kvp.Value;
                }
            }

            _provider.AddEntry(new LogEntry(
                _categoryName,
                logLevel,
                eventId,
                formatted,
                exception,
                exception?.Message,
                exception?.ToString(),
                structuredProps));
        }
    }

    private sealed class NullScope : IDisposable
    {
        public static NullScope Instance { get; } = new();
        public void Dispose() { }
    }
}

public record LogEntry(
    string Category,
    LogLevel Level,
    EventId EventId,
    string FormattedMessage,
    Exception? Exception,
    string? ExceptionMessage,
    string? ExceptionToString,
    IReadOnlyDictionary<string, object?> StructuredProperties);
