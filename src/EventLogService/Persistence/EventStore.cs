using Microsoft.EntityFrameworkCore;

namespace EventLogService.Persistence;

public sealed class EventLogDbContext(DbContextOptions<EventLogDbContext> options) : DbContext(options)
{
    public DbSet<EventEntry> Events => Set<EventEntry>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<EventEntry>().HasKey(entry => entry.EventId);
        model.Entity<EventEntry>().HasIndex(entry => entry.OccurredAt);
    }
}

public sealed record EventEntry(Guid EventId, string EventType, DateTime OccurredAt,
    DateTime ReceivedAt, string CorrelationId, string PayloadJson);

public sealed class EventStore(EventLogDbContext db, ILogger<EventStore> logger)
{
    public async Task SaveAsync(EventEntry entry, CancellationToken ct)
    {
        var existing = await db.Events.FindAsync([entry.EventId], ct);
        if (existing is not null)
        {
            if (existing.PayloadJson != entry.PayloadJson)
                logger.LogWarning("Conflicting payload for EventId={EventId}", entry.EventId);
            return;
        }

        db.Events.Add(entry);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Stored EventId={EventId} CorrelationId={CorrelationId}",
            entry.EventId, entry.CorrelationId);
    }
}
