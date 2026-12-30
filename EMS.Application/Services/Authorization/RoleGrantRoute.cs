namespace EMS.Application.Services.Authorization;

/// <summary>
/// B28: the routes that change which roles a person holds (R1 to R7 in the B28 requirements). Each one calls
/// <see cref="IRoleGrantGuard"/> before it changes anything. The name is written to the refused-attempt audit row.
/// </summary>
public enum RoleGrantRoute
{
    /// <summary>R1: <c>PUT api/Employees/{id}/roles/direct-overrides</c>.</summary>
    DirectOverrides = 1,

    /// <summary>R2: <c>PUT api/Employees/{id}/linked-user/roles</c>.</summary>
    LinkedUserRoles = 2,

    /// <summary>R3: <c>POST api/Employees/{id}/transfers/position</c>.</summary>
    PositionTransfer = 3,

    /// <summary>R4: <c>POST api/Employees</c> with a job position.</summary>
    CreateEmployee = 4,

    /// <summary>R5: <c>POST api/Employees/{id}/scheduled-changes</c> of type TransferPosition.</summary>
    ScheduledPositionChange = 5,

    /// <summary>R6: <c>POST api/Employees/{id}/link-user</c>.</summary>
    LinkExistingLogin = 6,

    /// <summary>R7: <c>POST api/Employees/{id}/invitations</c>.</summary>
    SendInvitation = 7,

    /// <summary>R5 at apply time: the background job applying a scheduled position change, checked as its scheduler.</summary>
    ScheduledPositionChangeApplied = 8,
}
