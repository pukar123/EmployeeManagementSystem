namespace EMS.Application.Services.Compliance;

/// <summary>
/// B20: what every check of one page load shares. <see cref="NowUtc"/> is read from the clock once per request, so all
/// checks use the same instant; <see cref="TodayUtc"/> is its UTC date (B36 will bring the organisation's time zone).
/// </summary>
public sealed record ComplianceCheckContext(int OrganizationId, DateTime NowUtc, DateTime TodayUtc, ComplianceCheckOptions Options);
