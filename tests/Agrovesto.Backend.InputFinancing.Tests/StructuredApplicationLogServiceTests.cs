using Agrovesto.Backend.API.Hosting;
using Microsoft.Extensions.Logging;
using Moq;

namespace Agrovesto.Backend.InputFinancing.Tests;

public sealed class StructuredApplicationLogServiceTests
{
    [Fact]
    public void Information_PreservesStructuredTemplateAndPropertyValue()
    {
        var logger = new Mock<ILogger<StructuredApplicationLogService>>();
        var logService = new StructuredApplicationLogService(logger.Object);

        logService.Information("Input package {PackageId} approved", 42);

        logger.Verify(
            entry => entry.Log(
                LogLevel.Information,
                It.IsAny<EventId>(),
                It.Is<It.IsAnyType>((state, _) => state.ToString() == "Input package 42 approved"),
                It.IsAny<Exception>(),
                It.IsAny<Func<It.IsAnyType, Exception, string>>()),
            Times.Once);
    }
    [Fact]
    public void AllLogLevels_ForwardEveryStructuredOverload()
    {
        var logger = new Mock<ILogger<StructuredApplicationLogService>>();
        var logService = new StructuredApplicationLogService(logger.Object);
        var exception = new InvalidOperationException("test exception");
        var values = new object[] { "value", 42 };

        logService.Information("information");
        logService.Information("information {Value}", 1);
        logService.Information("information {First} {Second}", propertyValues: values);
        logService.Information(exception, "information exception");
        logService.Information<int>(exception, "information exception {Value}", 1);
        logService.Information(exception, "information exception {First} {Second}", propertyValues: values);

        logService.Debug("debug");
        logService.Debug("debug {Value}", 1);
        logService.Debug("debug {First} {Second}", propertyValues: values);
        logService.Debug(exception, "debug exception");
        logService.Debug<int>(exception, "debug exception {Value}", 1);
        logService.Debug(exception, "debug exception {First} {Second}", propertyValues: values);

        logService.Error("error");
        logService.Error("error {Value}", 1);
        logService.Error("error {First} {Second}", propertyValues: values);
        logService.Error(exception, "error exception");
        logService.Error<int>(exception, "error exception {Value}", 1);
        logService.Error(exception, "error exception {First} {Second}", propertyValues: values);

        logService.Warning("warning");
        logService.Warning("warning {Value}", 1);
        logService.Warning("warning {First} {Second}", propertyValues: values);
        logService.Warning(exception, "warning exception");
        logService.Warning<int>(exception, "warning exception {Value}", 1);
        logService.Warning(exception, "warning exception {First} {Second}", propertyValues: values);

        logger.Verify(
            entry => entry.Log(
                It.IsAny<LogLevel>(),
                It.IsAny<EventId>(),
                It.IsAny<It.IsAnyType>(),
                It.IsAny<Exception>(),
                It.IsAny<Func<It.IsAnyType, Exception, string>>()),
            Times.Exactly(24));
    }

}
