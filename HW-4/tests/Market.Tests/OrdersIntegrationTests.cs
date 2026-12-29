using Market.Contracts;
using Market.Infrastructure.Http;
using Market.Infrastructure.Messaging;
using OrdersService.Application;

namespace Market.Tests;

[Collection("Database")]
public sealed class OrdersIntegrationTests(DatabaseFixture db)
{
    [IntegrationFact]
    public async Task ParallelOrderRetriesCreateOneOrderAndOneOutboxEvent()
    {
        var user = Guid.NewGuid();
        var key = Guid.NewGuid();
        var service = new OrderService(db.Orders);
        var results = await Task.WhenAll(Enumerable.Range(0, 30).Select(_ => service.CreateAsync(user, key, 12.34m, "Книга", default)));
        var id = results[0].Id;
        Assert.All(results, order => Assert.Equal(id, order.Id));
        Assert.Equal(1, await TestHelpers.Count(db.Orders, "SELECT count(*) FROM orders WHERE user_id=@id", user));
        Assert.Equal(1, await TestHelpers.Count(db.Orders, "SELECT count(*) FROM outbox WHERE payload->>'orderId'=@id::text", id));
        var error = await Assert.ThrowsAsync<ApiException>(() => service.CreateAsync(user, key, 99m, "Книга", default));
        Assert.Equal(409, error.StatusCode);
    }

    [IntegrationFact]
    public async Task RepeatedResultIsHarmlessAndConflictingFinalResultIsQuarantined()
    {
        var user = Guid.NewGuid();
        var service = new OrderService(db.Orders);
        var order = await service.CreateAsync(user, Guid.NewGuid(), 10m, "Книга", default);
        var result = new PaymentCompleted(Guid.NewGuid(), order.Id, user, 1000, true, null);
        var inbox = new Inbox<PaymentCompleted>(db.Orders);
        await inbox.StoreAsync(result, default);
        await TestHelpers.WithWorkers(db.Orders, new PaymentResultHandler(), async () =>
        {
            await TestHelpers.Eventually(async () => (await service.GetAsync(user, order.Id, default)).Status == "FINISHED");
            var duplicate = result with { MessageId = Guid.NewGuid() };
            await inbox.StoreAsync(duplicate, default);
            await TestHelpers.Eventually(async () => await TestHelpers.Count(db.Orders,
                "SELECT count(*) FROM inbox WHERE message_id=@id AND processed_at IS NOT NULL", duplicate.MessageId) == 1);
            var conflict = result with { MessageId = Guid.NewGuid(), Succeeded = false, FailureReason = "InsufficientFunds" };
            await inbox.StoreAsync(conflict, default);
            await TestHelpers.Eventually(async () => await TestHelpers.Count(db.Orders,
                "SELECT count(*) FROM inbox WHERE message_id=@id AND rejected_at IS NOT NULL", conflict.MessageId) == 1);
            Assert.Equal("FINISHED", (await service.GetAsync(user, order.Id, default)).Status);
        });
    }

    [IntegrationFact]
    public async Task OwnerAndAmountAreCheckedBeforeChangingOrder()
    {
        var user = Guid.NewGuid();
        var service = new OrderService(db.Orders);
        var order = await service.CreateAsync(user, Guid.NewGuid(), 10m, "Книга", default);
        var result = new PaymentCompleted(Guid.NewGuid(), order.Id, Guid.NewGuid(), 1000, true, null);
        await new Inbox<PaymentCompleted>(db.Orders).StoreAsync(result, default);
        await TestHelpers.WithWorkers(db.Orders, new PaymentResultHandler(), async () =>
        {
            await TestHelpers.Eventually(async () => await TestHelpers.Count(db.Orders,
                "SELECT count(*) FROM inbox WHERE message_id=@id AND rejected_at IS NOT NULL", result.MessageId) == 1);
            Assert.Equal("NEW", (await service.GetAsync(user, order.Id, default)).Status);
        });
        Assert.Empty(await service.ListAsync(Guid.NewGuid(), 50, 0, default));
        var error = await Assert.ThrowsAsync<ApiException>(() => service.GetAsync(Guid.NewGuid(), order.Id, default));
        Assert.Equal(404, error.StatusCode);
    }
}
