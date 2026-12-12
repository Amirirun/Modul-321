using RabbitMQ.Client;
namespace EventLogService.Messaging;

// Identical topology in both services; changing queue arguments requires coordination.
public static class Broker
{
    public const string Exchange = "lunchorder.events";
    public const string Queue = "lunchorder.eventlog";
    public const string DeadExchange = "lunchorder.dead";
    public const string DeadQueue = "lunchorder.eventlog.dead";

    public static string Required(IConfiguration configuration, string key)
    {
        var value = configuration[key];
        return string.IsNullOrWhiteSpace(value) ? throw new InvalidOperationException(key + " muss konfiguriert sein.") : value;
    }

    public static ConnectionFactory Factory(IConfiguration configuration)
    {
        return new ConnectionFactory
        {
            HostName = Required(configuration, "RabbitMq:Host"),
            UserName = Required(configuration, "RabbitMq:Username"),
            Password = Required(configuration, "RabbitMq:Password"),
            Port = configuration.GetValue("RabbitMq:Port", 5672),
            VirtualHost = configuration["RabbitMq:VirtualHost"] ?? "/",
            AutomaticRecoveryEnabled = false,
            RequestedConnectionTimeout = TimeSpan.FromSeconds(5),
            ContinuationTimeout = TimeSpan.FromSeconds(5),
            RequestedHeartbeat = TimeSpan.FromSeconds(10),
            ConsumerDispatchConcurrency = 1
        };
    }

    public static async Task DeclareAsync(IChannel channel, CancellationToken ct)
    {
        await channel.ExchangeDeclareAsync(Exchange, ExchangeType.Topic, durable: true, cancellationToken: ct);
        await channel.ExchangeDeclareAsync(DeadExchange, ExchangeType.Direct, durable: true, cancellationToken: ct);
        await channel.QueueDeclareAsync(DeadQueue, durable: true, exclusive: false, autoDelete: false, cancellationToken: ct);
        await channel.QueueBindAsync(DeadQueue, DeadExchange, "invalid", cancellationToken: ct);
        await channel.QueueDeclareAsync(Queue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?> { ["x-dead-letter-exchange"] = DeadExchange, ["x-dead-letter-routing-key"] = "invalid" },
            cancellationToken: ct);
        await channel.QueueBindAsync(Queue, Exchange, "order.*", cancellationToken: ct);
    }
}
