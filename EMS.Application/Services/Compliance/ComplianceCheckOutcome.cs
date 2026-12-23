namespace EMS.Application.Services.Compliance;

/// <summary>
/// B20: what a check found. <see cref="CountText"/> is the count with the right noun ("1 employee", "3 documents").
/// <see cref="Text"/> is usually <see cref="IComplianceCheck.Describe"/>; a check may change the title (the accrual
/// check names the period when every missing type shares it).
/// </summary>
public sealed record ComplianceCheckOutcome(int Count, string CountText, ComplianceCheckText Text);
