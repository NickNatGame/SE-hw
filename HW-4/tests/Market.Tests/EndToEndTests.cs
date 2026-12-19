using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Market.Contracts;
using Microsoft.Extensions.Configuration;
using Market.Infrastructure.Messaging;
using OrdersService.Application;
using PaymentsService.Application;

namespace Market.Tests;

public sealed class EndToEndTests : IDisposable
{
    private readonly HttpClient _client = new()
    {
        BaseAddress = new Uri(Environment.GetEnvironmentVariable("MARKET_URL") ?? "http://localhost:5100"),
        Timeout = TimeSpan.FromSeconds(10)
    };

    [IntegrationFact]
    public async Task FullApiScenarioIncludesAllSixOperationsAndUserIsolation()
    {
        var user = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Created, (await Send(HttpMethod.Post, "/api/accounts", user)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Post, "/api/accounts", user)).StatusCode);
        var key = Guid.NewGuid();
        var topup = await Send(HttpMethod.Post, "/api/accounts/topups", user, new { amount = 100.01m }, key);
        Assert.Equal(HttpStatusCode.OK, topup.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Post, "/api/accounts/topups", user, new { amount = 100.01m }, key)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(HttpMethod.Post, "/api/accounts/topups", user, new { amount = 100m }, key)).StatusCode);
        var orderKey = Guid.NewGuid();
        var order = await CreateOrder(user, 12.34m, orderKey);
        Assert.Equal(order.Id, (await CreateOrder(user, 12.34m, orderKey)).Id);
        await WaitForStatus(user, order.Id, "FINISHED");
        var balance = await Read<AccountView>(await Send(HttpMethod.Get, "/api/accounts/balance", user));
        Assert.Equal(87.67m, balance.Balance);
        var orders = await Read<OrderView[]>(await Send(HttpMethod.Get, "/api/orders?limit=10&offset=0", user));
        Assert.Single(orders);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, $"/api/orders/{order.Id}", Guid.NewGuid())).StatusCode);
        Assert.Empty(await Read<OrderView[]>(await Send(HttpMethod.Get, "/api/orders", Guid.NewGuid())));
        using var docs = await _client.GetAsync("/orders/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.OK, docs.StatusCode);
        using var paymentDocs = await _client.GetAsync("/payments/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.OK, paymentDocs.StatusCode);
    }

    [IntegrationFact]
    public async Task FailedPaymentIsFinalEvenIfAccountIsLaterFunded()
    {
        var absent = Guid.NewGuid();
        var missing = await CreateOrder(absent, 10m, Guid.NewGuid());
        var failed = await WaitForStatus(absent, missing.Id, "CANCELLED");
        Assert.Equal("AccountNotFound", failed.FailureReason);
        var user = Guid.NewGuid();
        await Send(HttpMethod.Post, "/api/accounts", user);
        var poor = await CreateOrder(user, 10m, Guid.NewGuid());
        Assert.Equal("InsufficientFunds", (await WaitForStatus(user, poor.Id, "CANCELLED")).FailureReason);
        await Send(HttpMethod.Post, "/api/accounts/topups", user, new { amount = 100m }, Guid.NewGuid());
        Assert.Equal("CANCELLED", (await Read<OrderView>(await Send(HttpMethod.Get, $"/api/orders/{poor.Id}", user))).Status);
        Assert.Equal(100m, (await Read<AccountView>(await Send(HttpMethod.Get, "/api/accounts/balance", user))).Balance);
    }

    [IntegrationFact]
    public async Task ApiRejectsInvalidMoneyDescriptionsHeadersAndPagination()
    {
        var user = Guid.NewGuid();
        foreach (var amount in new[] { 0m, -1m, 0.001m, 1_000_000_000.01m })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/api/orders", user,
                new { amount, description = "Книга" }, Guid.NewGuid())).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/api/accounts/topups", user,
                new { amount }, Guid.NewGuid())).StatusCode);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/api/orders", user,
            new { amount = 1, description = " " }, Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/api/orders", user,
            new { amount = 1, description = new string('x', 1001) }, Guid.NewGuid())).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Post, "/api/orders", user,
            new { amount = 1, description = "Книга" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Get, "/api/orders?limit=201", user)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Get, "/api/orders?offset=-1", user)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(HttpMethod.Get, "/api/orders", Guid.Empty)).StatusCode);
        using var noHeader = await _client.GetAsync("/api/accounts/balance");
        Assert.Equal(HttpStatusCode.BadRequest, noHeader.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(HttpMethod.Get, "/api/accounts/balance", user)).StatusCode);
    }

    [IntegrationFact]
    public async Task RealBrokerRedeliveryCannotDebitTwiceAndMalformedPayloadGoesToDeadLetterQueue()
    {
        var user = Guid.NewGuid();
        await Send(HttpMethod.Post, "/api/accounts", user);
        await Send(HttpMethod.Post, "/api/accounts/topups", user, new { amount = 100m }, Guid.NewGuid());
        var order = await CreateOrder(user, 10m, Guid.NewGuid());
        await WaitForStatus(user, order.Id, "FINISHED");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["RabbitMq:Host"] = Environment.GetEnvironmentVariable("MARKET_RABBIT_HOST") ?? "localhost",
            ["RabbitMq:Port"] = Environment.GetEnvironmentVariable("MARKET_RABBIT_PORT") ?? "5672"
        }).Build();
        using var connection = new RabbitConnection(configuration).Open();
        using var channel = connection.CreateModel();
        RabbitConnection.DeclareQueue(channel, Queues.PaymentRequests);
        channel.ConfirmSelect();
        var message = new PaymentRequested(Guid.NewGuid(), order.Id, user, 1000);
        for (var i = 0; i < 10; i++)
        {
            var body = JsonSerializer.SerializeToUtf8Bytes(i < 5 ? message : message with { MessageId = Guid.NewGuid() }, EventJson.Options);
            channel.BasicPublish("", Queues.PaymentRequests, true, null, body);
        }
        var deadBefore = channel.MessageCount(Queues.PaymentRequests + ".dead");
        channel.BasicPublish("", Queues.PaymentRequests, true, null, Encoding.UTF8.GetBytes("not a JSON event"));
        channel.WaitForConfirmsOrDie(TimeSpan.FromSeconds(5));
        await TestHelpers.Eventually(() => Task.FromResult(channel.MessageCount(Queues.PaymentRequests + ".dead") > deadBefore));
        // Wait until business duplicate messages are durably marked processed, rather than only sleeping.
        await using var db = Npgsql.NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("MARKET_PAYMENTS_DB") ??
            "Host=localhost;Port=5542;Database=payments;Username=payments;Password=payments-local-password");
        await TestHelpers.Eventually(async () => await TestHelpers.Count(db,
            "SELECT count(*) FROM inbox WHERE payload->>'orderId'=@id::text AND processed_at IS NOT NULL", order.Id) == 7);
        Assert.Equal(90m, (await Read<AccountView>(await Send(HttpMethod.Get, "/api/accounts/balance", user))).Balance);
        Assert.Equal(1, await TestHelpers.Count(db, "SELECT count(*) FROM payments WHERE order_id=@id", order.Id));
        Assert.Equal(1, await TestHelpers.Count(db, "SELECT count(*) FROM outbox WHERE payload->>'orderId'=@id::text", order.Id));
    }

    private async Task<OrderView> CreateOrder(Guid user, decimal amount, Guid key)
    {
        var response = await Send(HttpMethod.Post, "/api/orders", user, new { amount, description = "Книга" }, key);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.NotNull(response.Headers.Location);
        return await Read<OrderView>(response);
    }

    private async Task<OrderView> WaitForStatus(Guid user, Guid id, string status)
    {
        OrderView? result = null;
        await TestHelpers.Eventually(async () =>
        {
            result = await Read<OrderView>(await Send(HttpMethod.Get, $"/api/orders/{id}", user));
            return result.Status == status;
        });
        return result!;
    }

    private Task<HttpResponseMessage> Send(HttpMethod method, string path, Guid user, object? body = null, Guid? key = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add("X-User-Id", user.ToString());
        if (key.HasValue) request.Headers.Add("Idempotency-Key", key.ToString());
        if (body is not null) request.Content = JsonContent.Create(body);
        return _client.SendAsync(request);
    }

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    public void Dispose() => _client.Dispose();
}
