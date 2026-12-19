using System.Text.Json;
using Market.Contracts;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace Market.Infrastructure.Messaging;

public sealed class RabbitSubscriber<T>(RabbitConnection rabbit, MessagingRoute route, Inbox<T> inbox,
    ILogger<RabbitSubscriber<T>> logger) : PollingWorker(logger) where T : IIntegrationEvent
{
    protected override async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        using var connection = rabbit.Open();
        using var channel = connection.CreateModel();
        RabbitConnection.DeclareQueue(channel, route.IncomingQueue);
        channel.BasicQos(0, 16, false);
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.Received += async (_, delivery) =>
        {
            try
            {
                if (delivery.Body.Length > 65536) throw new InvalidMessageException("Event is too large.");
                var message = JsonSerializer.Deserialize<T>(delivery.Body.Span, EventJson.Options)
                    ?? throw new InvalidMessageException("Empty event.");
                message.Validate();
                if (delivery.BasicProperties.MessageId is { } transportId && transportId != message.MessageId.ToString())
                    throw new InvalidMessageException("AMQP message_id does not match the payload.");
                await inbox.StoreAsync(message, ct);
                // Durable Inbox is the ownership handover. Business processing may happen later.
                channel.BasicAck(delivery.DeliveryTag, multiple: false);
            }
            catch (Exception error) when (error is JsonException or ArgumentException or InvalidMessageException)
            {
                logger.LogError(error, "Rejecting malformed message from {Queue}", route.IncomingQueue);
                if (channel.IsOpen) channel.BasicReject(delivery.DeliveryTag, requeue: false);
            }
            catch (Exception error)
            {
                logger.LogWarning(error, "Could not persist Inbox message; delivery will be retried");
                if (!ct.IsCancellationRequested) await Task.Delay(TimeSpan.FromSeconds(1), ct);
                if (channel.IsOpen) channel.BasicNack(delivery.DeliveryTag, multiple: false, requeue: true);
            }
        };
        channel.BasicConsume(route.IncomingQueue, autoAck: false, consumer);
        while (connection.IsOpen && channel.IsOpen)
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        throw new IOException("RabbitMQ consumer connection closed.");
    }
}
