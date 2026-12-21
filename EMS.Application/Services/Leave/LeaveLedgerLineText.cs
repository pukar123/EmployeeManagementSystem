namespace EMS.Application.Services.Leave;

/// <summary>The text for one ledger line (B18).</summary>
/// <param name="EntryType">The entry type's name, or "Change" for an unknown type.</param>
/// <param name="EntryLabel">Short label, for example "Accrued".</param>
/// <param name="Description">The plain-English sentence.</param>
/// <param name="Note">A note meant for people (the partial-refund note), or null.</param>
public sealed record LeaveLedgerLineText(string EntryType, string EntryLabel, string Description, string? Note);
