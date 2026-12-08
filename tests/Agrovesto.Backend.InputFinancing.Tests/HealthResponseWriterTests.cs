using Agrovesto.Backend.API.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using System.Text.Json;

namespace Agrovesto.Backend.InputFinancing.Tests;

public sealed class HealthResponseWriterTests
{
    [Fact]
    public async Task WriteAsync_ReturnsStatusChecksAndUptime()
    {
        var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(TimeProvider.System)
            .AddSingleton<ApplicationUptime>()
            .BuildServiceProvider();
        await using var serviceProvider = services;
        var context = new DefaultHttpContext
        {
            RequestServices = serviceProvider
        };
        await using var responseBody = new MemoryStream();
        context.Response.Body = responseBody;

        var report = new HealthReport(
            new Dictionary<string, HealthReportEntry>
            {
                ["database"] = new HealthReportEntry(
                    HealthStatus.Healthy,
                    description: "Database reachable",
                    duration: TimeSpan.FromMilliseconds(4),
                    exception: null,
                    data: new Dictionary<string, object>(),
                    tags: ["ready"])
            },
            HealthStatus.Healthy,
            TimeSpan.FromMilliseconds(5));

        await HealthResponseWriter.WriteAsync(context, report);

        Assert.Equal("application/json; charset=utf-8", context.Response.ContentType);
        responseBody.Position = 0;
        using var document = await JsonDocument.ParseAsync(responseBody);
        var root = document.RootElement;

        Assert.Equal("healthy", root.GetProperty("status").GetString());
        Assert.True(root.GetProperty("uptimeSeconds").GetDouble() >= 0);
        Assert.Equal("database", root.GetProperty("checks")[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task WriteUptimeAsync_ReturnsAStandaloneUptimeResponse()
    {
        var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(TimeProvider.System)
            .AddSingleton<ApplicationUptime>()
            .BuildServiceProvider();
        await using var serviceProvider = services;
        var context = new DefaultHttpContext
        {
            RequestServices = serviceProvider
        };
        await using var responseBody = new MemoryStream();
        context.Response.Body = responseBody;

        await HealthResponseWriter.WriteUptimeAsync(context);

        Assert.Equal("application/json; charset=utf-8", context.Response.ContentType);
        responseBody.Position = 0;
        using var document = await JsonDocument.ParseAsync(responseBody);
        Assert.Equal("healthy", document.RootElement.GetProperty("status").GetString());
        Assert.True(document.RootElement.GetProperty("uptimeSeconds").GetDouble() >= 0);
    }
}
