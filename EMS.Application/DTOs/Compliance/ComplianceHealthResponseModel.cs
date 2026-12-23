namespace EMS.Application.DTOs.Compliance;

/// <summary>B20: <c>GET /api/Compliance/checks</c>. One result per registered check, in display order. No score or total.</summary>
public sealed class ComplianceHealthResponseModel
{
    public int OrganizationId { get; set; }

    public DateTime CheckedAtUtc { get; set; }

    /// <summary>"23 December 2026, 10:00 (UTC)".</summary>
    public string CheckedAtText { get; set; } = string.Empty;

    public List<ComplianceCheckResultResponseModel> Checks { get; set; } = [];
}
