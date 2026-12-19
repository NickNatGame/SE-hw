using Market.Contracts;
using Market.Infrastructure.Database;
using Market.Infrastructure.Messaging;
using Npgsql;
using OrdersService.Domain;

namespace OrdersService.Application;

public sealed class PaymentResultHandler : IInboxHandler<PaymentCompleted>
{
    public async Task HandleAsync(PaymentCompleted message, NpgsqlConnection connection,
        NpgsqlTransaction transaction, CancellationToken ct)
    {
        var status = OrderRules.FinalStatus(message);

        await using var select = connection.Command(
            "SELECT user_id,amount_minor,status,failure_reason FROM orders WHERE id=@id FOR UPDATE",
            transaction, ("id", message.OrderId));
        string currentStatus;
        string? currentFailureReason = null;

        await using (var reader = await select.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct))
            {
                throw new InvalidMessageException("Result refers to an unknown order.");
            }

            if (reader.GetGuid(0) != message.UserId || reader.GetInt64(1) != message.AmountMinor)
            {
                throw new InvalidMessageException("Result does not match the order's owner or amount.");
            }

            currentStatus = reader.GetString(2);
            if (!reader.IsDBNull(3))
            {
                currentFailureReason = reader.GetString(3);
            }
        }

        if (currentStatus != OrderRules.New)
        {
            if (currentStatus != status || currentFailureReason != message.FailureReason)
            {
                throw new InvalidMessageException("Conflicting final payment result.");
            }

            return;
        }

        await using var update = connection.Command(
            "UPDATE orders SET status=@status, failure_reason=@reason WHERE id=@id AND status='NEW'",
            transaction, ("status", status), ("reason", message.FailureReason), ("id", message.OrderId));
        await update.ExecuteNonQueryAsync(ct);
    }
}
