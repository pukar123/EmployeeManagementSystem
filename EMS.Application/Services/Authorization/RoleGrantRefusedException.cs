using Pukar.Shared;

namespace EMS.Application.Services.Authorization;

/// <summary>
/// B28: thrown by <see cref="IRoleGrantGuard"/> when a non-admin tries to give or remove an admin-level role.
/// It is a <see cref="BusinessRuleException"/>, so every existing catch still sees it; the employee controllers turn
/// it into 403 with the message in the body.
/// </summary>
public sealed class RoleGrantRefusedException : BusinessRuleException
{
    public RoleGrantRefusedException(string message, IReadOnlyList<string> adminLevelRoleKeys)
        : base(message)
    {
        AdminLevelRoleKeys = adminLevelRoleKeys;
    }

    /// <summary>The admin-level role keys that would have been given or removed (for logs and tests; not in the message).</summary>
    public IReadOnlyList<string> AdminLevelRoleKeys { get; }
}
