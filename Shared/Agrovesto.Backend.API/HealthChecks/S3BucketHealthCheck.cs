using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Agrovesto.Backend.API.HealthChecks;

/// <summary>
/// Checks S3 using the registered AWS SDK client so it follows the same role-based credential
/// chain as application requests.
/// </summary>
public sealed class S3BucketHealthCheck(IAmazonS3 s3, IConfiguration configuration) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var bucketName = configuration["AWS:BucketName"];
        if (string.IsNullOrWhiteSpace(bucketName))
        {
            return HealthCheckResult.Degraded("AWS:BucketName is not configured.");
        }

        try
        {
            await s3.GetBucketLocationAsync(
                new GetBucketLocationRequest { BucketName = bucketName },
                cancellationToken);

            return HealthCheckResult.Healthy("AWS S3 bucket is accessible.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            return HealthCheckResult.Degraded("AWS S3 bucket is unavailable.", exception);
        }
    }
}
