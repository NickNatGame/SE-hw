using Npgsql;

namespace Market.Infrastructure.Database;

public static class Schema
{
    public static async Task InitializeAsync(NpgsqlDataSource source, string serviceSchema, CancellationToken ct = default)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        // Serialize startup DDL across replicas. The lock is local to this service's database.
        await using var command = connection.Command("""
            SELECT pg_advisory_xact_lock(41024);
            CREATE TABLE IF NOT EXISTS inbox (
                message_id uuid PRIMARY KEY,
                payload jsonb NOT NULL,
                received_at timestamptz NOT NULL DEFAULT now(),
                processed_at timestamptz,
                rejected_at timestamptz,
                attempts integer NOT NULL DEFAULT 0,
                next_attempt_at timestamptz NOT NULL DEFAULT now(),
                last_error text
            );
            CREATE INDEX IF NOT EXISTS ix_inbox_pending ON inbox(next_attempt_at, received_at)
                WHERE processed_at IS NULL AND rejected_at IS NULL;
            CREATE TABLE IF NOT EXISTS outbox (
                message_id uuid PRIMARY KEY,
                payload jsonb NOT NULL,
                created_at timestamptz NOT NULL DEFAULT now(),
                published_at timestamptz
            );
            CREATE INDEX IF NOT EXISTS ix_outbox_pending ON outbox(created_at) WHERE published_at IS NULL;
            """ + serviceSchema, transaction);
        // Initial DDL can take longer than normal requests on a cold Docker volume.
        command.CommandTimeout = 120;
        await command.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
