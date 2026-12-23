using EMS.Application.Services.Compliance;
using EMS.Application.Services.Compliance.Checks;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using MockQueryable;
using Moq;
using static EMS.Application.UnitTests.Compliance.ComplianceTestData;

namespace EMS.Application.UnitTests.Compliance;

/// <summary>B20 C3 (AC-16 to AC-19): leave types not accrued for their last completed period.</summary>
public sealed class LeaveAccrualMissedCheckTests
{
    private static readonly DateTime Since2026 = Utc(2026, 1, 1);
    private static readonly DateTime Since2020 = Utc(2020, 1, 1);

    private readonly List<LeaveType> _types = [];
    private readonly List<LeavePolicyRule> _rules = [];
    private readonly List<LeaveAccrualRun> _runs = [];
    private int _nextId = 1;

    /// <summary>NUnit runs every test on one instance of the class, so each test starts from empty lists.</summary>
    [SetUp]
    public void Reset()
    {
        _types.Clear();
        _rules.Clear();
        _runs.Clear();
        _nextId = 1;
    }

    [Test]
    public async Task C3Seed_CountsThree()
    {
        SeedC3();

        var outcome = await RunAsync();

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Count, Is.EqualTo(3), "T2 (Nov voided), T3 (no 2025 run), T8 (October only)");
            Assert.That(outcome.CountText, Is.EqualTo("3 leave types"));
            Assert.That(outcome.Text.Title, Is.EqualTo("Leave not accrued for the last completed period"), "mixed periods");
            Assert.That(outcome.Text.FixRoute, Is.EqualTo("/leave/admin"));
        });
        AssertOneSentence(outcome.Text.WhyItMatters);
        AssertFixRouteHasNoIds(outcome.Text.FixRoute, _types.Select(t => t.Id).Concat(_rules.Select(r => r.Id)));
    }

    [Test]
    public async Task EveryMissingTypeSharesNovember_TitleNamesThePeriod()
    {
        var t2 = Type("T2");
        Rule(t2, AccrualFrequency.Monthly, Since2026);
        Run(t2, Utc(2026, 11, 1), Utc(2026, 11, 30), voided: true);
        var t8 = Type("T8");
        Rule(t8, AccrualFrequency.Monthly, Since2026);
        Run(t8, Utc(2026, 10, 1), Utc(2026, 10, 31));

        var outcome = await RunAsync();

        Assert.That(outcome.Count, Is.EqualTo(2));
        Assert.That(outcome.Text.Title, Is.EqualTo("Leave not accrued for 1–30 November 2026"));
        Assert.That(outcome.Text.Title, Does.EndWith("for 1–30 November 2026"));
    }

    [Test]
    public async Task OnlyRunIsBeforeTheLedger_CountsAsRun()
    {
        var t7 = Type("T7");
        Rule(t7, AccrualFrequency.PayCycle, Since2026);
        Run(t7, Utc(2026, 11, 1), Utc(2026, 11, 30), recordsLedgerEntries: false);

        Assert.That((await RunAsync()).Count, Is.EqualTo(0));
    }

    [Test]
    public async Task RuleStartingAfterThePeriod_OrEndedBeforeIt_OrInactive_OrInactiveType_IsNotCounted()
    {
        Rule(Type("T4"), AccrualFrequency.Monthly, Utc(2026, 12, 1));
        Rule(Type("T11"), AccrualFrequency.Monthly, Since2026, effectiveTo: Utc(2026, 10, 31));
        Rule(Type("T6"), AccrualFrequency.Monthly, Since2026, active: false);
        Rule(Type("T5", active: false), AccrualFrequency.Monthly, Since2026);

        Assert.That((await RunAsync()).Count, Is.EqualTo(0));
    }

    [Test]
    public async Task TwoRulesInForce_TheLaterMonthlyRuleDecidesThePeriod()
    {
        // A Yearly rule from 2020 with no 2025 run and a Monthly rule from June 2026 with a live November run: the
        // Monthly rule is the one RunAccrualAsync uses (latest effective-from), so nothing is missing.
        var t10 = Type("T10");
        Rule(t10, AccrualFrequency.Yearly, Since2020);
        Rule(t10, AccrualFrequency.Monthly, Utc(2026, 6, 1));
        Run(t10, Utc(2026, 11, 1), Utc(2026, 11, 30));

        Assert.That((await RunAsync()).Count, Is.EqualTo(0));
    }

    [Test]
    public async Task TwoRulesInForce_WithOnlyTheYearlyRun_IsCountedForNovember()
    {
        var t10 = Type("T10");
        Rule(t10, AccrualFrequency.Yearly, Since2020);
        Rule(t10, AccrualFrequency.Monthly, Utc(2026, 6, 1));
        Run(t10, Utc(2025, 1, 1), Utc(2025, 12, 31));

        var outcome = await RunAsync();

        Assert.That(outcome.Count, Is.EqualTo(1));
        Assert.That(outcome.Text.Title, Is.EqualTo("Leave not accrued for 1–30 November 2026"));
    }

    [Test]
    public async Task NoRules_IsZero_AndRunsAreNotQueried()
    {
        Type("T9");
        var runs = new Mock<IBaseRepository<LeaveAccrualRun>>();

        var outcome = await new LeaveAccrualMissedCheck(RulesRepository(), runs.Object).RunAsync(Context(), CancellationToken.None);

        Assert.That(outcome.Count, Is.EqualTo(0));
        runs.Verify(r => r.GetQueryable(), Times.Never);
    }

    private void SeedC3()
    {
        var t1 = Type("T1");
        Rule(t1, AccrualFrequency.Monthly, Since2026);
        Run(t1, Utc(2026, 11, 1), Utc(2026, 11, 30));

        var t2 = Type("T2");
        Rule(t2, AccrualFrequency.Monthly, Since2026);
        Run(t2, Utc(2026, 11, 1), Utc(2026, 11, 30), voided: true);

        var t3 = Type("T3");
        Rule(t3, AccrualFrequency.Yearly, Since2020);
        Run(t3, Utc(2024, 1, 1), Utc(2024, 12, 31));

        Rule(Type("T4"), AccrualFrequency.Monthly, Utc(2026, 12, 1));
        Rule(Type("T5", active: false), AccrualFrequency.Monthly, Since2026);
        Rule(Type("T6"), AccrualFrequency.Monthly, Since2026, active: false);

        var t7 = Type("T7");
        Rule(t7, AccrualFrequency.PayCycle, Since2026);
        Run(t7, Utc(2026, 11, 1), Utc(2026, 11, 30), recordsLedgerEntries: false);

        var t8 = Type("T8");
        Rule(t8, AccrualFrequency.Monthly, Since2026);
        Run(t8, Utc(2026, 10, 1), Utc(2026, 10, 31));

        Type("T9");

        var t10 = Type("T10");
        Rule(t10, AccrualFrequency.Yearly, Since2020);
        Rule(t10, AccrualFrequency.Monthly, Utc(2026, 6, 1));
        Run(t10, Utc(2026, 11, 1), Utc(2026, 11, 30));

        Rule(Type("T11"), AccrualFrequency.Monthly, Since2026, effectiveTo: Utc(2026, 10, 31));

        Rule(Type("Other org", organizationId: OtherOrg), AccrualFrequency.Monthly, Since2026);
    }

    private async Task<ComplianceCheckOutcome> RunAsync()
        => await new LeaveAccrualMissedCheck(RulesRepository(), Repository(_runs).Object).RunAsync(Context(), CancellationToken.None);

    private ILeavePolicyRuleRepository RulesRepository()
    {
        var mock = new Mock<ILeavePolicyRuleRepository>();
        mock.Setup(r => r.GetQueryable()).Returns(() => _rules.BuildMock());
        return mock.Object;
    }

    private LeaveType Type(string name, bool active = true, int organizationId = Org)
    {
        var type = NewLeaveType(_nextId++, name, active: active, organizationId: organizationId);
        _types.Add(type);
        return type;
    }

    private void Rule(LeaveType type, AccrualFrequency frequency, DateTime effectiveFrom, DateTime? effectiveTo = null, bool active = true)
        => _rules.Add(new LeavePolicyRule
        {
            Id = _nextId++,
            OrganizationId = type.OrganizationId,
            LeaveTypeId = type.Id,
            LeaveType = type,
            AccrualFrequency = frequency,
            AccrualRatePerPeriod = 1m,
            EffectiveFromDateUtc = effectiveFrom,
            EffectiveToDateUtc = effectiveTo,
            IsActive = active,
        });

    private void Run(LeaveType type, DateTime start, DateTime end, bool voided = false, bool recordsLedgerEntries = true)
        => _runs.Add(new LeaveAccrualRun
        {
            Id = _nextId++,
            OrganizationId = type.OrganizationId,
            LeaveTypeId = type.Id,
            LeaveType = type,
            RunKind = LeaveAccrualRunKind.Accrual,
            PeriodStartDate = start,
            PeriodEndDate = end,
            AsOfDate = end,
            CompletedAtUtc = end,
            RecordsLedgerEntries = recordsLedgerEntries,
            VoidedAtUtc = voided ? end.AddDays(2) : null,
            VoidReason = voided ? "Wrong rate used for this run." : null,
        });
}
