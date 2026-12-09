using Agrovesto.Backend.Infrastructure.DB;
using Agrovesto.Backend.Infrastructure.Logic.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;

namespace Agrovesto.Backend.InputFinancing.Tests;

public sealed class OutboxWriterTests
{
    [Fact]
    public async Task Enqueue_PersistsEventTypePayloadSourceAndInjectedTime()
    {
        var options = new DbContextOptionsBuilder<DataContext>()
            .UseInMemoryDatabase($"outbox-writer-{Guid.NewGuid():N}")
            .Options;
        await using var context = new DataContext(options);
        var now = new DateTimeOffset(2026, 10, 30, 12, 0, 0, TimeSpan.Zero);
        var timeProvider = new Mock<TimeProvider>();
        timeProvider.Setup(provider => provider.GetUtcNow()).Returns(now);
        var writer = new OutboxWriter(
            context,
            Options.Create(new OutboxOptions { Source = "input-financing" }),
            timeProvider.Object);

        writer.Enqueue("subscription.created", new { subscriptionId = 42 });
        await context.SaveChangesAsync();

        var message = await context.OutboxMessages.SingleAsync();
        Assert.Equal("subscription.created", message.EventType);
        Assert.Equal("input-financing", message.Source);
        Assert.Equal(now.UtcDateTime, message.CreatedOn);
        Assert.Contains("\"subscriptionId\":42", message.Payload);
    }
}
