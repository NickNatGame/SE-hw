using Microsoft.AspNetCore.Mvc;

namespace Market.Infrastructure.Http;

[ApiController]
public abstract class UserController : ControllerBase
{
    protected static Guid RequireUser(Guid userId)
    {
        if (userId == Guid.Empty)
        {
            throw new ApiException(400, "Требуется непустой UUID в заголовке X-User-Id.");
        }

        return userId;
    }
}
