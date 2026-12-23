using EMS.Application.DTOs.Compliance;

namespace EMS.Application.Services.Compliance;

/// <summary>
/// B20 §6: the read-only "Manual leave changes" view: manual openings, adjustments and reversals, and one row per voided
/// run. Full admins only.
/// </summary>
public interface ILeaveChangeAuditService
{
    Task<LeaveChangeAuditPageResponseModel> GetPageAsync(LeaveChangeAuditQueryModel query, CancellationToken cancellationToken = default);

    Task<LeaveChangeAuditOptionsResponseModel> GetOptionsAsync(
        int organizationId,
        DateTime? from,
        DateTime? to,
        CancellationToken cancellationToken = default);
}
