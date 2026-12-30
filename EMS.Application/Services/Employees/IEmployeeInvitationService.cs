using EMS.Application.DTOs.Employee;

namespace EMS.Application.Services.Employees;

public interface IEmployeeInvitationService
{
    /// <summary>
    /// Sends (or re-sends) the employee's invitation for a signed-in user (R7). B28: refused when a non-admin would
    /// hand an admin-level role to the login (see <c>IRoleGrantGuard</c>).
    /// </summary>
    Task<EmployeeInvitationResponseModel> SendAsync(int employeeId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The integration outbox's identity provisioning for a new employee, with no signed-in user. It does not call the
    /// role grant guard again: the roles were checked when the employee was created (B28 R4).
    /// </summary>
    Task<EmployeeInvitationResponseModel> SendForProvisioningAsync(int employeeId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EmployeeInvitationResponseModel>> ListAsync(int employeeId, CancellationToken cancellationToken = default);

    Task RevokeAsync(int employeeId, int invitationId, CancellationToken cancellationToken = default);
}
