using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OrderService.Persistence;
using RabbitMQ.Client;
namespace OrderService.Messaging;
public interface IEventPublisher
{
    Task PublishAsync(OutboxMessage message, CancellationToken ct);
}
public sealed class RabbitPublisher(IConfiguration configuration) : IEventPublisher, IAsyncDisposable
{
    private IConnection? connection;
    private IChannel? channel;
    public async Task PublishAsync(OutboxMessage message, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        if (channel is null || !channel.IsOpen || connection is null || !connection.IsOpen)
        {
            await DisposeAsync();
            connection = await Broker.Factory(configuration).CreateConnectionAsync(token);
            channel = await connection.CreateChannelAsync(new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), token);
            await Broker.DeclareAsync(channel, token);
        }
        using var json = JsonDocument.Parse(message.PayloadJson);
        var type = json.RootElement.GetProperty("eventType").GetString();
        var correlation = json.RootElement.GetProperty("correlationId").GetString();
        var properties = new BasicProperties { Persistent = true, ContentType = "application/json", MessageId = message.EventId.ToString(), CorrelationId = correlation, Type = type };
        // With confirmation tracking, a broker nack or basic.return causes this await to fail.
        await channel.BasicPublishAsync(Broker.Exchange, type == "OrderCreated" ? "order.created" : "order.ready", mandatory: true, properties, Encoding.UTF8.GetBytes(message.PayloadJson), token);
    }
    public async ValueTask DisposeAsync()
    {
        if (channel is not null) { await channel.DisposeAsync(); channel = null; }
        if (connection is not null) { await connection.DisposeAsync(); connection = null; }
    }
}
public sealed class OutboxDispatcher(OrderDbContext db, IEventPublisher publisher, ILogger<OutboxDispatcher> logger)
{
    public async Task<int> DispatchAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var messages = await db.OutboxMessages
            .Where(message => message.PublishedAt == null && message.NextAttemptAt <= now &&
                !db.OutboxMessages.Any(earlier => earlier.OrderId == message.OrderId && earlier.Sequence < message.Sequence && earlier.PublishedAt == null))
            .OrderBy(message => message.CreatedAt).Take(25).ToListAsync(ct);
        foreach (var message in messages)
        {
            try
            {
                await publisher.PublishAsync(message, ct);
                message.PublishedAt = DateTime.UtcNow;
                message.LastError = null;
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                message.AttemptCount++;
                message.LastError = error.GetType().Name; // No credentials or connection URI.
                var seconds = message.AttemptCount switch { 1 => 2, 2 => 5, 3 => 10, _ => 30 };
                message.NextAttemptAt = DateTime.UtcNow.AddSeconds(seconds);
                using var payload = JsonDocument.Parse(message.PayloadJson);
                logger.LogWarning("Publish failed EventId={EventId} CorrelationId={CorrelationId} ErrorType={ErrorType}", message.EventId, payload.RootElement.GetProperty("correlationId").GetString(), error.GetType().Name);
            }
            await db.SaveChangesAsync(ct);
        }
        return messages.Count;
    }
}
public sealed class OutboxWorker(IServiceScopeFactory scopes, ILogger<OutboxWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<OutboxDispatcher>().DispatchAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception error) { logger.LogWarning("Outbox cycle failed: {ErrorType}", error.GetType().Name); }
            try { await Task.Delay(TimeSpan.FromSeconds(1), ct); } catch (OperationCanceledException) { break; }
        }
    }
}
