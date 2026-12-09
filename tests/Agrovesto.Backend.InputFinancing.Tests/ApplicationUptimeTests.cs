using Agrovesto.Backend.API.Hosting;

namespace Agrovesto.Backend.InputFinancing.Tests;

public sealed class ApplicationUptimeTests
{
    [Fact]
    public void UptimeSeconds_UsesMonotonicElapsedTime()
    {
        var clock = new ManualTimeProvider();
        using var uptime = new ApplicationUptime(clock);

        clock.Advance(TimeSpan.FromSeconds(90));

        Assert.Equal(90, uptime.UptimeSeconds);
        Assert.Equal(TimeSpan.FromSeconds(90), uptime.Uptime);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _timestamp;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _timestamp;

        public void Advance(TimeSpan elapsed) => _timestamp += elapsed.Ticks;
    }
}
