using EMS.Application.DTOs.Leave;

namespace EMS.Application.Services.Leave;

/// <summary>
/// B19: manual openings, adjustments and their reversals, each with a written reason. Leave admins only (B06), and
/// never on the caller's own balance. Every change is one new ledger entry saved in the same save as the balance change.
/// </summary>
public interface ILeaveAdjustmentService
{
    /// <summary>What the Adjust dialog needs for one employee and leave type, with the manual changes so far.</summary>
    Task<LeaveBalanceAdjustmentsResponseModel> GetAdjustmentsAsync(
        int employeeId,
        int leaveTypeId,
        CancellationToken cancellationToken = default);

    /// <summary>Adds leave brought in from outside EMS (creates the balance when there is none yet).</summary>
    Task<LeaveBalanceChangeResultResponseModel> AddOpeningAsync(
        int employeeId,
        int leaveTypeId,
        CreateLeaveBalanceAdjustmentRequestModel request,
        CancellationToken cancellationToken = default);

    /// <summary>Adjusts an existing balance up or down.</summary>
    Task<LeaveBalanceChangeResultResponseModel> AddAdjustmentAsync(
        int employeeId,
        int leaveTypeId,
        CreateLeaveBalanceAdjustmentRequestModel request,
        CancellationToken cancellationToken = default);

    /// <summary>Reverses a manual opening or adjustment (once).</summary>
    Task<LeaveBalanceChangeResultResponseModel> ReverseAsync(
        long entryId,
        ReverseLeaveLedgerEntryRequestModel request,
        CancellationToken cancellationToken = default);
}
