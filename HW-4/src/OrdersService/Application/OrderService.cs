using Market.Contracts;
using Market.Infrastructure.Database;
using Market.Infrastructure.Http;
using Market.Infrastructure.Messaging;
using Npgsql;
using OrdersService.Domain;

namespace OrdersService.Application;

public sealed record OrderView(Guid Id, Guid UserId, decimal Amount, string Currency, string Description,
    string Status, string? FailureReason, DateTime CreatedAt);

public sealed class OrderService(NpgsqlDataSource source)
{
    public async Task<OrderView> CreateAsync(Guid userId, Guid requestId, decimal amount, string? description, CancellationToken ct)
    {
        if (requestId == Guid.Empty) throw new ApiException(400, "Требуется UUID в заголовке Idempotency-Key.");
        var minor = Money.ToMinor(amount);
        var text = OrderRules.Description(description);
        var id = Guid.NewGuid();
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var insert = connection.Command("""
            INSERT INTO orders(id,user_id,request_id,amount_minor,description,status)
            VALUES (@id,@user,@request,@amount,@text,'NEW') ON CONFLICT(user_id,request_id) DO NOTHING
            """, transaction, ("id", id), ("user", userId), ("request", requestId), ("amount", minor), ("text", text));
        var inserted = await insert.ExecuteNonQueryAsync(ct) == 1;
        await using var select = connection.Command(
            "SELECT id,user_id,amount_minor,description,status,failure_reason,created_at FROM orders WHERE user_id=@user AND request_id=@request",
            transaction, ("user", userId), ("request", requestId));
        OrderView order;
        await using (var reader = await select.ExecuteReaderAsync(ct))
        {
            await reader.ReadAsync(ct);
            order = Read(reader);
        }
        if (order.Amount != amount || order.Description != text)
            throw new ApiException(409, "Idempotency-Key уже использован для другого заказа.");
        if (inserted)
            await Outbox.AddAsync(connection, transaction, new PaymentRequested(Guid.NewGuid(), id, userId, minor), ct);
        await transaction.CommitAsync(ct);
        return order;
    }

    public async Task<OrderView> GetAsync(Guid userId, Guid orderId, CancellationToken ct)
    {
        await using var command = source.CreateCommand(
            "SELECT id,user_id,amount_minor,description,status,failure_reason,created_at FROM orders WHERE id=@id AND user_id=@user");
        command.Parameters.AddWithValue("id", orderId);
        command.Parameters.AddWithValue("user", userId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) throw new ApiException(404, "Заказ не найден.");
        return Read(reader);
    }

    public async Task<IReadOnlyList<OrderView>> ListAsync(Guid userId, int limit, int offset, CancellationToken ct)
    {
        if (limit is < 1 or > 200 || offset is < 0 or > 1_000_000)
            throw new ApiException(400, "limit: 1..200, offset: 0..1000000.");
        await using var command = source.CreateCommand("""
            SELECT id,user_id,amount_minor,description,status,failure_reason,created_at
            FROM orders WHERE user_id=@user ORDER BY created_at DESC,id LIMIT @limit OFFSET @offset
            """);
        command.Parameters.AddWithValue("user", userId);
        command.Parameters.AddWithValue("limit", limit);
        command.Parameters.AddWithValue("offset", offset);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var result = new List<OrderView>();
        while (await reader.ReadAsync(ct)) result.Add(Read(reader));
        return result;
    }

    private static OrderView Read(NpgsqlDataReader reader) => new(reader.GetGuid(0), reader.GetGuid(1),
        Money.FromMinor(reader.GetInt64(2)), "RUB", reader.GetString(3), reader.GetString(4),
        reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetDateTime(6));
}
