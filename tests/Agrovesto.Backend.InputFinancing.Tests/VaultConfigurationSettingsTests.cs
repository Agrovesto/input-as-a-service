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
            ["Vault:SecretPath"] = "kv/input-financing/staging/appsetting",
            ["Vault:Address"] = "https://vault.example.internal",
            ["VAULT_ROLE_ID"] = "role-id",
            ["VAULT_SECRET_ID"] = "secret-id"
        });

        var settings = VaultConfigurationSettings.Resolve(configuration, "Staging", "input-financing");

        Assert.True(settings.Enabled);
        Assert.Equal("input-financing", settings.ServiceName);
        Assert.Equal("kv", settings.MountPoint);
        Assert.Equal("input-financing/staging/appsetting", settings.SecretPath);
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

        var settings = VaultConfigurationSettings.Resolve(configuration, "Production", "input-financing");

        Assert.Equal("input-financing/prod/appsetting", settings.SecretPath);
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
        Assert.Equal("input-financing/staging/appsetting", settings.SecretPath);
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
            VaultConfigurationSettings.Resolve(configuration, "Staging", "input-financing"));

        Assert.Contains("VAULT_ROLE_ID", exception.Message);
        Assert.DoesNotContain("secret-id", exception.Message);
    }

    private static IConfiguration CreateConfiguration(Dictionary<string, string?> values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
}
