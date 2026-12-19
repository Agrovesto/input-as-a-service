using Agrovesto.Backend.API.Hosting;
using Moq;
using Serilog.Core;
using Serilog.Events;
using Serilog.Parsing;
using System.Diagnostics;

namespace Agrovesto.Backend.InputFinancing.Tests;

public sealed class ActivityTraceEnricherTests
{
    [Fact]
    public void Enrich_DoesNotAddTracePropertiesWithoutAnActiveActivity()
    {
        var previousActivity = Activity.Current;
        Activity.Current = null;

        try
        {
            var logEvent = CreateLogEvent();
            var enricher = new ActivityTraceEnricher();
            var factory = CreatePropertyFactory();

            enricher.Enrich(logEvent, factory.Object);

            Assert.DoesNotContain("trace_id", logEvent.Properties.Keys);
            Assert.DoesNotContain("span_id", logEvent.Properties.Keys);
        }
        finally
        {
            Activity.Current = previousActivity;
        }
    }

    [Fact]
    public void Enrich_AddsTraceAndSpanIdentifiersFromTheCurrentActivity()
    {
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "input-financing-tests",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                ActivitySamplingResult.AllDataAndRecorded
        };
        ActivitySource.AddActivityListener(listener);
        using var source = new ActivitySource("input-financing-tests");
        using var activity = source.StartActivity("request");

        Assert.NotNull(activity);

        var logEvent = CreateLogEvent();
        var enricher = new ActivityTraceEnricher();

        enricher.Enrich(logEvent, CreatePropertyFactory().Object);

        Assert.Equal(activity!.TraceId.ToHexString(), logEvent.Properties["trace_id"].ToString().Trim('"'));
        Assert.Equal(activity.SpanId.ToHexString(), logEvent.Properties["span_id"].ToString().Trim('"'));
    }

    private static LogEvent CreateLogEvent()
    {
        var template = new MessageTemplateParser().Parse("test event");
        return new LogEvent(
            DateTimeOffset.UtcNow,
            LogEventLevel.Information,
            exception: null,
            template,
            Array.Empty<LogEventProperty>());
    }

    private static Mock<ILogEventPropertyFactory> CreatePropertyFactory()
    {
        var factory = new Mock<ILogEventPropertyFactory>();
        factory
            .Setup(propertyFactory => propertyFactory.CreateProperty(
                It.IsAny<string>(),
                It.IsAny<object?>(),
                It.IsAny<bool>()))
            .Returns((string name, object? value, bool _) =>
                new LogEventProperty(name, new ScalarValue(value)));

        return factory;
    }
}
