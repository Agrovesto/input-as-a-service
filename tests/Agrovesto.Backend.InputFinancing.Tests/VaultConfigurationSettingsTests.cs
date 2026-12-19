
using Agrovesto.Backend.API.Hosting;
using Microsoft.Extensions.Configuration;

namespace Agrovesto.Backend.InputFinancing.Tests;

public sealed class VaultConfigurationSettingsTests
{
    [Fact]
    public void Resolve_UsesServiceScopedStagingPathAndStripsKvMountPrefix()
    {
        var configuration = CreateConfiguration(new Dictionary<string, string?>
        {
            ["Vault:SecretPath"] = "kv/input-financing/staging/appsettings",
            ["Vault:Address"] = "https://vault.example.internal",
            ["VAULT_ROLE_ID"] = "role-id",
            ["VAULT_SECRET_ID"] = "secret-id"
        });

        var settings = VaultConfigurationSettings.Resolve(
            configuration,
            "Staging",
            "input-financing");

        Assert.True(settings.Enabled);
        Assert.Equal("input-financing", settings.ServiceName);
        Assert.Equal("kv", settings.MountPoint);
        Assert.Equal("input-financing/staging/appsettings", settings.SecretPath);
        Assert.Equal("https://vault.example.internal", settings.Address);
    }

    [Fact]
    public void Resolve_DefaultsToNormalizedEnvironmentAndServiceScopedPath()
    {
        var configuration = CreateConfiguration(new Dictionary<string, string?>
        {
            ["Vault:Address"] = "https://vault.example.internal",
            ["VAULT_ROLE_ID"] = "role-id",
            ["VAULT_SECRET_ID"] = "secret-id"
        });

        var settings = VaultConfigurationSettings.Resolve(
            configuration,
            "Production",
            "input-financing");

        Assert.Equal("input-financing/prod/appsettings", settings.SecretPath);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("dev")]
    public void Resolve_DisablesVaultByDefaultInDevelopment(string environmentName)
    {
        var settings = VaultConfigurationSettings.Resolve(
            new ConfigurationBuilder().Build(),
            environmentName,
            "input-financing");

        Assert.False(settings.Enabled);
        Assert.Equal("input-financing/staging/appsettings", settings.SecretPath);
    }

    [Fact]
    public void Resolve_UsesDeploymentVaultEnvironmentVariables()
    {
        var configuration = CreateConfiguration(new Dictionary<string, string?>
        {
            ["VAULT_ADDR"] = "http://agrovesto-vault:8200",
            ["VAULT_KV_MOUNT"] = "kv",
            ["VAULT_SECRET_PATH"] = "input-financing/staging/appsettings",
            ["VAULT_ROLE_ID"] = "role-id",
            ["VAULT_SECRET_ID"] = "secret-id"
        });

        var settings = VaultConfigurationSettings.Resolve(
            configuration,
            "Staging",
            "input-financing");

        Assert.True(settings.Enabled);
        Assert.Equal("kv", settings.MountPoint);
        Assert.Equal("input-financing/staging/appsettings", settings.SecretPath);
        Assert.Equal("http://agrovesto-vault:8200", settings.Address);
        Assert.Equal("role-id", settings.RoleId);
        Assert.Equal("secret-id", settings.SecretId);
    }

    [Fact]
    public void Resolve_UsesDeploymentVariablesBeforeVaultConfigurationValues()
    {
        var configuration = CreateConfiguration(new Dictionary<string, string?>
        {
            ["Vault:MountPoint"] = "old-kv",
            ["Vault:SecretPath"] = "old-service/staging/appsettings",
            ["VAULT_KV_MOUNT"] = "kv",
            ["VAULT_SECRET_PATH"] = "input-financing/staging/appsettings",
            ["Vault:Address"] = "https://vault.example.internal",
            ["VAULT_ROLE_ID"] = "role-id",
            ["VAULT_SECRET_ID"] = "secret-id"
        });

        var settings = VaultConfigurationSettings.Resolve(
            configuration,
            "Staging",
            "input-financing");

        Assert.Equal("kv", settings.MountPoint);
        Assert.Equal("input-financing/staging/appsettings", settings.SecretPath);
    }

    [Fact]
    public void Resolve_UsesConfiguredVaultServiceName()
    {
        var configuration = CreateConfiguration(new Dictionary<string, string?>
        {
            ["Vault:ServiceName"] = "input-financing",
            ["Vault:Address"] = "https://vault.example.internal",
            ["VAULT_ROLE_ID"] = "role-id",
            ["VAULT_SECRET_ID"] = "secret-id"
        });

        var settings = VaultConfigurationSettings.Resolve(
            configuration,
            "Staging",
            "input-api");

        Assert.Equal("input-financing", settings.ServiceName);
        Assert.Equal("input-financing/staging/appsettings", settings.SecretPath);
    }

    [Fact]
    public void Resolve_FailsFastWhenEnabledWithoutAppRoleCredentials()
    {
        var configuration = CreateConfiguration(new Dictionary<string, string?>
        {
            ["Vault:Enabled"] = "true",
            ["Vault:Address"] = "https://vault.example.internal"
        });

        var exception = Assert.Throws<InvalidOperationException>(() =>
            VaultConfigurationSettings.Resolve(
                configuration,
                "Staging",
                "input-financing"));

        Assert.Contains("VAULT_ROLE_ID", exception.Message);
        Assert.DoesNotContain("secret-id", exception.Message);
    }


    [Fact]
    public void Resolve_AwsIamUsesTaskRoleWithoutAppRoleCredentials()
    {
        var configuration = CreateConfiguration(new Dictionary<string, string?>
        {
            ["Vault:SecretPath"] = "kv/input-financing/prod/appsetting",
            ["Vault:Address"] = "https://vault.example.internal",
            ["VAULT_AUTH_METHOD"] = "aws",
            ["VAULT_AWS_ROLE"] = "input",
            ["VAULT_AWS_REGION"] = "eu-west-1",
            ["VAULT_AWS_IAM_SERVER_ID"] = "agrovesto-prod-vault"
        });

        var settings = VaultConfigurationSettings.Resolve(configuration, "Production", "input-financing");

        Assert.True(settings.Enabled);
        Assert.Equal("aws", settings.AuthMethod);
        Assert.Equal("input", settings.AwsRole);
        Assert.Equal("eu-west-1", settings.AwsRegion);
        Assert.Equal("agrovesto-prod-vault", settings.AwsIamServerId);
        Assert.Null(settings.RoleId);
        Assert.Null(settings.SecretId);
        Assert.Equal("input-financing/prod/appsetting", settings.SecretPath);
    }

    [Fact]
    public void Resolve_AwsIamFailsClosedWhenServerIdIsMissing()
    {
        var configuration = CreateConfiguration(new Dictionary<string, string?>
        {
            ["Vault:SecretPath"] = "input-financing/prod/appsetting",
            ["Vault:Address"] = "https://vault.example.internal",
            ["VAULT_AUTH_METHOD"] = "aws",
            ["VAULT_AWS_ROLE"] = "input",
            ["VAULT_AWS_REGION"] = "eu-west-1"
        });

        var exception = Assert.Throws<InvalidOperationException>(() =>
            VaultConfigurationSettings.Resolve(configuration, "Production", "input-financing"));

        Assert.Contains("VAULT_AWS_IAM_SERVER_ID", exception.Message);
    }

    private static IConfiguration CreateConfiguration(
        Dictionary<string, string?> values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
}
