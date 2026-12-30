using EMS.Application.DTOs.Employee;
using EMS.Application.Services.Authorization;
using EMS.Domain.DbModels;
using EMS.Domain.Repositories.Interface;

namespace EMS.Application.Services.Employees;

/// <summary>
/// B28 (R7): runs the role grant guard before an invitation is sent, then hands over to the User Management
/// invitation port. The invited login (the linked one, or a new one with no roles) gets the employee's roles at the
/// next role sync, so that is the change checked.
/// </summary>
public sealed class EmployeeInvitationService : IEmployeeInvitationService
{
    private readonly IBaseRepository<Employee> _employees;
    private readonly IEmployeeInvitationGateway _invitations;
    private readonly IRoleGrantGuard _roleGrantGuard;

    public EmployeeInvitationService(
        IBaseRepository<Employee> employees,
        IEmployeeInvitationGateway invitations,
        IRoleGrantGuard roleGrantGuard)
    {
        _employees = employees;
        _invitations = invitations;
        _roleGrantGuard = roleGrantGuard;
    }

    public async Task<EmployeeInvitationResponseModel> SendAsync(int employeeId, CancellationToken cancellationToken = default)
    {
        // A missing or archived employee keeps the port's own answers (404 and 400).
        var employee = await _employees.GetByIdAsync(employeeId, cancellationToken);
        if (employee is not null && !employee.IsArchived)
        {
            IReadOnlyList<string> rolesNow = int.TryParse(employee.ExternalIdentityKey, out var linkedUserId)
                ? await _roleGrantGuard.GetLoginRoleKeysAsync(linkedUserId, cancellationToken)
                : [];
            var rolesAfter = await _roleGrantGuard.GetEffectiveRoleKeysAsync(
                employee.Id,
                employee.JobPositionId,
                cancellationToken: cancellationToken);
            await _roleGrantGuard.EnsureAllowedAsync(
                RoleGrantRoute.SendInvitation,
                employee,
                loginUserId: null,
                rolesNow,
                rolesAfter,
                cancellationToken);
        }

        return await _invitations.SendAsync(employeeId, cancellationToken);
    }

    public Task<IReadOnlyList<EmployeeInvitationResponseModel>> ListAsync(int employeeId, CancellationToken cancellationToken = default)
        => _invitations.ListAsync(employeeId, cancellationToken);

    public Task RevokeAsync(int employeeId, int invitationId, CancellationToken cancellationToken = default)
        => _invitations.RevokeAsync(employeeId, invitationId, cancellationToken);
}
