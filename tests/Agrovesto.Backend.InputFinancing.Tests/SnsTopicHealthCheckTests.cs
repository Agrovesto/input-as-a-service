using Agrovesto.Backend.API.HealthChecks;
using Agrovesto.Backend.Infrastructure.Logic.Services;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Moq;

namespace Agrovesto.Backend.InputFinancing.Tests;

public sealed class SnsTopicHealthCheckTests
{
    [Fact]
    public async Task CheckHealthAsync_ReturnsHealthyWhenTopicIsAccessible()
    {
        var sns = new Mock<IAmazonSimpleNotificationService>();
        sns.Setup(client => client.GetTopicAttributesAsync(
                It.IsAny<GetTopicAttributesRequest>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GetTopicAttributesResponse());
        var check = new SnsTopicHealthCheck(
            sns.Object,
            Options.Create(new OutboxOptions { TopicArn = "arn:aws:sns:eu-west-1:123456789012:input-financing" }),
            CreateEnvironment(Environments.Production));

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Healthy, result.Status);
        sns.Verify(client => client.GetTopicAttributesAsync(
            It.Is<GetTopicAttributesRequest>(request => request.TopicArn == "arn:aws:sns:eu-west-1:123456789012:input-financing"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CheckHealthAsync_ReturnsUnhealthyWhenTopicCannotBeRead()
    {
        var sns = new Mock<IAmazonSimpleNotificationService>();
        sns.Setup(client => client.GetTopicAttributesAsync(
                It.IsAny<GetTopicAttributesRequest>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SNS unavailable"));
        var check = new SnsTopicHealthCheck(
            sns.Object,
            Options.Create(new OutboxOptions { TopicArn = "arn:aws:sns:eu-west-1:123456789012:input-financing" }),
            CreateEnvironment(Environments.Production));

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Equal("SNS outbox topic is unavailable.", result.Description);
    }

    [Fact]
    public async Task CheckHealthAsync_RequiresTopicOutsideDevelopment()
    {
        var sns = new Mock<IAmazonSimpleNotificationService>(MockBehavior.Strict);
        var check = new SnsTopicHealthCheck(
            sns.Object,
            Options.Create(new OutboxOptions()),
            CreateEnvironment(Environments.Production));

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Equal("Outbox:TopicArn is not configured.", result.Description);
        sns.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task CheckHealthAsync_AllowsUnconfiguredTopicInDevelopment()
    {
        var sns = new Mock<IAmazonSimpleNotificationService>(MockBehavior.Strict);
        var check = new SnsTopicHealthCheck(
            sns.Object,
            Options.Create(new OutboxOptions()),
            CreateEnvironment(Environments.Development));

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Healthy, result.Status);
        sns.VerifyNoOtherCalls();
    }

    private static IHostEnvironment CreateEnvironment(string environmentName)
    {
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(value => value.EnvironmentName).Returns(environmentName);
        return environment.Object;
    }
}
