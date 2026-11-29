namespace EMS.Application.DTOs.Leave;

public class LeaveYearResetResultResponseModel
{
    public int OrganizationId { get; set; }
    public DateTime LeaveYearStartDateUtc { get; set; }

    /// <summary>Balances this call reset (0 when the leave year was already reset).</summary>
    public int BalancesReset { get; set; }

    /// <summary>True when this leave year had already been reset, so nothing was changed (B12).</summary>
    public bool AlreadyReset { get; set; }

    public string Message { get; set; } = string.Empty;

    /// <summary>When the earlier reset finished (only when <see cref="AlreadyReset"/>).</summary>
    public DateTime? PreviousRunCompletedAtUtc { get; set; }
}
