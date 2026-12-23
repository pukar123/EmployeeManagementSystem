namespace EMS.Application.Services.Compliance;

/// <summary>B20: how much a check matters when it finds something. A label only; the page never totals it.</summary>
public enum ComplianceSeverity
{
    Notice = 1,
    Warning = 2,
}
