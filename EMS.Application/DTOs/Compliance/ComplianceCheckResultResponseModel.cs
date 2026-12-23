namespace EMS.Application.DTOs.Compliance;

/// <summary>B20 §4: one check on the compliance page. Holds no database id.</summary>
public sealed class ComplianceCheckResultResponseModel
{
    public const string StatusAttention = "Attention";
    public const string StatusAllClear = "AllClear";
    public const string StatusCouldNotRun = "CouldNotRun";

    /// <summary>Stable kebab-case key (for example "employees-without-manager").</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Display order (ascending).</summary>
    public int SortOrder { get; set; }

    /// <summary>People, Documents, Leave, Logins, Onboarding or Leave changes (grouping only).</summary>
    public string Area { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    /// <summary>The count, or null when the check could not run.</summary>
    public int? Count { get; set; }

    /// <summary>"5 employees", or null when the check could not run.</summary>
    public string? CountText { get; set; }

    /// <summary>One plain-English sentence.</summary>
    public string WhyItMatters { get; set; } = string.Empty;

    /// <summary>The ems-web route that fixes it, with named filter values only.</summary>
    public string FixRoute { get; set; } = string.Empty;

    public string FixLabel { get; set; } = string.Empty;

    /// <summary>"Warning" or "Notice" when the count is above 0; null when it is 0 or the check could not run.</summary>
    public string? Severity { get; set; }

    /// <summary>Attention, AllClear or CouldNotRun.</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>Set only when the check could not run.</summary>
    public string? Message { get; set; }
}
