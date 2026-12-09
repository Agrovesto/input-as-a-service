using Agrovesto.Backend.API.Hosting;
using Amazon;
using Microsoft.Extensions.Configuration;

namespace Agrovesto.Backend.InputFinancing.Tests;

public sealed class AwsRoleBasedOptionsTests
{
    [Fact]
    public void FromConfiguration_UsesConfiguredRegionWithoutBindingStaticCredentials()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AWS:Region"] = "eu-west-1",
                ["AWS:AccessKey"] = "must-not-be-used",
                ["AWS:SecretKey"] = "must-not-be-used"
            })
            .Build();

        var options = AwsRoleBasedOptions.FromConfiguration(configuration);

        Assert.Equal(RegionEndpoint.EUWest1.SystemName, options.Region?.SystemName);
        Assert.Null(options.Credentials);
    }
}
