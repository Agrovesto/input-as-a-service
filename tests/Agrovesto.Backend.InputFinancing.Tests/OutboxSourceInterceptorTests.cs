using Agrovesto.Backend.API.Hosting;
using Agrovesto.Backend.Infrastructure.DB;
using Agrovesto.Backend.Infrastructure.Entities.Businesses;
using Microsoft.EntityFrameworkCore;

namespace Agrovesto.Backend.InputFinancing.Tests;

public sealed class OutboxSourceInterceptorTests
{
    [Fact]
    public async Task SavingChanges_StampsSourceOnDirectOutboxWritesWithoutOverwritingExplicitSource()
    {
        var interceptor = new OutboxSourceInterceptor("input-financing");
        var options = new DbContextOptionsBuilder<DataContext>()
            .UseInMemoryDatabase($"outbox-source-{Guid.NewGuid():N}")
            .AddInterceptors(interceptor)
            .Options;

        await using var context = new DataContext(options);
        var unstamped = new OutboxMessage
        {
            Id = Guid.NewGuid(),
            EventType = "subscription.created",
            Payload = "{}",
            CreatedOn = DateTime.UtcNow,
            IsProcessed = false
        };
        var explicitlyStamped = new OutboxMessage
        {
            Id = Guid.NewGuid(),
            EventType = "already.stamped",
            Payload = "{}",
            CreatedOn = DateTime.UtcNow,
            IsProcessed = false,
            Source = "another-service"
        };

        context.OutboxMessages.AddRange(unstamped, explicitlyStamped);
        await context.SaveChangesAsync();

        Assert.Equal("input-financing", unstamped.Source);
        Assert.Equal("another-service", explicitlyStamped.Source);
    }
}
