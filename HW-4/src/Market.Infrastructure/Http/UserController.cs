using Microsoft.AspNetCore.Mvc;

namespace Market.Infrastructure.Http;

[ApiController]
public abstract class UserController : ControllerBase
{
    protected static Guid RequireUser(Guid userId) => userId != Guid.Empty
        ? userId : throw new ApiException(400, "Требуется непустой UUID в заголовке X-User-Id.");
}
