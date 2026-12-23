namespace EMS.Application.Services.Compliance;

/// <summary>
/// B20: the words of a check. <see cref="WhyItMatters"/> is one plain-English sentence (at most 160 characters).
/// <see cref="FixRoute"/> is an ems-web route with named filter values only, never a database id.
/// </summary>
public sealed record ComplianceCheckText(string Title, string WhyItMatters, string FixRoute, string FixLabel);
