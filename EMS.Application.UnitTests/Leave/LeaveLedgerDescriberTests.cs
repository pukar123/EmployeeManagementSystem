using EMS.Application.Services.Leave;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;

namespace EMS.Application.UnitTests.Leave;

/// <summary>
/// B18 U1 to U20: <see cref="LeaveLedgerDescriber"/> gives the exact sentences of requirements §4, built from entries
/// written by the real B17 <see cref="LeaveLedgerWriter"/> where it can, and never throws on bad inputs.
/// </summary>
public class LeaveLedgerDescriberTests
{
    private const int ReviewerId = 501;
    private static readonly DateTime Now = Utc(2026, 11, 5, 9);

    private static string? Reviewers(int id) => id == ReviewerId ? "Mia Manager" : null;

    private static LeaveLedgerLineText Describe(LeaveLedgerEntry entry, LeaveUnit unit = LeaveUnit.Hours, bool viewerIsEmployee = true)
        => LeaveLedgerDescriber.Describe(entry, unit, Reviewers, viewerIsEmployee);

    [Test]
    public void U1_Opening()
    {
        var entry = LeaveLedgerWriter.Opening(Balance(), 40m, Utc(2026, 1, 1), 0m, false, LeaveLedgerMessages.FlaggedAcceptedNote, Now, null);

        var text = Describe(entry);

        Assert.Multiple(() =>
        {
            Assert.That(text.EntryType, Is.EqualTo("Opening"));
            Assert.That(text.EntryLabel, Is.EqualTo("Opening balance"));
            Assert.That(text.Description, Is.EqualTo("Opening balance when the detailed history started."));
            Assert.That(text.Note, Is.Null, "the backfill's review note is an admin record (U30)");
        });
    }

    [Test]
    public void U2_Accrual_MonthlyNotProrated()
    {
        var entry = Accrual(2.92m, AccrualFrequency.Monthly, joined: Utc(2020, 1, 1), returnedOn: null);

        var text = Describe(entry);

        Assert.Multiple(() =>
        {
            Assert.That(text.EntryType, Is.EqualTo("Accrual"));
            Assert.That(text.EntryLabel, Is.EqualTo("Accrued"));
            Assert.That(text.Description, Is.EqualTo("Accrued for 1–31 October 2026 at the monthly rate of 2.92 hours."));
        });
    }

    [Test]
    public void U3_Accrual_ProratedBecauseJoined()
    {
        var entry = Accrual(3.03m, AccrualFrequency.Monthly, joined: Utc(2026, 10, 17), returnedOn: null);

        Assert.Multiple(() =>
        {
            Assert.That(entry.Amount, Is.EqualTo(1.47m), "the B12 formula");
            Assert.That(
                Describe(entry).Description,
                Is.EqualTo("Accrued for 1–31 October 2026: 15 of 31 days at the monthly rate of 3.03 hours, because you started on 17 October 2026."));
        });
    }

    [Test]
    public void U4_Accrual_ProratedBecauseReturned()
    {
        var entry = Accrual(3.03m, AccrualFrequency.Monthly, joined: Utc(2026, 10, 17), returnedOn: Utc(2026, 10, 17));

        Assert.That(
            Describe(entry).Description,
            Is.EqualTo("Accrued for 1–31 October 2026: 15 of 31 days at the monthly rate of 3.03 hours, because you returned on 17 October 2026."));
    }

    [Test]
    public void U5_Accrual_YearlyAndPayCycleWords()
    {
        var yearly = Accrual(20m, AccrualFrequency.Yearly, joined: Utc(2020, 1, 1), returnedOn: null);
        var payCycle = Accrual(2.92m, AccrualFrequency.PayCycle, joined: Utc(2020, 1, 1), returnedOn: null);

        Assert.Multiple(() =>
        {
            Assert.That(
                Describe(yearly, LeaveUnit.Days).Description,
                Is.EqualTo("Accrued for 1 January–31 December 2026 at the yearly rate of 20.00 days."));
            Assert.That(
                Describe(payCycle).Description,
                Is.EqualTo("Accrued for 1–31 October 2026 at the pay-cycle rate of 2.92 hours."));
        });
    }

    [Test]
    public void U6_Accrual_CatchUpSuffix()
    {
        var entry = Accrual(2.92m, AccrualFrequency.Monthly, joined: Utc(2020, 1, 1), returnedOn: null, source: LeaveLedgerSource.AccrualCatchUp);

        Assert.That(
            Describe(entry).Description,
            Is.EqualTo("Accrued for 1–31 October 2026 at the monthly rate of 2.92 hours. Added on 5 November 2026 because you started or returned after this period was first accrued."));
    }

    [Test]
    public void U7_Taken_MultiDayWithReviewerName()
    {
        var entry = Taken(Utc(2026, 11, 3), Utc(2026, 11, 4), 16m, ReviewerId);

        var text = Describe(entry);

        Assert.Multiple(() =>
        {
            Assert.That(text.EntryType, Is.EqualTo("Taken"));
            Assert.That(text.EntryLabel, Is.EqualTo("Taken"));
            Assert.That(text.Description, Is.EqualTo("Leave taken from 3 to 4 November 2026, approved by Mia Manager."));
            Assert.That(LeaveLedgerDescriber.ReviewerEmployeeId(entry), Is.EqualTo(ReviewerId));
        });
    }

    [Test]
    public void U8_Taken_SingleDay()
    {
        var entry = Taken(Utc(2026, 11, 3), Utc(2026, 11, 3), 8m, ReviewerId);

        Assert.That(Describe(entry).Description, Is.EqualTo("Leave taken on 3 November 2026, approved by Mia Manager."));
    }

    [Test]
    public void U8_Taken_AcrossMonthsAndYears()
    {
        Assert.Multiple(() =>
        {
            Assert.That(
                Describe(Taken(Utc(2026, 10, 30), Utc(2026, 11, 2), 16m, ReviewerId)).Description,
                Is.EqualTo("Leave taken from 30 October to 2 November 2026, approved by Mia Manager."));
            Assert.That(
                Describe(Taken(Utc(2026, 12, 31), Utc(2027, 1, 2), 16m, ReviewerId)).Description,
                Is.EqualTo("Leave taken from 31 December 2026 to 2 January 2027, approved by Mia Manager."));
        });
    }

    [Test]
    public void U9_Taken_ReviewerNotFound_SaysApprovedWithNoNumber()
    {
        var entry = Taken(Utc(2026, 11, 3), Utc(2026, 11, 4), 16m, 987654);

        var description = Describe(entry).Description;

        Assert.Multiple(() =>
        {
            Assert.That(description, Is.EqualTo("Leave taken from 3 to 4 November 2026, approved."));
            Assert.That(description, Does.Not.Contain("987654"));
        });
    }

    [Test]
    public void U10_Refund_Full()
    {
        var entry = Refund(Utc(2026, 11, 3), Utc(2026, 11, 4), requested: 16m, usedBefore: 16m, usedAfter: 0m);

        var text = Describe(entry);

        Assert.Multiple(() =>
        {
            Assert.That(text.EntryType, Is.EqualTo("Refund"));
            Assert.That(text.EntryLabel, Is.EqualTo("Given back"));
            Assert.That(text.Description, Is.EqualTo("Given back: approved leave from 3 to 4 November 2026 was cancelled."));
            Assert.That(text.Note, Is.Null);
        });
    }

    [Test]
    public void U11_Refund_Partial_ReturnsTheNote()
    {
        var entry = Refund(Utc(2026, 11, 3), Utc(2026, 11, 4), requested: 16m, usedBefore: 8m, usedAfter: 0m);

        var text = Describe(entry);

        Assert.Multiple(() =>
        {
            Assert.That(entry.Amount, Is.EqualTo(8m));
            Assert.That(text.Description, Is.EqualTo("Given back: approved leave from 3 to 4 November 2026 was cancelled."));
            Assert.That(
                text.Note,
                Is.EqualTo("Only 8.00 of 16.00 hours could be given back, because less leave was still recorded as used (for example after a year reset)."));
        });
    }

    [Test]
    public void U12_YearEndClose()
    {
        var close = YearReset(available: 5m, carried: 5m, cap: 5m).Single(x => x.EntryType == LeaveLedgerEntryType.YearEndClose);

        var text = Describe(close, LeaveUnit.Days);

        Assert.Multiple(() =>
        {
            Assert.That(text.EntryLabel, Is.EqualTo("Year closed"));
            Assert.That(text.Description, Is.EqualTo("Leave year ending 31 December 2026 closed. 5.00 days moved to the next leave year."));
        });
    }

    [Test]
    public void U13_CarryForward_WithCap()
    {
        var carry = YearReset(available: 8m, carried: 5m, cap: 5m).Single(x => x.EntryType == LeaveLedgerEntryType.CarryForward);

        var text = Describe(carry, LeaveUnit.Days);

        Assert.Multiple(() =>
        {
            Assert.That(text.EntryLabel, Is.EqualTo("Carried forward"));
            Assert.That(text.Description, Is.EqualTo("Carried forward into the leave year starting 1 January 2027 (up to 5.00 days can be carried)."));
        });
    }

    [Test]
    public void U14_CarryForward_NoCap()
    {
        var carry = YearReset(available: 8m, carried: 8m, cap: null).Single(x => x.EntryType == LeaveLedgerEntryType.CarryForward);

        Assert.That(
            Describe(carry, LeaveUnit.Days).Description,
            Is.EqualTo("Carried forward into the leave year starting 1 January 2027 (no carry-forward limit)."));
    }

    [Test]
    public void U15_Forfeit_AboveCap()
    {
        var forfeit = YearReset(available: 8m, carried: 5m, cap: 5m).Single(x => x.EntryType == LeaveLedgerEntryType.Forfeit);

        var text = Describe(forfeit, LeaveUnit.Days);

        Assert.Multiple(() =>
        {
            Assert.That(forfeit.Amount, Is.EqualTo(-3m));
            Assert.That(text.EntryType, Is.EqualTo("Forfeit"));
            Assert.That(text.EntryLabel, Is.EqualTo("Forfeited"));
            Assert.That(
                text.Description,
                Is.EqualTo("Forfeited at the end of the leave year: 8.00 days was left and up to 5.00 days can be carried forward."));
        });
    }

    [Test]
    public void U16_Forfeit_DeficitWrittenOff()
    {
        var forfeit = YearReset(available: -2m, carried: 0m, cap: 5m).Single();

        var text = Describe(forfeit, LeaveUnit.Days);

        Assert.Multiple(() =>
        {
            Assert.That(forfeit.Amount, Is.EqualTo(2m));
            Assert.That(text.EntryType, Is.EqualTo("Forfeit"));
            Assert.That(text.EntryLabel, Is.EqualTo("Written off"));
            Assert.That(
                text.Description,
                Is.EqualTo("Written off at the end of the leave year: the year ended 2.00 days below zero, and a negative balance is not carried forward."));
        });
    }

    private static IEnumerable<TestCaseData> FallbackCases()
    {
        foreach (var (label, json) in new[] { ("missing", (string?)null), ("bad", "{not json"), ("v2", "{\"v\":2,\"rate\":1}") })
        {
            yield return new TestCaseData(LeaveLedgerEntryType.Opening, LeaveLedgerSource.Backfill, -1m, json, "Opening balance when the detailed history started.").SetName($"U17 Opening {label}");
            yield return new TestCaseData(LeaveLedgerEntryType.Accrual, LeaveLedgerSource.AccrualRun, 2m, json, "Accrued for 1–31 October 2026.").SetName($"U17 Accrual {label}");
            yield return new TestCaseData(LeaveLedgerEntryType.Accrual, LeaveLedgerSource.AccrualCatchUp, 2m, json, "Accrued for 1–31 October 2026 (catch-up).").SetName($"U17 Accrual catch-up {label}");
            yield return new TestCaseData(LeaveLedgerEntryType.Taken, LeaveLedgerSource.Approval, -2m, json, "Leave taken (approved request).").SetName($"U17 Taken {label}");
            yield return new TestCaseData(LeaveLedgerEntryType.Refund, LeaveLedgerSource.Cancellation, 2m, json, "Given back: approved leave was cancelled.").SetName($"U17 Refund {label}");
            yield return new TestCaseData(LeaveLedgerEntryType.YearEndClose, LeaveLedgerSource.YearReset, -2m, json, "Leave year closed.").SetName($"U17 YearEndClose {label}");
            yield return new TestCaseData(LeaveLedgerEntryType.CarryForward, LeaveLedgerSource.YearReset, 2m, json, "Carried forward into the new leave year.").SetName($"U17 CarryForward {label}");
            yield return new TestCaseData(LeaveLedgerEntryType.Forfeit, LeaveLedgerSource.YearReset, -2m, json, "Forfeited at the end of the leave year.").SetName($"U17 Forfeit {label}");
            yield return new TestCaseData(LeaveLedgerEntryType.Forfeit, LeaveLedgerSource.YearReset, 2m, json, "Written off at the end of the leave year.").SetName($"U17 Written off {label}");
        }
    }

    [TestCaseSource(nameof(FallbackCases))]
    public void U17_MissingBadOrNewerInputs_UseTheFallback(
        LeaveLedgerEntryType type, LeaveLedgerSource source, decimal amount, string? json, string expected)
    {
        var entry = Entry(type, amount, Utc(2026, 10, 31), source);
        entry.InputsJson = json;
        entry.PeriodStartDate = type == LeaveLedgerEntryType.Accrual ? Utc(2026, 10, 1) : null;
        entry.PeriodEndDate = type == LeaveLedgerEntryType.Accrual ? Utc(2026, 10, 31) : null;

        LeaveLedgerLineText? text = null;
        Assert.DoesNotThrow(() => text = Describe(entry));
        Assert.That(text!.Description, Is.EqualTo(expected));
    }

    [Test]
    public void U17_AccrualWithNoPeriod_SaysLeaveAccrued()
    {
        var entry = Entry(LeaveLedgerEntryType.Accrual, 2m, Utc(2026, 10, 31), LeaveLedgerSource.AccrualRun);

        Assert.That(Describe(entry).Description, Is.EqualTo("Leave accrued."));
    }

    [Test]
    public void U18_UnknownEntryType_IsAChange()
    {
        // B19 made 8 to 10 known types (ManualOpening, Adjustment, Reversal), so an unknown type is now 99.
        var entry = Entry((LeaveLedgerEntryType)99, 1m, Utc(2026, 10, 31), LeaveLedgerSource.Backfill);
        entry.InputsJson = "{\"v\":1,\"something\":\"new\"}";

        var text = Describe(entry);

        Assert.Multiple(() =>
        {
            Assert.That(text.EntryType, Is.EqualTo("Change"));
            Assert.That(text.EntryLabel, Is.EqualTo("Change"));
            Assert.That(text.Description, Is.EqualTo("Balance changed."));
        });
    }

    [Test]
    public void U19_ViewerIsNotTheEmployee_SaysTheEmployee()
    {
        var prorated = Accrual(3.03m, AccrualFrequency.Monthly, joined: Utc(2026, 10, 17), returnedOn: null);
        var catchUp = Accrual(2.92m, AccrualFrequency.Monthly, joined: Utc(2020, 1, 1), returnedOn: null, source: LeaveLedgerSource.AccrualCatchUp);

        Assert.Multiple(() =>
        {
            Assert.That(
                Describe(prorated, viewerIsEmployee: false).Description,
                Is.EqualTo("Accrued for 1–31 October 2026: 15 of 31 days at the monthly rate of 3.03 hours, because the employee started on 17 October 2026."));
            Assert.That(
                Describe(catchUp, viewerIsEmployee: false).Description,
                Does.EndWith("Added on 5 November 2026 because the employee started or returned after this period was first accrued."));
        });
    }

    [Test]
    public void U20_AmountText()
    {
        Assert.Multiple(() =>
        {
            Assert.That(LeaveAmountText.Signed(2.92m, LeaveUnit.Hours), Is.EqualTo("+2.92 hours"));
            Assert.That(LeaveAmountText.Signed(-16m, LeaveUnit.Hours), Is.EqualTo("-16.00 hours"));
            Assert.That(LeaveAmountText.Size(1m, LeaveUnit.Days), Is.EqualTo("1.00 day"));
            Assert.That(LeaveAmountText.Signed(1m, LeaveUnit.Hours), Is.EqualTo("+1.00 hour"));
            Assert.That(LeaveAmountText.Signed(0m, LeaveUnit.Days), Is.EqualTo("+0.00 days"));
            Assert.That(LeaveAmountText.Total(76m, LeaveUnit.Hours), Is.EqualTo("76.00 hours"));
            Assert.That(LeaveAmountText.Total(-2m, LeaveUnit.Days), Is.EqualTo("-2.00 days"));
            Assert.That(LeaveAmountText.Size(8.125m, LeaveUnit.Days), Is.EqualTo("8.13 days"), "half away from zero");
            Assert.That(LeaveAmountText.Total(-8.125m, LeaveUnit.Days), Is.EqualTo("-8.13 days"), "half away from zero");
        });
    }

    [Test]
    public void U20_ThreeDecimalSnapshotValue_IsRoundedHalfAwayFromZero()
    {
        var forfeit = Entry(LeaveLedgerEntryType.Forfeit, -3.13m, Utc(2026, 12, 31), LeaveLedgerSource.YearReset);
        forfeit.InputsJson = "{\"v\":1,\"reason\":\"AboveCap\",\"availableAtYearEnd\":8.125,\"carryForwardCap\":5,\"carriedForward\":5}";

        Assert.That(
            Describe(forfeit, LeaveUnit.Days).Description,
            Is.EqualTo("Forfeited at the end of the leave year: 8.13 days was left and up to 5.00 days can be carried forward."));
    }

    // ---------- helpers ----------

    private static DateTime Utc(int year, int month, int day, int hour = 0)
        => new(year, month, day, hour, 0, 0, DateTimeKind.Utc);

    private static LeaveBalance Balance() => new() { Id = 7, OrganizationId = 1, EmployeeId = 102, LeaveTypeId = 3 };

    private static LeaveLedgerEntry Entry(LeaveLedgerEntryType type, decimal amount, DateTime date, LeaveLedgerSource source)
        => new()
        {
            EntryType = type,
            Amount = amount,
            EffectiveDate = date,
            RecordedAtUtc = Now,
            Source = source,
        };

    private static LeaveLedgerEntry Accrual(
        decimal rate,
        AccrualFrequency frequency,
        DateTime joined,
        DateTime? returnedOn,
        LeaveLedgerSource source = LeaveLedgerSource.AccrualRun)
    {
        var rule = new LeavePolicyRule { Id = 4, AccrualRatePerPeriod = rate, AccrualFrequency = frequency, EnableProration = true };
        var asOf = Utc(2026, 10, 31);
        var period = LeaveAccrualPeriod.ForAccrual(frequency, asOf);
        var amount = LeaveAccrualAmount.B12(rule, returnedOn ?? joined, asOf);
        return LeaveLedgerWriter.Accrual(Balance(), rule, period, amount, asOf, joined, returnedOn, null, 9, source, Now, null);
    }

    private static LeaveLedgerEntry Taken(DateTime start, DateTime end, decimal amount, int reviewerId)
        => LeaveLedgerWriter.Taken(Balance(), Request(start, end, amount), 40m, reviewerId, Now, null);

    private static LeaveLedgerEntry Refund(DateTime start, DateTime end, decimal requested, decimal usedBefore, decimal usedAfter)
        => LeaveLedgerWriter.Refund(Balance(), Request(start, end, requested), usedBefore, usedAfter, Now, null)!;

    private static LeaveRequest Request(DateTime start, DateTime end, decimal amount)
        => new() { Id = 11, StartDateUtc = start, EndDateUtc = end, RequestedAmount = amount, Unit = LeaveUnit.Hours };

    private static IReadOnlyList<LeaveLedgerEntry> YearReset(decimal available, decimal carried, decimal? cap)
        => LeaveLedgerWriter.YearReset(
            Balance(), available, carried, cap, cap.HasValue ? 4 : null, new LeaveAccrualRun { Id = 12 }, Utc(2027, 1, 1), Now, null);
}
