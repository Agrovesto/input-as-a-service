
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using VaultSharp.Extensions.Configuration;
using VaultSharp.V1.AuthMethods.AppRole;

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
    string? SecretId)
{
    public static VaultConfigurationSettings Resolve(
        IConfiguration configuration,
        string environmentName,
        string serviceName)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentException.ThrowIfNullOrWhiteSpace(environmentName);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);

        var isDevelopment = IsDevelopment(environmentName);
        var enabled = ResolveEnabled(configuration["Vault:Enabled"], isDevelopment);
        var resolvedServiceName = ResolveServiceName(configuration, serviceName);
        var mountPoint = ResolveMountPoint(configuration);
        var environmentSegment = NormalizeEnvironment(
            ResolveEnvironment(configuration, environmentName));
        var logicalPath = ResolveLogicalPath(
            configuration,
            mountPoint,
            resolvedServiceName,
            environmentSegment);

        var address = GetConfiguredValue(configuration, "VAULT_ADDR", "Vault:Address");
        var roleId = GetConfiguredValue(configuration, "VAULT_ROLE_ID", "Vault:RoleId");
        var secretId = GetConfiguredValue(configuration, "VAULT_SECRET_ID", "Vault:SecretId");
        ValidateCredentials(enabled, address, roleId, secretId);

        return new VaultConfigurationSettings(
            enabled,
            resolvedServiceName,
            mountPoint,
            logicalPath,
            address,
            roleId,
            secretId);
    }

    private static bool IsDevelopment(string environmentName) =>
        environmentName.Equals("Development", StringComparison.OrdinalIgnoreCase)
        || environmentName.Equals("dev", StringComparison.OrdinalIgnoreCase);

    private static bool ResolveEnabled(string? configuredValue, bool isDevelopment)
    {
        if (configuredValue is null)
        {
            return !isDevelopment;
        }

        if (!bool.TryParse(configuredValue, out var enabled))
        {
            throw new InvalidOperationException("Vault:Enabled must be either true or false.");
        }

        return enabled;
    }

    private static string ResolveServiceName(IConfiguration configuration, string serviceName)
    {
        var configuredName = configuration["Vault:ServiceName"];
        return string.IsNullOrWhiteSpace(configuredName) ? serviceName : configuredName;
    }

    private static string ResolveMountPoint(IConfiguration configuration)
    {
        var mountPoint = (
            configuration["VAULT_KV_MOUNT"]
            ?? configuration["Vault:MountPoint"]
            ?? "kv").Trim('/');

        if (string.IsNullOrWhiteSpace(mountPoint))
        {
            throw new InvalidOperationException(
                "Vault:MountPoint or VAULT_KV_MOUNT cannot be empty.");
        }

        return mountPoint;
    }

    private static string ResolveEnvironment(IConfiguration configuration, string environmentName)
    {
        var configuredEnvironment = configuration["Vault:Environment"];
        return string.IsNullOrWhiteSpace(configuredEnvironment)
            ? environmentName
            : configuredEnvironment;
    }

    private static string ResolveLogicalPath(
        IConfiguration configuration,
        string mountPoint,
        string serviceName,
        string environmentSegment)
    {
        var configuredPath = configuration["VAULT_SECRET_PATH"]
            ?? configuration["Vault:SecretPath"];
        var fullPath = string.IsNullOrWhiteSpace(configuredPath)
            ? $"{mountPoint}/{serviceName}/{environmentSegment}/appsettings"
            : configuredPath.Trim('/');

        var mountPrefix = $"{mountPoint}/";
        string logicalPath;
        if (fullPath.Equals(mountPoint, StringComparison.OrdinalIgnoreCase))
        {
            logicalPath = string.Empty;
        }
        else if (fullPath.StartsWith(mountPrefix, StringComparison.OrdinalIgnoreCase))
        {
            logicalPath = fullPath[mountPrefix.Length..];
        }
        else
        {
            logicalPath = fullPath;
        }

        if (string.IsNullOrWhiteSpace(logicalPath))
        {
            throw new InvalidOperationException(
                "Vault:SecretPath must identify a secret within the configured mount.");
        }

        return logicalPath;
    }

    private static string? GetConfiguredValue(
        IConfiguration configuration,
        string environmentVariableKey,
        string configurationKey) =>
        configuration[environmentVariableKey] ?? configuration[configurationKey];

    private static void ValidateCredentials(
        bool enabled,
        string? address,
        string? roleId,
        string? secretId)
    {
        if (!enabled)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(address))
        {
            throw new InvalidOperationException(
                "Vault is enabled, but VAULT_ADDR (or Vault:Address) is not configured.");
        }

        if (string.IsNullOrWhiteSpace(roleId) || string.IsNullOrWhiteSpace(secretId))
        {
            throw new InvalidOperationException(
                "Vault AppRole is enabled, but VAULT_ROLE_ID and VAULT_SECRET_ID are not configured.");
        }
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

        ((IConfigurationBuilder)builder.Configuration).AddVaultConfiguration(
            () => new VaultOptions(
                settings.Address!,
                new AppRoleAuthMethodInfo(
                    settings.RoleId!,
                    settings.SecretId!),
                reloadOnChange: true,
                reloadCheckIntervalSeconds: 60),
            settings.SecretPath,
            settings.MountPoint);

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