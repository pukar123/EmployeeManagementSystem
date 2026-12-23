using System.ComponentModel.DataAnnotations;

namespace EMS.Application.Services.Compliance;

/// <summary>
/// B20: the numbers the compliance checks use (configuration section <c>ComplianceChecks</c>). Checked when the API
/// starts (<c>ValidateDataAnnotations</c> and <c>ValidateOnStart</c>): a value outside its range stops start-up with a
/// message naming the option. Titles show the configured numbers.
/// </summary>
public sealed class ComplianceCheckOptions
{
    public const string SectionName = "ComplianceChecks";

    private const string RangeMessage = "ComplianceChecks:{0} must be between {1} and {2}.";

    /// <summary>Documents expiring within this many days (today and the last day both count).</summary>
    [Range(1, 365, ErrorMessage = RangeMessage)]
    public int DocumentExpiryDays { get; set; } = 30;

    /// <summary>Leave requests waiting longer than this many days (elapsed UTC time, 24 hours a day).</summary>
    [Range(1, 60, ErrorMessage = RangeMessage)]
    public int PendingLeaveDays { get; set; } = 5;

    /// <summary>The rolling window, in days, for the reciprocal and "many changes" checks.</summary>
    [Range(1, 365, ErrorMessage = RangeMessage)]
    public int AdjustmentWindowDays { get; set; } = 30;

    /// <summary>A person with at least this many manual leave changes in the window is counted.</summary>
    [Range(2, 1000, ErrorMessage = RangeMessage)]
    public int ManyAdjustmentsCount { get; set; } = 20;

    /// <summary>The rolling window, in days, for the "large totals" check.</summary>
    [Range(1, 90, ErrorMessage = RangeMessage)]
    public int LargeTotalWindowDays { get; set; } = 7;

    /// <summary>Gross manual change, in days, that counts as large for a days-based leave type.</summary>
    [Range(typeof(decimal), "0.01", "365", ErrorMessage = RangeMessage, ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public decimal LargeTotalDays { get; set; } = 10.00m;

    /// <summary>Gross manual change, in hours, that counts as large for an hours-based leave type (two weeks at 38 hours).</summary>
    [Range(typeof(decimal), "0.01", "3000", ErrorMessage = RangeMessage, ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public decimal LargeTotalHours { get; set; } = 76.00m;
}
