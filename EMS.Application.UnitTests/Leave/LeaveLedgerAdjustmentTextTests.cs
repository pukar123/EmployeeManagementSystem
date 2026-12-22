using System.Text.Json;
using EMS.Application.Services.Leave;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;

namespace EMS.Application.UnitTests.Leave;

/// <summary>
/// B19: the three new <see cref="LeaveLedgerWriter"/> builders set the cause fields exactly as the check constraints
/// need (requirements §2.4), and <see cref="LeaveLedgerDescriber"/> gives every §8.2 sentence, built from entries the
/// real writer made, with " by {name}" or " by a leave administrator", the fallbacks, and the "Reversed on" note.
/// </summary>
public class LeaveLedgerAdjustmentTextTests
{
    private const int AdminEmployeeId = 777;
    private const string Reason = "Time in lieu for working the 28 November stocktake.";
    private static readonly DateTime Now = Utc(2026, 12, 3, 9);

    private static string? Names(int id) => id == AdminEmployeeId ? "Priya Shah" : null;

    private static LeaveLedgerLineText Describe(LeaveLedgerEntry entry, LeaveUnit unit = LeaveUnit.Hours)
        => LeaveLedgerDescriber.Describe(entry, unit, Names, viewerIsEmployee: true);

    // ---------- Writer ----------

    [TestCase(LeaveLedgerEntryType.ManualOpening)]
    [TestCase(LeaveLedgerEntryType.Adjustment)]
    public void Writer_Manual_SetsTheCauseFieldsTheConstraintsNeed(LeaveLedgerEntryType type)
    {
        var balance = Balance();

        var entry = Manual(type, 7.60m, AdminEmployeeId);

        var inputs = JsonDocument.Parse(entry.InputsJson!).RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(entry.EntryType, Is.EqualTo(type));
            Assert.That(entry.Source, Is.EqualTo(LeaveLedgerSource.ManualAdjustment));
            Assert.That(entry.LeaveRequestId, Is.Null, "CK_Cause");
            Assert.That(entry.LeaveAccrualRunId, Is.Null, "CK_Cause");
            Assert.That(entry.LeaveAccrualRun, Is.Null);
            Assert.That(entry.ReversesEntryId, Is.Null, "CK_Reversal");
            Assert.That(entry.Reason, Is.EqualTo(Reason), "CK_Reason");
            Assert.That(entry.Note, Is.Null, "reasons never go in the system note");
            Assert.That(entry.PeriodStartDate, Is.Null);
            Assert.That(entry.LeaveBalanceId, Is.EqualTo(balance.Id));
            Assert.That(entry.EmployeeId, Is.EqualTo(balance.EmployeeId));
            Assert.That(entry.LeaveTypeId, Is.EqualTo(balance.LeaveTypeId));
            Assert.That(entry.OrganizationId, Is.EqualTo(balance.OrganizationId));
            Assert.That(inputs.GetProperty("v").GetInt32(), Is.EqualTo(1));
            Assert.That(inputs.GetProperty("kind").GetString(), Is.EqualTo(type.ToString()));
            Assert.That(inputs.GetProperty("allowNegativeBalance").GetBoolean(), Is.False);
        });
    }

    [Test]
    public void Writer_Manual_RefusesOtherTypes()
        => Assert.Throws<ArgumentOutOfRangeException>(() => Manual(LeaveLedgerEntryType.Accrual, 1m, null));

    [Test]
    public void Writer_Reversal_IsTheExactNegative_OnTheSameBalance_WithNoRunOrRequest()
    {
        var original = Manual(LeaveLedgerEntryType.Adjustment, 76m, AdminEmployeeId);
        original.Id = 9012;

        var reversal = LeaveLedgerWriter.Reversal(Balance(), original, LeaveLedgerSource.ManualReversal, "Typed 76 instead of 7.60.", AdminEmployeeId, null, 152m, 76m, Now.AddDays(1), 42);

        var inputs = JsonDocument.Parse(reversal.InputsJson!).RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(reversal.EntryType, Is.EqualTo(LeaveLedgerEntryType.Reversal));
            Assert.That(reversal.Amount, Is.EqualTo(-76m));
            Assert.That(reversal.ReversesEntryId, Is.EqualTo(9012));
            Assert.That(reversal.EffectiveDate, Is.EqualTo(original.EffectiveDate));
            Assert.That(reversal.RecordedAtUtc, Is.EqualTo(Now.AddDays(1)));
            Assert.That(reversal.RecordedByUserId, Is.EqualTo(42));
            Assert.That(reversal.LeaveRequestId, Is.Null);
            Assert.That(reversal.LeaveAccrualRunId, Is.Null, "never the run id (UX_LeaveLedgerEntries_Run)");
            Assert.That(reversal.Source, Is.EqualTo(LeaveLedgerSource.ManualReversal));
            Assert.That(inputs.GetProperty("reversedEntryType").GetString(), Is.EqualTo("Adjustment"));
            Assert.That(inputs.GetProperty("reversedAmount").GetDecimal(), Is.EqualTo(76m));
            Assert.That(inputs.GetProperty("reversedEffectiveDate").GetString(), Is.EqualTo("2026-12-03"));
            Assert.That(inputs.GetProperty("reversedRecordedAt").GetString(), Is.EqualTo("2026-12-03"));
            Assert.That(inputs.GetProperty("forfeitReason").ValueKind, Is.EqualTo(JsonValueKind.Null));
        });
    }

    [Test]
    public void Writer_Reversal_RefusesAnotherBalance_AndOtherSources()
    {
        var original = Manual(LeaveLedgerEntryType.Adjustment, 1m, null);
        var other = new LeaveBalance { Id = 8, OrganizationId = 1, EmployeeId = 102, LeaveTypeId = 3 };

        Assert.Multiple(() =>
        {
            Assert.Throws<ArgumentException>(() =>
                LeaveLedgerWriter.Reversal(other, original, LeaveLedgerSource.ManualReversal, Reason, null, null, 0m, 0m, Now, null));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                LeaveLedgerWriter.Reversal(Balance(), original, LeaveLedgerSource.Backfill, Reason, null, null, 0m, 0m, Now, null));
        });
    }

    // ---------- Describer: manual openings and adjustments ----------

    [Test]
    public void ManualOpening_WithAName()
    {
        var text = Describe(Manual(LeaveLedgerEntryType.ManualOpening, 12.50m, AdminEmployeeId), LeaveUnit.Days);

        Assert.Multiple(() =>
        {
            Assert.That(text.EntryType, Is.EqualTo("ManualOpening"));
            Assert.That(text.EntryLabel, Is.EqualTo("Opening balance (added)"));
            Assert.That(text.Description, Is.EqualTo("Opening balance added by Priya Shah."));
            Assert.That(text.Reason, Is.EqualTo(Reason));
            Assert.That(text.Note, Is.Null);
        });
    }

    [Test]
    public void Adjustment_Up_And_Down_WithAndWithoutAName()
    {
        var up = Describe(Manual(LeaveLedgerEntryType.Adjustment, 7.60m, AdminEmployeeId));
        var down = Describe(Manual(LeaveLedgerEntryType.Adjustment, -4m, null));
        var unknownName = Describe(Manual(LeaveLedgerEntryType.Adjustment, -4m, 12345));

        Assert.Multiple(() =>
        {
            Assert.That(up.EntryLabel, Is.EqualTo("Adjusted"));
            Assert.That(up.Description, Is.EqualTo("Balance increased by Priya Shah."));
            Assert.That(down.Description, Is.EqualTo("Balance reduced by a leave administrator."));
            Assert.That(unknownName.Description, Is.EqualTo("Balance reduced by a leave administrator."), "never a number");
            Assert.That(up.Description, Does.Not.Contain("+").And.Not.Contain("-"), "no sign in the sentence");
        });
    }

    [TestCase(null)]
    [TestCase("not json")]
    [TestCase("{\"v\":2,\"kind\":\"Adjustment\"}")]
    public void Manual_UnreadableInputs_UseTheFallback(string? json)
    {
        var opening = Manual(LeaveLedgerEntryType.ManualOpening, 1m, AdminEmployeeId);
        opening.InputsJson = json;
        var adjustment = Manual(LeaveLedgerEntryType.Adjustment, 1m, AdminEmployeeId);
        adjustment.InputsJson = json;

        Assert.Multiple(() =>
        {
            Assert.That(Describe(opening).Description, Is.EqualTo("Opening balance added."));
            Assert.That(Describe(adjustment).Description, Is.EqualTo("Balance changed by a leave administrator."));
            Assert.That(Describe(adjustment).Reason, Is.EqualTo(Reason), "the reason is a column, not an input");
        });
    }

    // ---------- Describer: reversals ----------

    [Test]
    public void Reversal_OfAManualOpening_AndOfAnAdjustment()
    {
        var opening = Manual(LeaveLedgerEntryType.ManualOpening, 12.50m, AdminEmployeeId);
        var adjustment = Manual(LeaveLedgerEntryType.Adjustment, 76m, AdminEmployeeId);

        var ofOpening = Describe(Reverse(opening, LeaveLedgerSource.ManualReversal, null, AdminEmployeeId), LeaveUnit.Days);
        var ofAdjustment = Describe(Reverse(adjustment, LeaveLedgerSource.ManualReversal, null, null));

        Assert.Multiple(() =>
        {
            Assert.That(ofOpening.EntryType, Is.EqualTo("Reversal"));
            Assert.That(ofOpening.EntryLabel, Is.EqualTo("Reversed"));
            Assert.That(ofOpening.Description, Is.EqualTo("Reverses the opening balance added on 3 December 2026 (+12.50 days) by Priya Shah."));
            Assert.That(ofAdjustment.Description, Is.EqualTo("Reverses the adjustment made on 3 December 2026 (+76.00 hours) by a leave administrator."));
            Assert.That(ofAdjustment.Reason, Is.EqualTo("Typed the wrong amount by mistake."));
        });
    }

    [Test]
    public void Reversal_OfAVoidedAccrual()
    {
        var run = new LeaveAccrualRun { Id = 5, RunKind = LeaveAccrualRunKind.Accrual, PeriodStartDate = Utc(2026, 10, 1), PeriodEndDate = Utc(2026, 10, 31) };
        var accrual = Original(LeaveLedgerEntryType.Accrual, 29.20m, Utc(2026, 10, 31));
        accrual.PeriodStartDate = Utc(2026, 10, 1);
        accrual.PeriodEndDate = Utc(2026, 10, 31);

        var text = Describe(Reverse(accrual, LeaveLedgerSource.RunVoid, run, AdminEmployeeId));

        Assert.Multiple(() =>
        {
            Assert.That(text.EntryLabel, Is.EqualTo("Reversed (run voided)"));
            Assert.That(text.Description, Is.EqualTo("Reverses the accrual for 1–31 October 2026 because that accrual run was voided by Priya Shah."));
        });
    }

    [Test]
    public void Reversal_OfAVoidedYearReset_UsesTheThreeTemplates()
    {
        var reset = new LeaveAccrualRun { Id = 9, RunKind = LeaveAccrualRunKind.YearReset, PeriodStartDate = Utc(2027, 1, 1), PeriodEndDate = Utc(2027, 12, 31) };
        var entries = LeaveLedgerWriter.YearReset(Balance(), 50m, 40m, 40m, 4, reset, Utc(2027, 1, 1), Now, null);
        var deficit = LeaveLedgerWriter.YearReset(Balance(), -4m, 0m, 40m, 4, reset, Utc(2027, 1, 1), Now, null).Single();

        var forfeit = Describe(Reverse(entries[0], LeaveLedgerSource.RunVoid, reset, null));
        var close = Describe(Reverse(entries[1], LeaveLedgerSource.RunVoid, reset, null));
        var carry = Describe(Reverse(entries[2], LeaveLedgerSource.RunVoid, reset, AdminEmployeeId));
        var writtenOff = Describe(Reverse(deficit, LeaveLedgerSource.RunVoid, reset, null));

        Assert.Multiple(() =>
        {
            Assert.That(new[] { forfeit, close, carry, writtenOff }.Select(x => x.EntryLabel), Is.All.EqualTo("Reversed (reset voided)"));
            Assert.That(forfeit.Description, Is.EqualTo("Gives back the leave forfeited at the end of the leave year ending 31 December 2026 because that year reset was voided by a leave administrator."));
            Assert.That(close.Description, Is.EqualTo("Reopens the leave year ending 31 December 2026 because that year reset was voided by a leave administrator."));
            Assert.That(carry.Description, Is.EqualTo("Takes back the carry-forward into the leave year starting 1 January 2027 because that year reset was voided by Priya Shah."));
            Assert.That(writtenOff.Description, Is.EqualTo("Puts back the shortfall written off at the end of the leave year ending 31 December 2026 because that year reset was voided by a leave administrator."));
        });
    }

    [TestCase(null)]
    [TestCase("{\"v\":1}")]
    [TestCase("{\"v\":1,\"reversedEntryType\":\"Adjustment\"}")]
    [TestCase("{\"v\":1,\"reversedEntryType\":\"Accrual\"}")]
    [TestCase("{\"v\":1,\"reversedEntryType\":\"SomethingNew\"}")]
    public void Reversal_UnreadableInputs_UseTheFallback(string? json)
    {
        var reversal = Reverse(Manual(LeaveLedgerEntryType.Adjustment, 1m, null), LeaveLedgerSource.ManualReversal, null, null);
        reversal.InputsJson = json;

        var text = Describe(reversal);

        Assert.Multiple(() =>
        {
            Assert.That(text.EntryLabel, Is.EqualTo("Reversed"));
            Assert.That(text.Description, Is.EqualTo("Reverses an earlier change."));
        });
    }

    [Test]
    public void ReversedNote_IsAdded_AndJoinedToAPartialRefundNote()
    {
        var plain = new LeaveLedgerLineText("Adjustment", "Adjusted", "Balance increased.", null);
        var refund = new LeaveLedgerLineText("Refund", "Given back", "Given back.", "Only 8.00 of 16.00 hours could be given back.");

        Assert.Multiple(() =>
        {
            Assert.That(LeaveLedgerDescriber.WithReversedNote(plain, Utc(2026, 12, 22, 9)).Note, Is.EqualTo("Reversed on 22 December 2026."));
            Assert.That(
                LeaveLedgerDescriber.WithReversedNote(refund, Utc(2026, 12, 22, 9)).Note,
                Is.EqualTo("Only 8.00 of 16.00 hours could be given back. Reversed on 22 December 2026."));
        });
    }

    [Test]
    public void PersonEmployeeId_ReadsTheRecorderOfB19Entries_AndTheReviewerOfTakenEntries()
    {
        var adjustment = Manual(LeaveLedgerEntryType.Adjustment, 1m, AdminEmployeeId);
        var accrual = Original(LeaveLedgerEntryType.Accrual, 1m, Utc(2026, 10, 31));

        Assert.Multiple(() =>
        {
            Assert.That(LeaveLedgerDescriber.PersonEmployeeId(adjustment), Is.EqualTo(AdminEmployeeId));
            Assert.That(LeaveLedgerDescriber.PersonEmployeeId(accrual), Is.Null);
            Assert.That(LeaveLedgerDescriber.ReviewerEmployeeId(adjustment), Is.Null, "unchanged: Taken only");
        });
    }

    [Test]
    public void OtherEntryTypes_HaveNoReason()
    {
        var accrual = Original(LeaveLedgerEntryType.Accrual, 1m, Utc(2026, 10, 31));
        accrual.Reason = "should never be shown";

        Assert.That(Describe(accrual).Reason, Is.Null);
    }

    // ---------- helpers ----------

    private static DateTime Utc(int year, int month, int day, int hour = 0) => new(year, month, day, hour, 0, 0, DateTimeKind.Utc);

    private static LeaveBalance Balance() => new() { Id = 7, OrganizationId = 1, EmployeeId = 102, LeaveTypeId = 3 };

    private static LeaveLedgerEntry Manual(LeaveLedgerEntryType type, decimal amount, int? byEmployeeId)
        => LeaveLedgerWriter.Manual(Balance(), type, amount, Utc(2026, 12, 3), Reason, byEmployeeId, 76m, 76m + amount, false, Now, 42);

    private static LeaveLedgerEntry Original(LeaveLedgerEntryType type, decimal amount, DateTime date)
        => new()
        {
            Id = 33,
            OrganizationId = 1,
            LeaveBalanceId = 7,
            EmployeeId = 102,
            LeaveTypeId = 3,
            EntryType = type,
            Amount = amount,
            EffectiveDate = date,
            RecordedAtUtc = date,
            Source = LeaveLedgerSource.AccrualRun,
        };

    private static LeaveLedgerEntry Reverse(LeaveLedgerEntry original, LeaveLedgerSource source, LeaveAccrualRun? run, int? byEmployeeId)
        => LeaveLedgerWriter.Reversal(Balance(), original, source, "Typed the wrong amount by mistake.", byEmployeeId, run, 0m, 0m, Now.AddDays(19), 42);
}
