using Market.Contracts;
using Market.Infrastructure.Database;
using Market.Infrastructure.Http;
using Npgsql;

namespace PaymentsService.Application;

public sealed record AccountView(Guid UserId, decimal Balance, string Currency = "RUB");
public sealed record TopUpView(Guid RequestId, decimal Amount, decimal BalanceAfter, string Currency = "RUB");

public sealed class AccountService(NpgsqlDataSource source)
{
    public async Task<AccountView> CreateAsync(Guid userId, CancellationToken ct)
    {
        await using var command = source.CreateCommand(
            "INSERT INTO accounts(user_id) VALUES (@user) ON CONFLICT (user_id) DO NOTHING");
        command.Parameters.AddWithValue("user", userId);
        if (await command.ExecuteNonQueryAsync(ct) == 0) throw new ApiException(409, "Счёт уже существует.");
        return new(userId, 0m);
    }

    public async Task<AccountView> GetAsync(Guid userId, CancellationToken ct)
    {
        await using var command = source.CreateCommand("SELECT balance_minor FROM accounts WHERE user_id=@user");
        command.Parameters.AddWithValue("user", userId);
        var balance = await command.ExecuteScalarAsync(ct);
        if (balance is null) throw new ApiException(404, "Счёт не найден.");
        return new(userId, Money.FromMinor((long)balance));
    }

    public async Task<TopUpView> TopUpAsync(Guid userId, Guid requestId, decimal amount, CancellationToken ct)
    {
        if (requestId == Guid.Empty) throw new ApiException(400, "Требуется UUID в заголовке Idempotency-Key.");
        var minor = Money.ToMinor(amount);
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        // All changes to this account (including payment debits) acquire the same row lock.
        await using var get = connection.Command("SELECT balance_minor FROM accounts WHERE user_id=@user FOR UPDATE",
            transaction, ("user", userId));
        var value = await get.ExecuteScalarAsync(ct);
        if (value is null) throw new ApiException(404, "Счёт не найден.");
        var balance = (long)value;
        await using var existing = connection.Command(
            "SELECT amount_minor,balance_after_minor FROM topups WHERE user_id=@user AND request_id=@request",
            transaction, ("user", userId), ("request", requestId));
        await using (var reader = await existing.ExecuteReaderAsync(ct))
        {
            if (await reader.ReadAsync(ct))
            {
                if (reader.GetInt64(0) != minor) throw new ApiException(409, "Idempotency-Key уже использован для другой суммы.");
                return new(requestId, amount, Money.FromMinor(reader.GetInt64(1)));
            }
        }
        if (balance > Money.MaximumMinor - minor) throw new ApiException(409, "Превышен максимальный баланс счёта.");
        await using var update = connection.Command(
            "UPDATE accounts SET balance_minor=balance_minor+@amount WHERE user_id=@user",
            transaction, ("user", userId), ("amount", minor));
        await update.ExecuteNonQueryAsync(ct);
        await using var insert = connection.Command("""
            INSERT INTO topups(user_id,request_id,amount_minor,balance_after_minor) VALUES (@user,@request,@amount,@balance)
            """, transaction, ("user", userId), ("request", requestId), ("amount", minor), ("balance", balance + minor));
        await insert.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
        return new(requestId, amount, Money.FromMinor(balance + minor));
    }
}
