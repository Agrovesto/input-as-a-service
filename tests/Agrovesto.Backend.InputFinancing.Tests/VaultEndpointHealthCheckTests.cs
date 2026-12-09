using Agrovesto.Backend.API.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Moq;
using System.Net;
using System.Net.Http;

namespace Agrovesto.Backend.InputFinancing.Tests;

public sealed class VaultEndpointHealthCheckTests
{
    [Fact]
    public async Task CheckHealthAsync_ReturnsHealthyWhenVaultReportsHealthy()
    {
        var handler = new StubHttpMessageHandler(HttpStatusCode.OK);
        using var client = new HttpClient(handler);
        var httpClientFactory = new Mock<IHttpClientFactory>();
        httpClientFactory.Setup(factory => factory.CreateClient("health")).Returns(client);
        var check = new VaultEndpointHealthCheck(
            new VaultEndpointHealthCheckOptions(true, "https://vault.example.internal/"),
            httpClientFactory.Object);

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Healthy, result.Status);
        Assert.Equal(
            "https://vault.example.internal/v1/sys/health?standbyok=true&perfstandbyok=true",
            handler.LastRequestUri?.ToString());
    }

    [Fact]
    public async Task CheckHealthAsync_ReturnsUnhealthyWhenVaultIsUnavailable()
    {
        var handler = new StubHttpMessageHandler(HttpStatusCode.ServiceUnavailable);
        using var client = new HttpClient(handler);
        var httpClientFactory = new Mock<IHttpClientFactory>();
        httpClientFactory.Setup(factory => factory.CreateClient("health")).Returns(client);
        var check = new VaultEndpointHealthCheck(
            new VaultEndpointHealthCheckOptions(true, "https://vault.example.internal"),
            httpClientFactory.Object);

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Contains("503", result.Description);
    }

    [Fact]
    public async Task CheckHealthAsync_SkipsNetworkProbeWhenVaultIsDisabled()
    {
        var httpClientFactory = new Mock<IHttpClientFactory>(MockBehavior.Strict);
        var check = new VaultEndpointHealthCheck(
            new VaultEndpointHealthCheckOptions(false, null),
            httpClientFactory.Object);

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Healthy, result.Status);
        httpClientFactory.Verify(factory => factory.CreateClient(It.IsAny<string>()), Times.Never);
    }

    private sealed class StubHttpMessageHandler(HttpStatusCode statusCode) : HttpMessageHandler
    {
        public Uri? LastRequestUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastRequestUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(statusCode));
        }
    }
}
