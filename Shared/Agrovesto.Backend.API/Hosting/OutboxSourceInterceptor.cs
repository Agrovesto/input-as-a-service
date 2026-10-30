using Agrovesto.Backend.Infrastructure.Entities.Businesses;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Agrovesto.Backend.API.Hosting;

/// <summary>
/// Stamps direct outbox writes with the owning microservice so its dispatcher can publish them.
/// </summary>
public sealed class OutboxSourceInterceptor : SaveChangesInterceptor
{
    private readonly string _source;

    public OutboxSourceInterceptor(string source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        _source = source;
    }

    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result)
    {
        StampUnassignedMessages(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        StampUnassignedMessages(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void StampUnassignedMessages(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        foreach (var entry in context.ChangeTracker.Entries<OutboxMessage>())
        {
            if (entry.State == EntityState.Added && string.IsNullOrWhiteSpace(entry.Entity.Source))
            {
                entry.Entity.Source = _source;
            }
        }
    }
}
