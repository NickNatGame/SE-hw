using Market.Infrastructure.Http;
using Microsoft.AspNetCore.Mvc;
using PaymentsService.Application;

namespace PaymentsService.Api;

public sealed record TopUpRequest(decimal Amount);

[Route("api/accounts")]
public sealed class AccountsController(AccountService accounts) : UserController
{
    [HttpPost]
    [ProducesResponseType<AccountView>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromHeader(Name = "X-User-Id")] Guid userId, CancellationToken ct)
    {
        var account = await accounts.CreateAsync(RequireUser(userId), ct);
        return CreatedAtAction(nameof(Get), account);
    }

    [HttpGet("balance")]
    public Task<AccountView> Get([FromHeader(Name = "X-User-Id")] Guid userId, CancellationToken ct)
        => accounts.GetAsync(RequireUser(userId), ct);

    [HttpPost("topups")]
    public Task<TopUpView> TopUp([FromHeader(Name = "X-User-Id")] Guid userId,
        [FromHeader(Name = "Idempotency-Key")] Guid requestId, TopUpRequest request, CancellationToken ct)
        => accounts.TopUpAsync(RequireUser(userId), requestId, request.Amount, ct);
}
