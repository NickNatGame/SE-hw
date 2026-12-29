using Microsoft.Extensions.Configuration;
using RabbitMQ.Client;

namespace Market.Infrastructure.Messaging;

public sealed class RabbitConnection
{
    private readonly IConfiguration _configuration;

    public RabbitConnection(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public IConnection Open()
    {
        var factory = new ConnectionFactory
        {
            HostName = _configuration["RabbitMq:Host"] ?? "localhost",
            Port = _configuration.GetValue("RabbitMq:Port", 5672),
            UserName = _configuration["RabbitMq:User"] ?? "market",
            Password = _configuration["RabbitMq:Password"] ?? "market-local-password",
            VirtualHost = _configuration["RabbitMq:VirtualHost"] ?? "/",
            DispatchConsumersAsync = true,
            AutomaticRecoveryEnabled = false,
            RequestedConnectionTimeout = TimeSpan.FromSeconds(5),
            RequestedHeartbeat = TimeSpan.FromSeconds(10)
        };

        return factory.CreateConnection("VyshMarket");
    }

    public static void DeclareQueue(IModel channel, string queue)
    {
        string deadLetterQueue = queue + ".dead";
        var deadLetterArguments = new Dictionary<string, object>
        {
            ["x-queue-type"] = "quorum"
        };

        channel.QueueDeclare(deadLetterQueue, durable: true, exclusive: false,
            autoDelete: false, arguments: deadLetterArguments);

        var queueArguments = new Dictionary<string, object>
        {
            ["x-queue-type"] = "quorum",
            ["x-delivery-limit"] = -1,
            ["x-dead-letter-exchange"] = "",
            ["x-dead-letter-routing-key"] = deadLetterQueue
        };

        channel.QueueDeclare(queue, durable: true, exclusive: false,
            autoDelete: false, arguments: queueArguments);
    }
}
