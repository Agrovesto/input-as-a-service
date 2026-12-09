using Amazon;
using Amazon.Extensions.NETCore.Setup;
using Microsoft.Extensions.Configuration;

namespace Agrovesto.Backend.API.Hosting;

/// <summary>
/// Creates AWS options without binding application-configured access keys or pinning an IAM role ARN.
/// AWS SDK clients use the standard credential provider chain, which resolves the role attached to
/// the current runtime (ECS task role, EC2 instance profile, or a developer profile locally). This
/// lets each environment supply a different role without changing application code.
/// </summary>
public static class AwsRoleBasedOptions
{
    public static AWSOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        // Intentionally do not call IConfiguration.GetAWSOptions(): that binds AWS:AccessKey
        // and AWS:SecretKey when present, which would bypass the runtime role.
        var options = new AWSOptions();
        var regionName = configuration["AWS:Region"];
        if (string.IsNullOrWhiteSpace(regionName))
        {
            regionName = configuration["AWS_REGION"];
        }
        if (string.IsNullOrWhiteSpace(regionName))
        {
            regionName = Environment.GetEnvironmentVariable("AWS_REGION");
        }

        if (!string.IsNullOrWhiteSpace(regionName))
        {
            options.Region = RegionEndpoint.GetBySystemName(regionName.Trim());
        }

        return options;
    }
}
