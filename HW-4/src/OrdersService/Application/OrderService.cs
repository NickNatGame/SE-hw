using Market.Contracts;
using Market.Infrastructure.Database;
using Market.Infrastructure.Http;
using Market.Infrastructure.Messaging;
using Npgsql;
using OrdersService.Domain;

namespace OrdersService.Application;

public sealed record OrderView(Guid Id, Guid UserId, decimal Amount, string Currency, string Description,
    string Status, string? FailureReason, DateTime CreatedAt);

public sealed class OrderService
{
    private readonly NpgsqlDataSource _dataSource;

    public OrderService(NpgsqlDataSource source)
    {
        _dataSource = source;
    }

    public async Task<OrderView> CreateAsync(Guid userId, Guid requestId, decimal amount, string? description, CancellationToken ct)
    {
        if (requestId == Guid.Empty)
        {
            throw new ApiException(400, "Требуется UUID в заголовке Idempotency-Key.");
        }

        long amountMinor = Money.ToMinor(amount);
        string orderDescription = OrderRules.Description(description);
        Guid orderId = Guid.NewGuid();

        await using var connection = await _dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var insert = connection.Command("""
            INSERT INTO orders(id,user_id,request_id,amount_minor,description,status)
            VALUES (@id,@user,@request,@amount,@text,'NEW')
            ON CONFLICT(user_id,request_id) DO NOTHING
            """, transaction, ("id", orderId), ("user", userId), ("request", requestId),
            ("amount", amountMinor), ("text", orderDescription));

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
        if (order.Amount != amount || order.Description != orderDescription)
        {
            throw new ApiException(409, "Idempotency-Key уже использован для другого заказа.");
        }

        if (inserted)
        {
            var paymentRequest = new PaymentRequested(Guid.NewGuid(), orderId, userId, amountMinor);
            await Outbox.AddAsync(connection, transaction, paymentRequest, ct);
        }

        await transaction.CommitAsync(ct);
        return order;
    }

    public async Task<OrderView> GetAsync(Guid userId, Guid orderId, CancellationToken ct)
    {
        await using var command = _dataSource.CreateCommand(
            "SELECT id,user_id,amount_minor,description,status,failure_reason,created_at FROM orders WHERE id=@id AND user_id=@user");
        command.Parameters.AddWithValue("id", orderId);
        command.Parameters.AddWithValue("user", userId);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            throw new ApiException(404, "Заказ не найден.");
        }

        return Read(reader);
    }

    public async Task<IReadOnlyList<OrderView>> ListAsync(Guid userId, int limit, int offset, CancellationToken ct)
    {
        if (limit < 1 || limit > 200 || offset < 0 || offset > 1_000_000)
        {
            throw new ApiException(400, "limit: 1..200, offset: 0..1000000.");
        }

        await using var command = _dataSource.CreateCommand("""
            SELECT id,user_id,amount_minor,description,status,failure_reason,created_at
            FROM orders WHERE user_id=@user ORDER BY created_at DESC,id LIMIT @limit OFFSET @offset
            """);
        command.Parameters.AddWithValue("user", userId);
        command.Parameters.AddWithValue("limit", limit);
        command.Parameters.AddWithValue("offset", offset);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var result = new List<OrderView>();
        while (await reader.ReadAsync(ct))
        {
            result.Add(Read(reader));
        }

        return result;
    }

    private static OrderView Read(NpgsqlDataReader reader)
    {
        Guid orderId = reader.GetGuid(0);
        Guid userId = reader.GetGuid(1);
        decimal amount = Money.FromMinor(reader.GetInt64(2));
        string description = reader.GetString(3);
        string status = reader.GetString(4);
        string? failureReason = null;
        if (!reader.IsDBNull(5))
        {
            failureReason = reader.GetString(5);
        }

        DateTime createdAt = reader.GetDateTime(6);
        return new OrderView(orderId, userId, amount, "RUB", description, status, failureReason, createdAt);
    }
}
