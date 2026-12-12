using System.Text.Json;
using EventLogService.Persistence;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace EventLogService.Messaging;

public sealed class EventConsumer(IConfiguration configuration, IServiceScopeFactory scopes,
    ILogger<EventConsumer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await RunConnectionAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("Event consumer will reconnect: {ErrorType}", error.GetType().Name);
            }
            await Task.Delay(TimeSpan.FromSeconds(3), ct);
        }
    }

    private async Task RunConnectionAsync(CancellationToken ct)
    {
        await using var connection = await Broker.Factory(configuration).CreateConnectionAsync(ct);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
        await Broker.DeclareAsync(channel, ct);
        await channel.BasicQosAsync(0, 1, false, ct);

        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        channel.ChannelShutdownAsync += (_, _) =>
        {
            disconnected.TrySetResult();
            return Task.CompletedTask;
        };
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, delivery) =>
        {
            try
            {
                var entry = Parse(delivery.Body);
                if (entry is null)
                {
                    logger.LogWarning("Rejected invalid order event");
                    await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, ct);
                    return;
                }

                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<EventStore>().SaveAsync(entry, ct);
                await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, ct);
            }
            catch (Exception error)
            {
                // Close the channel outside the callback so RabbitMQ can redeliver unacked messages.
                disconnected.TrySetException(error);
            }
        };
        await channel.BasicConsumeAsync(Broker.Queue, autoAck: false, consumer, ct);
        await disconnected.Task.WaitAsync(ct);
    }

    private static EventEntry? Parse(ReadOnlyMemory<byte> body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var id = root.GetProperty("eventId").GetGuid();
            var type = root.GetProperty("eventType").GetString();
            var version = root.GetProperty("schemaVersion").GetInt32();
            var time = root.GetProperty("occurredAt").GetDateTimeOffset();
            var correlation = root.GetProperty("correlationId").GetString();
            var data = root.GetProperty("data");
            var expectedStatus = type switch { "OrderCreated" => "Created", "OrderReady" => "Ready", _ => null };
            if (id == Guid.Empty || version != 1 || expectedStatus is null ||
                correlation is not { Length: >= 1 and <= 64 } ||
                data.GetProperty("status").GetString() != expectedStatus ||
                data.GetProperty("orderId").GetGuid() == Guid.Empty ||
                data.GetProperty("userId").GetGuid() == Guid.Empty ||
                data.GetProperty("menuId").GetGuid() == Guid.Empty ||
                string.IsNullOrWhiteSpace(data.GetProperty("menuName").GetString()) ||
                data.GetProperty("priceCents").GetInt32() is < 1 or > 100000)
                return null;

            return new EventEntry(id, type!, time.UtcDateTime, DateTime.UtcNow, correlation, root.GetRawText());
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or FormatException or InvalidOperationException)
        {
            return null;
        }
    }
}
