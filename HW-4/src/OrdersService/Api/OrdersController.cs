using Market.Infrastructure.Http;
using Microsoft.AspNetCore.Mvc;
using OrdersService.Application;

namespace OrdersService.Api;

public sealed record CreateOrderRequest(decimal Amount, string? Description);

[Route("api/orders")]
public sealed class OrdersController : UserController
{
    private readonly OrderService _orders;

    public OrdersController(OrderService orders)
    {
        _orders = orders;
    }

    [HttpPost]
    [ProducesResponseType<OrderView>(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> Create([FromHeader(Name = "X-User-Id")] Guid userId,
        [FromHeader(Name = "Idempotency-Key")] Guid requestId, CreateOrderRequest request, CancellationToken ct)
    {
        RequireUser(userId);
        var order = await _orders.CreateAsync(userId, requestId, request.Amount, request.Description, ct);
        return AcceptedAtAction(nameof(Get), new { orderId = order.Id }, order);
    }

    [HttpGet]
    public Task<IReadOnlyList<OrderView>> List([FromHeader(Name = "X-User-Id")] Guid userId,
        CancellationToken ct, [FromQuery] int limit = 50, [FromQuery] int offset = 0)
    {
        RequireUser(userId);
        return _orders.ListAsync(userId, limit, offset, ct);
    }

    [HttpGet("{orderId:guid}")]
    public Task<OrderView> Get(Guid orderId, [FromHeader(Name = "X-User-Id")] Guid userId, CancellationToken ct)
    {
        RequireUser(userId);
        return _orders.GetAsync(userId, orderId, ct);
    }
}
