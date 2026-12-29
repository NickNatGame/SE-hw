using Market.Infrastructure.Http;
using Microsoft.AspNetCore.Mvc;
using PaymentsService.Application;

namespace PaymentsService.Api;

public sealed record TopUpRequest(decimal Amount);

[Route("api/accounts")]
public sealed class AccountsController : UserController
{
    private readonly AccountService _accounts;

    public AccountsController(AccountService accounts)
    {
        _accounts = accounts;
    }

    [HttpPost]
    [ProducesResponseType<AccountView>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create([FromHeader(Name = "X-User-Id")] Guid userId, CancellationToken ct)
    {
        RequireUser(userId);
        var account = await _accounts.CreateAsync(userId, ct);
        return CreatedAtAction(nameof(Get), account);
    }

    [HttpGet("balance")]
    public Task<AccountView> Get([FromHeader(Name = "X-User-Id")] Guid userId, CancellationToken ct)
    {
        RequireUser(userId);
        return _accounts.GetAsync(userId, ct);
    }

    [HttpPost("topups")]
    public Task<TopUpView> TopUp([FromHeader(Name = "X-User-Id")] Guid userId,
        [FromHeader(Name = "Idempotency-Key")] Guid requestId, TopUpRequest request, CancellationToken ct)
    {
        RequireUser(userId);
        return _accounts.TopUpAsync(userId, requestId, request.Amount, ct);
    }
}
