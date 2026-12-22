using EMS.Application.DTOs.Leave;

namespace EMS.Application.Services.Leave;

/// <summary>
/// B19: lists an organisation's accrual runs and year resets and voids a wrong one, so its period or leave year can be
/// run again. Full admins only until B33 scopes leave admins to an organisation (Delivery manager decision).
/// </summary>
public interface ILeaveRunVoidService
{
    /// <summary>The organisation's runs, newest first (at most 100), with whether each can be voided.</summary>
    Task<IReadOnlyList<LeaveRunListItemResponseModel>> ListRunsAsync(
        int organizationId,
        bool includeVoided,
        CancellationToken cancellationToken = default);

    /// <summary>What voiding the run would do. Writes nothing.</summary>
    Task<LeaveRunVoidPreviewResponseModel> PreviewVoidAsync(int runId, CancellationToken cancellationToken = default);

    /// <summary>Reverses every entry of the run and marks it voided, all in one save.</summary>
    Task<LeaveRunVoidResultResponseModel> VoidAsync(
        int runId,
        VoidLeaveRunRequestModel request,
        CancellationToken cancellationToken = default);
}
