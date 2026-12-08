using Agrovesto.Backend.API.HealthChecks;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Moq;

namespace Agrovesto.Backend.InputFinancing.Tests;

public sealed class DistributedCacheHealthCheckTests
{
    [Fact]
    public async Task CheckHealthAsync_ReturnsHealthyWhenCacheResponds()
    {
        var cache = new Mock<IDistributedCache>();
        cache.Setup(service => service.GetAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((byte[]?)null);

        var result = await new DistributedCacheHealthCheck(cache.Object)
            .CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Healthy, result.Status);
        cache.Verify(service => service.GetAsync(
            "nomaos:health:cache-probe",
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CheckHealthAsync_ReturnsUnhealthyWhenCacheThrows()
    {
        var cache = new Mock<IDistributedCache>();
        cache.Setup(service => service.GetAsync(
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("cache unavailable"));

        var result = await new DistributedCacheHealthCheck(cache.Object)
            .CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Equal("Distributed cache is unavailable.", result.Description);
    }
}
