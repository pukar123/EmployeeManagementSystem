using System.Text.Json;
using EMS.Application.DTOs.Leave;
using EMS.Application.Services.Authorization;
using EMS.Application.Services.Leave;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;
using MockQueryable;
using Moq;
using Pukar.Shared;

namespace EMS.Application.UnitTests.Leave;

/// <summary>
/// B17 L-U3 to L-U11 and the accrual part of L-U16: the accrual run writes one Accrual entry per employee with a
/// non-zero amount, and every accrual call catches up employees who started or returned after a ledger-era period of
/// the current leave year (worked examples E1 to E7). The run, balance and ledger lists stand in for the tables:
/// records the service adds are visible to its next call, as they would be after the save.
/// Rule for every example: Monthly, 1.67 days, proration on.
/// </summary>
public class LeaveLedgerAccrualTests
{
    private const int OrganizationId = 1;
    private const int LeaveTypeId = 10;
    private const int RuleId = 1;
    private const int CurrentUserId = 42;
    private const decimal Rate = 1.67m;

    private static readonly DateTime Nov1 = Utc(2026, 11, 1);
    private static readonly DateTime Nov30 = Utc(2026, 11, 30);
    private static readonly DateTime Dec31 = Utc(2026, 12, 31);

    private List<Employee> _employees = null!;
    private List<LeavePolicyRule> _rules = null!;
    private List<LeaveBalance> _balances = null!;
    private List<LeaveBalance> _addedBalances = null!;
    private List<LeaveAccrualRun> _runs = null!;
    private List<LeaveAccrualRun> _addedRuns = null!;
    private List<EmployeeEmploymentStatusHistory> _history = null!;
    private FakeLeaveLedgerRepository _ledger = null!;
    private Mock<ILeaveBalanceRepository> _balanceRepository = null!;
    private DateTime _today;

    [SetUp]
    public void SetUp()
    {
        _employees = [];
        _rules = [];
        _balances = [];
        _addedBalances = [];
        _runs = [];
        _addedRuns = [];
        _history = [];
        _ledger = new FakeLeaveLedgerRepository();
        _today = Utc(2026, 12, 4);

        _balanceRepository = new Mock<ILeaveBalanceRepository>();
        _balanceRepository.Setup(x => x.GetQueryable()).Returns(() => _balances.BuildMock());
        _balanceRepository.Setup(x => x.AddAsync(It.IsAny<LeaveBalance>(), It.IsAny<CancellationToken>()))
            .Callback<LeaveBalance, CancellationToken>((balance, _) => _addedBalances.Add(balance))
            .Returns(Task.CompletedTask);
        _balanceRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() =>
            {
                _balances.AddRange(_addedBalances);
                _addedBalances.Clear();
                foreach (var run in _addedRuns)
                {
                    run.Id = 100 + _runs.Count;
                    _runs.Add(run);
                }

                _addedRuns.Clear();
            })
            .Returns(Task.CompletedTask);
    }

    private LeaveAccrualService CreateSut()
    {
        var employees = new Mock<IBaseRepository<Employee>>();
        employees.Setup(x => x.GetQueryable()).Returns(() => _employees.BuildMock());

        var policies = new Mock<ILeavePolicyRuleRepository>();
        policies.Setup(x => x.GetQueryable()).Returns(() => _rules.BuildMock());

        var runs = new Mock<IBaseRepository<LeaveAccrualRun>>();
        runs.Setup(x => x.GetQueryable()).Returns(() => _runs.BuildMock());
        runs.Setup(x => x.AddAsync(It.IsAny<LeaveAccrualRun>(), It.IsAny<CancellationToken>()))
            .Callback<LeaveAccrualRun, CancellationToken>((run, _) => _addedRuns.Add(run))
            .Returns(Task.CompletedTask);

        var history = new Mock<IBaseRepository<EmployeeEmploymentStatusHistory>>();
        history.Setup(x => x.GetQueryable()).Returns(() => _history.BuildMock());

        var identity = new Mock<IIdentityContext>();
        identity.Setup(x => x.GetCurrent()).Returns(new UserIdentitySnapshot { UserId = CurrentUserId });

        return new LeaveAccrualService(
            policies.Object,
            _balanceRepository.Object,
            employees.Object,
            runs.Object,
            _ledger,
            history.Object,
            identity.Object,
            new FixedTimeProvider(_today.AddHours(9)));
    }

    // ---------- L-U3: the current period (E1 to E3) ----------

    [Test]
    public async Task L_U3_AccrualRun_WritesOneEntryPerEmployeeWithAnAmount_AndMarksTheRun()
    {
        AddRule();
        var a = AddEmployee(101, Utc(2023, 1, 1));
        var b = AddEmployee(102, Utc(2026, 11, 11));
        var e = AddEmployee(103, Utc(2026, 12, 5));

        var result = await CreateSut().RunAccrualAsync(Request(Nov30));

        var run = _runs.Single();
        var entryA = EntriesFor(a).Single();
        var entryB = EntriesFor(b).Single();
        var inputsB = Inputs(entryB);
        Assert.Multiple(() =>
        {
            Assert.That(result.AlreadyAccrued, Is.False);
            Assert.That(result.EmployeesCaughtUp, Is.EqualTo(0));
            Assert.That(run.RecordsLedgerEntries, Is.True, "a ledger-era run");

            // E1: full rate.
            Assert.That(entryA.EntryType, Is.EqualTo(LeaveLedgerEntryType.Accrual));
            Assert.That(entryA.Amount, Is.EqualTo(1.67m));
            Assert.That(entryA.Source, Is.EqualTo(LeaveLedgerSource.AccrualRun));
            Assert.That(entryA.LeaveAccrualRun, Is.SameAs(run), "the run saved in the same save");
            Assert.That(entryA.LeavePolicyRuleId, Is.EqualTo(RuleId));
            Assert.That(entryA.PeriodStartDate, Is.EqualTo(Nov1));
            Assert.That(entryA.PeriodEndDate, Is.EqualTo(Nov30));
            Assert.That(entryA.EffectiveDate, Is.EqualTo(Nov30));
            Assert.That(entryA.LeaveRequestId, Is.Null);
            Assert.That(entryA.RecordedByUserId, Is.EqualTo(CurrentUserId));
            Assert.That(entryA.LeaveBalance, Is.SameAs(BalanceOf(a)));

            // E2: 20 of 30 days.
            Assert.That(entryB.Amount, Is.EqualTo(1.11m));
            Assert.That(inputsB.GetProperty("formula").GetString(), Is.EqualTo("B12"));
            Assert.That(inputsB.GetProperty("rate").GetDecimal(), Is.EqualTo(Rate));
            Assert.That(inputsB.GetProperty("frequency").GetString(), Is.EqualTo("Monthly"));
            Assert.That(inputsB.GetProperty("enableProration").GetBoolean(), Is.True);
            Assert.That(inputsB.GetProperty("dateJoined").GetString(), Is.EqualTo("2026-11-11"));
            Assert.That(inputsB.GetProperty("returnedOn").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(inputsB.GetProperty("asOf").GetString(), Is.EqualTo("2026-11-30"));
            Assert.That(inputsB.GetProperty("daysInMonth").GetInt32(), Is.EqualTo(30));
            Assert.That(inputsB.GetProperty("workedDays").GetInt32(), Is.EqualTo(20));
            Assert.That(inputsB.GetProperty("prorated").GetBoolean(), Is.True);

            // E3: not started on the as-of date: balance created at 0, no entry (D6).
            Assert.That(EntriesFor(e), Is.Empty);
            Assert.That(BalanceOf(e).AccruedAmount, Is.EqualTo(0m));
        });
        _balanceRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task L_U3_ZeroAccrual_UpdatesTheBalanceAsToday_ButWritesNoEntry()
    {
        AddRule();
        var future = AddEmployee(103, Utc(2026, 12, 5));
        var balance = AddBalance(future.Id, accrued: 0m);

        await CreateSut().RunAccrualAsync(Request(Nov30));

        Assert.Multiple(() =>
        {
            Assert.That(_ledger.Entries, Is.Empty);
            Assert.That(balance.BalanceAsOfUtc, Is.EqualTo(Nov30), "balance updated as before B17");
        });
        _balanceRepository.Verify(x => x.Update(balance), Times.Once);
    }

    // ---------- L-U4: new hire (E4) ----------

    [Test]
    public async Task L_U4_NewHire_IsCaughtUpForNovember_InDecembersRun()
    {
        AddRule();
        var a = AddEmployee(101, Utc(2023, 1, 1));
        var november = AddLedgerRun(Nov1, Nov30, asOf: Nov30);
        AddAccrualEntry(a, Nov1, Nov30);
        var c = AddEmployee(104, Utc(2026, 11, 20));
        _today = Dec31;

        var result = await CreateSut().RunAccrualAsync(Request(Dec31));

        var entries = EntriesFor(c).ToList();
        var december = entries.Single(x => x.Source == LeaveLedgerSource.AccrualRun);
        var catchUp = entries.Single(x => x.Source == LeaveLedgerSource.AccrualCatchUp);
        Assert.Multiple(() =>
        {
            Assert.That(december.Amount, Is.EqualTo(1.67m));
            Assert.That(catchUp.Amount, Is.EqualTo(0.61m), "11 of 30 days");
            Assert.That(catchUp.LeaveAccrualRunId, Is.EqualTo(november.Id), "the November run");
            Assert.That(catchUp.LeaveAccrualRun, Is.Null, "an existing run is referenced by id only");
            Assert.That(catchUp.PeriodStartDate, Is.EqualTo(Nov1));
            Assert.That(catchUp.PeriodEndDate, Is.EqualTo(Nov30));
            Assert.That(catchUp.EffectiveDate, Is.EqualTo(Nov30));
            Assert.That(catchUp.LeavePolicyRuleId, Is.EqualTo(RuleId));
            Assert.That(Inputs(catchUp).GetProperty("workedDays").GetInt32(), Is.EqualTo(11));
            Assert.That(BalanceOf(c).AccruedAmount, Is.EqualTo(2.28m));
            Assert.That(EntriesFor(a).Count(x => x.Source == LeaveLedgerSource.AccrualCatchUp), Is.EqualTo(0), "A already had November");

            Assert.That(result.AlreadyAccrued, Is.False);
            Assert.That(result.EmployeesCaughtUp, Is.EqualTo(1));
            Assert.That(result.LeaveTypes.Single().CatchUpEntries, Is.EqualTo(1));
            Assert.That(result.Message, Is.EqualTo(
                "Accrual completed; balances were updated. 1 employee(s) who started or returned since were accrued for 1–30 November 2026."));
        });
    }

    [Test]
    public async Task L_U4_NewHire_IsCaughtUp_WhenNovemberIsRunAgain()
    {
        AddRule();
        AddLedgerRun(Nov1, Nov30, asOf: Nov30);
        var c = AddEmployee(104, Utc(2026, 11, 20));
        _today = Utc(2026, 12, 3);

        var result = await CreateSut().RunAccrualAsync(Request(Nov30));

        var catchUp = EntriesFor(c).Single();
        Assert.Multiple(() =>
        {
            Assert.That(catchUp.Source, Is.EqualTo(LeaveLedgerSource.AccrualCatchUp));
            Assert.That(catchUp.Amount, Is.EqualTo(0.61m));
            Assert.That(result.AlreadyAccrued, Is.True, "no current-period accrual happened (B12 meaning)");
            Assert.That(result.EmployeesCaughtUp, Is.EqualTo(1));
            Assert.That(result.Message, Is.EqualTo(
                "Already accrued for 1–30 November 2026. 1 employee(s) who started or returned since were accrued for 1–30 November 2026."));
            Assert.That(_runs, Has.Count.EqualTo(1), "no new run record");
        });
        _balanceRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---------- L-U5: reactivated (E6) ----------

    [Test]
    public async Task L_U5_Reactivated_IsCaughtUpOnlyForPeriodsEndingOnOrAfterTheReturnDate()
    {
        AddRule();
        AddResetRun(Utc(2026, 7, 1));
        AddLedgerRun(Utc(2026, 9, 1), Utc(2026, 9, 30), asOf: Utc(2026, 9, 30));
        AddLedgerRun(Utc(2026, 10, 1), Utc(2026, 10, 31), asOf: Utc(2026, 10, 31));
        var november = AddLedgerRun(Nov1, Nov30, asOf: Nov30);
        var d = AddEmployee(105, Utc(2022, 3, 1));
        _history.Add(new EmployeeEmploymentStatusHistory
        {
            Id = 1,
            EmployeeId = d.Id,
            PreviousStatus = EmploymentStatus.Active,
            NewStatus = EmploymentStatus.Inactive,
            EffectiveDateUtc = Utc(2026, 9, 1),
        });
        _history.Add(new EmployeeEmploymentStatusHistory
        {
            Id = 2,
            EmployeeId = d.Id,
            PreviousStatus = EmploymentStatus.Inactive,
            NewStatus = EmploymentStatus.Active,
            EffectiveDateUtc = Utc(2026, 11, 15),
        });
        _today = Dec31;

        var result = await CreateSut().RunAccrualAsync(Request(Dec31));

        var catchUps = EntriesFor(d).Where(x => x.Source == LeaveLedgerSource.AccrualCatchUp).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(EntriesFor(d).Count(x => x.Source == LeaveLedgerSource.AccrualRun), Is.EqualTo(1), "December as normal");
            Assert.That(catchUps, Has.Count.EqualTo(1), "November only; September and October ended before the return");
            Assert.That(catchUps[0].LeaveAccrualRunId, Is.EqualTo(november.Id));
            Assert.That(catchUps[0].Amount, Is.EqualTo(1.67m), "today's formula uses DateJoined (B42 will prorate returners)");
            Assert.That(Inputs(catchUps[0]).GetProperty("returnedOn").GetString(), Is.EqualTo("2026-11-15"));
            Assert.That(BalanceOf(d).AccruedAmount, Is.EqualTo(3.34m));
            Assert.That(result.EmployeesCaughtUp, Is.EqualTo(1));
        });
    }

    // ---------- L-U6 to L-U9: no catch-up ----------

    [Test]
    public async Task L_U6_AnOverlappingAccrualEntry_FromAnotherFrequency_BlocksTheCatchUp()
    {
        AddRule();
        AddLedgerRun(Nov1, Nov30, asOf: Nov30);
        var employee = AddEmployee(101, Utc(2023, 1, 1));
        AddAccrualEntry(employee, Utc(2026, 1, 1), Utc(2026, 12, 31));
        _today = Dec31;

        await CreateSut().RunAccrualAsync(Request(Dec31));

        Assert.That(_ledger.Entries.Where(x => x.Source == LeaveLedgerSource.AccrualCatchUp), Is.Empty);
    }

    [Test]
    public async Task L_U7_ARunRecordedBeforeTheLedger_IsNeverCaughtUp()
    {
        AddRule();
        AddLedgerRun(Nov1, Nov30, asOf: Nov30, recordsLedgerEntries: false);
        var employee = AddEmployee(101, Utc(2023, 1, 1));
        _today = Dec31;

        var result = await CreateSut().RunAccrualAsync(Request(Dec31));

        Assert.Multiple(() =>
        {
            Assert.That(EntriesFor(employee).Single().Source, Is.EqualTo(LeaveLedgerSource.AccrualRun), "December only");
            Assert.That(result.EmployeesCaughtUp, Is.EqualTo(0));
        });
    }

    [Test]
    public async Task L_U8_APeriodBeforeTheLatestResetStart_IsNotCaughtUp()
    {
        AddRule();
        AddResetRun(Utc(2026, 7, 1));
        AddLedgerRun(Utc(2026, 6, 1), Utc(2026, 6, 30), asOf: Utc(2026, 6, 30));
        var employee = AddEmployee(101, Utc(2023, 1, 1));
        _today = Dec31;

        await CreateSut().RunAccrualAsync(Request(Dec31));

        Assert.That(EntriesFor(employee).Single().PeriodStartDate, Is.EqualTo(Utc(2026, 12, 1)), "June is in the closed year");
    }

    [Test]
    public async Task L_U8_WithNoReset_APeriodBeforeTheFirstOfJanuary_IsNotCaughtUp()
    {
        AddRule();
        AddLedgerRun(Nov1, Nov30, asOf: Nov30);
        var employee = AddEmployee(101, Utc(2023, 1, 1));
        _today = Utc(2027, 1, 15);

        await CreateSut().RunAccrualAsync(Request(Utc(2027, 1, 15)));

        Assert.That(EntriesFor(employee).Single().PeriodStartDate, Is.EqualTo(Utc(2027, 1, 1)), "November 2026 is before the floor");
    }

    [Test]
    public async Task L_U9_APeriodWhoseRuleWasDeleted_IsSkipped_AndReported()
    {
        AddRule();
        AddLedgerRun(Nov1, Nov30, asOf: Nov30, ruleId: 99);
        var employee = AddEmployee(101, Utc(2023, 1, 1));
        _today = Dec31;

        var result = await CreateSut().RunAccrualAsync(Request(Dec31));

        var type = result.LeaveTypes.Single();
        Assert.Multiple(() =>
        {
            Assert.That(type.CatchUpSkippedPeriods, Is.EqualTo("1–30 November 2026"));
            Assert.That(type.CatchUpEntries, Is.EqualTo(0));
            Assert.That(EntriesFor(employee).Single().Source, Is.EqualTo(LeaveLedgerSource.AccrualRun), "the rest of the run completes");
            Assert.That(result.AlreadyAccrued, Is.False);
        });
    }

    // ---------- L-U10: repeat runs ----------

    [Test]
    public async Task L_U10_ASecondRun_WritesNoSecondCatchUp_AndKeepsTheB12Message()
    {
        AddRule();
        AddLedgerRun(Nov1, Nov30, asOf: Nov30);
        var c = AddEmployee(104, Utc(2026, 11, 20));
        _today = Dec31;
        var sut = CreateSut();

        var first = await sut.RunAccrualAsync(Request(Dec31));
        var entriesAfterFirst = _ledger.Entries.Count;
        var second = await sut.RunAccrualAsync(Request(Dec31));

        Assert.Multiple(() =>
        {
            Assert.That(first.EmployeesCaughtUp, Is.EqualTo(1));
            Assert.That(_ledger.Entries, Has.Count.EqualTo(entriesAfterFirst), "nothing new");
            Assert.That(EntriesFor(c).Count(x => x.Source == LeaveLedgerSource.AccrualCatchUp), Is.EqualTo(1));
            Assert.That(second.AlreadyAccrued, Is.True);
            Assert.That(second.EmployeesCaughtUp, Is.EqualTo(0));
            Assert.That(second.Message, Is.EqualTo("Already accrued for 1–31 December 2026; no balances were changed."));
        });
        _balanceRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once, "the repeat saves nothing");
    }

    // ---------- L-U11: who is not caught up, and the catch-up as-of date ----------

    [Test]
    public async Task L_U11_ArchivedInactiveAndLaterJoiners_AreNotCaughtUp()
    {
        AddRule();
        AddLedgerRun(Nov1, Nov30, asOf: Nov30);
        var archived = AddEmployee(201, Utc(2023, 1, 1));
        archived.IsArchived = true;
        var inactive = AddEmployee(202, Utc(2023, 1, 1));
        inactive.IsActive = false;
        var joinedLater = AddEmployee(203, Utc(2026, 12, 5));
        _today = Dec31;

        var result = await CreateSut().RunAccrualAsync(Request(Dec31));

        Assert.Multiple(() =>
        {
            Assert.That(EntriesFor(archived), Is.Empty);
            Assert.That(EntriesFor(inactive), Is.Empty);
            Assert.That(EntriesFor(joinedLater).Single().Source, Is.EqualTo(LeaveLedgerSource.AccrualRun), "December only");
            Assert.That(result.EmployeesCaughtUp, Is.EqualTo(0));
        });
    }

    [Test]
    public async Task L_U11_E5_AFutureDatedJoiner_IsNotCaughtUpWhenNovemberIsRunAgain()
    {
        AddRule();
        AddLedgerRun(Nov1, Nov30, asOf: Nov30);
        var future = AddEmployee(103, Utc(2026, 12, 5));
        _today = Utc(2026, 12, 10);

        var result = await CreateSut().RunAccrualAsync(Request(Nov30));

        Assert.Multiple(() =>
        {
            Assert.That(EntriesFor(future), Is.Empty);
            Assert.That(result.EmployeesCaughtUp, Is.EqualTo(0));
            Assert.That(result.Message, Is.EqualTo("Already accrued for 1–30 November 2026; no balances were changed."));
        });
        _balanceRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task L_U11_E7_YearlyPeriodNotEnded_UsesTodayAsTheCatchUpAsOfDate()
    {
        // Yearly rule, 20 days, recorded for 2027 by a run as of 30 June; F joined 1 August; re-run on 20 November.
        AddRule(frequency: AccrualFrequency.Yearly, rate: 20m);
        AddLedgerRun(Utc(2027, 1, 1), Utc(2027, 12, 31), asOf: Utc(2027, 6, 30), frequency: AccrualFrequency.Yearly);
        var f = AddEmployee(106, Utc(2027, 8, 1));
        _today = Utc(2027, 11, 20);

        var result = await CreateSut().RunAccrualAsync(Request(Utc(2027, 11, 20)));

        var entry = EntriesFor(f).Single();
        var inputs = Inputs(entry);
        Assert.Multiple(() =>
        {
            Assert.That(entry.Source, Is.EqualTo(LeaveLedgerSource.AccrualCatchUp));
            Assert.That(entry.EffectiveDate, Is.EqualTo(Utc(2027, 11, 20)), "max(30 Jun, min(31 Dec, today))");
            Assert.That(entry.Amount, Is.EqualTo(20m), "today's yearly behaviour (B12 review C4; B42 will prorate)");
            Assert.That(inputs.GetProperty("workedDays").GetInt32(), Is.EqualTo(30));
            Assert.That(inputs.GetProperty("prorated").GetBoolean(), Is.False);
            Assert.That(result.AlreadyAccrued, Is.True);
            Assert.That(result.EmployeesCaughtUp, Is.EqualTo(1));
        });
    }

    // ---------- Round 2: review C1 and the tester's reactivated-twice case ----------

    [Test]
    public async Task C1_ANegativeRate_NeverChangesTheBalanceWithoutAnEntry()
    {
        // Saving such a rule is refused now (LeavePolicyRuleService); an older stored one accrues nothing.
        AddRule(rate: -1m);
        var employee = AddEmployee(101, Utc(2023, 1, 1));
        var balance = AddBalance(employee.Id, accrued: 5m);

        await CreateSut().RunAccrualAsync(Request(Nov30));

        Assert.Multiple(() =>
        {
            Assert.That(balance.AccruedAmount, Is.EqualTo(5m), "unchanged");
            Assert.That(_ledger.Entries, Is.Empty);
            Assert.That(balance.BalanceAsOfUtc, Is.EqualTo(Nov30), "touched as for a zero accrual");
        });
    }

    [Test]
    public async Task ReactivatedTwice_OnlyPeriodsEndingOnOrAfterTheLatestReturn_AreCaughtUp()
    {
        AddRule();
        AddResetRun(Utc(2026, 7, 1));
        AddLedgerRun(Utc(2026, 9, 1), Utc(2026, 9, 30), asOf: Utc(2026, 9, 30));
        AddLedgerRun(Utc(2026, 10, 1), Utc(2026, 10, 31), asOf: Utc(2026, 10, 31));
        var november = AddLedgerRun(Nov1, Nov30, asOf: Nov30);
        var d = AddEmployee(105, Utc(2022, 3, 1));
        AddStatusChange(d, 1, EmploymentStatus.Active, EmploymentStatus.Inactive, Utc(2026, 8, 20));
        AddStatusChange(d, 2, EmploymentStatus.Inactive, EmploymentStatus.Active, Utc(2026, 9, 10));
        AddStatusChange(d, 3, EmploymentStatus.Active, EmploymentStatus.Inactive, Utc(2026, 10, 5));
        AddStatusChange(d, 4, EmploymentStatus.Inactive, EmploymentStatus.Active, Utc(2026, 11, 15));
        _today = Dec31;
        var sut = CreateSut();

        var first = await sut.RunAccrualAsync(Request(Dec31));
        var second = await sut.RunAccrualAsync(Request(Dec31));

        var catchUps = EntriesFor(d).Where(x => x.Source == LeaveLedgerSource.AccrualCatchUp).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(catchUps, Has.Count.EqualTo(1), "only the latest return counts (conservative)");
            Assert.That(catchUps[0].LeaveAccrualRunId, Is.EqualTo(november.Id));
            Assert.That(Inputs(catchUps[0]).GetProperty("returnedOn").GetString(), Is.EqualTo("2026-11-15"));
            Assert.That(first.EmployeesCaughtUp, Is.EqualTo(1));
            Assert.That(second.EmployeesCaughtUp, Is.EqualTo(0), "never caught up twice");
        });
    }

    // ---------- L-U16: the accrual's exception mapping ----------

    [Test]
    public void L_U16_TwoCatchUpsAtOnce_RunIndexViolation_IsBalanceConflict()
    {
        AddRule();
        AddEmployee(101, Utc(2023, 1, 1));
        _balanceRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateException(
                "An error occurred while saving the entity changes.",
                new InvalidOperationException(
                    "Cannot insert duplicate key row in object 'org.LeaveLedgerEntries' with unique index 'UX_LeaveLedgerEntries_Run'.")));

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().RunAccrualAsync(Request(Nov30)));

        Assert.That(ex!.Message, Is.EqualTo(LeaveAccrualMessages.BalanceConflict));
        Assert.That(LeaveAccrualMessages.IsConflict(ex.Message), Is.True);
    }

    [Test]
    public void L_U16_ATriggerError_IsNotTurnedInto409()
    {
        AddRule();
        AddEmployee(101, Utc(2023, 1, 1));
        var original = new DbUpdateException(
            "An error occurred while saving the entity changes.",
            new InvalidOperationException("Leave ledger entries cannot be changed or deleted. Add a new entry instead."));
        _balanceRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(original);

        var ex = Assert.ThrowsAsync<DbUpdateException>(() => CreateSut().RunAccrualAsync(Request(Nov30)));

        Assert.That(ex, Is.SameAs(original));
    }

    // ---------- Helpers ----------

    private static DateTime Utc(int year, int month, int day) => new(year, month, day, 0, 0, 0, DateTimeKind.Utc);

    private static RunLeaveAccrualRequestModel Request(DateTime asOf) => new()
    {
        OrganizationId = OrganizationId,
        AsOfUtc = asOf,
    };

    private IEnumerable<LeaveLedgerEntry> EntriesFor(Employee employee)
        => _ledger.Entries.Where(x => x.EmployeeId == employee.Id && x.EntryType == LeaveLedgerEntryType.Accrual);

    private LeaveBalance BalanceOf(Employee employee)
        => _balances.Concat(_addedBalances).Single(x => x.EmployeeId == employee.Id && x.LeaveTypeId == LeaveTypeId);

    private static JsonElement Inputs(LeaveLedgerEntry entry)
    {
        using var document = JsonDocument.Parse(entry.InputsJson!);
        return document.RootElement.Clone();
    }

    private void AddRule(AccrualFrequency frequency = AccrualFrequency.Monthly, decimal rate = Rate)
    {
        _rules.Add(new LeavePolicyRule
        {
            Id = RuleId,
            OrganizationId = OrganizationId,
            LeaveTypeId = LeaveTypeId,
            LeaveType = new LeaveType { Id = LeaveTypeId, OrganizationId = OrganizationId, Name = "Annual" },
            AccrualRatePerPeriod = rate,
            AccrualFrequency = frequency,
            EnableProration = true,
            IsActive = true,
            EffectiveFromDateUtc = Utc(2026, 1, 1),
        });
    }

    private Employee AddEmployee(int id, DateTime dateJoined)
    {
        var employee = new Employee
        {
            Id = id,
            OrganizationId = OrganizationId,
            FirstName = "E",
            LastName = id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            DateJoined = dateJoined,
            IsActive = true,
            IsArchived = false,
        };
        _employees.Add(employee);
        return employee;
    }

    private LeaveBalance AddBalance(int employeeId, decimal accrued)
    {
        var balance = new LeaveBalance
        {
            Id = _balances.Count + 1,
            OrganizationId = OrganizationId,
            EmployeeId = employeeId,
            LeaveTypeId = LeaveTypeId,
            AccruedAmount = accrued,
            BalanceAsOfUtc = Utc(2026, 10, 31),
        };
        _balances.Add(balance);
        return balance;
    }

    private LeaveAccrualRun AddLedgerRun(
        DateTime start,
        DateTime end,
        DateTime asOf,
        bool recordsLedgerEntries = true,
        int ruleId = RuleId,
        AccrualFrequency frequency = AccrualFrequency.Monthly)
    {
        var run = new LeaveAccrualRun
        {
            Id = _runs.Count + 1,
            OrganizationId = OrganizationId,
            LeaveTypeId = LeaveTypeId,
            RunKind = LeaveAccrualRunKind.Accrual,
            AccrualFrequency = frequency,
            LeavePolicyRuleId = ruleId,
            PeriodStartDate = start,
            PeriodEndDate = end,
            AsOfDate = asOf,
            CompletedAtUtc = asOf.AddHours(1),
            RecordsLedgerEntries = recordsLedgerEntries,
        };
        _runs.Add(run);
        return run;
    }

    private void AddResetRun(DateTime start)
    {
        _runs.Add(new LeaveAccrualRun
        {
            Id = _runs.Count + 1,
            OrganizationId = OrganizationId,
            LeaveTypeId = null,
            RunKind = LeaveAccrualRunKind.YearReset,
            PeriodStartDate = start,
            PeriodEndDate = start.AddYears(1).AddDays(-1),
            AsOfDate = start,
            CompletedAtUtc = start,
            RecordsLedgerEntries = true,
        });
    }

    private void AddStatusChange(Employee employee, long id, EmploymentStatus previous, EmploymentStatus next, DateTime effective)
        => _history.Add(new EmployeeEmploymentStatusHistory
        {
            Id = id,
            EmployeeId = employee.Id,
            PreviousStatus = previous,
            NewStatus = next,
            EffectiveDateUtc = effective,
        });

    private void AddAccrualEntry(Employee employee, DateTime start, DateTime end)
    {
        _ledger.Entries.Add(new LeaveLedgerEntry
        {
            Id = _ledger.Entries.Count + 1,
            OrganizationId = OrganizationId,
            EmployeeId = employee.Id,
            LeaveTypeId = LeaveTypeId,
            EntryType = LeaveLedgerEntryType.Accrual,
            Amount = Rate,
            EffectiveDate = end,
            PeriodStartDate = start,
            PeriodEndDate = end,
            Source = LeaveLedgerSource.AccrualRun,
            LeaveAccrualRunId = 1,
        });
    }
}
