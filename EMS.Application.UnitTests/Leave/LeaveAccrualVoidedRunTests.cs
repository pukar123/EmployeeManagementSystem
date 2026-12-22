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
/// B19 R1 to R3 (requirements §2.6): every accrual and year-reset query ignores voided runs, so a voided period or
/// leave year can be run again. The clock is fixed at 22 December 2026 (the catch-up reads "today").
/// </summary>
public class LeaveAccrualVoidedRunTests
{
    private const int OrganizationId = 1;
    private const int AnnualLeave = 10;

    private static readonly DateTime Today = Utc(2026, 12, 22);

    private List<Employee> _employees = null!;
    private List<LeavePolicyRule> _rules = null!;
    private List<LeaveBalance> _balances = null!;
    private List<LeaveAccrualRun> _runs = null!;
    private FakeLeaveLedgerRepository _ledger = null!;
    private Mock<IBaseRepository<LeaveAccrualRun>> _runRepository = null!;

    [SetUp]
    public void SetUp()
    {
        _employees = [];
        _rules =
        [
            new LeavePolicyRule
            {
                Id = 1,
                OrganizationId = OrganizationId,
                LeaveTypeId = AnnualLeave,
                LeaveType = new LeaveType { Id = AnnualLeave, OrganizationId = OrganizationId, Name = "Annual" },
                AccrualRatePerPeriod = 2.92m,
                AccrualFrequency = AccrualFrequency.Monthly,
                EnableProration = true,
                IsActive = true,
                EffectiveFromDateUtc = Utc(2026, 1, 1),
            },
        ];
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
        balances.Setup(x => x.AddAsync(It.IsAny<LeaveBalance>(), It.IsAny<CancellationToken>()))
            .Callback<LeaveBalance, CancellationToken>((b, _) => _balances.Add(b))
            .Returns(Task.CompletedTask);
        balances.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var employees = new Mock<IBaseRepository<Employee>>();
        employees.Setup(x => x.GetQueryable()).Returns(() => _employees.BuildMock());
        var runs = new Mock<IBaseRepository<LeaveAccrualRun>>();
        _runRepository = runs;
        runs.Setup(x => x.GetQueryable()).Returns(() => _runs.BuildMock());
        runs.Setup(x => x.AddAsync(It.IsAny<LeaveAccrualRun>(), It.IsAny<CancellationToken>()))
            .Callback<LeaveAccrualRun, CancellationToken>((run, _) =>
            {
                run.Id = _runs.Count + 100;
                _runs.Add(run);
            })
            .Returns(Task.CompletedTask);
        var history = new Mock<IBaseRepository<EmployeeEmploymentStatusHistory>>();
        history.Setup(x => x.GetQueryable()).Returns(() => new List<EmployeeEmploymentStatusHistory>().BuildMock());
        var identity = new Mock<IIdentityContext>();
        identity.Setup(x => x.GetCurrent()).Returns(new UserIdentitySnapshot { UserId = 42 });

        return new LeaveAccrualService(
            policies.Object,
            balances.Object,
            employees.Object,
            runs.Object,
            _ledger,
            history.Object,
            identity.Object,
            new FixedTimeProvider(Today.AddHours(9)));
    }

    [Test]
    public async Task R1_AVoidedRun_IsNotAlreadyAccrued_AndTheReRunAccruesEveryEmployee()
    {
        // A has worked all year; B started on 20 October, so B gets nothing as of 10 October and is caught up instead.
        var a = AddEmployee(1, Utc(2020, 1, 1));
        var b = AddEmployee(2, Utc(2026, 10, 20));
        var voided = AddVoidedOctoberRun();
        foreach (var employee in new[] { a, b })
        {
            var balance = AddBalance(employee.Id);
            AddEntry(balance, LeaveLedgerEntryType.Accrual, 29.20m, voided.Id);
            AddEntry(balance, LeaveLedgerEntryType.Reversal, -29.20m, runId: null);
        }

        var result = await CreateSut().RunAccrualAsync(new RunLeaveAccrualRequestModel { OrganizationId = OrganizationId, AsOfUtc = Utc(2026, 10, 10) });

        var newRun = _runs.Single(x => x.VoidedAtUtc is null);
        var newEntries = _ledger.Entries.Where(x => x.EntryType == LeaveLedgerEntryType.Accrual && x.LeaveAccrualRunId != voided.Id).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(result.AlreadyAccrued, Is.False, "the voided run does not count (the recorded query)");
            Assert.That(result.Message, Does.Not.Contain("Already accrued"));
            Assert.That(newRun.PeriodStartDate, Is.EqualTo(Utc(2026, 10, 1)));
            Assert.That(newEntries.Single(x => x.EmployeeId == a.Id).Source, Is.EqualTo(LeaveLedgerSource.AccrualRun));
            Assert.That(newEntries.Single(x => x.EmployeeId == a.Id).Amount, Is.EqualTo(2.92m));
            Assert.That(
                newEntries.Single(x => x.EmployeeId == b.Id).Source,
                Is.EqualTo(LeaveLedgerSource.AccrualCatchUp),
                "the voided accrual entry no longer counts as already having the period (the accrued query)");
        });
    }

    [Test]
    public async Task R2_AVoidedRun_IsNotACatchUpCandidate()
    {
        var c = AddEmployee(3, Utc(2020, 1, 1));
        AddBalance(c.Id);
        AddVoidedOctoberRun();

        await CreateSut().RunAccrualAsync(new RunLeaveAccrualRequestModel { OrganizationId = OrganizationId, AsOfUtc = Utc(2026, 11, 20) });

        Assert.Multiple(() =>
        {
            Assert.That(_ledger.Entries.Select(x => x.PeriodStartDate), Is.EqualTo(new DateTime?[] { Utc(2026, 11, 1) }), "November only, no October catch-up");
            Assert.That(_ledger.Entries.Single().Source, Is.EqualTo(LeaveLedgerSource.AccrualRun));
        });
    }

    [Test]
    public async Task R3_AVoidedReset_DoesNotTriggerG2()
    {
        AddEmployee(1, Utc(2020, 1, 1));
        AddReset(Utc(2027, 1, 1), voided: true);

        var result = await CreateSut().RunAccrualAsync(new RunLeaveAccrualRequestModel { OrganizationId = OrganizationId, AsOfUtc = Utc(2026, 12, 20) });

        Assert.That(result.AlreadyAccrued, Is.False);
    }

    [Test]
    public async Task R3_AVoidedReset_DoesNotTriggerG1_OrAlreadyReset()
    {
        AddReset(Utc(2028, 1, 1), voided: true);
        AddReset(Utc(2027, 1, 1), voided: true);

        var result = await CreateSut().RunLeaveYearResetAsync(new RunLeaveYearResetRequestModel
        {
            OrganizationId = OrganizationId,
            LeaveYearStartDateUtc = Utc(2027, 1, 1),
        });

        Assert.Multiple(() =>
        {
            Assert.That(result.AlreadyReset, Is.False);
            Assert.That(_runs.Count(x => x.RunKind == LeaveAccrualRunKind.YearReset && x.VoidedAtUtc is null), Is.EqualTo(1), "a new live reset");
        });
    }

    [Test]
    public void R3_ALiveReset_StillTriggersG2()
    {
        AddEmployee(1, Utc(2020, 1, 1));
        AddReset(Utc(2027, 1, 1), voided: false);

        Assert.ThrowsAsync<Pukar.Shared.BusinessRuleException>(() =>
            CreateSut().RunAccrualAsync(new RunLeaveAccrualRequestModel { OrganizationId = OrganizationId, AsOfUtc = Utc(2026, 12, 20) }));
    }

    // ---------- Round 2, review C1: saves that depend on a run touch its row version ----------

    [Test]
    public async Task C1_ACatchUpIntoARecordedRun_MarksThatRunUpdated_SoAVoidAtTheSameMomentClashes()
    {
        var c = AddEmployee(3, Utc(2020, 1, 1));
        AddBalance(c.Id);
        var october = AddVoidedOctoberRun();
        october.VoidedAtUtc = null;
        october.VoidReason = null;

        await CreateSut().RunAccrualAsync(new RunLeaveAccrualRequestModel { OrganizationId = OrganizationId, AsOfUtc = Utc(2026, 11, 20) });

        Assert.Multiple(() =>
        {
            Assert.That(_ledger.Entries.Count(x => x.LeaveAccrualRunId == october.Id), Is.EqualTo(1), "caught up into October");
            _runRepository.Verify(x => x.Update(It.Is<LeaveAccrualRun>(r => r.Id == october.Id)), Times.Once);
        });
    }

    [Test]
    public async Task C1_AnAccrualAfterAReset_MarksTheLatestResetUpdated()
    {
        AddEmployee(1, Utc(2020, 1, 1));
        AddReset(Utc(2026, 1, 1), voided: false);

        await CreateSut().RunAccrualAsync(new RunLeaveAccrualRequestModel { OrganizationId = OrganizationId, AsOfUtc = Utc(2026, 12, 20) });

        _runRepository.Verify(x => x.Update(It.Is<LeaveAccrualRun>(r => r.RunKind == LeaveAccrualRunKind.YearReset)), Times.Once);
    }

    private static DateTime Utc(int year, int month, int day) => new(year, month, day, 0, 0, 0, DateTimeKind.Utc);

    private Employee AddEmployee(int id, DateTime joined)
    {
        var employee = new Employee
        {
            Id = id,
            OrganizationId = OrganizationId,
            FirstName = "E",
            LastName = id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            DateJoined = joined,
            IsActive = true,
        };
        _employees.Add(employee);
        return employee;
    }

    private LeaveBalance AddBalance(int employeeId)
    {
        var balance = new LeaveBalance
        {
            Id = 70 + employeeId,
            OrganizationId = OrganizationId,
            EmployeeId = employeeId,
            LeaveTypeId = AnnualLeave,
            BalanceAsOfUtc = Utc(2026, 10, 31),
        };
        _balances.Add(balance);
        return balance;
    }

    private LeaveAccrualRun AddVoidedOctoberRun()
    {
        var run = new LeaveAccrualRun
        {
            Id = 5,
            OrganizationId = OrganizationId,
            LeaveTypeId = AnnualLeave,
            RunKind = LeaveAccrualRunKind.Accrual,
            AccrualFrequency = AccrualFrequency.Monthly,
            LeavePolicyRuleId = 1,
            PeriodStartDate = Utc(2026, 10, 1),
            PeriodEndDate = Utc(2026, 10, 31),
            AsOfDate = Utc(2026, 10, 10),
            CompletedAtUtc = Utc(2026, 10, 10),
            RecordsLedgerEntries = true,
            VoidedAtUtc = Utc(2026, 12, 21),
            VoidReason = "October run used 29.2 instead of 2.92 hours.",
        };
        _runs.Add(run);
        return run;
    }

    private void AddReset(DateTime start, bool voided)
        => _runs.Add(new LeaveAccrualRun
        {
            Id = _runs.Count + 1,
            OrganizationId = OrganizationId,
            RunKind = LeaveAccrualRunKind.YearReset,
            PeriodStartDate = start,
            PeriodEndDate = start.AddYears(1).AddDays(-1),
            AsOfDate = start,
            CompletedAtUtc = start,
            RecordsLedgerEntries = true,
            VoidedAtUtc = voided ? start.AddDays(1) : null,
            VoidReason = voided ? "Reset used the wrong cap." : null,
        });

    private void AddEntry(LeaveBalance balance, LeaveLedgerEntryType type, decimal amount, int? runId)
        => _ledger.Entries.Add(new LeaveLedgerEntry
        {
            Id = _ledger.Entries.Count + 1,
            OrganizationId = OrganizationId,
            LeaveBalanceId = balance.Id,
            EmployeeId = balance.EmployeeId,
            LeaveTypeId = AnnualLeave,
            EntryType = type,
            Amount = amount,
            EffectiveDate = Utc(2026, 10, 10),
            RecordedAtUtc = Utc(2026, 10, 10),
            Source = type == LeaveLedgerEntryType.Accrual ? LeaveLedgerSource.AccrualRun : LeaveLedgerSource.RunVoid,
            LeaveAccrualRunId = runId,
            PeriodStartDate = type == LeaveLedgerEntryType.Accrual ? Utc(2026, 10, 1) : null,
            PeriodEndDate = type == LeaveLedgerEntryType.Accrual ? Utc(2026, 10, 31) : null,
            ReversesEntryId = type == LeaveLedgerEntryType.Reversal ? _ledger.Entries.Count : null,
            Reason = type == LeaveLedgerEntryType.Reversal ? "October run used 29.2 instead of 2.92 hours." : null,
        });
}
