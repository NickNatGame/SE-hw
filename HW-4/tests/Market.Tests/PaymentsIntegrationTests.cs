using Market.Contracts;
using Market.Infrastructure.Messaging;
using Npgsql;
using PaymentsService.Application;

namespace Market.Tests;

[Collection("Database")]
public sealed class PaymentsIntegrationTests(DatabaseFixture db)
{
    [IntegrationFact]
    public async Task DuplicatesWithBothSameAndDifferentMessageIdsDebitOnlyOnce()
    {
        var user = Guid.NewGuid();
        var accounts = new AccountService(db.Payments);
        await accounts.CreateAsync(user, default);
        await accounts.TopUpAsync(user, Guid.NewGuid(), 100m, default);
        var message = new PaymentRequested(Guid.NewGuid(), Guid.NewGuid(), user, 1234);
        var inbox = new Inbox<PaymentRequested>(db.Payments);
        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => inbox.StoreAsync(message, default)));
        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => inbox.StoreAsync(message with { MessageId = Guid.NewGuid() }, default)));
        await TestHelpers.WithWorkers(db.Payments, new PaymentRequestHandler(), async () =>
        {
            await TestHelpers.Eventually(async () => await TestHelpers.Count(db.Payments,
                "SELECT count(*) FROM inbox WHERE payload->>'userId'=@id::text AND processed_at IS NOT NULL", user) == 21);
            Assert.Equal(87.66m, (await accounts.GetAsync(user, default)).Balance);
            Assert.Equal(1, await TestHelpers.Count(db.Payments, "SELECT count(*) FROM payments WHERE order_id=@id", message.OrderId));
            Assert.Equal(1, await TestHelpers.Count(db.Payments,
                "SELECT count(*) FROM outbox WHERE payload->>'orderId'=@id::text", message.OrderId));
        });
    }

    [IntegrationFact]
    public async Task ConcurrentPaymentsCannotOverdrawAnAccount()
    {
        var user = Guid.NewGuid();
        var accounts = new AccountService(db.Payments);
        await accounts.CreateAsync(user, default);
        await accounts.TopUpAsync(user, Guid.NewGuid(), 50m, default);
        var inbox = new Inbox<PaymentRequested>(db.Payments);
        await Task.WhenAll(Enumerable.Range(0, 100).Select(_ =>
            inbox.StoreAsync(new(Guid.NewGuid(), Guid.NewGuid(), user, 100), default)));
        await TestHelpers.WithWorkers(db.Payments, new PaymentRequestHandler(), async () =>
        {
            await TestHelpers.Eventually(async () => await TestHelpers.Count(db.Payments,
                "SELECT count(*) FROM payments WHERE user_id=@id", user) == 100);
            Assert.Equal(0m, (await accounts.GetAsync(user, default)).Balance);
            Assert.Equal(50, await TestHelpers.Count(db.Payments,
                "SELECT count(*) FROM payments WHERE user_id=@id AND succeeded", user));
            Assert.Equal(50, await TestHelpers.Count(db.Payments,
                "SELECT count(*) FROM payments WHERE user_id=@id AND failure_reason='InsufficientFunds'", user));
        });
    }

    [IntegrationFact]
    public async Task ConcurrentTopupsAndDebitsPreserveEveryKopeck()
    {
        var user = Guid.NewGuid();
        var accounts = new AccountService(db.Payments);
        await accounts.CreateAsync(user, default);
        await accounts.TopUpAsync(user, Guid.NewGuid(), 100m, default);
        var inbox = new Inbox<PaymentRequested>(db.Payments);
        await TestHelpers.WithWorkers(db.Payments, new PaymentRequestHandler(), async () =>
        {
            await Task.WhenAll(Enumerable.Range(0, 100).Select(async _ =>
            {
                await inbox.StoreAsync(new(Guid.NewGuid(), Guid.NewGuid(), user, 100), default);
                await accounts.TopUpAsync(user, Guid.NewGuid(), 1m, default);
            }));
            await TestHelpers.Eventually(async () => await TestHelpers.Count(db.Payments,
                "SELECT count(*) FROM payments WHERE user_id=@id AND succeeded", user) == 100);
            Assert.Equal(100m, (await accounts.GetAsync(user, default)).Balance);
        });
    }

    [IntegrationFact]
    public async Task ConcurrentRetriesOfTopupAreIdempotentAndAmountConflictsAreRejected()
    {
        var user = Guid.NewGuid();
        var key = Guid.NewGuid();
        var accounts = new AccountService(db.Payments);
        await accounts.CreateAsync(user, default);
        var results = await Task.WhenAll(Enumerable.Range(0, 30).Select(_ => accounts.TopUpAsync(user, key, 0.01m, default)));
        Assert.All(results, result => Assert.Equal(0.01m, result.BalanceAfter));
        Assert.Equal(0.01m, (await accounts.GetAsync(user, default)).Balance);
        var error = await Assert.ThrowsAsync<Market.Infrastructure.Http.ApiException>(() => accounts.TopUpAsync(user, key, 1m, default));
        Assert.Equal(409, error.StatusCode);
    }

    [IntegrationFact]
    public async Task FailureAfterDebitRollsBackDebitPaymentAndOutboxThenRetries()
    {
        var user = Guid.NewGuid();
        var accounts = new AccountService(db.Payments);
        await accounts.CreateAsync(user, default);
        await accounts.TopUpAsync(user, Guid.NewGuid(), 100m, default);
        var request = new PaymentRequested(Guid.NewGuid(), Guid.NewGuid(), user, 2500);
        await new Inbox<PaymentRequested>(db.Payments).StoreAsync(request, default);
        await TestHelpers.WithWorkers(db.Payments, new FailOnceHandler(), async () =>
        {
            await TestHelpers.Eventually(async () => await TestHelpers.Count(db.Payments,
                "SELECT count(*) FROM inbox WHERE message_id=@id AND attempts=1 AND processed_at IS NULL", request.MessageId) == 1);
            Assert.Equal(100m, (await accounts.GetAsync(user, default)).Balance);
            Assert.Equal(0, await TestHelpers.Count(db.Payments, "SELECT count(*) FROM payments WHERE order_id=@id", request.OrderId));
            Assert.Equal(0, await TestHelpers.Count(db.Payments,
                "SELECT count(*) FROM outbox WHERE payload->>'orderId'=@id::text", request.OrderId));
            await TestHelpers.Eventually(async () => await TestHelpers.Count(db.Payments,
                "SELECT count(*) FROM inbox WHERE message_id=@id AND processed_at IS NOT NULL", request.MessageId) == 1);
            Assert.Equal(75m, (await accounts.GetAsync(user, default)).Balance);
        }, count: 1);
    }

    [IntegrationFact]
    public async Task ReusedMessageIdWithChangedPayloadIsRejected()
    {
        var request = new PaymentRequested(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 100);
        var inbox = new Inbox<PaymentRequested>(db.Payments);
        await inbox.StoreAsync(request, default);
        await Assert.ThrowsAsync<InvalidMessageException>(() => inbox.StoreAsync(request with { AmountMinor = 200 }, default));
        await TestHelpers.WithWorkers(db.Payments, new PaymentRequestHandler(), async () =>
        {
            await TestHelpers.Eventually(async () => await TestHelpers.Count(db.Payments,
                "SELECT count(*) FROM inbox WHERE message_id=@id AND processed_at IS NOT NULL", request.MessageId) == 1);
        });
    }

    [IntegrationFact]
    public async Task BalanceLimitIsEnforcedWithoutRecordingAFailedTopup()
    {
        var user = Guid.NewGuid();
        var accounts = new AccountService(db.Payments);
        await accounts.CreateAsync(user, default);
        await accounts.TopUpAsync(user, Guid.NewGuid(), Money.Maximum, default);
        var error = await Assert.ThrowsAsync<Market.Infrastructure.Http.ApiException>(() =>
            accounts.TopUpAsync(user, Guid.NewGuid(), 0.01m, default));
        Assert.Equal(409, error.StatusCode);
        Assert.Equal(Money.Maximum, (await accounts.GetAsync(user, default)).Balance);
        Assert.Equal(1, await TestHelpers.Count(db.Payments, "SELECT count(*) FROM topups WHERE user_id=@id", user));
    }

    [IntegrationFact]
    public async Task FailedPaymentRemainsFailedOnRedeliveryAfterAccountIsFunded()
    {
        var user = Guid.NewGuid();
        var accounts = new AccountService(db.Payments);
        var inbox = new Inbox<PaymentRequested>(db.Payments);
        var first = new PaymentRequested(Guid.NewGuid(), Guid.NewGuid(), user, 1000);
        await inbox.StoreAsync(first, default);
        await TestHelpers.WithWorkers(db.Payments, new PaymentRequestHandler(), async () =>
        {
            await TestHelpers.Eventually(async () => await TestHelpers.Count(db.Payments,
                "SELECT count(*) FROM payments WHERE order_id=@id AND failure_reason='AccountNotFound'", first.OrderId) == 1);
            await accounts.CreateAsync(user, default);
            await accounts.TopUpAsync(user, Guid.NewGuid(), 100m, default);
            var duplicate = first with { MessageId = Guid.NewGuid() };
            await inbox.StoreAsync(duplicate, default);
            await TestHelpers.Eventually(async () => await TestHelpers.Count(db.Payments,
                "SELECT count(*) FROM inbox WHERE message_id=@id AND processed_at IS NOT NULL", duplicate.MessageId) == 1);
            Assert.Equal(100m, (await accounts.GetAsync(user, default)).Balance);
            Assert.Equal(1, await TestHelpers.Count(db.Payments,
                "SELECT count(*) FROM outbox WHERE payload->>'orderId'=@id::text", first.OrderId));
        });
    }

    private sealed class FailOnceHandler : IInboxHandler<PaymentRequested>
    {
        private bool _failed;
        public async Task HandleAsync(PaymentRequested message, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken ct)
        {
            await new PaymentRequestHandler().HandleAsync(message, connection, transaction, ct);
            if (!_failed) { _failed = true; throw new InvalidOperationException("Injected failure after all business writes."); }
        }
    }
}
