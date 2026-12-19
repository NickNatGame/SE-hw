using Market.Contracts;
using Market.Infrastructure.Database;
using Market.Infrastructure.Messaging;
using Npgsql;
using PaymentsService.Domain;

namespace PaymentsService.Application;

public sealed class PaymentRequestHandler : IInboxHandler<PaymentRequested>
{
    public async Task HandleAsync(PaymentRequested message, NpgsqlConnection connection,
        NpgsqlTransaction transaction, CancellationToken ct)
    {
        message.Validate();
        // Different message_ids for one order must serialize even before a payments row exists.
        await using var orderLock = connection.Command("SELECT pg_advisory_xact_lock(hashtextextended(@order,0))",
            transaction, ("order", message.OrderId.ToString()));
        await orderLock.ExecuteNonQueryAsync(ct);
        await using var existing = connection.Command("SELECT user_id,amount_minor FROM payments WHERE order_id=@order",
            transaction, ("order", message.OrderId));
        await using (var reader = await existing.ExecuteReaderAsync(ct))
        {
            if (await reader.ReadAsync(ct))
            {
                if (reader.GetGuid(0) != message.UserId || reader.GetInt64(1) != message.AmountMinor)
                    throw new InvalidMessageException("The order_id was reused with a different payment.");
                return; // The first result and its durable Outbox entry remain authoritative.
            }
        }
        await using var account = connection.Command("SELECT balance_minor FROM accounts WHERE user_id=@user FOR UPDATE",
            transaction, ("user", message.UserId));
        var balance = (long?)await account.ExecuteScalarAsync(ct);
        var decision = PaymentDecision.Decide(balance, message.AmountMinor);
        if (decision.Succeeded)
        {
            // Conditional atomic SQL + row lock prevent overdrafts and lost updates.
            await using var debit = connection.Command("""
                UPDATE accounts SET balance_minor=balance_minor-@amount
                WHERE user_id=@user AND balance_minor>=@amount
                """, transaction, ("user", message.UserId), ("amount", message.AmountMinor));
            if (await debit.ExecuteNonQueryAsync(ct) != 1)
                throw new InvalidOperationException("Account changed while holding its row lock.");
        }
        await using var insert = connection.Command("""
            INSERT INTO payments(order_id,user_id,amount_minor,succeeded,failure_reason)
            VALUES (@order,@user,@amount,@success,@reason)
            """, transaction, ("order", message.OrderId), ("user", message.UserId),
            ("amount", message.AmountMinor), ("success", decision.Succeeded), ("reason", decision.FailureReason));
        await insert.ExecuteNonQueryAsync(ct);
        await Outbox.AddAsync(connection, transaction, new PaymentCompleted(Guid.NewGuid(), message.OrderId,
            message.UserId, message.AmountMinor, decision.Succeeded, decision.FailureReason), ct);
        // InboxWorker commits the debit, payment, result event, and Inbox completion together.
    }
}
