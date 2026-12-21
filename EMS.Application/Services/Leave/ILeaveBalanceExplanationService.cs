using EMS.Application.DTOs.Leave;

namespace EMS.Application.Services.Leave;

/// <summary>
/// B18 "Why is my balance this number?": read-only, plain-English explanations of one leave balance from its ledger
/// entries (B17). Access is the B06 View rule (<see cref="ILeaveEmployeeAccessService.EnsureCanViewEmployeeLeaveAsync"/>):
/// the employee, their current direct manager, or a leave admin.
/// </summary>
public interface ILeaveBalanceExplanationService
{
    /// <summary>The signed-in user's own balance. An unlinked user is denied (403).</summary>
    /// <param name="leaveTypeId">The leave type.</param>
    /// <param name="leaveYear">"current" (default), "all", "before" or a leave-year start date (yyyy-MM-dd).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<LeaveBalanceExplanationResponseModel> GetMineAsync(
        int leaveTypeId,
        string? leaveYear,
        CancellationToken cancellationToken = default);

    /// <summary>Another employee's balance (or one's own), after the B06 View check.</summary>
    /// <param name="employeeId">The employee.</param>
    /// <param name="leaveTypeId">The leave type.</param>
    /// <param name="leaveYear">"current" (default), "all", "before" or a leave-year start date (yyyy-MM-dd).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<LeaveBalanceExplanationResponseModel> GetForEmployeeAsync(
        int employeeId,
        int leaveTypeId,
        string? leaveYear,
        CancellationToken cancellationToken = default);
}
