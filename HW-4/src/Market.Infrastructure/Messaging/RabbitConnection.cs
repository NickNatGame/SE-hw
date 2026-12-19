using Microsoft.Extensions.Configuration;
using RabbitMQ.Client;

namespace Market.Infrastructure.Messaging;

public sealed class RabbitConnection(IConfiguration configuration)
{
    public IConnection Open() => new ConnectionFactory
    {
        HostName = configuration["RabbitMq:Host"] ?? "localhost",
        Port = configuration.GetValue("RabbitMq:Port", 5672),
        UserName = configuration["RabbitMq:User"] ?? "market",
        Password = configuration["RabbitMq:Password"] ?? "market-local-password",
        VirtualHost = configuration["RabbitMq:VirtualHost"] ?? "/",
        DispatchConsumersAsync = true,
        AutomaticRecoveryEnabled = false,
        RequestedConnectionTimeout = TimeSpan.FromSeconds(5),
        RequestedHeartbeat = TimeSpan.FromSeconds(10)
    }.CreateConnection("VyshMarket");

    public static void DeclareQueue(IModel channel, string queue)
    {
        channel.QueueDeclare(queue + ".dead", durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object> { ["x-queue-type"] = "quorum" });
        channel.QueueDeclare(queue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object>
            {
                ["x-queue-type"] = "quorum",
                ["x-delivery-limit"] = -1,
                ["x-dead-letter-exchange"] = "",
                ["x-dead-letter-routing-key"] = queue + ".dead"
            });
    }
}
