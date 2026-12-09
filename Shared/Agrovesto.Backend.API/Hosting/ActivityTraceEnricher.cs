using Serilog.Core;
using Serilog.Events;
using System.Diagnostics;

namespace Agrovesto.Backend.API.Hosting;

public sealed class ActivityTraceEnricher : ILogEventEnricher
{
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        var activity = Activity.Current;
        if (activity is null)
        {
            return;
        }

        if (activity.TraceId != default)
        {
            logEvent.AddOrUpdateProperty(propertyFactory.CreateProperty("trace_id", activity.TraceId.ToHexString()));
        }

        if (activity.SpanId != default)
        {
            logEvent.AddOrUpdateProperty(propertyFactory.CreateProperty("span_id", activity.SpanId.ToHexString()));
        }
    }
}
