
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using VaultSharp.Extensions.Configuration;
using VaultSharp.V1.AuthMethods;
using VaultSharp.V1.AuthMethods.AppRole;
using Agrovesto.Backend.API.Vault;

namespace Agrovesto.Backend.API.Hosting;

/// <summary>
/// Resolves Vault's KV mount/path and AppRole credentials without placing credentials in source control.
/// </summary>
public sealed record VaultConfigurationSettings(
    bool Enabled,
    string ServiceName,
    string MountPoint,
    string SecretPath,
    string? Address,
    string? RoleId,
    string? SecretId,
    string AuthMethod = "approle",
    string? AwsRole = null,
    string? AwsRegion = null,
    string? AwsIamServerId = null)
{
    public static VaultConfigurationSettings Resolve(
        IConfiguration configuration,
        string environmentName,
        string serviceName)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentName);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);

        var enabledSetting = configuration["Vault:Enabled"];

        var isDevelopment =
            environmentName.Equals("Development", StringComparison.OrdinalIgnoreCase)
            || environmentName.Equals("dev", StringComparison.OrdinalIgnoreCase);

        var enabled = enabledSetting is null
            ? !isDevelopment
            : bool.TryParse(enabledSetting, out var configuredEnabled)
                ? configuredEnabled
                : throw new InvalidOperationException(
                    "Vault:Enabled must be either true or false.");

        var resolvedServiceName = configuration["Vault:ServiceName"];

        if (string.IsNullOrWhiteSpace(resolvedServiceName))
        {
            resolvedServiceName = serviceName;
        }

        // Support both deployment environment variables and appsettings configuration.
        var mountPoint = (
            configuration["VAULT_KV_MOUNT"]
            ?? configuration["Vault:MountPoint"]
            ?? "kv"
        ).Trim('/');

        if (string.IsNullOrWhiteSpace(mountPoint))
        {
            throw new InvalidOperationException(
                "Vault:MountPoint or VAULT_KV_MOUNT cannot be empty.");
        }

        var configuredEnvironment = configuration["Vault:Environment"];

        var environmentSegment = NormalizeEnvironment(
            string.IsNullOrWhiteSpace(configuredEnvironment)
                ? environmentName
                : configuredEnvironment);

        // Prefer the deployment environment variable.
        // Fall back to the standard .NET Vault configuration key.
        var configuredPath =
            configuration["VAULT_SECRET_PATH"]
            ?? configuration["Vault:SecretPath"];

        // Use appsettings (plural) consistently.
        var fullPath = string.IsNullOrWhiteSpace(configuredPath)
            ? $"{mountPoint}/{resolvedServiceName}/{environmentSegment}/appsettings"
            : configuredPath.Trim('/');

        // VaultSharp accepts the KV mount and logical path separately.
        // Accept both:
        // kv/input-financing/staging/appsettings
        // input-financing/staging/appsettings
        var mountPrefix = $"{mountPoint}/";

        var logicalPath = fullPath.StartsWith(
            mountPrefix,
            StringComparison.OrdinalIgnoreCase)
                ? fullPath[mountPrefix.Length..]
                : fullPath;

        if (string.IsNullOrWhiteSpace(logicalPath))
        {
            throw new InvalidOperationException(
                "Vault:SecretPath must identify a secret within the configured mount.");
        }

        var address =
            configuration["VAULT_ADDR"]
            ?? configuration["Vault:Address"];

        var authMethod = (
            configuration["VAULT_AUTH_METHOD"]
            ?? configuration["Vault:AuthMethod"]
            ?? "approle").Trim().ToLowerInvariant();
        var awsRole =
            configuration["VAULT_AWS_ROLE"]
            ?? configuration["Vault:AwsRole"]
            ?? resolvedServiceName;
        var awsRegion =
            configuration["VAULT_AWS_REGION"]
            ?? configuration["Vault:AwsRegion"]
            ?? configuration["AWS_REGION"];
        var awsIamServerId =
            configuration["VAULT_AWS_IAM_SERVER_ID"]
            ?? configuration["Vault:AwsIamServerId"];

        var roleId =
            configuration["VAULT_ROLE_ID"]
            ?? configuration["Vault:RoleId"];

        var secretId =
            configuration["VAULT_SECRET_ID"]
            ?? configuration["Vault:SecretId"];

        if (authMethod is not ("approle" or "aws"))
            throw new InvalidOperationException("Vault:AuthMethod must be either 'approle' or 'aws'.");

        if (enabled)
        {
            if (string.IsNullOrWhiteSpace(address))
                throw new InvalidOperationException("Vault is enabled, but VAULT_ADDR (or Vault:Address) is not configured.");

            if (authMethod == "aws")
            {
                if (string.IsNullOrWhiteSpace(awsRole))
                    throw new InvalidOperationException("VAULT_AWS_ROLE (or Vault:AwsRole) is required for AWS IAM authentication.");
                if (string.IsNullOrWhiteSpace(awsRegion))
                    throw new InvalidOperationException("VAULT_AWS_REGION (or AWS_REGION) is required for AWS IAM authentication.");
                if (string.IsNullOrWhiteSpace(awsIamServerId))
                    throw new InvalidOperationException("VAULT_AWS_IAM_SERVER_ID is required for AWS IAM authentication.");
            }
            else if (string.IsNullOrWhiteSpace(roleId) || string.IsNullOrWhiteSpace(secretId))
                throw new InvalidOperationException("Vault AppRole is enabled, but VAULT_ROLE_ID and VAULT_SECRET_ID are not configured.");
        }

        return new VaultConfigurationSettings(
            enabled, resolvedServiceName, mountPoint, logicalPath, address, roleId, secretId,
            authMethod, awsRole, awsRegion, awsIamServerId);
    }

    public static VaultConfigurationSettings AddTo(
        WebApplicationBuilder builder,
        string serviceName)
    {
        var settings = Resolve(
            builder.Configuration,
            builder.Environment.EnvironmentName,
            serviceName);

        if (!settings.Enabled)
        {
            return settings;
        }

        IAuthMethodInfo authMethod = settings.AuthMethod.Equals("aws", StringComparison.OrdinalIgnoreCase)
            ? VaultAwsIamAuth.Create(settings.Address!, settings.AwsRole!, settings.AwsRegion!, settings.AwsIamServerId!)
            : new AppRoleAuthMethodInfo(settings.RoleId!, settings.SecretId!);

        ((IConfigurationBuilder)builder.Configuration).AddVaultConfiguration(
            () => new VaultOptions(settings.Address!, authMethod,
                reloadOnChange: true, reloadCheckIntervalSeconds: 60),
            settings.SecretPath, settings.MountPoint);

        return settings;
    }

    private static string NormalizeEnvironment(string environmentName) =>
        environmentName.ToLowerInvariant() switch
        {
            "production" or "prod" => "prod",
            "development" or "dev" or "staging" => "staging",
            var value => value
        };
}