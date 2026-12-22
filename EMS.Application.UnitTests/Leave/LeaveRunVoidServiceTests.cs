using System.Text.Json;
using EMS.Application.DTOs.Leave;
using EMS.Application.Services.Authorization;
using EMS.Application.Services.EmployeePortal;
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
/// B19 V1 to V7: <see cref="LeaveRunVoidService"/> with in-memory repositories. Worked example 5 (a wrong October
/// accrual run for three employees) and worked example 6 (a wrong 2027 year reset). The caller is a full admin linked
/// to Priya Shah.
/// </summary>
public class LeaveRunVoidServiceTests
{
    private const int OrganizationId = 1;
    private const int AnnualLeave = 3;
    private const int UserId = 42;
    private const int AdminEmployeeId = 100;
    private const string VoidReason = "October run used 29.2 instead of 2.92 hours.";

    private List<Employee> _employees = null!;
    private List<LeaveType> _leaveTypes = null!;
    private List<LeaveBalance> _balances = null!;
    private List<LeaveAccrualRun> _runs = null!;
    private FakeLeaveLedgerRepository _ledger = null!;
    private Mock<ILeaveBalanceRepository> _balanceRepository = null!;
    private Mock<ILeaveAdminAccessService> _access = null!;
    private List<LeaveBalance> _updated = null!;
    private int _saves;
    private long _nextEntryId;
    private DateTime _now;

    [SetUp]
    public void SetUp()
    {
        _employees = [new Employee { Id = AdminEmployeeId, OrganizationId = OrganizationId, FirstName = "Priya", LastName = "Shah", EmployeeNumber = "EMP-100" }];
        _leaveTypes = [new LeaveType { Id = AnnualLeave, OrganizationId = OrganizationId, Name = "Annual leave", Unit = LeaveUnit.Hours }];
        _balances = [];
        _runs = [];
        _updated = [];
        _saves = 0;
        _nextEntryId = 1;
        _now = Utc(2026, 12, 22, 9);
        _ledger = new FakeLeaveLedgerRepository();

        _balanceRepository = new Mock<ILeaveBalanceRepository>();
        _balanceRepository.Setup(x => x.GetQueryable()).Returns(() => _balances.BuildMock());
        _balanceRepository.Setup(x => x.Update(It.IsAny<LeaveBalance>())).Callback<LeaveBalance>(b => _updated.Add(b));
        _balanceRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => _saves++)
            .Returns(Task.CompletedTask);

        _access = new Mock<ILeaveAdminAccessService>();
        _access.Setup(x => x.IsAdminAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _access.Setup(x => x.IsLeaveAdminAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
    }

    private LeaveRunVoidService CreateSut()
    {
        var runs = new Mock<IBaseRepository<LeaveAccrualRun>>();
        runs.Setup(x => x.GetQueryable()).Returns(() => _runs.BuildMock());
        var employees = new Mock<IBaseRepository<Employee>>();
        employees.Setup(x => x.GetQueryable()).Returns(() => _employees.BuildMock());
        var leaveTypes = new Mock<ILeaveTypeRepository>();
        leaveTypes.Setup(x => x.GetQueryable()).Returns(() => _leaveTypes.BuildMock());
        var linked = new Mock<ILinkedEmployeeService>();
        linked.Setup(x => x.TryGetLinkedEmployeeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(_employees[0]);
        var identity = new Mock<IIdentityContext>();
        identity.Setup(x => x.GetCurrent()).Returns(new UserIdentitySnapshot { UserId = UserId });

        return new LeaveRunVoidService(
            _access.Object,
            linked.Object,
            runs.Object,
            _balanceRepository.Object,
            _ledger,
            employees.Object,
            leaveTypes.Object,
            identity.Object,
            new FixedTimeProvider(_now));
    }

    // ---------- V1: accrual void (worked example 5) ----------

    [Test]
    public async Task V1_Preview_ReportsWhatTheVoidWouldDo_AndWritesNothing()
    {
        var run = Example5();

        var preview = await CreateSut().PreviewVoidAsync(run.Id);

        Assert.Multiple(() =>
        {
            Assert.That(preview.Title, Is.EqualTo("Accrual — Annual leave, 1–31 October 2026"));
            Assert.That(preview.CanVoid, Is.True);
            Assert.That(preview.BlockedReason, Is.Null);
            Assert.That(preview.EntriesToReverse, Is.EqualTo(3));
            Assert.That(preview.BalancesAffected, Is.EqualTo(3));
            Assert.That(preview.EmployeesAffected, Is.EqualTo(3));
            Assert.That(preview.BalancesGoingNegative, Is.EqualTo(1));
            Assert.That(preview.SummaryText, Is.EqualTo("Takes back 87.60 hours of Annual leave from 3 employees."));
            Assert.That(preview.NegativeExamples, Has.Count.EqualTo(1));
            Assert.That(preview.NegativeExamples[0].EmployeeName, Is.EqualTo("Eve Two"));
            Assert.That(preview.NegativeExamples[0].EmployeeNumber, Is.EqualTo("EMP-2"));
            Assert.That(preview.NegativeExamples[0].LeaveTypeName, Is.EqualTo("Annual leave"));
            Assert.That(preview.NegativeExamples[0].BalanceAfterText, Is.EqualTo("-27.00 hours"));
            Assert.That(_saves, Is.EqualTo(0), "the preview writes nothing");
            Assert.That(_ledger.Entries, Has.Count.EqualTo(8), "3 openings, 3 accruals and 2 taken; nothing added");
            Assert.That(run.VoidedAtUtc, Is.Null);
        });
    }

    [Test]
    public async Task V1_V4_Void_NeedsTheFlagForANegativeResult_ThenReversesEveryEntry_InOneSave()
    {
        var run = Example5();
        var sut = CreateSut();

        var refused = Assert.ThrowsAsync<BusinessRuleException>(() => sut.VoidAsync(run.Id, Void(VoidReason)));
        Assert.Multiple(() =>
        {
            Assert.That(refused!.Message, Is.EqualTo("Voiding this run would leave 1 balance below zero. Confirm to go ahead."));
            Assert.That(_saves, Is.EqualTo(0));
            Assert.That(run.VoidedAtUtc, Is.Null);
        });

        var originals = _ledger.Entries.Where(x => x.LeaveAccrualRunId == run.Id).ToList();
        var result = await sut.VoidAsync(run.Id, Void("  " + VoidReason + " ", allowNegative: true));

        var reversals = _ledger.Entries.Where(x => x.EntryType == LeaveLedgerEntryType.Reversal).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(reversals, Has.Count.EqualTo(3));
            Assert.That(reversals.All(x => x.Source == LeaveLedgerSource.RunVoid), Is.True);
            Assert.That(reversals.All(x => x.Reason == VoidReason), Is.True, "trimmed void reason");
            Assert.That(reversals.All(x => x.LeaveAccrualRunId is null), Is.True);
            foreach (var original in originals)
            {
                var reversal = reversals.Single(x => x.ReversesEntryId == original.Id);
                Assert.That(reversal.Amount, Is.EqualTo(-original.Amount), "exact negative");
                Assert.That(reversal.EffectiveDate, Is.EqualTo(original.EffectiveDate), "dated like its accrual");
                Assert.That(reversal.LeaveBalanceId, Is.EqualTo(original.LeaveBalanceId), "same balance");
                var inputs = JsonDocument.Parse(reversal.InputsJson!).RootElement;
                Assert.That(inputs.GetProperty("runKind").GetString(), Is.EqualTo("Accrual"));
                Assert.That(inputs.GetProperty("periodStart").GetString(), Is.EqualTo("2026-10-01"));
                Assert.That(inputs.GetProperty("periodEnd").GetString(), Is.EqualTo("2026-10-31"));
                Assert.That(inputs.GetProperty("recordedByEmployeeId").GetInt32(), Is.EqualTo(AdminEmployeeId));
            }

            Assert.That(_balances.Select(LeaveBalanceMath.Available), Is.EqualTo(new[] { 16.80m, -27.00m, 10.00m }));
            Assert.That(_balances.All(x => x.AccruedAmount == 0m), Is.True);
            Assert.That(_updated, Is.EquivalentTo(_balances), "every balance marked updated");
            Assert.That(run.VoidedAtUtc, Is.EqualTo(_now));
            Assert.That(run.VoidedByUserId, Is.EqualTo(UserId));
            Assert.That(run.VoidReason, Is.EqualTo(VoidReason));
            Assert.That(_saves, Is.EqualTo(1), "one save");
            Assert.That(result.Message, Is.EqualTo("Run voided. You can now run accrual for 1–31 October 2026 again."));
            Assert.That(result.EntriesReversed, Is.EqualTo(3));
            Assert.That(result.BalancesUpdated, Is.EqualTo(3));
            AssertLedgerMatchesEveryBalance();
        });
    }

    [Test]
    public async Task V1_CatchUpEntriesOfTheRun_AreReversedToo()
    {
        var run = AddAccrualRun(5, Utc(2026, 10, 1), Utc(2026, 10, 31));
        var balance = AddBalance(1, "Ann", "One", opening: 0m, accrued: 2.92m + 1.13m);
        AddEntry(balance, LeaveLedgerEntryType.Accrual, 2.92m, Utc(2026, 10, 31), run.Id, LeaveLedgerSource.AccrualRun);
        AddEntry(balance, LeaveLedgerEntryType.Accrual, 1.13m, Utc(2026, 11, 20), run.Id, LeaveLedgerSource.AccrualCatchUp, recordedAt: Utc(2026, 11, 20));

        var result = await CreateSut().VoidAsync(run.Id, Void(VoidReason));

        Assert.Multiple(() =>
        {
            Assert.That(result.EntriesReversed, Is.EqualTo(2));
            Assert.That(_ledger.Entries.Count(x => x.EntryType == LeaveLedgerEntryType.Reversal), Is.EqualTo(2));
            Assert.That(balance.AccruedAmount, Is.EqualTo(0m));
            AssertLedgerMatchesEveryBalance();
        });
    }

    // ---------- V2: accrual void blocked by a later reset ----------

    [Test]
    public async Task V2_AnAccrualInALeaveYearClosedByALaterLiveReset_IsBlocked_UntilThatResetIsVoided()
    {
        var run = Example5();
        var reset = AddResetRun(9, Utc(2027, 1, 1), completedAt: Utc(2027, 1, 2, 10));

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().VoidAsync(run.Id, Void(VoidReason, allowNegative: true)));
        Assert.Multiple(() =>
        {
            Assert.That(ex!.Message, Is.EqualTo("The leave year with this accrual has been closed by the year reset of 1 January 2027. Void that year reset first."));
            Assert.That(_saves, Is.EqualTo(0));
        });

        reset.VoidedAtUtc = Utc(2027, 1, 2, 11);
        reset.VoidReason = "Reset used the wrong cap.";
        await CreateSut().VoidAsync(run.Id, Void(VoidReason, allowNegative: true));
        Assert.That(run.VoidedAtUtc, Is.Not.Null);
    }

    // ---------- V3: what cannot be voided ----------

    [Test]
    public void V3_ARunRecordedBeforeTheLedger_AnAlreadyVoidedRun_AShortReason_AndAMissingRun_AreRefused()
    {
        var preLedger = AddAccrualRun(5, Utc(2026, 9, 1), Utc(2026, 9, 30), recordsLedger: false);
        var voided = AddAccrualRun(6, Utc(2026, 10, 1), Utc(2026, 10, 31));
        voided.VoidedAtUtc = Utc(2026, 12, 20, 8);
        voided.VoidReason = "Wrong rate in the October run.";
        var live = AddAccrualRun(7, Utc(2026, 11, 1), Utc(2026, 11, 30));

        var sut = CreateSut();
        var before = Assert.ThrowsAsync<BusinessRuleException>(() => sut.VoidAsync(preLedger.Id, Void(VoidReason)));
        var again = Assert.ThrowsAsync<BusinessRuleException>(() => sut.VoidAsync(voided.Id, Void(VoidReason)));
        var shortReason = Assert.ThrowsAsync<BusinessRuleException>(() => sut.VoidAsync(live.Id, Void("too short")));
        var missing = Assert.ThrowsAsync<BusinessRuleException>(() => sut.VoidAsync(999, Void(VoidReason)));

        Assert.Multiple(() =>
        {
            Assert.That(before!.Message, Is.EqualTo(LeaveAdjustmentMessages.RunBeforeLedger));
            Assert.That(again!.Message, Is.EqualTo("This run was already voided on 20 December 2026."));
            Assert.That(shortReason!.Message, Is.EqualTo(LeaveAdjustmentMessages.ReasonTooShort));
            Assert.That(missing!.Message, Is.EqualTo(LeaveAdjustmentMessages.RunNotFound));
            Assert.That(_saves, Is.EqualTo(0));
        });
    }

    // ---------- V4: names, never ids ----------

    [Test]
    public void V4_ThePreviewAndListShapes_CarryNoIdsButTheRunIdForWiring()
    {
        static IEnumerable<string> IdProperties(Type type)
            => type.GetProperties().Select(x => x.Name).Where(x => x.EndsWith("Id", StringComparison.Ordinal));

        Assert.Multiple(() =>
        {
            Assert.That(IdProperties(typeof(LeaveRunVoidPreviewResponseModel)), Is.Empty);
            Assert.That(IdProperties(typeof(LeaveRunVoidNegativeExampleResponseModel)), Is.Empty);
            Assert.That(IdProperties(typeof(LeaveRunVoidResultResponseModel)), Is.Empty);
            Assert.That(IdProperties(typeof(LeaveRunListItemResponseModel)), Is.EqualTo(new[] { "RunId" }));
        });
    }

    // ---------- V5: year reset void (worked example 6) ----------

    [Test]
    public async Task V5_ResetVoid_ReversesAllThreeEntriesForEveryBalance_AndRestoresTheYearEndAmount()
    {
        var reset = Example6(out var e1, out var e2, out var e3, out var untouched);
        var sut = CreateSut();

        var preview = await sut.PreviewVoidAsync(reset.Id);
        Assert.Multiple(() =>
        {
            Assert.That(preview.Title, Is.EqualTo("Year reset — leave year starting 1 January 2027"));
            Assert.That(preview.CanVoid, Is.True);
            Assert.That(preview.EntriesToReverse, Is.EqualTo(7));
            Assert.That(preview.BalancesAffected, Is.EqualTo(3));
            Assert.That(preview.BalancesGoingNegative, Is.EqualTo(1), "E2 goes back to -4.00");
            Assert.That(preview.SummaryText, Is.EqualTo("Undoes the year reset for 3 balances of 3 employees: each goes back to its amount at the end of the leave year ending 31 December 2026."));
        });

        var refused = Assert.ThrowsAsync<BusinessRuleException>(() => sut.VoidAsync(reset.Id, Void("Carry-forward cap was set to 40 instead of 76 hours.")));
        Assert.That(refused!.Message, Does.Contain("would leave 1 balance below zero"));

        var result = await sut.VoidAsync(reset.Id, Void("Carry-forward cap was set to 40 instead of 76 hours.", allowNegative: true));

        Assert.Multiple(() =>
        {
            Assert.That(Fields(e1), Is.EqualTo((50m, 0m, 0m, 0m, 0m)), "E1: Opening 50, Carry 0");
            Assert.That(LeaveBalanceMath.Available(e1), Is.EqualTo(50m));
            Assert.That(Fields(e2), Is.EqualTo((-4m, 0m, 0m, 0m, 0m)));
            Assert.That(Fields(e3), Is.EqualTo((90m, 0m, 0m, 0m, 0m)));
            Assert.That(new[] { e1, e2, e3 }.All(x => x.BalanceAsOfUtc == Utc(2026, 12, 31)), Is.True, "A6");
            Assert.That(new[] { e1, e2, e3 }.All(x => !LeaveLedgerWriter.LooksDoubledFromOldReset(x)), Is.True);
            Assert.That(Fields(untouched), Is.EqualTo((0m, 0m, 0m, 0m, 0m)));
            Assert.That(_updated, Does.Contain(untouched), "review C1: every other balance of the organisation is in the save too, values unchanged");
            Assert.That(_ledger.Entries.Count(x => x.EntryType == LeaveLedgerEntryType.Reversal), Is.EqualTo(7));
            Assert.That(result.Message, Is.EqualTo("Year reset voided. You can now run the year reset for the leave year starting 1 January 2027 again."));
            Assert.That(reset.VoidedAtUtc, Is.EqualTo(_now));
            Assert.That(_saves, Is.EqualTo(1));

            var forfeitReasons = _ledger.Entries
                .Where(x => x.EntryType == LeaveLedgerEntryType.Reversal && JsonDocument.Parse(x.InputsJson!).RootElement.GetProperty("reversedEntryType").GetString() == "Forfeit")
                .Select(x => JsonDocument.Parse(x.InputsJson!).RootElement.GetProperty("forfeitReason").GetString())
                .OrderBy(x => x)
                .ToList();
            Assert.That(forfeitReasons, Is.EqualTo(new[] { "AboveCap", "AboveCap", "DeficitWrittenOff" }));
            Assert.That(
                _ledger.Entries.Where(x => x.EntryType == LeaveLedgerEntryType.Reversal)
                    .All(x => JsonDocument.Parse(x.InputsJson!).RootElement.GetProperty("leaveYearStart").GetString() == "2027-01-01"),
                Is.True);
            AssertLedgerMatchesEveryBalance();
        });
    }

    // ---------- Round 2: worked examples 5 and 6 to the end (the re-run) ----------

    [Test]
    public async Task Example5_VoidThenReRunAt2_92_Gives19_72_Minus24_08_And12_92()
    {
        var run = Example5();
        await CreateSut().VoidAsync(run.Id, Void(VoidReason, allowNegative: true));

        await AccrualService(cap: null).RunAccrualAsync(new RunLeaveAccrualRequestModel { OrganizationId = OrganizationId, AsOfUtc = Utc(2026, 10, 31) });

        Assert.Multiple(() =>
        {
            Assert.That(_balances.Select(LeaveBalanceMath.Available), Is.EqualTo(new[] { 19.72m, -24.08m, 12.92m }));
            Assert.That(_runs.Count(x => x.VoidedAtUtc is null && x.RunKind == LeaveAccrualRunKind.Accrual), Is.EqualTo(1), "one new live run");
            AssertLedgerMatchesEveryBalance();
        });
    }

    [Test]
    public async Task Example6_VoidThenResetAgainWithCap76_Gives50_0_And76()
    {
        var reset = Example6(out var e1, out var e2, out var e3, out _);
        await CreateSut().VoidAsync(reset.Id, Void(VoidReason, allowNegative: true));

        var result = await AccrualService(cap: 76m).RunLeaveYearResetAsync(new RunLeaveYearResetRequestModel
        {
            OrganizationId = OrganizationId,
            LeaveYearStartDateUtc = Utc(2027, 1, 1),
        });

        Assert.Multiple(() =>
        {
            Assert.That(result.AlreadyReset, Is.False);
            Assert.That(new[] { e1, e2, e3 }.Select(LeaveBalanceMath.Available), Is.EqualTo(new[] { 50m, 0m, 76m }));
            AssertLedgerMatchesEveryBalance();
        });
    }

    private LeaveAccrualService AccrualService(decimal? cap)
    {
        var rules = new List<LeavePolicyRule>
        {
            new()
            {
                Id = 9,
                OrganizationId = OrganizationId,
                LeaveTypeId = AnnualLeave,
                LeaveType = _leaveTypes[0],
                AccrualRatePerPeriod = 2.92m,
                AccrualFrequency = AccrualFrequency.Monthly,
                EnableProration = false,
                MaximumCarryForward = cap,
                IsActive = true,
                EffectiveFromDateUtc = Utc(2026, 1, 1),
            },
        };
        var policies = new Mock<ILeavePolicyRuleRepository>();
        policies.Setup(x => x.GetQueryable()).Returns(() => rules.BuildMock());
        var runs = new Mock<IBaseRepository<LeaveAccrualRun>>();
        runs.Setup(x => x.GetQueryable()).Returns(() => _runs.BuildMock());
        runs.Setup(x => x.AddAsync(It.IsAny<LeaveAccrualRun>(), It.IsAny<CancellationToken>()))
            .Callback<LeaveAccrualRun, CancellationToken>((r, _) =>
            {
                r.Id = 500 + _runs.Count;
                _runs.Add(r);
            })
            .Returns(Task.CompletedTask);
        var employees = new Mock<IBaseRepository<Employee>>();
        employees.Setup(x => x.GetQueryable()).Returns(() => _employees.Where(x => x.Id != AdminEmployeeId).ToList().BuildMock());
        var history = new Mock<IBaseRepository<EmployeeEmploymentStatusHistory>>();
        history.Setup(x => x.GetQueryable()).Returns(() => new List<EmployeeEmploymentStatusHistory>().BuildMock());
        return new LeaveAccrualService(
            policies.Object,
            _balanceRepository.Object,
            employees.Object,
            runs.Object,
            _ledger,
            history.Object,
            Mock.Of<IIdentityContext>(x => x.GetCurrent() == new UserIdentitySnapshot { UserId = UserId }),
            new FixedTimeProvider(_now));
    }

    // ---------- V6: reset void blocked by anything later ----------

    [Test]
    public void V6_AResetFollowedByALaterRun_IsBlocked_NamingTheRuns()
    {
        var reset = Example6(out _, out _, out _, out _);
        AddAccrualRun(12, Utc(2027, 1, 1), Utc(2027, 1, 31), completedAt: Utc(2027, 1, 2, 11));

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().VoidAsync(reset.Id, Void(VoidReason, allowNegative: true)));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Message, Is.EqualTo("Void the later runs first: Accrual — Annual leave, 1–31 January 2027."));
            Assert.That(_saves, Is.EqualTo(0));
        });
    }

    [TestCase(LeaveLedgerEntryType.Taken, -1)]
    [TestCase(LeaveLedgerEntryType.Refund, 1)]
    [TestCase(LeaveLedgerEntryType.Accrual, 1)]
    [TestCase(LeaveLedgerEntryType.ManualOpening, 1)]
    [TestCase(LeaveLedgerEntryType.Adjustment, -1)]
    [TestCase(LeaveLedgerEntryType.Reversal, -1)]
    public void V6_AResetFollowedByAnyLaterEntry_IsBlocked(LeaveLedgerEntryType type, int amount)
    {
        var reset = Example6(out var e1, out _, out _, out _);
        AddEntry(e1, type, amount, Utc(2027, 1, 3), runId: null, LeaveLedgerSource.Approval, recordedAt: Utc(2027, 1, 3, 9));

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().VoidAsync(reset.Id, Void(VoidReason, allowNegative: true)));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Message, Is.EqualTo(LeaveAdjustmentMessages.LeaveChangedSinceReset));
            Assert.That(reset.VoidedAtUtc, Is.Null);
        });
    }

    [Test]
    public async Task V6_AVoidedLaterRun_DoesNotBlock()
    {
        var reset = Example6(out _, out _, out _, out _);
        var later = AddAccrualRun(12, Utc(2027, 1, 1), Utc(2027, 1, 31), completedAt: Utc(2027, 1, 2, 11));
        later.VoidedAtUtc = Utc(2027, 1, 2, 12);
        later.VoidReason = "January run used the wrong rate.";

        await CreateSut().VoidAsync(reset.Id, Void(VoidReason, allowNegative: true));

        Assert.That(reset.VoidedAtUtc, Is.Not.Null);
    }

    // ---------- V7: access ----------

    [Test]
    public void V7_NotAnAdmin_IsDenied_IncludingALeaveAdmin()
    {
        var run = Example5();
        _access.Setup(x => x.IsAdminAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var list = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().ListRunsAsync(OrganizationId, includeVoided: true));
        var preview = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().PreviewVoidAsync(run.Id));
        var voided = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().VoidAsync(999, Void(VoidReason)));

        Assert.Multiple(() =>
        {
            Assert.That(list!.Message, Is.EqualTo(LeaveAccessMessages.Denied));
            Assert.That(preview!.Message, Is.EqualTo(LeaveAccessMessages.Denied));
            Assert.That(voided!.Message, Is.EqualTo(LeaveAccessMessages.Denied), "403 before 404");
            Assert.That(run.VoidedAtUtc, Is.Null);
        });
    }

    // ---------- The runs list ----------

    [Test]
    public async Task List_ShowsStatuses_Counts_AndWhetherEachCanBeVoided()
    {
        var october = Example5();
        var preLedger = AddAccrualRun(4, Utc(2026, 9, 1), Utc(2026, 9, 30), recordsLedger: false, completedAt: Utc(2026, 9, 30, 9));
        var voided = AddAccrualRun(6, Utc(2026, 11, 1), Utc(2026, 11, 30), completedAt: Utc(2026, 11, 30, 9));
        voided.VoidedAtUtc = Utc(2026, 12, 1, 9);
        voided.VoidReason = "November run used the wrong rate.";

        var all = await CreateSut().ListRunsAsync(OrganizationId, includeVoided: true);
        var liveOnly = await CreateSut().ListRunsAsync(OrganizationId, includeVoided: false);

        Assert.Multiple(() =>
        {
            Assert.That(all.Select(x => x.RunId), Is.EqualTo(new[] { voided.Id, october.Id, preLedger.Id }), "newest first");
            Assert.That(all.Select(x => x.Status), Is.EqualTo(new[] { "Voided", "Live", "BeforeLedger" }));
            Assert.That(all[0].VoidedAtText, Is.EqualTo("1 December 2026"));
            Assert.That(all[0].VoidReason, Is.EqualTo("November run used the wrong rate."));
            Assert.That(all[0].CanVoid, Is.False);
            Assert.That(all[1].Kind, Is.EqualTo("Accrual"));
            Assert.That(all[1].Title, Is.EqualTo("Accrual — Annual leave, 1–31 October 2026"));
            Assert.That(all[1].EntriesCount, Is.EqualTo(3));
            Assert.That(all[1].BalancesAffected, Is.EqualTo(3));
            Assert.That(all[1].CanVoid, Is.True);
            Assert.That(all[1].CannotVoidReason, Is.Null);
            Assert.That(all[2].CanVoid, Is.False);
            Assert.That(all[2].CannotVoidReason, Is.EqualTo(LeaveAdjustmentMessages.RunBeforeLedger));
            Assert.That(liveOnly.Select(x => x.RunId), Is.EqualTo(new[] { october.Id, preLedger.Id }));
        });
    }

    [Test]
    public void Void_AClashWhileSaving_IsTheVoidConflict()
    {
        var run = Example5();
        _balanceRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateConcurrencyException("Row version mismatch."));

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().VoidAsync(run.Id, Void(VoidReason, allowNegative: true)));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Message, Is.EqualTo(LeaveAdjustmentMessages.VoidConflict));
            Assert.That(LeaveAdjustmentMessages.IsConflict(ex.Message), Is.True);
        });
    }

    // ---------- helpers ----------

    private static DateTime Utc(int year, int month, int day, int hour = 0) => new(year, month, day, hour, 0, 0, DateTimeKind.Utc);

    private static VoidLeaveRunRequestModel Void(string? reason, bool allowNegative = false)
        => new() { Reason = reason, AllowNegativeBalance = allowNegative };

    private static (decimal Opening, decimal Accrued, decimal Used, decimal Adjusted, decimal Carry) Fields(LeaveBalance b)
        => (b.OpeningBalance, b.AccruedAmount, b.UsedAmount, b.AdjustedAmount, b.CarryForwardAmount);

    /// <summary>
    /// Worked example 5: the October run added 29.20 hours to three balances; leave was taken since. Each balance has a
    /// backfill opening that explains what it held before the run, so the ledger agrees with it.
    /// </summary>
    private LeaveAccrualRun Example5()
    {
        var run = AddAccrualRun(5, Utc(2026, 10, 1), Utc(2026, 10, 31), completedAt: Utc(2026, 10, 31, 9));
        (int Id, string First, string Last, decimal Before, decimal Taken)[] people =
        [
            (1, "Ann", "One", 46.80m, 30m),
            (2, "Eve", "Two", 5.00m, 32m),
            (3, "Sam", "Three", 10.00m, 0m),
        ];
        foreach (var person in people)
        {
            var balance = AddBalance(person.Id, person.First, person.Last, opening: person.Before, accrued: 29.20m, used: person.Taken);
            AddEntry(balance, LeaveLedgerEntryType.Opening, person.Before, Utc(2026, 1, 1), runId: null, LeaveLedgerSource.Backfill);
            AddEntry(balance, LeaveLedgerEntryType.Accrual, 29.20m, Utc(2026, 10, 31), run.Id, LeaveLedgerSource.AccrualRun);
            if (person.Taken > 0)
                AddEntry(balance, LeaveLedgerEntryType.Taken, -person.Taken, Utc(2026, 11, 10), runId: null, LeaveLedgerSource.Approval);
        }

        return run;
    }

    /// <summary>
    /// Worked example 6: the reset for the leave year starting 1 January 2027 ran on 2 January 2027 with a cap of 40.
    /// E1 had 50 (forfeit 10, carry 40), E2 had -4 (deficit written off), E3 had 90 (forfeit 50, carry 40); a fourth
    /// balance had nothing and got no entries.
    /// </summary>
    private LeaveAccrualRun Example6(out LeaveBalance e1, out LeaveBalance e2, out LeaveBalance e3, out LeaveBalance untouched)
    {
        _now = Utc(2027, 1, 2, 12);
        var reset = AddResetRun(9, Utc(2027, 1, 1), completedAt: Utc(2027, 1, 2, 10));
        var yearEnd = Utc(2026, 12, 31);
        var start = Utc(2027, 1, 1);
        var recorded = Utc(2027, 1, 2, 10);

        e1 = AddBalance(1, "Ann", "One", opening: 0m, accrued: 0m, carry: 40m);
        AddEntry(e1, LeaveLedgerEntryType.Opening, 50m, Utc(2026, 1, 1), null, LeaveLedgerSource.Backfill);
        AddEntry(e1, LeaveLedgerEntryType.Forfeit, -10m, yearEnd, reset.Id, LeaveLedgerSource.YearReset, recorded, "{\"v\":1,\"reason\":\"AboveCap\"}");
        AddEntry(e1, LeaveLedgerEntryType.YearEndClose, -40m, yearEnd, reset.Id, LeaveLedgerSource.YearReset, recorded);
        AddEntry(e1, LeaveLedgerEntryType.CarryForward, 40m, start, reset.Id, LeaveLedgerSource.YearReset, recorded);

        e2 = AddBalance(2, "Eve", "Two", opening: 0m, accrued: 0m);
        AddEntry(e2, LeaveLedgerEntryType.Opening, -4m, Utc(2026, 1, 1), null, LeaveLedgerSource.Backfill);
        AddEntry(e2, LeaveLedgerEntryType.Forfeit, 4m, yearEnd, reset.Id, LeaveLedgerSource.YearReset, recorded, "{\"v\":1,\"reason\":\"DeficitWrittenOff\"}");

        e3 = AddBalance(3, "Sam", "Three", opening: 0m, accrued: 0m, carry: 40m);
        AddEntry(e3, LeaveLedgerEntryType.Opening, 90m, Utc(2026, 1, 1), null, LeaveLedgerSource.Backfill);
        AddEntry(e3, LeaveLedgerEntryType.Forfeit, -50m, yearEnd, reset.Id, LeaveLedgerSource.YearReset, recorded, "{\"v\":1,\"reason\":\"AboveCap\"}");
        AddEntry(e3, LeaveLedgerEntryType.YearEndClose, -40m, yearEnd, reset.Id, LeaveLedgerSource.YearReset, recorded);
        AddEntry(e3, LeaveLedgerEntryType.CarryForward, 40m, start, reset.Id, LeaveLedgerSource.YearReset, recorded);

        untouched = AddBalance(4, "Zoe", "Four", opening: 0m, accrued: 0m);
        return reset;
    }

    private LeaveAccrualRun AddAccrualRun(int id, DateTime start, DateTime end, bool recordsLedger = true, DateTime? completedAt = null)
    {
        var run = new LeaveAccrualRun
        {
            Id = id,
            OrganizationId = OrganizationId,
            LeaveTypeId = AnnualLeave,
            LeaveType = _leaveTypes[0],
            RunKind = LeaveAccrualRunKind.Accrual,
            AccrualFrequency = AccrualFrequency.Monthly,
            PeriodStartDate = start,
            PeriodEndDate = end,
            AsOfDate = end,
            CompletedAtUtc = completedAt ?? end.AddHours(9),
            RecordsLedgerEntries = recordsLedger,
        };
        _runs.Add(run);
        return run;
    }

    private LeaveAccrualRun AddResetRun(int id, DateTime start, DateTime completedAt)
    {
        var run = new LeaveAccrualRun
        {
            Id = id,
            OrganizationId = OrganizationId,
            RunKind = LeaveAccrualRunKind.YearReset,
            PeriodStartDate = start,
            PeriodEndDate = start.AddYears(1).AddDays(-1),
            AsOfDate = start,
            CompletedAtUtc = completedAt,
            RecordsLedgerEntries = true,
        };
        _runs.Add(run);
        return run;
    }

    private LeaveBalance AddBalance(int id, string first, string last, decimal opening, decimal accrued, decimal used = 0m, decimal carry = 0m)
    {
        _employees.Add(new Employee { Id = id, OrganizationId = OrganizationId, FirstName = first, LastName = last, EmployeeNumber = $"EMP-{id}" });
        var balance = new LeaveBalance
        {
            Id = 70 + id,
            OrganizationId = OrganizationId,
            EmployeeId = id,
            LeaveTypeId = AnnualLeave,
            OpeningBalance = opening,
            AccruedAmount = accrued,
            UsedAmount = used,
            CarryForwardAmount = carry,
            BalanceAsOfUtc = Utc(2026, 10, 31),
        };
        _balances.Add(balance);
        return balance;
    }

    private LeaveLedgerEntry AddEntry(
        LeaveBalance balance,
        LeaveLedgerEntryType type,
        decimal amount,
        DateTime date,
        int? runId,
        LeaveLedgerSource source,
        DateTime? recordedAt = null,
        string? json = null)
    {
        var entry = new LeaveLedgerEntry
        {
            Id = _nextEntryId++,
            OrganizationId = OrganizationId,
            LeaveBalanceId = balance.Id,
            EmployeeId = balance.EmployeeId,
            LeaveTypeId = balance.LeaveTypeId,
            EntryType = type,
            Amount = amount,
            EffectiveDate = date,
            RecordedAtUtc = recordedAt ?? date.AddHours(9),
            Source = source,
            LeaveAccrualRunId = runId,
            PeriodStartDate = type == LeaveLedgerEntryType.Accrual ? new DateTime(date.Year, date.Month, 1, 0, 0, 0, DateTimeKind.Utc) : null,
            PeriodEndDate = type == LeaveLedgerEntryType.Accrual ? new DateTime(date.Year, date.Month, DateTime.DaysInMonth(date.Year, date.Month), 0, 0, 0, DateTimeKind.Utc) : null,
            InputsJson = json,
        };
        _ledger.Entries.Add(entry);
        return entry;
    }

    private void AssertLedgerMatchesEveryBalance()
    {
        foreach (var balance in _balances)
        {
            var total = _ledger.Entries
                .Where(x => x.LeaveBalanceId == balance.Id || ReferenceEquals(x.LeaveBalance, balance))
                .Sum(x => x.Amount);
            Assert.That(total, Is.EqualTo(LeaveBalanceMath.Available(balance)), $"ledger sum of balance {balance.Id}");
        }
    }
}
