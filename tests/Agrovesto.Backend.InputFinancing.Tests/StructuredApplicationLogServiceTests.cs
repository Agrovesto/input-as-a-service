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
                It.IsAny<Exception?>(),
                It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
            Times.Once);
    }

}
