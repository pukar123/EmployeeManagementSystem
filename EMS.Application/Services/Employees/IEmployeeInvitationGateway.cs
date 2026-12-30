using EMS.Application.DTOs.Employee;

namespace EMS.Application.Services.Employees;

/// <summary>
/// EMS-owned port for User Management invitations (implemented in Infrastructure). It does no role check of its own.
/// Signed-in users reach it only through <see cref="IEmployeeInvitationService"/>, which runs the B28 role grant guard
/// first (R7). The integration outbox calls it directly to provision a new employee's login: those roles were checked
/// when the employee was created (R4), and only employee creation queues that message.
/// </summary>
public interface IEmployeeInvitationGateway
{
    Task<EmployeeInvitationResponseModel> SendAsync(int employeeId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<EmployeeInvitationResponseModel>> ListAsync(int employeeId, CancellationToken cancellationToken = default);

    Task RevokeAsync(int employeeId, int invitationId, CancellationToken cancellationToken = default);
}
