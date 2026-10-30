using System.Diagnostics.Metrics;

namespace Agrovesto.Backend.API.Hosting;

/// <summary>
/// Exposes process uptime to health responses and Prometheus through the OpenTelemetry meter.
/// </summary>
public sealed class ApplicationUptime : IDisposable
{
    public const string MeterName = "Agrovesto.InputFinancing.Runtime";

    private readonly TimeProvider _timeProvider;
    private readonly long _startedAtTimestamp;
    private readonly Meter _meter;

    public ApplicationUptime(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
        _startedAtTimestamp = timeProvider.GetTimestamp();
        _meter = new Meter(MeterName);
        _meter.CreateObservableGauge(
            "service.uptime",
            () => Uptime.TotalSeconds,
            unit: "s",
            description: "Elapsed time since this service process started.");
    }

    public TimeSpan Uptime => _timeProvider.GetElapsedTime(_startedAtTimestamp);

    public double UptimeSeconds => Math.Max(0, Uptime.TotalSeconds);

    public void Dispose() => _meter.Dispose();
}
