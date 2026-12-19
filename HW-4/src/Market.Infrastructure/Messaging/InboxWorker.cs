using System.Text.Json;
using Market.Contracts;
using Market.Infrastructure.Database;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Market.Infrastructure.Messaging;

public sealed class InboxWorker<T> : PollingWorker where T : IIntegrationEvent
{
    private readonly NpgsqlDataSource _dataSource;
    private readonly IInboxHandler<T> _handler;
    private readonly ILogger<InboxWorker<T>> _logger;

    public InboxWorker(NpgsqlDataSource source, IInboxHandler<T> handler, ILogger<InboxWorker<T>> logger)
        : base(logger)
    {
        _dataSource = source;
        _handler = handler;
        _logger = logger;
    }

    protected override async Task<bool> RunOnceAsync(CancellationToken ct)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var select = connection.Command("""
            SELECT message_id,payload::text FROM inbox
            WHERE processed_at IS NULL AND rejected_at IS NULL AND next_attempt_at <= now()
            ORDER BY received_at
            LIMIT 1
            FOR UPDATE SKIP LOCKED
            """, transaction);
        Guid id;
        string payload;

        await using (var reader = await select.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct))
            {
                return false;
            }

            id = reader.GetGuid(0);
            payload = reader.GetString(1);
        }

        try
        {
            var message = JsonSerializer.Deserialize<T>(payload, EventJson.Options);
            if (message == null)
            {
                throw new InvalidMessageException("Empty event.");
            }

            message.Validate();

            await _handler.HandleAsync(message, connection, transaction, ct);
            await using var update = connection.Command(
                "UPDATE inbox SET processed_at=now(), attempts=attempts+1, last_error=NULL WHERE message_id=@id",
                transaction, ("id", id));
            await update.ExecuteNonQueryAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            await transaction.RollbackAsync(ct);
            bool permanent = error is InvalidMessageException
                || error is ArgumentException
                || error is JsonException;
            await using var update = connection.Command("""
                UPDATE inbox SET attempts=attempts+1, last_error=@error,
                    next_attempt_at=now()+interval '5 seconds',
                    rejected_at=CASE WHEN @permanent THEN now() ELSE rejected_at END
                WHERE message_id=@id AND processed_at IS NULL AND rejected_at IS NULL
                """, null, ("id", id), ("error", error.Message), ("permanent", permanent));
            await update.ExecuteNonQueryAsync(ct);
            _logger.LogError(error, "Inbox message {MessageId} failed; permanent={Permanent}", id, permanent);
        }
        return true;
    }
}
