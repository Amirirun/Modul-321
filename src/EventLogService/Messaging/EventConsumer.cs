using System.Text;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
namespace EventLogService.Messaging;
public sealed class EventConsumer(IConfiguration configuration, IServiceScopeFactory scopes, ILogger<EventConsumer> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var connection = await Broker.Factory(configuration).CreateConnectionAsync(ct);
                await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
                await Broker.DeclareAsync(channel, ct);
                await channel.BasicQosAsync(0, 1, false, ct);
                var sessionEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                connection.ConnectionShutdownAsync += (_, _) => { sessionEnded.TrySetResult(); return Task.CompletedTask; };
                channel.ChannelShutdownAsync += (_, _) => { sessionEnded.TrySetResult(); return Task.CompletedTask; };
                channel.CallbackExceptionAsync += (_, _) => { sessionEnded.TrySetResult(); return Task.CompletedTask; };
                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += async (_, delivery) =>
                {
                    try
                    {
                        var payload = Encoding.UTF8.GetString(delivery.Body.Span);
                        var envelope = EventStore.Validate(payload);
                        var key = envelope.EventType == "OrderCreated" ? "order.created" : "order.ready";
                        if (delivery.RoutingKey != key || delivery.BasicProperties.ContentType != "application/json" ||
                            delivery.BasicProperties.MessageId != envelope.EventId.ToString() ||
                            delivery.BasicProperties.CorrelationId != envelope.CorrelationId)
                            throw new InvalidEventException();
                        await using var scope = scopes.CreateAsyncScope();
                        await scope.ServiceProvider.GetRequiredService<EventStore>().SaveAsync(payload, ct);
                        await channel.BasicAckAsync(delivery.DeliveryTag, false, ct); // Only after successful DB commit or verified duplicate.
                    }
                    catch (InvalidEventException)
                    {
                        logger.LogWarning("Invalid event sent to DLQ DeliveryTag={DeliveryTag}", delivery.DeliveryTag);
                        await channel.BasicRejectAsync(delivery.DeliveryTag, requeue: false, ct);
                    }
                    catch (Exception error) when (!ct.IsCancellationRequested)
                    {
                        logger.LogWarning("Consumer session interrupted: {ErrorType}", error.GetType().Name);
                        sessionEnded.TrySetResult(); // Close channel; leave delivery unacked, retry with backoff.
                    }
                };
                await channel.BasicConsumeAsync(Broker.Queue, autoAck: false, consumer, ct);
                logger.LogInformation("RabbitMQ consumer connected");
                await sessionEnded.Task.WaitAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception error) { logger.LogWarning("RabbitMQ connection failed: {ErrorType}", error.GetType().Name); }
            try { await Task.Delay(TimeSpan.FromSeconds(5), ct); } catch (OperationCanceledException) { break; }
        }
    }
}
