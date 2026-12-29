using System.Text.Json;
using Market.Contracts;
using Market.Infrastructure.Database;
using Npgsql;

namespace Market.Infrastructure.Messaging;

public static class Outbox
{
    public static async Task AddAsync<T>(NpgsqlConnection connection, NpgsqlTransaction transaction, T message,
        CancellationToken ct) where T : IIntegrationEvent
    {
        message.Validate();
        string payload = JsonSerializer.Serialize(message, EventJson.Options);
        await using var command = connection.Command(
            "INSERT INTO outbox(message_id,payload) VALUES (@id,@payload::jsonb)", transaction,
            ("id", message.MessageId), ("payload", payload));
        await command.ExecuteNonQueryAsync(ct);
    }
}
