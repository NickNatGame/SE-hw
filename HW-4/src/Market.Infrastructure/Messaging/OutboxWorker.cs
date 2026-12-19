using System.Text;
using Market.Infrastructure.Database;
using Microsoft.Extensions.Logging;
using Npgsql;
using RabbitMQ.Client;

namespace Market.Infrastructure.Messaging;

public sealed class OutboxWorker(NpgsqlDataSource source, RabbitConnection rabbit,
    MessagingRoute route, ILogger<OutboxWorker> logger) : PollingWorker(logger)
{
    private IConnection? _connection;
    private IModel? _channel;
    private int _returned;

    protected override async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var select = connection.Command("""
            SELECT message_id,payload::text FROM outbox WHERE published_at IS NULL
            ORDER BY created_at LIMIT 1 FOR UPDATE SKIP LOCKED
            """, transaction);
        Guid id;
        string payload;
        await using (var reader = await select.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct)) return false;
            id = reader.GetGuid(0);
            payload = reader.GetString(1);
        }
        try
        {
            EnsureChannel();
            Interlocked.Exchange(ref _returned, 0);
            var properties = _channel!.CreateBasicProperties();
            properties.Persistent = true;
            properties.ContentType = "application/json";
            properties.MessageId = id.ToString();
            _channel.BasicPublish("", route.OutgoingQueue, mandatory: true, properties, Encoding.UTF8.GetBytes(payload));
            _channel.WaitForConfirmsOrDie(TimeSpan.FromSeconds(5));
            if (Volatile.Read(ref _returned) != 0) throw new IOException("RabbitMQ returned an unroutable message.");
            await using var update = connection.Command("UPDATE outbox SET published_at=now() WHERE message_id=@id",
                transaction, ("id", id));
            await update.ExecuteNonQueryAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch
        {
            CloseChannel();
            throw; // The row remains pending, including an uncertain broker confirmation.
        }
        return true;
    }

    private void EnsureChannel()
    {
        if (_channel is { IsOpen: true } && _connection is { IsOpen: true }) return;
        CloseChannel();
        _connection = rabbit.Open();
        _channel = _connection.CreateModel();
        RabbitConnection.DeclareQueue(_channel, route.OutgoingQueue);
        _channel.ConfirmSelect();
        _channel.BasicReturn += (_, _) => Interlocked.Exchange(ref _returned, 1);
    }

    private void CloseChannel()
    {
        _channel?.Dispose();
        _connection?.Dispose();
        _channel = null;
        _connection = null;
    }

    public override void Dispose() { CloseChannel(); base.Dispose(); }
}
