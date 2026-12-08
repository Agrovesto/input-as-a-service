using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using Agrovesto.Backend.Infrastructure.Logic.Services;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using System.Net.Http;

namespace Agrovesto.Backend.API.HealthChecks;

/// <summary>
/// Health-check-safe subset of Vault configuration. Credentials are deliberately not retained here.
/// </summary>
public sealed record VaultEndpointHealthCheckOptions(bool Enabled, string? Address);

/// <summary>
/// Verifies the configured distributed cache can answer a read without changing application data.
/// In Development this checks the in-memory fallback; otherwise it checks Redis.
/// </summary>
public sealed class DistributedCacheHealthCheck(IDistributedCache cache) : IHealthCheck
{
    private const string ProbeKey = "nomaos:health:cache-probe";

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await cache.GetAsync(ProbeKey, cancellationToken);
            return HealthCheckResult.Healthy("Distributed cache is reachable.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return HealthCheckResult.Unhealthy("Distributed cache is unavailable.", exception);
        }
    }
}

/// <summary>
/// Probes Vault's unauthenticated health endpoint. Secret values and Vault credentials are never
/// included in the health response.
/// </summary>
public sealed class VaultEndpointHealthCheck(
    VaultEndpointHealthCheckOptions options,
    IHttpClientFactory httpClientFactory) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        if (!options.Enabled)
        {
            return HealthCheckResult.Healthy("Vault is disabled for this environment.");
        }

        if (string.IsNullOrWhiteSpace(options.Address))
        {
            return HealthCheckResult.Unhealthy("Vault is enabled but its address is not configured.");
        }

        var healthUrl = $"{options.Address.TrimEnd('/')}/v1/sys/health?standbyok=true&perfstandbyok=true";

        try
        {
            using var response = await httpClientFactory
                .CreateClient("health")
                .GetAsync(healthUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            if (response.IsSuccessStatusCode)
            {
                return HealthCheckResult.Healthy("Vault is reachable and healthy.");
            }

            return HealthCheckResult.Unhealthy(
                $"Vault health endpoint returned HTTP {(int)response.StatusCode}.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return HealthCheckResult.Unhealthy("Vault health endpoint could not be reached.", exception);
        }
    }
}

/// <summary>
/// Verifies that the configured SNS outbox topic is accessible to the service task role.
/// </summary>
public sealed class SnsTopicHealthCheck(
    IAmazonSimpleNotificationService sns,
    IOptions<OutboxOptions> outboxOptions,
    IHostEnvironment environment) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var topicArn = outboxOptions.Value.TopicArn;
        if (string.IsNullOrWhiteSpace(topicArn))
        {
            if (environment.IsDevelopment()
                || environment.EnvironmentName.Equals("dev", StringComparison.OrdinalIgnoreCase))
            {
                return HealthCheckResult.Healthy("SNS outbox is not configured in Development.");
            }

            return HealthCheckResult.Unhealthy("Outbox:TopicArn is not configured.");
        }

        try
        {
            await sns.GetTopicAttributesAsync(
                new GetTopicAttributesRequest { TopicArn = topicArn },
                cancellationToken);

            return HealthCheckResult.Healthy("SNS outbox topic is accessible.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return HealthCheckResult.Unhealthy("SNS outbox topic is unavailable.", exception);
        }
    }
}
