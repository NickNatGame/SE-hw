using System.Text.Json;
using Market.Contracts;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Market.Infrastructure.Messaging;

public sealed class RabbitSubscriber<T> : PollingWorker where T : IIntegrationEvent
{
    private readonly RabbitConnection _rabbit;
    private readonly MessagingRoute _route;
    private readonly Inbox<T> _inbox;
    private readonly ILogger<RabbitSubscriber<T>> _logger;

    public RabbitSubscriber(RabbitConnection rabbit, MessagingRoute route, Inbox<T> inbox,
        ILogger<RabbitSubscriber<T>> logger) : base(logger)
    {
        _rabbit = rabbit;
        _route = route;
        _inbox = inbox;
        _logger = logger;
    }

    protected override async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        using var connection = _rabbit.Open();
        using var channel = connection.CreateModel();
        RabbitConnection.DeclareQueue(channel, _route.IncomingQueue);
        channel.BasicQos(0, 16, false);
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.Received += (_, delivery) => HandleDeliveryAsync(channel, delivery, ct);
        channel.BasicConsume(_route.IncomingQueue, autoAck: false, consumer);

        while (connection.IsOpen && channel.IsOpen)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }

        throw new IOException("RabbitMQ consumer connection closed.");
    }

    private async Task HandleDeliveryAsync(IModel channel, BasicDeliverEventArgs delivery, CancellationToken ct)
    {
        try
        {
            if (delivery.Body.Length > 65536)
            {
                throw new InvalidMessageException("Event is too large.");
            }

            var message = JsonSerializer.Deserialize<T>(delivery.Body.Span, EventJson.Options);
            if (message == null)
            {
                throw new InvalidMessageException("Empty event.");
            }

            message.Validate();
            string? transportId = delivery.BasicProperties.MessageId;
            if (transportId != null && transportId != message.MessageId.ToString())
            {
                throw new InvalidMessageException("AMQP message_id does not match the payload.");
            }

            await _inbox.StoreAsync(message, ct);
            channel.BasicAck(delivery.DeliveryTag, multiple: false);
        }
        catch (Exception error) when (error is JsonException
            || error is ArgumentException || error is InvalidMessageException)
        {
            _logger.LogError(error, "Rejecting malformed message from {Queue}", _route.IncomingQueue);
            if (channel.IsOpen)
            {
                channel.BasicReject(delivery.DeliveryTag, requeue: false);
            }
        }
        catch (Exception error)
        {
            _logger.LogWarning(error, "Could not persist Inbox message; delivery will be retried");
            if (!ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), ct);
            }

            if (channel.IsOpen)
            {
                channel.BasicNack(delivery.DeliveryTag, multiple: false, requeue: true);
            }
        }
    }
}
