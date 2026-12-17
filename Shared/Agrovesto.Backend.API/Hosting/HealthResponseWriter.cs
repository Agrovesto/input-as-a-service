using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using System.Text.Json;

namespace Agrovesto.Backend.API.Hosting;

public static class HealthResponseWriter
{
    public static async Task WriteUptimeAsync(HttpContext context)
    {
        context.Response.ContentType = "application/json; charset=utf-8";
        var uptime = context.RequestServices.GetRequiredService<ApplicationUptime>();
        var environment = context.RequestServices.GetService<IHostEnvironment>();
        var response = new
        {
            status = "Healthy",
            service = Environment.GetEnvironmentVariable("OTEL_SERVICE_NAME") ?? "input-api",
            version = Environment.GetEnvironmentVariable("OTEL_SERVICE_VERSION") ?? "unknown",
            environment = environment?.EnvironmentName
                ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
                ?? "Unknown",
            timestamp = DateTimeOffset.UtcNow.ToString("O"),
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
        context.Response.Headers.CacheControl = "no-store";
        var uptime = context.RequestServices.GetRequiredService<ApplicationUptime>();
        var environment = context.RequestServices.GetService<IHostEnvironment>();

        var response = new
        {
            status = report.Status.ToString(),
            ready = report.Entries.Count > 0 && report.Status != HealthStatus.Unhealthy,
            service = Environment.GetEnvironmentVariable("OTEL_SERVICE_NAME") ?? "input-api",
            version = Environment.GetEnvironmentVariable("OTEL_SERVICE_VERSION") ?? "unknown",
            environment = environment?.EnvironmentName
                ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
                ?? "Unknown",
            timestamp = DateTimeOffset.UtcNow.ToString("O"),
            uptimeSeconds = Math.Round(uptime.UptimeSeconds, 3),
            totalDurationMs = Math.Round(report.TotalDuration.TotalMilliseconds, 2),
            checks = report.Entries.Select(entry => new
            {
                name = entry.Key,
                status = entry.Value.Status.ToString(),
                description = entry.Value.Status == HealthStatus.Healthy
                    ? "Check passed"
                    : "Check requires attention",
                durationMs = Math.Round(entry.Value.Duration.TotalMilliseconds, 2)
            })
        };

        await JsonSerializer.SerializeAsync(
            context.Response.Body,
            response,
            cancellationToken: context.RequestAborted);
    }
}
