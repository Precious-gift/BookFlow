using System.Collections.Concurrent;

namespace BookFlow.Api.Logging;

public class RedactingLoggerFactory : ILoggerFactory
{
    private readonly ILoggerFactory _innerFactory;
    private readonly ConcurrentDictionary<string, ILogger> _loggers = new(StringComparer.Ordinal);

    public RedactingLoggerFactory(ILoggerFactory innerFactory)
    {
        _innerFactory = innerFactory;
    }

    public void AddProvider(ILoggerProvider provider)
    {
        _innerFactory.AddProvider(provider);
        _loggers.Clear();
    }

    public ILogger CreateLogger(string categoryName)
    {
        return _loggers.GetOrAdd(categoryName, name =>
        {
            var inner = _innerFactory.CreateLogger(name);
            return new RedactingLogger(inner);
        });
    }

    public void Dispose()
    {
        _loggers.Clear();
        _innerFactory.Dispose();
        GC.SuppressFinalize(this);
    }
}
