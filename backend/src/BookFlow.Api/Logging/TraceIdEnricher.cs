using System.Diagnostics;
using Serilog.Core;
using Serilog.Events;

namespace BookFlow.Api.Logging;

/// <summary>
/// Serilog enricher that captures the current activity or diagnostic trace identifier.
/// </summary>
public class TraceIdEnricher : ILogEventEnricher
{
    public const string TraceIdPropertyName = "TraceId";

    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        var traceId = Activity.Current?.Id;
        if (!string.IsNullOrEmpty(traceId))
        {
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty(TraceIdPropertyName, traceId));
        }
    }
}

