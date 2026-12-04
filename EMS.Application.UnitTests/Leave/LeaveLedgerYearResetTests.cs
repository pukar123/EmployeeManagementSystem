using System.Text.Json;
using EMS.Application.DTOs.Leave;
using EMS.Application.Services.Authorization;
using EMS.Application.Services.Leave;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using MockQueryable;
using Moq;

namespace EMS.Application.UnitTests.Leave;

/// <summary>
/// B17 L-U12 and L-U13: the year reset records what was carried and what was lost (worked examples E11 to E13,
/// AC 23 to 27). Entries are Forfeit (C − A, when C ≠ A), YearEndClose (−C) dated the last day of the old year and
/// CarryForward (+C) dated the first day of the new one, all pointing at the reset run; never an Opening.
/// </summary>
public class LeaveLedgerYearResetTests
{
    private const int OrganizationId = 1;
    private const int CappedLeaveTypeId = 3;
    private const int UncappedLeaveTypeId = 4;
    private const int CappedRuleId = 7;

    private static readonly DateTime LeaveYearStart = Utc(2027, 7, 1);
    private static readonly DateTime YearEnd = Utc(2027, 6, 30);

    private List<LeavePolicyRule> _rules = null!;
    private List<LeaveBalance> _balances = null!;
    private List<LeaveAccrualRun> _runs = null!;
    private FakeLeaveLedgerRepository _ledger = null!;

    [SetUp]
    public void SetUp()
    {
        _rules = [];
        _balances = [];
        _runs = [];
        _ledger = new FakeLeaveLedgerRepository();
    }

    private LeaveAccrualService CreateSut()
    {
        var policies = new Mock<ILeavePolicyRuleRepository>();
        policies.Setup(x => x.GetQueryable()).Returns(() => _rules.BuildMock());

        var balances = new Mock<ILeaveBalanceRepository>();
        balances.Setup(x => x.GetQueryable()).Returns(() => _balances.BuildMock());
        balances.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var runs = new Mock<IBaseRepository<LeaveAccrualRun>>();
        runs.Setup(x => x.GetQueryable()).Returns(() => _runs.BuildMock());
        runs.Setup(x => x.AddAsync(It.IsAny<LeaveAccrualRun>(), It.IsAny<CancellationToken>()))
            .Callback<LeaveAccrualRun, CancellationToken>((run, _) => _runs.Add(run))
            .Returns(Task.CompletedTask);

        var identity = new Mock<IIdentityContext>();
        identity.Setup(x => x.GetCurrent()).Returns(new UserIdentitySnapshot { UserId = 42 });

        return new LeaveAccrualService(
            policies.Object,
            balances.Object,
            new Mock<IBaseRepository<Employee>>().Object,
            runs.Object,
            _ledger,
            new Mock<IBaseRepository<EmployeeEmploymentStatusHistory>>().Object,
            identity.Object,
            TimeProvider.System);
    }

    [Test]
    public async Task L_U12_E11_AboveTheCap_ForfeitsTheExcess_ClosesTheYear_AndCarriesTheCap()
    {
        AddRule(CappedRuleId, CappedLeaveTypeId, cap: 10m, Utc(2026, 7, 1));
        var balance = AddBalance(1, CappedLeaveTypeId, accrued: 20m, used: 5m);

        await CreateSut().RunLeaveYearResetAsync(Request());

        var run = _runs.Single();
        var entries = _ledger.Entries.ToList();
        Assert.That(entries.Select(x => x.EntryType), Is.EqualTo(new[]
        {
            LeaveLedgerEntryType.Forfeit,
            LeaveLedgerEntryType.YearEndClose,
            LeaveLedgerEntryType.CarryForward,
        }), "order");

        var forfeit = Inputs(entries[0]);
        Assert.Multiple(() =>
        {
            Assert.That(run.RecordsLedgerEntries, Is.True);
            Assert.That(entries.Select(x => x.Amount), Is.EqualTo(new[] { -5m, -10m, 10m }));
            Assert.That(entries.Select(x => x.EffectiveDate), Is.EqualTo(new[] { YearEnd, YearEnd, LeaveYearStart }));
            Assert.That(entries.All(x => x.Source == LeaveLedgerSource.YearReset), Is.True, "source");
            Assert.That(entries.All(x => ReferenceEquals(x.LeaveAccrualRun, run)), Is.True, "the reset run");
            Assert.That(entries.All(x => x.LeaveRequestId is null), Is.True);
            Assert.That(entries.All(x => ReferenceEquals(x.LeaveBalance, balance)), Is.True);
            Assert.That(entries[0].LeavePolicyRuleId, Is.EqualTo(CappedRuleId), "the cap's rule");
            Assert.That(forfeit.GetProperty("reason").GetString(), Is.EqualTo("AboveCap"));
            Assert.That(forfeit.GetProperty("availableAtYearEnd").GetDecimal(), Is.EqualTo(15m));
            Assert.That(forfeit.GetProperty("carryForwardCap").GetDecimal(), Is.EqualTo(10m));
            Assert.That(forfeit.GetProperty("carriedForward").GetDecimal(), Is.EqualTo(10m));
            Assert.That(Inputs(entries[2]).GetProperty("leaveYearStart").GetString(), Is.EqualTo("2027-07-01"));
            Assert.That(entries.Sum(x => x.Amount), Is.EqualTo(10m - 15m), "net change = C − A");
            Assert.That(balance.CarryForwardAmount, Is.EqualTo(10m), "balance reset as before");
            Assert.That(LeaveBalanceMath.Available(balance), Is.EqualTo(10m));
        });
    }

    [Test]
    public async Task L_U12_E12_ADeficit_IsWrittenOffAsAPositiveForfeit_WithNoCarry()
    {
        AddRule(CappedRuleId, CappedLeaveTypeId, cap: 10m, Utc(2026, 7, 1));
        AddBalance(2, CappedLeaveTypeId, accrued: 2m, used: 5m);

        await CreateSut().RunLeaveYearResetAsync(Request());

        var entry = _ledger.Entries.Single();
        var inputs = Inputs(entry);
        Assert.Multiple(() =>
        {
            Assert.That(entry.EntryType, Is.EqualTo(LeaveLedgerEntryType.Forfeit));
            Assert.That(entry.Amount, Is.EqualTo(3m));
            Assert.That(entry.EffectiveDate, Is.EqualTo(YearEnd));
            Assert.That(entry.LeavePolicyRuleId, Is.Null, "no cap applied");
            Assert.That(inputs.GetProperty("reason").GetString(), Is.EqualTo("DeficitWrittenOff"));
            Assert.That(inputs.GetProperty("availableAtYearEnd").GetDecimal(), Is.EqualTo(-3m));
            Assert.That(inputs.GetProperty("carriedForward").GetDecimal(), Is.EqualTo(0m));
        });
    }

    [Test]
    public async Task L_U12_E13_NoCap_ClosesAndCarriesEverything_WithNoForfeit()
    {
        AddRule(8, UncappedLeaveTypeId, cap: null, Utc(2026, 7, 1));
        AddBalance(3, UncappedLeaveTypeId, accrued: 20m, used: 5m);

        await CreateSut().RunLeaveYearResetAsync(Request());

        var entries = _ledger.Entries.ToList();
        Assert.Multiple(() =>
        {
            Assert.That(entries.Select(x => x.EntryType), Is.EqualTo(new[] { LeaveLedgerEntryType.YearEndClose, LeaveLedgerEntryType.CarryForward }));
            Assert.That(entries.Select(x => x.Amount), Is.EqualTo(new[] { -15m, 15m }));
            Assert.That(Inputs(entries[0]).GetProperty("carryForwardCap").ValueKind, Is.EqualTo(JsonValueKind.Null));
        });
    }

    [Test]
    public async Task L_U12_ZeroAvailable_WritesNoEntries()
    {
        AddRule(CappedRuleId, CappedLeaveTypeId, cap: 10m, Utc(2026, 7, 1));
        var balance = AddBalance(4, CappedLeaveTypeId, accrued: 5m, used: 5m);

        var result = await CreateSut().RunLeaveYearResetAsync(Request());

        Assert.Multiple(() =>
        {
            Assert.That(_ledger.Entries, Is.Empty);
            Assert.That(result.BalancesReset, Is.EqualTo(1));
            Assert.That(LeaveBalanceMath.Available(balance), Is.EqualTo(0m));
        });
    }

    [Test]
    public async Task L_U12_NeverWritesAnOpeningEntry()
    {
        AddRule(CappedRuleId, CappedLeaveTypeId, cap: 10m, Utc(2026, 7, 1));
        AddBalance(1, CappedLeaveTypeId, accrued: 20m, used: 5m);
        AddBalance(2, CappedLeaveTypeId, accrued: 2m, used: 5m, employeeId: 102);

        await CreateSut().RunLeaveYearResetAsync(Request());

        Assert.That(_ledger.Entries.Any(x => x.EntryType == LeaveLedgerEntryType.Opening), Is.False);
    }

    [Test]
    public async Task L_U13_TheCapComesFromTheRuleInEffectOnTheLastDayOfTheOldYear()
    {
        // AC 27: the rule ending 30 June 2027 (cap 10) applies, not the newer one from 1 July 2027 (cap 5).
        var old = AddRule(1, CappedLeaveTypeId, cap: 10m, Utc(2026, 7, 1));
        old.EffectiveToDateUtc = YearEnd;
        AddRule(2, CappedLeaveTypeId, cap: 5m, LeaveYearStart);
        var balance = AddBalance(1, CappedLeaveTypeId, accrued: 20m, used: 5m);

        await CreateSut().RunLeaveYearResetAsync(Request());

        Assert.Multiple(() =>
        {
            Assert.That(balance.CarryForwardAmount, Is.EqualTo(10m));
            Assert.That(_ledger.Entries.First().LeavePolicyRuleId, Is.EqualTo(1));
            Assert.That(Inputs(_ledger.Entries.First()).GetProperty("carryForwardCap").GetDecimal(), Is.EqualTo(10m));
        });
    }

    [Test]
    public async Task L_U13_WhenNoRuleIsInEffectThatDay_TheLatestActiveRuleIsUsed()
    {
        // Fallback (B12 choice): the only rule starts after the closed year, so it is still used.
        AddRule(2, CappedLeaveTypeId, cap: 5m, LeaveYearStart);
        var balance = AddBalance(1, CappedLeaveTypeId, accrued: 20m, used: 5m);

        await CreateSut().RunLeaveYearResetAsync(Request());

        Assert.That(balance.CarryForwardAmount, Is.EqualTo(5m));
    }

    [Test]
    public async Task C5_ARuleDeactivatedSince_StillDecidesTheCapOfTheYearItCovered()
    {
        // Review C5: the old rule (cap 10) was deactivated and replaced by a rule from 1 July 2027 (cap 5).
        var old = AddRule(1, CappedLeaveTypeId, cap: 10m, Utc(2026, 7, 1));
        old.IsActive = false;
        AddRule(2, CappedLeaveTypeId, cap: 5m, LeaveYearStart);
        var balance = AddBalance(1, CappedLeaveTypeId, accrued: 20m, used: 5m);

        await CreateSut().RunLeaveYearResetAsync(Request());

        Assert.Multiple(() =>
        {
            Assert.That(balance.CarryForwardAmount, Is.EqualTo(10m), "not the future rule's cap of 5");
            Assert.That(_ledger.Entries.First().LeavePolicyRuleId, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task C5_AnInactiveRuleNotInEffectThatDay_IsNotUsed()
    {
        var rule = AddRule(1, CappedLeaveTypeId, cap: 5m, LeaveYearStart);
        rule.IsActive = false;
        var balance = AddBalance(1, CappedLeaveTypeId, accrued: 20m, used: 5m);

        await CreateSut().RunLeaveYearResetAsync(Request());

        Assert.That(balance.CarryForwardAmount, Is.EqualTo(15m), "no rule applies, so no cap");
    }

    [Test]
    public void C6_AResetWaitsWhileABalanceStillLooksDoubledAndHasNoOpening()
    {
        AddRule(CappedRuleId, CappedLeaveTypeId, cap: 10m, Utc(2026, 7, 1));
        var doubled = AddBalance(7, CappedLeaveTypeId, accrued: 4m, used: 1m);
        doubled.OpeningBalance = 10m;
        doubled.CarryForwardAmount = 10m;
        var normal = AddBalance(8, CappedLeaveTypeId, accrued: 20m, used: 5m, employeeId: 102);

        var ex = Assert.ThrowsAsync<Pukar.Shared.BusinessRuleException>(() => CreateSut().RunLeaveYearResetAsync(Request()));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Message, Is.EqualTo(LeaveAccrualMessages.DoubledBalancesNotReviewed(new[] { 7 })));
            Assert.That(ex.Message, Does.Contain("docs/leave-ledger-backfill.md"));
            Assert.That(LeaveAccrualMessages.IsConflict(ex.Message), Is.False, "a 400, not a 409");
            Assert.That(doubled.OpeningBalance, Is.EqualTo(10m), "nothing reset");
            Assert.That(normal.AccruedAmount, Is.EqualTo(20m), "nothing reset");
            Assert.That(_runs, Is.Empty, "no reset recorded");
            Assert.That(_ledger.Entries, Is.Empty);
        });
    }

    [Test]
    public async Task C6_OnceTheBackfillHasAcceptedIt_TheResetRuns()
    {
        AddRule(CappedRuleId, CappedLeaveTypeId, cap: 10m, Utc(2026, 7, 1));
        var doubled = AddBalance(7, CappedLeaveTypeId, accrued: 4m, used: 1m);
        doubled.OpeningBalance = 10m;
        doubled.CarryForwardAmount = 10m;
        _ledger.Entries.Add(new LeaveLedgerEntry
        {
            Id = 1,
            OrganizationId = OrganizationId,
            LeaveBalanceId = 7,
            EmployeeId = doubled.EmployeeId,
            LeaveTypeId = CappedLeaveTypeId,
            EntryType = LeaveLedgerEntryType.Opening,
            Amount = 23m,
        });

        var result = await CreateSut().RunLeaveYearResetAsync(Request());

        Assert.Multiple(() =>
        {
            Assert.That(result.BalancesReset, Is.EqualTo(1));
            Assert.That(doubled.CarryForwardAmount, Is.EqualTo(10m));
            Assert.That(_ledger.Entries.Sum(x => x.Amount), Is.EqualTo(10m), "opening 23, then −13 forfeit, −10 close, +10 carry");
        });
    }

    private static DateTime Utc(int year, int month, int day) => new(year, month, day, 0, 0, 0, DateTimeKind.Utc);

    private static RunLeaveYearResetRequestModel Request() => new()
    {
        OrganizationId = OrganizationId,
        LeaveYearStartDateUtc = LeaveYearStart,
    };

    private static JsonElement Inputs(LeaveLedgerEntry entry)
    {
        using var document = JsonDocument.Parse(entry.InputsJson!);
        return document.RootElement.Clone();
    }

    private LeavePolicyRule AddRule(int id, int leaveTypeId, decimal? cap, DateTime effectiveFrom)
    {
        var rule = new LeavePolicyRule
        {
            Id = id,
            OrganizationId = OrganizationId,
            LeaveTypeId = leaveTypeId,
            AccrualRatePerPeriod = 1m,
            AccrualFrequency = AccrualFrequency.Monthly,
            MaximumCarryForward = cap,
            IsActive = true,
            EffectiveFromDateUtc = effectiveFrom,
        };
        _rules.Add(rule);
        return rule;
    }

    private LeaveBalance AddBalance(int id, int leaveTypeId, decimal accrued, decimal used, int employeeId = 101)
    {
        var balance = new LeaveBalance
        {
            Id = id,
            OrganizationId = OrganizationId,
            EmployeeId = employeeId,
            LeaveTypeId = leaveTypeId,
            AccruedAmount = accrued,
            UsedAmount = used,
            BalanceAsOfUtc = YearEnd,
        };
        _balances.Add(balance);
        return balance;
    }
}
