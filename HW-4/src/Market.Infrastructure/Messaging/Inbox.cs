using System.Text.Json;
using Market.Contracts;
using Market.Infrastructure.Database;
using Npgsql;

namespace Market.Infrastructure.Messaging;

public sealed class Inbox<T> where T : IIntegrationEvent
{
    private readonly NpgsqlDataSource _dataSource;

    public Inbox(NpgsqlDataSource source)
    {
        _dataSource = source;
    }

    public async Task StoreAsync(T message, CancellationToken ct)
    {
        message.Validate();
        var payload = JsonSerializer.Serialize(message, EventJson.Options);
        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var insert = connection.Command("""
            INSERT INTO inbox(message_id,payload)
            VALUES (@id,@payload::jsonb)
            ON CONFLICT (message_id) DO NOTHING
            """, transaction, ("id", message.MessageId), ("payload", payload));
        await insert.ExecuteNonQueryAsync(ct);

        await using var compare = connection.Command(
            "SELECT payload = @payload::jsonb FROM inbox WHERE message_id = @id", transaction,
            ("id", message.MessageId), ("payload", payload));

        var payloadMatches = await compare.ExecuteScalarAsync(ct);
        if (payloadMatches is not true)
        {
            throw new InvalidMessageException("The same message_id was reused with a different payload.");
        }

        await transaction.CommitAsync(ct);
    }
}
