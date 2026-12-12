using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using EventLogService.Persistence;
namespace EventLogService.Messaging;
public sealed class InvalidEventException : Exception;
public sealed record EventData(Guid OrderId, Guid UserId, Guid MenuId, string MenuName, int PriceCents, string Status);
public sealed record EventEnvelope(Guid EventId, string EventType, int SchemaVersion, DateTimeOffset OccurredAt, string CorrelationId, EventData Data);
public sealed class EventStore(EventLogDbContext db, ILogger<EventStore> logger)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { PropertyNameCaseInsensitive = false };
    public static EventEnvelope Validate(string payload)
    {
        EventEnvelope? envelope;
        try { envelope = JsonSerializer.Deserialize<EventEnvelope>(payload, Json); }
        catch (JsonException) { throw new InvalidEventException(); }
        if (envelope is null || envelope.EventId == Guid.Empty || envelope.SchemaVersion != 1 ||
            envelope.OccurredAt == default || !Correlation.IsValid(envelope.CorrelationId) || envelope.Data is null)
            throw new InvalidEventException();
        using var json = JsonDocument.Parse(payload);
        var time = json.RootElement.GetProperty("occurredAt").GetString()!;
        var explicitOffset = time.EndsWith('Z') || (time.Length >= 6 && (time[^6] == '+' || time[^6] == '-') && time[^3] == ':');
        if (!time.Contains('T') || !explicitOffset) throw new InvalidEventException();
        var data = envelope.Data;
        if (data.OrderId == Guid.Empty || data.UserId == Guid.Empty || data.MenuId == Guid.Empty ||
            string.IsNullOrWhiteSpace(data.MenuName) || data.MenuName.Trim().Length > 100 || data.PriceCents is < 1 or > 100000 ||
            !((envelope.EventType == "OrderCreated" && data.Status == "Created") || (envelope.EventType == "OrderReady" && data.Status == "Ready")))
            throw new InvalidEventException();
        return envelope;
    }
    public async Task<bool> SaveAsync(string payload, CancellationToken ct)
    {
        var envelope = Validate(payload);
        var existing = await db.Events.AsNoTracking().SingleOrDefaultAsync(entry => entry.EventId == envelope.EventId, ct);
        if (existing is not null) { Duplicate(existing, payload); return false; }
        var entry = new StoredEvent { EventId = envelope.EventId, EventType = envelope.EventType, OccurredAt = envelope.OccurredAt.UtcDateTime, ReceivedAt = DateTime.UtcNow, CorrelationId = envelope.CorrelationId, PayloadJson = payload };
        db.Events.Add(entry);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException error) when (error.InnerException is SqliteException { SqliteErrorCode: 19 })
        {
            db.Entry(entry).State = EntityState.Detached;
            existing = await db.Events.AsNoTracking().SingleOrDefaultAsync(row => row.EventId == envelope.EventId, ct);
            if (existing is null) throw;
            Duplicate(existing, payload);
            return false;
        }
        logger.LogInformation("Event stored EventId={EventId} CorrelationId={CorrelationId}", envelope.EventId, envelope.CorrelationId);
        return true;
    }
    private void Duplicate(StoredEvent existing, string payload)
    {
        if (existing.PayloadJson != payload)
            logger.LogWarning("Duplicate EventId with differing payload EventId={EventId} CorrelationId={CorrelationId}", existing.EventId, existing.CorrelationId);
    }
}
