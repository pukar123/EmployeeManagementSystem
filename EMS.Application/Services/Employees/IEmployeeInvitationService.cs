using EMS.Application.DTOs.Employee;

namespace EMS.Application.Services.Employees;

/// <summary>Employee invitations for signed-in users (the employee invitation endpoints).</summary>
public interface IEmployeeInvitationService
{
    /// <summary>
    /// Sends (or re-sends) the employee's invitation (R7). B28: refused when a non-admin would hand an admin-level role
    /// to the invited login.
    /// </summary>
    Task<EmployeeInvitationResponseModel> SendAsync(int employeeId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EmployeeInvitationResponseModel>> ListAsync(int employeeId, CancellationToken cancellationToken = default);

    Task RevokeAsync(int employeeId, int invitationId, CancellationToken cancellationToken = default);
}
