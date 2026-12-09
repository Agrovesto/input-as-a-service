using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using System.Text.Json;

namespace Agrovesto.Backend.API.Hosting;

public static class HealthResponseWriter
{
    public static async Task WriteUptimeAsync(HttpContext context)
    {
        context.Response.ContentType = "application/json; charset=utf-8";
        var uptime = context.RequestServices.GetRequiredService<ApplicationUptime>();
        var response = new
        {
            status = "healthy",
            uptimeSeconds = Math.Round(uptime.UptimeSeconds, 3)
        };

        await JsonSerializer.SerializeAsync(
            context.Response.Body,
            response,
            cancellationToken: context.RequestAborted);
    }

    public static async Task WriteAsync(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json; charset=utf-8";
        var uptime = context.RequestServices.GetRequiredService<ApplicationUptime>();

        var response = new
        {
            status = report.Status.ToString().ToLowerInvariant(),
            uptimeSeconds = Math.Round(uptime.UptimeSeconds, 3),
            totalDurationMilliseconds = Math.Round(report.TotalDuration.TotalMilliseconds, 2),
            checks = report.Entries.Select(entry => new
            {
                name = entry.Key,
                status = entry.Value.Status.ToString().ToLowerInvariant(),
                description = entry.Value.Description,
                durationMilliseconds = Math.Round(entry.Value.Duration.TotalMilliseconds, 2)
            })
        };

        await JsonSerializer.SerializeAsync(
            context.Response.Body,
            response,
            cancellationToken: context.RequestAborted);
    }
}
