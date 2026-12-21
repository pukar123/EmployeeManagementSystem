namespace EMS.Application.Services.Leave;

/// <summary>B18: the <c>status</c> of a balance explanation (requirements §7). Sent as these exact names.</summary>
public static class LeaveBalanceExplanationStatus
{
    /// <summary>The entries add up to the stored balance.</summary>
    public const string Ready = "Ready";

    /// <summary>There is no balance row for this employee and leave type.</summary>
    public const string NoBalance = "NoBalance";

    /// <summary>No opening entry and the entries do not add up (the B17 backfill has not been run for this balance).</summary>
    public const string HistoryNotStarted = "HistoryNotStarted";

    /// <summary>There is an opening entry, but the entries still do not add up to the stored balance.</summary>
    public const string DoesNotAddUp = "DoesNotAddUp";
}
