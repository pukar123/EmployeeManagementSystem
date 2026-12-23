using EMS.Application.Services.Compliance;
using EMS.Application.Services.Compliance.Checks;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using static EMS.Application.UnitTests.Compliance.ComplianceTestData;

namespace EMS.Application.UnitTests.Compliance;

/// <summary>
/// B20 U1 to U3 (AC-32 to AC-38): <c>LeaveAdjustmentsReciprocalCheckTests</c>, <c>LeaveAdjustmentsManyCheckTests</c> and
/// <c>LeaveAdjustmentsLargeCheckTests</c>. Users A=201, B=202, C=203, E=205 are linked to employees EA, EB, EC, EE;
/// D=204 has no employee.
/// </summary>
public sealed class LeaveAdjustmentChecksTests
{
    private const int A = 201, B = 202, C = 203, D = 204, E = 205;

    private static readonly LeaveType Annual = NewLeaveType(1, "Annual leave");
    private static readonly LeaveType PersonalHours = NewLeaveType(2, "Personal leave", LeaveUnit.Hours);
    private static readonly LeaveType OtherAnnual = NewLeaveType(3, "Annual leave", organizationId: OtherOrg);

    private static readonly LeaveBalance EA = NewBalance(1, Emp(1, "EA", key: Key(A)), Annual);
    private static readonly LeaveBalance EB = NewBalance(2, Emp(2, "EB", key: Key(B)), Annual);
    private static readonly LeaveBalance EC = NewBalance(3, Emp(3, "EC", key: Key(C)), Annual);
    private static readonly LeaveBalance EE = NewBalance(5, Emp(5, "EE", key: Key(E), archived: true), Annual);
    private static readonly LeaveBalance EAHours = NewBalance(6, EA.Employee, PersonalHours);
    private static readonly LeaveBalance OX = NewBalance(7, Emp(7, "OX", key: "301", organizationId: OtherOrg), OtherAnnual);
    private static readonly LeaveBalance OY = NewBalance(8, Emp(8, "OY", key: "302", organizationId: OtherOrg), OtherAnnual);

    // ---- U1: reciprocal ------------------------------------------------------------------------------------------

    public static List<LeaveLedgerEntry> U1Seed()
    {
        var aToB = NewEntry(EB, A, 2m, Utc(2026, 12, 10));
        return
        [
            aToB,
            NewEntry(EA, B, 1m, Utc(2026, 12, 12)),
            NewEntry(EB, A, 1m, Utc(2026, 12, 15)),
            NewEntry(EC, A, 1m, Utc(2026, 12, 5)),
            NewEntry(EA, C, -1m, Utc(2026, 12, 6)),
            NewEntry(EE, C, 1m, Utc(2026, 12, 1)),
            NewEntry(EC, E, 1m, Utc(2026, 11, 1)),
            NewEntry(EA, D, 5m, Utc(2026, 12, 2)),
            NewEntry(EA, E, 1m, Utc(2026, 12, 5)),
            NewEntry(EE, A, 3m, Utc(2026, 12, 6), LeaveLedgerEntryType.ManualOpening),
            NewEntry(EB, B, -2m, Utc(2026, 12, 16), LeaveLedgerEntryType.Reversal, LeaveLedgerSource.ManualReversal, aToB.Id),
            NewEntry(OY, 301, 1m, Utc(2026, 12, 10)),
            NewEntry(OX, 302, 1m, Utc(2026, 12, 11)),
        ];
    }

    [Test]
    public async Task Reciprocal_U1Seed_CountsTwoPairs()
    {
        var check = new LeaveAdjustmentsReciprocalCheck(Ledger(U1Seed()));

        var outcome = await check.RunAsync(Context(), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Count, Is.EqualTo(2), "{A, B} and {A, E}");
            Assert.That(outcome.CountText, Is.EqualTo("2 pairs"));
            Assert.That(outcome.Text.Title, Is.EqualTo("Leave admins who added leave to each other's balances (last 30 days)"));
            Assert.That(outcome.Text.FixRoute, Is.EqualTo("/compliance/leave-changes?days=30&kind=manual"));
        });
        AssertOneSentence(outcome.Text.WhyItMatters);
        AssertFixRouteHasNoIds(outcome.Text.FixRoute, [A, B, C, D, E, 1, 2, 3, 5]);
    }

    [Test]
    public async Task Reciprocal_OtherSideOutsideTheWindow_OrAReduction_OrNoBalance_IsNoPair()
    {
        var entries = new List<LeaveLedgerEntry>
        {
            NewEntry(EB, A, 1m, Utc(2026, 12, 20)),
            NewEntry(EA, B, 1m, Now.AddDays(-31)),
            NewEntry(EC, A, 1m, Utc(2026, 12, 20)),
            NewEntry(EA, C, -1m, Utc(2026, 12, 20)),
            NewEntry(EA, D, 1m, Utc(2026, 12, 20)),
        };

        var outcome = await new LeaveAdjustmentsReciprocalCheck(Ledger(entries)).RunAsync(Context(), CancellationToken.None);

        Assert.That(outcome.Count, Is.EqualTo(0));
        Assert.That(outcome.CountText, Is.EqualTo("0 pairs"));
    }

    [Test]
    public async Task Reciprocal_RepeatedAndLaterReversedCredits_AreStillOnePair()
    {
        var first = NewEntry(EB, A, 1m, Utc(2026, 12, 10));
        var entries = new List<LeaveLedgerEntry>
        {
            first,
            NewEntry(EB, A, 1m, Utc(2026, 12, 11)),
            NewEntry(EA, B, 1m, Utc(2026, 12, 12)),
            NewEntry(EB, A, -1m, Utc(2026, 12, 13), LeaveLedgerEntryType.Reversal, LeaveLedgerSource.ManualReversal, first.Id),
        };

        var outcome = await new LeaveAdjustmentsReciprocalCheck(Ledger(entries)).RunAsync(Context(), CancellationToken.None);

        Assert.That(outcome.Count, Is.EqualTo(1));
        Assert.That(outcome.CountText, Is.EqualTo("1 pair"));
    }

    // ---- U2: many changes ----------------------------------------------------------------------------------------

    public static List<LeaveLedgerEntry> U2Seed()
    {
        var entries = new List<LeaveLedgerEntry>();
        var inWindow = Utc(2026, 12, 10);
        entries.AddRange(Many(EA, 401, 12, inWindow));
        entries.AddRange(Many(EA, 401, 5, inWindow, LeaveLedgerEntryType.ManualOpening));
        entries.AddRange(Many(EA, 401, 3, inWindow, LeaveLedgerEntryType.Reversal, LeaveLedgerSource.ManualReversal));
        entries.AddRange(Many(EA, 402, 19, inWindow));
        entries.AddRange(Many(EA, 403, 15, inWindow));
        entries.AddRange(Many(EA, 403, 10, Now.AddDays(-31)));
        entries.AddRange(Many(EA, 404, 5, inWindow));
        entries.AddRange(Many(EA, 404, 30, inWindow, LeaveLedgerEntryType.Reversal, LeaveLedgerSource.RunVoid));
        entries.AddRange(Many(OX, 405, 20, inWindow));
        return entries;
    }

    [Test]
    public async Task Many_U2Seed_CountsOnePerson()
    {
        var outcome = await new LeaveAdjustmentsManyCheck(Ledger(U2Seed())).RunAsync(Context(), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Count, Is.EqualTo(1), "P1 only (20 = the threshold)");
            Assert.That(outcome.CountText, Is.EqualTo("1 person"));
            Assert.That(outcome.Text.Title, Is.EqualTo("People who made 20 or more manual leave changes (last 30 days)"));
            Assert.That(outcome.Text.FixRoute, Is.EqualTo("/compliance/leave-changes?days=30&kind=manual"));
        });
        AssertOneSentence(outcome.Text.WhyItMatters);
        AssertFixRouteHasNoIds(outcome.Text.FixRoute, [401, 402, 403, 404, 405]);
    }

    [Test]
    public async Task Many_TwentyWithNoUser_AreOneUnknownPerson()
    {
        var outcome = await new LeaveAdjustmentsManyCheck(Ledger(Many(EA, null, 20, Utc(2026, 12, 10)))).RunAsync(Context(), CancellationToken.None);

        Assert.That(outcome.Count, Is.EqualTo(1));
    }

    // ---- U3: large totals ----------------------------------------------------------------------------------------

    public static List<LeaveLedgerEntry> U3Seed()
    {
        var inWindow = Utc(2026, 12, 20);
        return
        [
            NewEntry(EA, 501, 6m, inWindow),
            NewEntry(EA, 501, -4m, inWindow),
            NewEntry(EAHours, 502, 40m, inWindow),
            NewEntry(EAHours, 502, 30m, inWindow),
            NewEntry(EAHours, 502, 10m, Utc(2026, 12, 16, 9, 59, 59)),
            NewEntry(EAHours, 503, 80m, inWindow, LeaveLedgerEntryType.ManualOpening),
            NewEntry(EA, 504, 9.99m, inWindow),
            NewEntry(EA, 505, -20m, inWindow, LeaveLedgerEntryType.Reversal, LeaveLedgerSource.ManualReversal, 1),
            NewEntry(EA, 506, 6m, inWindow),
            NewEntry(EAHours, 506, 50m, inWindow),
            NewEntry(OX, 507, 11m, inWindow),
        ];
    }

    [Test]
    public async Task Large_U3Seed_CountsTwoPeople()
    {
        var outcome = await new LeaveAdjustmentsLargeCheck(Ledger(U3Seed())).RunAsync(Context(), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Count, Is.EqualTo(2), "P1 (6 + 4 = 10.00 days gross) and P3 (80 hours)");
            Assert.That(outcome.CountText, Is.EqualTo("2 people"));
            Assert.That(outcome.Text.Title, Is.EqualTo("Large manual leave changes in a short time (last 7 days)"));
            Assert.That(outcome.Text.FixRoute, Is.EqualTo("/compliance/leave-changes?days=7&kind=manual"));
        });
        AssertOneSentence(outcome.Text.WhyItMatters);
        AssertFixRouteHasNoIds(outcome.Text.FixRoute, [501, 502, 503, 504, 505, 506, 507]);
    }

    [TestCase("76.00", 1)]
    [TestCase("75.99", 0)]
    public async Task Large_HoursThreshold_Boundary(string hours, int expected)
    {
        // Round 2 (Tester D2): 76.00 hours reaches the default threshold, 75.99 does not.
        var amount = decimal.Parse(hours, System.Globalization.CultureInfo.InvariantCulture);
        var entries = new List<LeaveLedgerEntry> { NewEntry(EAHours, 801, amount, Utc(2026, 12, 20)) };

        Assert.That((await new LeaveAdjustmentsLargeCheck(Ledger(entries)).RunAsync(Context(), CancellationToken.None)).Count, Is.EqualTo(expected));
    }

    [Test]
    public async Task Large_OverTheThresholdInBothUnits_CountsOnce()
    {
        var entries = new List<LeaveLedgerEntry> { NewEntry(EA, 601, 12m, Utc(2026, 12, 20)), NewEntry(EAHours, 601, 80m, Utc(2026, 12, 20)) };

        Assert.That((await new LeaveAdjustmentsLargeCheck(Ledger(entries)).RunAsync(Context(), CancellationToken.None)).Count, Is.EqualTo(1));
    }

    [Test]
    public async Task ConfiguredThresholds_AreUsedInTheCountsAndTitles()
    {
        var options = new ComplianceCheckOptions { ManyAdjustmentsCount = 3, LargeTotalDays = 2m };
        var entries = new List<LeaveLedgerEntry>
        {
            NewEntry(EA, 701, 1m, Utc(2026, 12, 20)),
            NewEntry(EA, 701, 1m, Utc(2026, 12, 21)),
            NewEntry(EA, 701, -1m, Utc(2026, 12, 22)),
        };

        var many = await new LeaveAdjustmentsManyCheck(Ledger(entries)).RunAsync(Context(options), CancellationToken.None);
        var large = await new LeaveAdjustmentsLargeCheck(Ledger(entries)).RunAsync(Context(options), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(many.Count, Is.EqualTo(1));
            Assert.That(many.Text.Title, Is.EqualTo("People who made 3 or more manual leave changes (last 30 days)"));
            Assert.That(large.Count, Is.EqualTo(1), "3.00 days gross reaches 2");
        });
    }

    private static IEnumerable<LeaveLedgerEntry> Many(
        LeaveBalance balance,
        int? userId,
        int count,
        DateTime recordedAtUtc,
        LeaveLedgerEntryType type = LeaveLedgerEntryType.Adjustment,
        LeaveLedgerSource source = LeaveLedgerSource.ManualAdjustment)
        => Enumerable.Range(0, count).Select(i => NewEntry(balance, userId, 1m, recordedAtUtc.AddMinutes(i), type, source));
}
