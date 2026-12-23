namespace EMS.Application.DTOs.Compliance;

/// <summary>B20 §6.2: one page of the "Manual leave changes" view, newest first.</summary>
public sealed class LeaveChangeAuditPageResponseModel
{
    public List<LeaveChangeAuditItemResponseModel> Items { get; set; } = [];

    public int TotalCount { get; set; }

    public int Page { get; set; }

    public int PageSize { get; set; }

    /// <summary>True when more than 1,000 changes match; only the newest 1,000 can be paged through.</summary>
    public bool IsCapped { get; set; }

    public string? CapMessage { get; set; }
}
