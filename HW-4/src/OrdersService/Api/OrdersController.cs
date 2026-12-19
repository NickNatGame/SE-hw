using Market.Infrastructure.Http;
using Microsoft.AspNetCore.Mvc;
using OrdersService.Application;

namespace OrdersService.Api;

public sealed record CreateOrderRequest(decimal Amount, string? Description);

[Route("api/orders")]
public sealed class OrdersController(OrderService orders) : UserController
{
    [HttpPost]
    [ProducesResponseType<OrderView>(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Create([FromHeader(Name = "X-User-Id")] Guid userId,
        [FromHeader(Name = "Idempotency-Key")] Guid requestId, CreateOrderRequest request, CancellationToken ct)
    {
        var order = await orders.CreateAsync(RequireUser(userId), requestId, request.Amount, request.Description, ct);
        return AcceptedAtAction(nameof(Get), new { orderId = order.Id }, order);
    }

    [HttpGet]
    public Task<IReadOnlyList<OrderView>> List([FromHeader(Name = "X-User-Id")] Guid userId,
        CancellationToken ct, [FromQuery] int limit = 50, [FromQuery] int offset = 0)
        => orders.ListAsync(RequireUser(userId), limit, offset, ct);

    [HttpGet("{orderId:guid}")]
    public Task<OrderView> Get(Guid orderId, [FromHeader(Name = "X-User-Id")] Guid userId, CancellationToken ct)
        => orders.GetAsync(RequireUser(userId), orderId, ct);
}
