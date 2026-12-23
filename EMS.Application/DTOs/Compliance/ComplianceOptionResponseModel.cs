namespace EMS.Application.DTOs.Compliance;

/// <summary>B20: one choice in a filter list. <see cref="Value"/> is for wiring only and is never shown.</summary>
public sealed class ComplianceOptionResponseModel
{
    public int Value { get; set; }

    public string Label { get; set; } = string.Empty;
}
