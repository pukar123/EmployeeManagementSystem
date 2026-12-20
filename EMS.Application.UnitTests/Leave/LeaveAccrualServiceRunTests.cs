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
/// B12: accrual runs and leave-year resets are recorded once per period (cases U1 to U15 in the B12 requirements).
/// The run repository's list stands in for the table: records the service adds are visible to its next query, as
/// they would be after the save. Balances come from one query (never the per-employee lookup).
/// </summary>
public class LeaveAccrualServiceRunTests
{
    private const int OrganizationId = 1;
    private const int AnnualLeaveTypeId = 10;
    private const int SickLeaveTypeId = 11;
    private const int CurrentUserId = 42;

    private static readonly DateTime Nov20 = Utc(2026, 11, 20);

    private List<Employee> _employees = null!;
    private List<LeavePolicyRule> _rules = null!;
    private List<LeaveBalance> _balances = null!;
    private List<LeaveBalance> _addedBalances = null!;
    private List<LeaveAccrualRun> _runs = null!;
    private List<LeaveAccrualRun> _addedRuns = null!;
    private int _balanceQueries;
    private Mock<ILeavePolicyRuleRepository> _policyRepository = null!;
    private Mock<ILeaveBalanceRepository> _balanceRepository = null!;
    private Mock<IBaseRepository<Employee>> _employeeRepository = null!;
    private Mock<IBaseRepository<LeaveAccrualRun>> _runRepository = null!;
    private Mock<IIdentityContext> _identityContext = null!;
    private FakeLeaveLedgerRepository _ledger = null!;
    private Mock<IBaseRepository<EmployeeEmploymentStatusHistory>> _statusHistoryRepository = null!;

    [SetUp]
    public void SetUp()
    {
        _employees = [];
        _rules = [];
        _balances = [];
        _addedBalances = [];
        _runs = [];
        _addedRuns = [];
        _balanceQueries = 0;

        _employeeRepository = new Mock<IBaseRepository<Employee>>();
        _employeeRepository.Setup(x => x.GetQueryable()).Returns(() => _employees.BuildMock());

        _policyRepository = new Mock<ILeavePolicyRuleRepository>();
        _policyRepository.Setup(x => x.GetQueryable()).Returns(() => _rules.BuildMock());

        _balanceRepository = new Mock<ILeaveBalanceRepository>();
        _balanceRepository.Setup(x => x.GetQueryable()).Returns(() =>
        {
            _balanceQueries++;
            return _balances.BuildMock();
        });
        _balanceRepository.Setup(x => x.AddAsync(It.IsAny<LeaveBalance>(), It.IsAny<CancellationToken>()))
            .Callback<LeaveBalance, CancellationToken>((balance, _) => _addedBalances.Add(balance))
            .Returns(Task.CompletedTask);
        _balanceRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() =>
            {
                _balances.AddRange(_addedBalances);
                _addedBalances.Clear();
                _runs.AddRange(_addedRuns);
                _addedRuns.Clear();
            })
            .Returns(Task.CompletedTask);

        _runRepository = new Mock<IBaseRepository<LeaveAccrualRun>>();
        _runRepository.Setup(x => x.GetQueryable()).Returns(() => _runs.BuildMock());
        _runRepository.Setup(x => x.AddAsync(It.IsAny<LeaveAccrualRun>(), It.IsAny<CancellationToken>()))
            .Callback<LeaveAccrualRun, CancellationToken>((run, _) => _addedRuns.Add(run))
            .Returns(Task.CompletedTask);

        _identityContext = new Mock<IIdentityContext>();
        _identityContext.Setup(x => x.GetCurrent()).Returns(new UserIdentitySnapshot { UserId = CurrentUserId });

        // B17: the ledger and the status history (no returns) the catch-up reads.
        _ledger = new FakeLeaveLedgerRepository();
        _statusHistoryRepository = new Mock<IBaseRepository<EmployeeEmploymentStatusHistory>>();
        _statusHistoryRepository.Setup(x => x.GetQueryable())
            .Returns(() => new List<EmployeeEmploymentStatusHistory>().BuildMock());
    }

    private LeaveAccrualService CreateSut() => new(
        _policyRepository.Object,
        _balanceRepository.Object,
        _employeeRepository.Object,
        _runRepository.Object,
        _ledger,
        _statusHistoryRepository.Object,
        _identityContext.Object,
        TimeProvider.System);

    // ---------- Accrual ----------

    [Test]
    public async Task U1_FirstMonthlyRun_AccruesOnce_AndRecordsTheRun()
    {
        var withBalance = AddEmployee(101);
        var withoutBalance = AddEmployee(102);
        AddRule(1, AnnualLeaveTypeId, AccrualFrequency.Monthly, rate: 2m);
        var existing = AddBalance(withBalance.Id, AnnualLeaveTypeId, accrued: 5m);

        var result = await CreateSut().RunAccrualAsync(AccrualRequest(Nov20));

        var created = _balances.Single(x => x.EmployeeId == withoutBalance.Id);
        var run = _runs.Single();
        Assert.Multiple(() =>
        {
            Assert.That(existing.AccruedAmount, Is.EqualTo(7m), "existing balance");
            Assert.That(created.AccruedAmount, Is.EqualTo(2m), "created balance");
            Assert.That(created.OrganizationId, Is.EqualTo(OrganizationId));
            Assert.That(result.AlreadyAccrued, Is.False);
            Assert.That(result.EmployeesProcessed, Is.EqualTo(2));
            Assert.That(result.BalancesCreated, Is.EqualTo(1));
            Assert.That(result.BalancesUpdated, Is.EqualTo(2));
            Assert.That(result.Message, Is.EqualTo(LeaveAccrualMessages.AccrualCompleted));

            Assert.That(run.OrganizationId, Is.EqualTo(OrganizationId));
            Assert.That(run.LeaveTypeId, Is.EqualTo(AnnualLeaveTypeId));
            Assert.That(run.RunKind, Is.EqualTo(LeaveAccrualRunKind.Accrual));
            Assert.That(run.AccrualFrequency, Is.EqualTo(AccrualFrequency.Monthly));
            Assert.That(run.LeavePolicyRuleId, Is.EqualTo(1));
            Assert.That(run.PeriodStartDate, Is.EqualTo(Utc(2026, 11, 1)));
            Assert.That(run.PeriodEndDate, Is.EqualTo(Utc(2026, 11, 30)));
            Assert.That(run.AsOfDate, Is.EqualTo(Nov20));
            Assert.That(run.EmployeesProcessed, Is.EqualTo(2));
            Assert.That(run.BalancesCreated, Is.EqualTo(1));
            Assert.That(run.BalancesUpdated, Is.EqualTo(2));
            Assert.That(run.CompletedByUserId, Is.EqualTo(CurrentUserId));
            Assert.That(run.CompletedAtUtc, Is.Not.EqualTo(default(DateTime)));

            var type = result.LeaveTypes.Single();
            Assert.That(type.LeaveTypeName, Is.EqualTo("Annual"));
            Assert.That(type.AlreadyAccrued, Is.False);
            Assert.That(type.PeriodStartUtc, Is.EqualTo(Utc(2026, 11, 1)));
            Assert.That(type.PeriodEndUtc, Is.EqualTo(Utc(2026, 11, 30)));
        });
        _balanceRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _balanceRepository.Verify(x => x.Update(existing), Times.Once);
        _balanceRepository.Verify(x => x.Update(created), Times.Never, "A new balance must stay an insert.");
    }

    [Test]
    public async Task U2_RepeatRun_ChangesNothing_AndSaysAlreadyAccrued()
    {
        var employee = AddEmployee(101);
        AddRule(1, AnnualLeaveTypeId, AccrualFrequency.Monthly, rate: 2m);
        var balance = AddBalance(employee.Id, AnnualLeaveTypeId, accrued: 5m);
        var earlier = AddRun(AnnualLeaveTypeId, Utc(2026, 11, 1), Utc(2026, 11, 30));

        var result = await CreateSut().RunAccrualAsync(AccrualRequest(Utc(2026, 11, 28)));

        Assert.Multiple(() =>
        {
            Assert.That(balance.AccruedAmount, Is.EqualTo(5m));
            Assert.That(result.AlreadyAccrued, Is.True);
            Assert.That(result.BalancesCreated, Is.EqualTo(0));
            Assert.That(result.BalancesUpdated, Is.EqualTo(0));
            Assert.That(result.Message, Is.EqualTo("Already accrued for 1–30 November 2026; no balances were changed."));
            Assert.That(result.LeaveTypes.Single().AlreadyAccrued, Is.True);
            Assert.That(result.LeaveTypes.Single().PreviousRunCompletedAtUtc, Is.EqualTo(earlier.CompletedAtUtc));
            Assert.That(_runs, Has.Count.EqualTo(1));
        });
        _runRepository.Verify(x => x.AddAsync(It.IsAny<LeaveAccrualRun>(), It.IsAny<CancellationToken>()), Times.Never);
        _balanceRepository.Verify(x => x.AddAsync(It.IsAny<LeaveBalance>(), It.IsAny<CancellationToken>()), Times.Never);
        _balanceRepository.Verify(x => x.Update(It.IsAny<LeaveBalance>()), Times.Never);
        _balanceRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task U3_NewPeriod_AccruesAgain_AndRecordsDecember()
    {
        var employee = AddEmployee(101);
        AddRule(1, AnnualLeaveTypeId, AccrualFrequency.Monthly, rate: 2m);
        var balance = AddBalance(employee.Id, AnnualLeaveTypeId, accrued: 5m);
        AddRun(AnnualLeaveTypeId, Utc(2026, 11, 1), Utc(2026, 11, 30));

        var result = await CreateSut().RunAccrualAsync(AccrualRequest(Utc(2026, 12, 5)));

        Assert.Multiple(() =>
        {
            Assert.That(result.AlreadyAccrued, Is.False);
            Assert.That(balance.AccruedAmount, Is.EqualTo(7m));
            Assert.That(_runs, Has.Count.EqualTo(2));
            Assert.That(_runs[1].PeriodStartDate, Is.EqualTo(Utc(2026, 12, 1)));
            Assert.That(_runs[1].PeriodEndDate, Is.EqualTo(Utc(2026, 12, 31)));
        });
    }

    [Test]
    public async Task U4_MixedLeaveTypes_AccruesOnlyTheTypeNotYetAccrued()
    {
        var employee = AddEmployee(101);
        AddRule(1, AnnualLeaveTypeId, AccrualFrequency.Monthly, rate: 2m);
        AddRule(2, SickLeaveTypeId, AccrualFrequency.Monthly, rate: 1m);
        var annual = AddBalance(employee.Id, AnnualLeaveTypeId, accrued: 5m);
        var sick = AddBalance(employee.Id, SickLeaveTypeId, accrued: 3m);
        AddRun(AnnualLeaveTypeId, Utc(2026, 11, 1), Utc(2026, 11, 30));

        var result = await CreateSut().RunAccrualAsync(AccrualRequest(Nov20));

        var annualResult = result.LeaveTypes.Single(x => x.LeaveTypeId == AnnualLeaveTypeId);
        var sickResult = result.LeaveTypes.Single(x => x.LeaveTypeId == SickLeaveTypeId);
        Assert.Multiple(() =>
        {
            Assert.That(annual.AccruedAmount, Is.EqualTo(5m), "annual unchanged");
            Assert.That(sick.AccruedAmount, Is.EqualTo(4m), "sick accrued");
            Assert.That(result.AlreadyAccrued, Is.False);
            Assert.That(annualResult.AlreadyAccrued, Is.True);
            Assert.That(sickResult.AlreadyAccrued, Is.False);
            Assert.That(sickResult.BalancesUpdated, Is.EqualTo(1));
            Assert.That(result.BalancesUpdated, Is.EqualTo(1));
            Assert.That(result.Message, Is.EqualTo(LeaveAccrualMessages.PartlyAccrued("1–30 November 2026")));
            Assert.That(_runs.Count(x => x.LeaveTypeId == SickLeaveTypeId), Is.EqualTo(1));
            Assert.That(_runs.Count(x => x.LeaveTypeId == AnnualLeaveTypeId), Is.EqualTo(1), "no second annual record");
        });
        _balanceRepository.Verify(x => x.Update(annual), Times.Never);
    }

    private static IEnumerable<TestCaseData> PeriodCases()
    {
        yield return new TestCaseData(AccrualFrequency.Monthly, Utc(2027, 1, 31), Utc(2027, 1, 1), Utc(2027, 1, 31))
            .SetName("U5 Monthly 31 January");
        yield return new TestCaseData(AccrualFrequency.Monthly, Utc(2028, 2, 29), Utc(2028, 2, 1), Utc(2028, 2, 29))
            .SetName("U5 Monthly 29 February leap year");
        yield return new TestCaseData(AccrualFrequency.PayCycle, Utc(2026, 11, 20), Utc(2026, 11, 1), Utc(2026, 11, 30))
            .SetName("U5 PayCycle is the calendar month");
        yield return new TestCaseData(AccrualFrequency.Yearly, Utc(2027, 3, 15), Utc(2027, 1, 1), Utc(2027, 12, 31))
            .SetName("U5 Yearly is the calendar year");
    }

    [TestCaseSource(nameof(PeriodCases))]
    public async Task U5_PeriodFollowsTheFrequency(AccrualFrequency frequency, DateTime asOf, DateTime expectedStart, DateTime expectedEnd)
    {
        var period = LeaveAccrualPeriod.ForAccrual(frequency, asOf);
        Assert.That(period, Is.EqualTo(new LeaveAccrualPeriod(expectedStart, expectedEnd)));

        AddEmployee(101);
        AddRule(1, AnnualLeaveTypeId, frequency, rate: 1m);

        await CreateSut().RunAccrualAsync(AccrualRequest(asOf));

        Assert.Multiple(() =>
        {
            Assert.That(_runs.Single().PeriodStartDate, Is.EqualTo(expectedStart));
            Assert.That(_runs.Single().PeriodEndDate, Is.EqualTo(expectedEnd));
            Assert.That(_runs.Single().AccrualFrequency, Is.EqualTo(frequency));
        });
    }

    [Test]
    public async Task U5_YearlyRule_SecondRunInTheSameYear_IsAlreadyAccrued()
    {
        var employee = AddEmployee(101);
        AddRule(1, AnnualLeaveTypeId, AccrualFrequency.Yearly, rate: 20m, proration: false);
        var balance = AddBalance(employee.Id, AnnualLeaveTypeId, accrued: 0m);
        var sut = CreateSut();

        await sut.RunAccrualAsync(AccrualRequest(Utc(2027, 2, 1)));
        var second = await sut.RunAccrualAsync(AccrualRequest(Utc(2027, 9, 1)));

        Assert.Multiple(() =>
        {
            Assert.That(balance.AccruedAmount, Is.EqualTo(20m));
            Assert.That(second.AlreadyAccrued, Is.True);
            Assert.That(second.Message, Is.EqualTo("Already accrued for 1 January–31 December 2027; no balances were changed."));
        });
    }

    [Test]
    public async Task U6_OverlapWithARecordedYearlyPeriod_IsAlreadyAccrued()
    {
        var employee = AddEmployee(101);
        AddRule(1, AnnualLeaveTypeId, AccrualFrequency.Monthly, rate: 2m);
        var balance = AddBalance(employee.Id, AnnualLeaveTypeId, accrued: 20m);
        AddRun(AnnualLeaveTypeId, Utc(2027, 1, 1), Utc(2027, 12, 31), AccrualFrequency.Yearly);

        var result = await CreateSut().RunAccrualAsync(AccrualRequest(Utc(2027, 3, 15)));

        var type = result.LeaveTypes.Single();
        Assert.Multiple(() =>
        {
            Assert.That(result.AlreadyAccrued, Is.True);
            Assert.That(balance.AccruedAmount, Is.EqualTo(20m));
            Assert.That(type.PeriodStartUtc, Is.EqualTo(Utc(2027, 1, 1)), "names the recorded period");
            Assert.That(type.PeriodEndUtc, Is.EqualTo(Utc(2027, 12, 31)));
        });
        _balanceRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [TestCase(true, TestName = "U7 two rules: latest effective-from used (listed first)")]
    [TestCase(false, TestName = "U7 two rules: latest effective-from used (listed last)")]
    public async Task U7_TwoRulesForOneLeaveType_UsesTheLatestOnce(bool latestFirst)
    {
        var employee = AddEmployee(101);
        var older = Rule(1, AnnualLeaveTypeId, AccrualFrequency.Monthly, 1m, Utc(2025, 1, 1));
        var latest = Rule(2, AnnualLeaveTypeId, AccrualFrequency.Monthly, 3m, Utc(2026, 1, 1));
        _rules.AddRange(latestFirst ? new[] { latest, older } : new[] { older, latest });
        var balance = AddBalance(employee.Id, AnnualLeaveTypeId, accrued: 0m);

        var result = await CreateSut().RunAccrualAsync(AccrualRequest(Nov20));

        Assert.Multiple(() =>
        {
            Assert.That(balance.AccruedAmount, Is.EqualTo(3m), "only the latest rule, once");
            Assert.That(_runs.Single().LeavePolicyRuleId, Is.EqualTo(2));
            Assert.That(result.LeaveTypes, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task U7_SameEffectiveFrom_UsesTheHighestId()
    {
        var employee = AddEmployee(101);
        _rules.Add(Rule(5, AnnualLeaveTypeId, AccrualFrequency.Monthly, 4m, Utc(2026, 1, 1)));
        _rules.Add(Rule(3, AnnualLeaveTypeId, AccrualFrequency.Monthly, 1m, Utc(2026, 1, 1)));
        var balance = AddBalance(employee.Id, AnnualLeaveTypeId, accrued: 0m);

        await CreateSut().RunAccrualAsync(AccrualRequest(Nov20));

        Assert.That(balance.AccruedAmount, Is.EqualTo(4m));
        Assert.That(_runs.Single().LeavePolicyRuleId, Is.EqualTo(5));
    }

    [Test]
    public async Task U8_BalancesAreLoadedWithOneQuery()
    {
        for (var id = 101; id <= 105; id++)
            AddBalance(AddEmployee(id).Id, AnnualLeaveTypeId, accrued: 0m);
        AddRule(1, AnnualLeaveTypeId, AccrualFrequency.Monthly, rate: 1m);
        AddRule(2, SickLeaveTypeId, AccrualFrequency.Monthly, rate: 1m);

        await CreateSut().RunAccrualAsync(AccrualRequest(Nov20));

        Assert.That(_balanceQueries, Is.EqualTo(1), "one balance query for every employee and leave type");
        _balanceRepository.Verify(
            x => x.GetByEmployeeAndTypeAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public void U8_NoActiveRules_IsStill400()
    {
        AddEmployee(101);

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().RunAccrualAsync(AccrualRequest(Nov20)));

        Assert.That(ex!.Message, Is.EqualTo("No active leave policy rules found for accrual run."));
    }

    [Test]
    public void U9_AccrualSave_ConcurrencyClash_IsBalanceConflict()
    {
        AddBalance(AddEmployee(101).Id, AnnualLeaveTypeId, accrued: 0m);
        AddRule(1, AnnualLeaveTypeId, AccrualFrequency.Monthly, rate: 1m);
        _balanceRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateConcurrencyException("Row version mismatch."));

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().RunAccrualAsync(AccrualRequest(Nov20)));

        Assert.That(ex!.Message, Is.EqualTo(LeaveAccrualMessages.BalanceConflict));
        Assert.That(LeaveAccrualMessages.IsConflict(ex.Message), Is.True);
    }

    [TestCase("Cannot insert duplicate key row in object 'org.LeaveAccrualRuns' with unique index 'UX_LeaveAccrualRuns_Accrual_Period'.",
        LeaveAccrualMessages.AccrualRunCollision, TestName = "U10 accrual run index violation is AccrualRunCollision")]
    [TestCase("Cannot insert duplicate key row in object 'org.LeaveBalances' with unique index 'IX_LeaveBalances_EmployeeId_LeaveTypeId'.",
        LeaveAccrualMessages.BalanceConflict, TestName = "U10 balance index violation is BalanceConflict")]
    public void U10_AccrualSave_UniqueViolation_IsMappedByIndexName(string innerMessage, string expected)
    {
        AddEmployee(101);
        AddRule(1, AnnualLeaveTypeId, AccrualFrequency.Monthly, rate: 1m);
        _balanceRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateException("An error occurred while saving the entity changes.", new InvalidOperationException(innerMessage)));

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().RunAccrualAsync(AccrualRequest(Nov20)));

        Assert.That(ex!.Message, Is.EqualTo(expected));
    }

    [TestCase("The INSERT statement conflicted with the FOREIGN KEY constraint \"FK_LeaveAccrualRuns_LeaveTypes_LeaveTypeId\".",
        TestName = "U10 foreign key failure is not a 409")]
    [TestCase("The INSERT statement conflicted with the CHECK constraint \"CK_LeaveAccrualRuns_PeriodOrder\".",
        TestName = "U10 check constraint failure is not a 409")]
    [TestCase("String or binary data would be truncated.", TestName = "U10 truncation is not a 409")]
    public void U10_AccrualSave_UnknownDbUpdateException_IsNotTurnedInto409(string innerMessage)
    {
        // Review C3: only known clashes become the retryable 409; anything else propagates (500 in the API).
        AddEmployee(101);
        AddRule(1, AnnualLeaveTypeId, AccrualFrequency.Monthly, rate: 1m);
        var original = new DbUpdateException("An error occurred while saving the entity changes.", new InvalidOperationException(innerMessage));
        _balanceRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(original);

        var ex = Assert.ThrowsAsync<DbUpdateException>(() => CreateSut().RunAccrualAsync(AccrualRequest(Nov20)));

        Assert.That(ex, Is.SameAs(original));
    }

    [Test]
    public void U15_YearResetSave_UnknownDbUpdateException_IsNotTurnedInto409()
    {
        AddBalance(101, AnnualLeaveTypeId, accrued: 20m);
        var original = new DbUpdateException(
            "An error occurred while saving the entity changes.",
            new InvalidOperationException("Arithmetic overflow error converting numeric to data type numeric."));
        _balanceRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(original);

        var ex = Assert.ThrowsAsync<DbUpdateException>(() =>
            CreateSut().RunLeaveYearResetAsync(ResetRequest(Utc(2027, 7, 1))));

        Assert.That(ex, Is.SameAs(original));
    }

    // ---------- Year reset ----------

    [Test]
    public async Task U11_YearReset_FirstRun_ResetsAndRecordsTheRunInTheSameSave()
    {
        AddRule(1, AnnualLeaveTypeId, AccrualFrequency.Monthly, rate: 1m, limit: 10m);
        var balance = AddBalance(101, AnnualLeaveTypeId, accrued: 20m, used: 5m);

        var result = await CreateSut().RunLeaveYearResetAsync(ResetRequest(Utc(2027, 7, 1)));

        var run = _runs.Single();
        Assert.Multiple(() =>
        {
            Assert.That(balance.CarryForwardAmount, Is.EqualTo(10m), "B11 carry, capped");
            Assert.That(balance.AccruedAmount, Is.EqualTo(0m));
            Assert.That(balance.UsedAmount, Is.EqualTo(0m));
            Assert.That(result.BalancesReset, Is.EqualTo(1));
            Assert.That(result.AlreadyReset, Is.False);
            Assert.That(run.RunKind, Is.EqualTo(LeaveAccrualRunKind.YearReset));
            Assert.That(run.LeaveTypeId, Is.Null);
            Assert.That(run.AccrualFrequency, Is.Null);
            Assert.That(run.LeavePolicyRuleId, Is.Null);
            Assert.That(run.PeriodStartDate, Is.EqualTo(Utc(2027, 7, 1)));
            Assert.That(run.PeriodEndDate, Is.EqualTo(Utc(2028, 6, 30)));
            Assert.That(run.AsOfDate, Is.EqualTo(Utc(2027, 7, 1)));
            Assert.That(run.BalancesUpdated, Is.EqualTo(1));
            Assert.That(run.BalancesCreated, Is.EqualTo(0));
            Assert.That(run.CompletedByUserId, Is.EqualTo(CurrentUserId));
        });
        _balanceRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task U12_YearReset_Repeat_ChangesNothing()
    {
        var balance = AddBalance(101, AnnualLeaveTypeId, accrued: 20m, used: 5m);
        var earlier = AddResetRun(Utc(2027, 7, 1));

        var result = await CreateSut().RunLeaveYearResetAsync(ResetRequest(Utc(2027, 7, 1)));

        Assert.Multiple(() =>
        {
            Assert.That(result.AlreadyReset, Is.True);
            Assert.That(result.BalancesReset, Is.EqualTo(0));
            Assert.That(result.PreviousRunCompletedAtUtc, Is.EqualTo(earlier.CompletedAtUtc));
            Assert.That(result.Message, Is.EqualTo("The leave year starting 1 July 2027 has already been reset; no balances were changed."));
            Assert.That(balance.AccruedAmount, Is.EqualTo(20m));
            Assert.That(balance.UsedAmount, Is.EqualTo(5m));
            Assert.That(_balanceQueries, Is.EqualTo(0), "balances are not even read");
        });
        _balanceRepository.Verify(x => x.Update(It.IsAny<LeaveBalance>()), Times.Never);
        _balanceRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _runRepository.Verify(x => x.AddAsync(It.IsAny<LeaveAccrualRun>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task U13_YearReset_RepeatAfterNewYearActivity_KeepsTheActivity()
    {
        AddRule(1, AnnualLeaveTypeId, AccrualFrequency.Monthly, rate: 2m, limit: 10m);
        var balance = AddBalance(101, AnnualLeaveTypeId, accrued: 20m, used: 5m);
        var sut = CreateSut();

        await sut.RunLeaveYearResetAsync(ResetRequest(Utc(2027, 7, 1)));
        // New-year activity: an accrual and an approval after the reset.
        balance.AccruedAmount = 2m;
        balance.UsedAmount = 1m;

        var second = await sut.RunLeaveYearResetAsync(ResetRequest(Utc(2027, 7, 1)));

        Assert.Multiple(() =>
        {
            Assert.That(second.AlreadyReset, Is.True);
            Assert.That(balance.CarryForwardAmount, Is.EqualTo(10m));
            Assert.That(balance.AccruedAmount, Is.EqualTo(2m), "new-year accrual kept");
            Assert.That(balance.UsedAmount, Is.EqualTo(1m), "new-year approval kept");
        });
    }

    [Test]
    public void U14_G1_OlderResetAfterANewerOne_Is400()
    {
        var balance = AddBalance(101, AnnualLeaveTypeId, accrued: 20m, used: 5m);
        AddResetRun(Utc(2027, 7, 1));

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() =>
            CreateSut().RunLeaveYearResetAsync(ResetRequest(Utc(2026, 7, 1))));

        Assert.That(ex!.Message, Is.EqualTo("A later leave year (starting 1 Jul 2027) has already been reset for this organisation."));
        Assert.That(LeaveAccrualMessages.IsConflict(ex.Message), Is.False, "400, not 409");
        Assert.That(balance.AccruedAmount, Is.EqualTo(20m));
        _balanceRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public void U14_G2_AccrualBeforeTheLatestResetStart_Is400()
    {
        var balance = AddBalance(AddEmployee(101).Id, AnnualLeaveTypeId, accrued: 3m);
        AddRule(1, AnnualLeaveTypeId, AccrualFrequency.Monthly, rate: 1m);
        AddResetRun(Utc(2027, 7, 1));

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() =>
            CreateSut().RunAccrualAsync(AccrualRequest(Utc(2027, 6, 15))));

        Assert.That(ex!.Message, Is.EqualTo(
            "Accrual as of 15 Jun 2027 is in a leave year that has already been reset (new year started 1 Jul 2027)."));
        Assert.That(balance.AccruedAmount, Is.EqualTo(3m));
        _balanceRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task U14_G2_AccrualOnOrAfterTheLatestResetStart_IsAllowed()
    {
        AddBalance(AddEmployee(101).Id, AnnualLeaveTypeId, accrued: 0m);
        AddRule(1, AnnualLeaveTypeId, AccrualFrequency.Monthly, rate: 1m);
        AddResetRun(Utc(2027, 7, 1));

        var result = await CreateSut().RunAccrualAsync(AccrualRequest(Utc(2027, 7, 1)));

        Assert.That(result.AlreadyAccrued, Is.False);
    }

    [Test]
    public void U15_YearResetSave_ConcurrencyClash_IsBalanceConflict()
    {
        AddBalance(101, AnnualLeaveTypeId, accrued: 20m);
        _balanceRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateConcurrencyException("Row version mismatch."));

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() =>
            CreateSut().RunLeaveYearResetAsync(ResetRequest(Utc(2027, 7, 1))));

        Assert.That(ex!.Message, Is.EqualTo(LeaveAccrualMessages.BalanceConflict));
    }

    [Test]
    public void U15_YearResetSave_RunIndexViolation_IsYearResetRunCollision()
    {
        AddBalance(101, AnnualLeaveTypeId, accrued: 20m);
        _balanceRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateException(
                "An error occurred while saving the entity changes.",
                new InvalidOperationException(
                    "Cannot insert duplicate key row in object 'org.LeaveAccrualRuns' with unique index 'UX_LeaveAccrualRuns_YearReset_Period'.")));

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() =>
            CreateSut().RunLeaveYearResetAsync(ResetRequest(Utc(2027, 7, 1))));

        Assert.That(ex!.Message, Is.EqualTo(LeaveAccrualMessages.YearResetRunCollision));
        Assert.That(LeaveAccrualMessages.IsConflict(ex.Message), Is.True);
    }

    [Test]
    public void Describe_FormatsPeriodsForMessages()
    {
        Assert.Multiple(() =>
        {
            Assert.That(new LeaveAccrualPeriod(Utc(2026, 11, 1), Utc(2026, 11, 30)).Describe(), Is.EqualTo("1–30 November 2026"));
            Assert.That(new LeaveAccrualPeriod(Utc(2027, 1, 1), Utc(2027, 12, 31)).Describe(), Is.EqualTo("1 January–31 December 2027"));
            Assert.That(LeaveAccrualPeriod.ForYearReset(Utc(2027, 7, 1)).Describe(), Is.EqualTo("1 July 2027–30 June 2028"));
        });
    }

    // ---------- Helpers ----------

    private static DateTime Utc(int year, int month, int day) => new(year, month, day, 0, 0, 0, DateTimeKind.Utc);

    private static RunLeaveAccrualRequestModel AccrualRequest(DateTime asOf) => new()
    {
        OrganizationId = OrganizationId,
        AsOfUtc = asOf,
    };

    private static RunLeaveYearResetRequestModel ResetRequest(DateTime start) => new()
    {
        OrganizationId = OrganizationId,
        LeaveYearStartDateUtc = start,
    };

    private Employee AddEmployee(int id)
    {
        var employee = new Employee
        {
            Id = id,
            OrganizationId = OrganizationId,
            FirstName = "E",
            LastName = id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            DateJoined = Utc(2020, 1, 1),
            IsActive = true,
            IsArchived = false,
        };
        _employees.Add(employee);
        return employee;
    }

    private void AddRule(
        int id,
        int leaveTypeId,
        AccrualFrequency frequency,
        decimal rate,
        bool proration = true,
        decimal? limit = null)
    {
        var rule = Rule(id, leaveTypeId, frequency, rate, Utc(2026, 1, 1));
        rule.EnableProration = proration;
        rule.MaximumCarryForward = limit;
        _rules.Add(rule);
    }

    private static LeavePolicyRule Rule(int id, int leaveTypeId, AccrualFrequency frequency, decimal rate, DateTime effectiveFrom) => new()
    {
        Id = id,
        OrganizationId = OrganizationId,
        LeaveTypeId = leaveTypeId,
        LeaveType = new LeaveType
        {
            Id = leaveTypeId,
            OrganizationId = OrganizationId,
            Name = leaveTypeId == AnnualLeaveTypeId ? "Annual" : "Sick",
        },
        AccrualRatePerPeriod = rate,
        AccrualFrequency = frequency,
        EnableProration = true,
        IsActive = true,
        EffectiveFromDateUtc = effectiveFrom,
    };

    private LeaveBalance AddBalance(int employeeId, int leaveTypeId, decimal accrued, decimal used = 0m)
    {
        var balance = new LeaveBalance
        {
            Id = _balances.Count + 1,
            OrganizationId = OrganizationId,
            EmployeeId = employeeId,
            LeaveTypeId = leaveTypeId,
            AccruedAmount = accrued,
            UsedAmount = used,
            BalanceAsOfUtc = Utc(2026, 10, 31),
        };
        _balances.Add(balance);
        return balance;
    }

    private LeaveAccrualRun AddRun(
        int leaveTypeId,
        DateTime start,
        DateTime end,
        AccrualFrequency frequency = AccrualFrequency.Monthly)
    {
        var run = new LeaveAccrualRun
        {
            Id = _runs.Count + 1,
            OrganizationId = OrganizationId,
            LeaveTypeId = leaveTypeId,
            RunKind = LeaveAccrualRunKind.Accrual,
            AccrualFrequency = frequency,
            PeriodStartDate = start,
            PeriodEndDate = end,
            AsOfDate = start,
            CompletedAtUtc = new DateTime(2026, 11, 2, 3, 4, 5, DateTimeKind.Utc),
        };
        _runs.Add(run);
        return run;
    }

    private LeaveAccrualRun AddResetRun(DateTime start)
    {
        var run = new LeaveAccrualRun
        {
            Id = _runs.Count + 1,
            OrganizationId = OrganizationId,
            LeaveTypeId = null,
            RunKind = LeaveAccrualRunKind.YearReset,
            PeriodStartDate = start,
            PeriodEndDate = start.AddYears(1).AddDays(-1),
            AsOfDate = start,
            CompletedAtUtc = new DateTime(2027, 7, 1, 1, 0, 0, DateTimeKind.Utc),
        };
        _runs.Add(run);
        return run;
    }
}
