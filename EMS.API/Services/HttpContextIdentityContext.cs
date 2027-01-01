using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using EMS.Application.Services.Authorization;
using Pukar.Shared.Authorization;

namespace EMS.API.Services;

public sealed class HttpContextIdentityContext : IIdentityContext
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public HttpContextIdentityContext(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    public UserIdentitySnapshot GetCurrent()
    {
        var user = _httpContextAccessor.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated != true)
            return new UserIdentitySnapshot();

        var sub = user.FindFirstValue(JwtRegisteredClaimNames.Sub)
                  ?? user.FindFirstValue(ClaimTypes.NameIdentifier);

        int? userId = int.TryParse(sub, out var parsed) ? parsed : null;

        // B30: the one helper that reads role claims (both claim types, trimmed, upper case, no duplicates).
        var roleKeys = AdminRoles.RoleKeysFrom(user);

        return new UserIdentitySnapshot
        {
            UserId = userId,
            Email = user.FindFirstValue(JwtRegisteredClaimNames.Email),
            UserName = user.FindFirstValue(JwtRegisteredClaimNames.Name)
                       ?? user.FindFirstValue(ClaimTypes.Name),
            RoleKeys = roleKeys,
        };
    }
}
