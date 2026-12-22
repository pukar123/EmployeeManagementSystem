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
/// B19 U1 to U13: <see cref="LeaveAdjustmentService"/> with in-memory repositories and a fixed clock (22 December 2026,
/// no year reset unless a test adds one). The caller is a leave admin linked to Priya Shah (P1); the target is Eli
/// Report (E1), whose Annual leave (hours) balance is 76.00 and agrees with its ledger (one backfill opening).
/// </summary>
public class LeaveAdjustmentServiceTests
{
    private const int OrganizationId = 1;
    private const int OtherOrganizationId = 2;
    private const int P1 = 101;
    private const int E1 = 102;
    private const int Archived = 103;
    private const int AnnualLeave = 3;
    private const int PersonalLeave = 4;
    private const int OtherOrgLeave = 5;
    private const int InactiveLeave = 6;
    private const int BalanceId = 70;
    private const int UserId = 42;
    private const string GoodReason = "Time in lieu for working the 28 November stocktake.";

    private static readonly DateTime Today = Utc(2026, 12, 22);

    private List<Employee> _employees = null!;
    private List<LeaveType> _leaveTypes = null!;
    private List<LeaveBalance> _balances = null!;
    private List<LeaveAccrualRun> _runs = null!;
    private FakeLeaveLedgerRepository _ledger = null!;
    private Mock<ILeaveBalanceRepository> _balanceRepository = null!;
    private Mock<ILeaveAdminAccessService> _leaveAdmin = null!;
    private Mock<ILinkedEmployeeService> _linked = null!;
    private List<LeaveBalance> _updated = null!;
    private int _saves;
    private long _nextEntryId;

    [SetUp]
    public void SetUp()
    {
        _employees =
        [
            new Employee { Id = P1, OrganizationId = OrganizationId, FirstName = "Priya", LastName = "Shah", DateJoined = Utc(2020, 1, 1) },
            new Employee { Id = E1, OrganizationId = OrganizationId, FirstName = "Eli", LastName = "Report", DateJoined = Utc(2021, 3, 1) },
            new Employee { Id = Archived, OrganizationId = OrganizationId, FirstName = "Old", LastName = "Hand", DateJoined = Utc(2019, 1, 1), IsArchived = true },
        ];
        _leaveTypes =
        [
            new LeaveType { Id = AnnualLeave, OrganizationId = OrganizationId, Name = "Annual leave", Unit = LeaveUnit.Hours },
            new LeaveType { Id = PersonalLeave, OrganizationId = OrganizationId, Name = "Personal leave", Unit = LeaveUnit.Days },
            new LeaveType { Id = OtherOrgLeave, OrganizationId = OtherOrganizationId, Name = "Other leave", Unit = LeaveUnit.Days },
            new LeaveType { Id = InactiveLeave, OrganizationId = OrganizationId, Name = "Retired leave", Unit = LeaveUnit.Hours, IsActive = false },
        ];
        _balances = [];
        _runs = [];
        _updated = [];
        _saves = 0;
        _nextEntryId = 1000;
        _ledger = new FakeLeaveLedgerRepository();

        _balanceRepository = new Mock<ILeaveBalanceRepository>();
        _balanceRepository.Setup(x => x.GetQueryable()).Returns(() => _balances.BuildMock());
        _balanceRepository.Setup(x => x.AddAsync(It.IsAny<LeaveBalance>(), It.IsAny<CancellationToken>()))
            .Callback<LeaveBalance, CancellationToken>((balance, _) => _balances.Add(balance))
            .Returns(Task.CompletedTask);
        _balanceRepository.Setup(x => x.Update(It.IsAny<LeaveBalance>()))
            .Callback<LeaveBalance>(balance => _updated.Add(balance));
        _balanceRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() =>
            {
                _saves++;
                // Ids the database would give the new entries, so a later call can reverse them.
                foreach (var entry in _ledger.Entries.Where(x => x.Id == 0))
                    entry.Id = _nextEntryId++;
            })
            .Returns(Task.CompletedTask);

        _leaveAdmin = new Mock<ILeaveAdminAccessService>();
        _leaveAdmin.Setup(x => x.IsLeaveAdminAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _linked = new Mock<ILinkedEmployeeService>();
        _linked.Setup(x => x.TryGetLinkedEmployeeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(_employees[0]);
    }

    private LeaveAdjustmentService CreateSut()
    {
        var employees = new Mock<IBaseRepository<Employee>>();
        employees.Setup(x => x.GetQueryable()).Returns(() => _employees.BuildMock());
        var leaveTypes = new Mock<ILeaveTypeRepository>();
        leaveTypes.Setup(x => x.GetQueryable()).Returns(() => _leaveTypes.BuildMock());
        var runs = new Mock<IBaseRepository<LeaveAccrualRun>>();
        runs.Setup(x => x.GetQueryable()).Returns(() => _runs.BuildMock());
        var identity = new Mock<IIdentityContext>();
        identity.Setup(x => x.GetCurrent()).Returns(new UserIdentitySnapshot { UserId = UserId });

        return new LeaveAdjustmentService(
            _leaveAdmin.Object,
            _linked.Object,
            employees.Object,
            leaveTypes.Object,
            _balanceRepository.Object,
            _ledger,
            runs.Object,
            identity.Object,
            new FixedTimeProvider(Today.AddHours(9)));
    }

    // ---------- U1: adjustment ----------

    [Test]
    public async Task U1_AdjustmentUp_WritesOneEntry_AndMovesOnlyTheAdjustedAmount()
    {
        var balance = AgreeingBalance(accrued: 80m, used: 4m);

        var result = await CreateSut().AddAdjustmentAsync(E1, AnnualLeave, Request(7.60m, Utc(2026, 12, 3), "  " + GoodReason + "\n "));

        var entry = _ledger.Entries.Single(x => x.EntryType == LeaveLedgerEntryType.Adjustment);
        var inputs = Inputs(entry);
        Assert.Multiple(() =>
        {
            Assert.That(entry.Amount, Is.EqualTo(7.60m));
            Assert.That(entry.Source, Is.EqualTo(LeaveLedgerSource.ManualAdjustment));
            Assert.That(entry.Reason, Is.EqualTo(GoodReason), "trimmed");
            Assert.That(entry.EffectiveDate, Is.EqualTo(Utc(2026, 12, 3)));
            Assert.That(entry.RecordedAtUtc, Is.EqualTo(Today.AddHours(9)));
            Assert.That(entry.RecordedByUserId, Is.EqualTo(UserId));
            Assert.That(entry.LeaveRequestId, Is.Null);
            Assert.That(entry.LeaveAccrualRunId, Is.Null);
            Assert.That(entry.ReversesEntryId, Is.Null);
            Assert.That(entry.LeaveBalance, Is.SameAs(balance));
            Assert.That(inputs.GetProperty("v").GetInt32(), Is.EqualTo(1));
            Assert.That(inputs.GetProperty("kind").GetString(), Is.EqualTo("Adjustment"));
            Assert.That(inputs.GetProperty("recordedByEmployeeId").GetInt32(), Is.EqualTo(P1));
            Assert.That(inputs.GetProperty("balanceBefore").GetDecimal(), Is.EqualTo(76m));
            Assert.That(inputs.GetProperty("balanceAfter").GetDecimal(), Is.EqualTo(83.60m));
            Assert.That(balance.AdjustedAmount, Is.EqualTo(7.60m));
            Assert.That(balance.OpeningBalance, Is.EqualTo(0m));
            Assert.That(balance.AccruedAmount, Is.EqualTo(80m));
            Assert.That(balance.UsedAmount, Is.EqualTo(4m));
            Assert.That(balance.UpdatedAtUtc, Is.EqualTo(Today.AddHours(9)));
            Assert.That(_updated, Is.EqualTo(new[] { balance }), "marked updated, so its row version is checked");
            Assert.That(_saves, Is.EqualTo(1), "one save");
            Assert.That(result.Message, Is.EqualTo("Adjustment saved. Annual leave is now 83.60 hours."));
            Assert.That(result.BalanceBeforeText, Is.EqualTo("76.00 hours"));
            Assert.That(result.BalanceAfter, Is.EqualTo(83.60m));
            AssertLedgerMatches(balance);
        });
    }

    [Test]
    public async Task U1_AdjustmentDown_TakesTheBalanceTo72()
    {
        var balance = AgreeingBalance(accrued: 80m, used: 4m);

        await CreateSut().AddAdjustmentAsync(E1, AnnualLeave, Request(-4m));

        Assert.Multiple(() =>
        {
            Assert.That(_ledger.Entries.Single(x => x.EntryType == LeaveLedgerEntryType.Adjustment).Amount, Is.EqualTo(-4m));
            Assert.That(LeaveBalanceMath.Available(balance), Is.EqualTo(72m));
            AssertLedgerMatches(balance);
        });
    }

    // ---------- U2: manual opening ----------

    [Test]
    public async Task U2_ManualOpening_OnAnExistingBalance_MovesTheOpeningBalance_AndAddsToIt()
    {
        var balance = AgreeingBalance(accrued: 80m, used: 4m);

        var result = await CreateSut().AddOpeningAsync(E1, AnnualLeave, Request(12.50m));

        var entry = _ledger.Entries.Single(x => x.EntryType == LeaveLedgerEntryType.ManualOpening);
        Assert.Multiple(() =>
        {
            Assert.That(entry.Source, Is.EqualTo(LeaveLedgerSource.ManualAdjustment));
            Assert.That(Inputs(entry).GetProperty("kind").GetString(), Is.EqualTo("ManualOpening"));
            Assert.That(balance.OpeningBalance, Is.EqualTo(12.50m), "combines by addition with the backfill opening");
            Assert.That(balance.AdjustedAmount, Is.EqualTo(0m));
            Assert.That(LeaveBalanceMath.Available(balance), Is.EqualTo(88.50m));
            Assert.That(result.Message, Is.EqualTo("Opening balance saved. Annual leave is now 88.50 hours."));
            AssertLedgerMatches(balance);
        });
    }

    [Test]
    public async Task U2_ManualOpening_WithNoBalance_CreatesIt_InTheSameSave()
    {
        _employees.Add(new Employee { Id = 110, OrganizationId = OrganizationId, FirstName = "Mia", LastName = "New", DateJoined = Utc(2026, 12, 1) });

        await CreateSut().AddOpeningAsync(110, PersonalLeave, Request(12.50m, Utc(2026, 12, 1)));

        var balance = _balances.Single(x => x.EmployeeId == 110);
        var entry = _ledger.Entries.Single();
        Assert.Multiple(() =>
        {
            Assert.That(balance.OrganizationId, Is.EqualTo(OrganizationId));
            Assert.That(balance.LeaveTypeId, Is.EqualTo(PersonalLeave));
            Assert.That(balance.OpeningBalance, Is.EqualTo(12.50m));
            Assert.That(balance.AccruedAmount + balance.UsedAmount + balance.AdjustedAmount + balance.CarryForwardAmount, Is.EqualTo(0m));
            Assert.That(balance.BalanceAsOfUtc, Is.EqualTo(Utc(2026, 12, 1)));
            Assert.That(entry.LeaveBalance, Is.SameAs(balance));
            Assert.That(entry.Amount, Is.EqualTo(12.50m));
            Assert.That(_updated, Is.Empty, "a new balance is an insert");
            Assert.That(_saves, Is.EqualTo(1));
        });
    }

    [Test]
    public void U2_ManualOpening_InactiveLeaveType_WithNoBalance_IsRefused()
    {
        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().AddOpeningAsync(E1, InactiveLeave, Request(5m)));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Message, Is.EqualTo(LeaveAdjustmentMessages.LeaveTypeInactive));
            AssertNothingSaved();
        });
    }

    [Test]
    public void U2_LeaveTypeOfAnotherOrganisation_IsNotFound()
    {
        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().AddOpeningAsync(E1, OtherOrgLeave, Request(5m)));

        Assert.That(ex!.Message, Is.EqualTo(LeaveAdjustmentMessages.LeaveTypeNotFound));
    }

    [Test]
    public async Task U2_InactiveLeaveType_WithABalance_CanStillBeAdjusted()
    {
        var balance = AgreeingBalance(accrued: 10m, used: 0m, leaveTypeId: InactiveLeave);

        await CreateSut().AddAdjustmentAsync(E1, InactiveLeave, Request(-2m));

        Assert.That(LeaveBalanceMath.Available(balance), Is.EqualTo(8m));
    }

    // ---------- U3: reason ----------

    [TestCase(null, LeaveAdjustmentMessages.ReasonRequired)]
    [TestCase("", LeaveAdjustmentMessages.ReasonRequired)]
    [TestCase("   \r\n ", LeaveAdjustmentMessages.ReasonRequired)]
    [TestCase("123456789", LeaveAdjustmentMessages.ReasonTooShort)]
    [TestCase("   123456789  \n", LeaveAdjustmentMessages.ReasonTooShort)]
    public void U3_AReasonThatIsMissingOrShort_IsRefused(string? reason, string message)
    {
        AgreeingBalance(accrued: 80m, used: 4m);

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().AddAdjustmentAsync(E1, AnnualLeave, Request(1m, reason: reason)));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Message, Is.EqualTo(message));
            AssertNothingSaved();
        });
    }

    [TestCase(10)]
    [TestCase(500)]
    public async Task U3_AReasonOf10To500Characters_IsAccepted_AndStoredTrimmed(int length)
    {
        AgreeingBalance(accrued: 80m, used: 4m);
        var reason = new string('r', length);

        await CreateSut().AddAdjustmentAsync(E1, AnnualLeave, Request(1m, reason: "  " + reason + "  "));

        Assert.That(_ledger.Entries.Single(x => x.EntryType == LeaveLedgerEntryType.Adjustment).Reason, Is.EqualTo(reason));
    }

    [Test]
    public void U3_AReasonOf501Characters_IsRefused()
    {
        AgreeingBalance(accrued: 80m, used: 4m);

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() =>
            CreateSut().AddAdjustmentAsync(E1, AnnualLeave, Request(1m, reason: new string('r', 501))));

        Assert.That(ex!.Message, Is.EqualTo(LeaveAdjustmentMessages.ReasonTooLong));
    }

    // ---------- U4: amount ----------

    [TestCase("0", LeaveAdjustmentMessages.AmountZero)]
    [TestCase("0.001", LeaveAdjustmentMessages.AmountDecimals)]
    [TestCase("1.234", LeaveAdjustmentMessages.AmountDecimals)]
    [TestCase("3000.01", "An adjustment can be at most 3,000.00 hours.")]
    [TestCase("-3000.01", "An adjustment can be at most 3,000.00 hours.")]
    public void U4_AnAmountThatBreaksARule_IsRefused_ForHours(string amount, string message)
    {
        AgreeingBalance(accrued: 80m, used: 4m);

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() =>
            CreateSut().AddAdjustmentAsync(E1, AnnualLeave, Request(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), allowNegative: true)));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Message, Is.EqualTo(message));
            AssertNothingSaved();
        });
    }

    [Test]
    public void U4_DaysLimit_Is365()
    {
        AgreeingBalance(accrued: 10m, used: 0m, leaveTypeId: PersonalLeave);

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().AddAdjustmentAsync(E1, PersonalLeave, Request(365.01m)));

        Assert.That(ex!.Message, Is.EqualTo("An adjustment can be at most 365.00 days."));
    }

    [TestCase("3000.00", AnnualLeave)]
    [TestCase("-0.01", AnnualLeave)]
    [TestCase("0.01", AnnualLeave)]
    [TestCase("365.00", PersonalLeave)]
    public async Task U4_AmountsOnTheBoundary_AreAccepted(string amount, int leaveTypeId)
    {
        AgreeingBalance(accrued: 10m, used: 0m, leaveTypeId: leaveTypeId);
        var value = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);

        await CreateSut().AddAdjustmentAsync(E1, leaveTypeId, Request(value));

        Assert.That(_ledger.Entries.Single(x => x.EntryType == LeaveLedgerEntryType.Adjustment).Amount, Is.EqualTo(value));
    }

    // ---------- U5: effective date ----------

    [Test]
    public void U5_ADateTomorrow_IsRefused()
    {
        AgreeingBalance(accrued: 80m, used: 4m);

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().AddAdjustmentAsync(E1, AnnualLeave, Request(1m, Today.AddDays(1))));

        Assert.That(ex!.Message, Is.EqualTo(LeaveAdjustmentMessages.DateInFuture));
    }

    [Test]
    public async Task U5_Today_IsAccepted()
    {
        AgreeingBalance(accrued: 80m, used: 4m);

        await CreateSut().AddAdjustmentAsync(E1, AnnualLeave, Request(1m, Today));

        Assert.That(_ledger.Entries.Single(x => x.EntryType == LeaveLedgerEntryType.Adjustment).EffectiveDate, Is.EqualTo(Today));
    }

    [Test]
    public void U5_NoReset_ADateBefore1January_IsRefused()
    {
        AgreeingBalance(accrued: 80m, used: 4m, openingDate: Utc(2025, 6, 1));

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().AddAdjustmentAsync(E1, AnnualLeave, Request(1m, Utc(2025, 12, 31))));

        Assert.That(ex!.Message, Is.EqualTo(
            "The date must be in the current leave year (from 1 January 2026). Earlier years are closed by the year reset."));
    }

    [Test]
    public void U5_WithAReset_ADateBeforeTheResetStart_IsRefused()
    {
        AgreeingBalance(accrued: 80m, used: 4m, openingDate: Utc(2025, 6, 1));
        AddReset(Utc(2026, 7, 1));

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().AddAdjustmentAsync(E1, AnnualLeave, Request(1m, Utc(2026, 6, 30))));

        Assert.That(ex!.Message, Does.Contain("must be in the current leave year (from 1 July 2026)"));
    }

    [Test]
    public async Task U5_AVoidedReset_IsIgnored()
    {
        AgreeingBalance(accrued: 80m, used: 4m, openingDate: Utc(2025, 6, 1));
        AddReset(Utc(2026, 7, 1), voided: true);

        await CreateSut().AddAdjustmentAsync(E1, AnnualLeave, Request(1m, Utc(2026, 6, 30)));

        Assert.That(_ledger.Entries.Any(x => x.EntryType == LeaveLedgerEntryType.Adjustment), Is.True);
    }

    [Test]
    public void U5_ADateBeforeTheBalancesHistoryStarts_IsRefused()
    {
        AgreeingBalance(accrued: 80m, used: 4m, openingDate: Utc(2026, 12, 10));

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().AddAdjustmentAsync(E1, AnnualLeave, Request(1m, Utc(2026, 12, 9))));

        Assert.That(ex!.Message, Is.EqualTo("The date can't be before this balance's history starts on 10 December 2026."));
    }

    [Test]
    public void U5_ADateBeforeTheEmployeeStarted_IsRefused()
    {
        _employees.Add(new Employee { Id = 110, OrganizationId = OrganizationId, FirstName = "Mia", LastName = "New", DateJoined = Utc(2026, 12, 1) });

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().AddOpeningAsync(110, AnnualLeave, Request(12.50m, Utc(2026, 11, 30))));

        Assert.That(ex!.Message, Is.EqualTo("The date can't be before the employee started on 1 December 2026."));
    }

    // ---------- U6: one manual opening per leave year ----------

    [Test]
    public async Task U6_ASecondManualOpening_IsRefused_UntilTheFirstIsReversed()
    {
        var balance = AgreeingBalance(accrued: 80m, used: 4m);
        var sut = CreateSut();
        await sut.AddOpeningAsync(E1, AnnualLeave, Request(12.50m, Utc(2026, 12, 1)));
        var first = _ledger.Entries.Single(x => x.EntryType == LeaveLedgerEntryType.ManualOpening);

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => sut.AddOpeningAsync(E1, AnnualLeave, Request(3m)));
        Assert.That(ex!.Message, Does.StartWith("This balance already has an opening balance for this leave year (added on 22 December 2026)."));

        await sut.ReverseAsync(first.Id, Reverse("Opening typed against the wrong person."));
        await sut.AddOpeningAsync(E1, AnnualLeave, Request(3m));

        Assert.Multiple(() =>
        {
            Assert.That(_ledger.Entries.Count(x => x.EntryType == LeaveLedgerEntryType.ManualOpening), Is.EqualTo(2));
            Assert.That(balance.OpeningBalance, Is.EqualTo(3m));
            AssertLedgerMatches(balance);
        });
    }

    [Test]
    public async Task U6_AManualOpeningInAnEarlierLeaveYear_DoesNotBlockANewOne()
    {
        var balance = AgreeingBalance(accrued: 80m, used: 4m, openingDate: Utc(2025, 6, 1));
        AddEntry(LeaveLedgerEntryType.ManualOpening, 5m, Utc(2026, 5, 1), reason: GoodReason);
        balance.OpeningBalance = 5m;
        AddReset(Utc(2026, 7, 1));

        await CreateSut().AddOpeningAsync(E1, AnnualLeave, Request(2m, Utc(2026, 12, 1)));

        Assert.That(balance.OpeningBalance, Is.EqualTo(7m));
    }

    // ---------- U7: negative results ----------

    [Test]
    public async Task U7_ANegativeResult_NeedsTheFlag_AndExactlyZeroDoesNot()
    {
        var balance = AgreeingBalance(accrued: 1m, used: 0m, leaveTypeId: PersonalLeave);
        var sut = CreateSut();

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => sut.AddAdjustmentAsync(E1, PersonalLeave, Request(-3m)));
        Assert.Multiple(() =>
        {
            Assert.That(ex!.Message, Is.EqualTo("This would leave the balance at -2.00 days. Confirm a negative balance to go ahead."));
            AssertNothingSaved();
        });

        await sut.AddAdjustmentAsync(E1, PersonalLeave, Request(-1m));
        Assert.That(LeaveBalanceMath.Available(balance), Is.EqualTo(0m), "exactly zero needs no confirmation");

        await sut.AddAdjustmentAsync(E1, PersonalLeave, Request(-2m, allowNegative: true));
        Assert.Multiple(() =>
        {
            Assert.That(LeaveBalanceMath.Available(balance), Is.EqualTo(-2m));
            Assert.That(Inputs(_ledger.Entries.Last()).GetProperty("allowNegativeBalance").GetBoolean(), Is.True);
            AssertLedgerMatches(balance);
        });
    }

    // ---------- U8: the balance must agree with its ledger ----------

    [Test]
    public void U8_ABalanceThatDoesNotMatchItsLedger_IsRefused()
    {
        AddBalance(accrued: 80m, used: 4m); // no entries: the backfill has not been run

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().AddAdjustmentAsync(E1, AnnualLeave, Request(1m)));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Message, Is.EqualTo(LeaveAdjustmentMessages.HistoryNotComplete));
            AssertNothingSaved();
        });
    }

    // ---------- U9: access ----------

    [Test]
    public void U9_NotALeaveAdmin_IsDenied_BeforeAnythingIsRead()
    {
        _leaveAdmin.Setup(x => x.IsLeaveAdminAsync(It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var adjust = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().AddAdjustmentAsync(999, 999, Request(1m)));
        var reverse = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().ReverseAsync(999, Reverse(GoodReason)));
        var list = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().GetAdjustmentsAsync(999, 999));

        Assert.Multiple(() =>
        {
            Assert.That(adjust!.Message, Is.EqualTo(LeaveAccessMessages.Denied));
            Assert.That(reverse!.Message, Is.EqualTo(LeaveAccessMessages.Denied), "403, not 404, for an id that does not exist");
            Assert.That(list!.Message, Is.EqualTo(LeaveAccessMessages.Denied));
            _balanceRepository.Verify(x => x.GetQueryable(), Times.Never);
        });
    }

    [Test]
    public void U9_OwnBalance_IsDenied()
    {
        AgreeingBalance(accrued: 80m, used: 4m);
        _linked.Setup(x => x.TryGetLinkedEmployeeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(_employees[1]);

        var opening = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().AddOpeningAsync(E1, AnnualLeave, Request(1m)));
        var adjust = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().AddAdjustmentAsync(E1, AnnualLeave, Request(1m)));

        Assert.Multiple(() =>
        {
            Assert.That(opening!.Message, Is.EqualTo(LeaveAccessMessages.Denied));
            Assert.That(adjust!.Message, Is.EqualTo(LeaveAccessMessages.Denied));
            AssertNothingSaved();
        });
    }

    [Test]
    public async Task U9_OwnBalance_ReversalIsDenied_AndTheListSaysSo()
    {
        var balance = AgreeingBalance(accrued: 80m, used: 4m);
        await CreateSut().AddAdjustmentAsync(E1, AnnualLeave, Request(5m));
        var adjustment = _ledger.Entries.Single(x => x.EntryType == LeaveLedgerEntryType.Adjustment);
        _linked.Setup(x => x.TryGetLinkedEmployeeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(_employees[1]);

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().ReverseAsync(adjustment.Id, Reverse(GoodReason)));
        var list = await CreateSut().GetAdjustmentsAsync(E1, AnnualLeave);

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Message, Is.EqualTo(LeaveAccessMessages.Denied));
            Assert.That(list.CanChange, Is.False);
            Assert.That(list.CannotChangeReason, Is.EqualTo(LeaveAdjustmentMessages.OwnBalance));
            Assert.That(list.Items.Single().CanReverse, Is.False);
            AssertLedgerMatches(balance);
        });
    }

    [Test]
    public async Task U9_AnUnlinkedAdmin_CanAdjust_AndIsDescribedAsALeaveAdministrator()
    {
        var balance = AgreeingBalance(accrued: 80m, used: 4m);
        _linked.Setup(x => x.TryGetLinkedEmployeeAsync(It.IsAny<CancellationToken>())).ReturnsAsync((Employee?)null);

        await CreateSut().AddAdjustmentAsync(E1, AnnualLeave, Request(1m));
        var list = await CreateSut().GetAdjustmentsAsync(E1, AnnualLeave);

        Assert.Multiple(() =>
        {
            Assert.That(Inputs(_ledger.Entries.Last()).GetProperty("recordedByEmployeeId").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(list.Items.Single().RecordedByName, Is.Null);
            AssertLedgerMatches(balance);
        });
    }

    // ---------- U10: archived ----------

    [Test]
    public void U10_AnArchivedEmployee_IsRefused()
    {
        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().AddOpeningAsync(Archived, AnnualLeave, Request(1m)));

        Assert.That(ex!.Message, Is.EqualTo(LeaveAdjustmentMessages.EmployeeArchived));
    }

    [Test]
    public void U10_AnAdjustmentWithNoBalance_SaysAddAnOpeningFirst()
    {
        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().AddAdjustmentAsync(E1, AnnualLeave, Request(1m)));

        Assert.That(ex!.Message, Is.EqualTo("There is no Annual leave balance yet. Add an opening balance first."));
    }

    // ---------- U11: clashes ----------

    [Test]
    public void U11_AConcurrencyClash_IsTheConflictMessage()
    {
        AgreeingBalance(accrued: 80m, used: 4m);
        _balanceRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateConcurrencyException("Row version mismatch."));

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().AddAdjustmentAsync(E1, AnnualLeave, Request(1m)));

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Message, Is.EqualTo(LeaveAdjustmentMessages.BalanceConflict));
            Assert.That(LeaveAdjustmentMessages.IsConflict(ex.Message), Is.True);
        });
    }

    [TestCase("Cannot insert duplicate key row in object 'org.LeaveBalances' with unique index 'IX_LeaveBalances_EmployeeId_LeaveTypeId'.")]
    [TestCase("Cannot insert duplicate key row in object 'org.LeaveLedgerEntries' with unique index 'UX_LeaveLedgerEntries_Reverses'.")]
    public void U11_AUniqueIndexClash_IsTheConflictMessage(string sqlMessage)
    {
        _employees.Add(new Employee { Id = 110, OrganizationId = OrganizationId, FirstName = "Mia", LastName = "New", DateJoined = Utc(2026, 1, 1) });
        _balanceRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateException("save failed", new InvalidOperationException(sqlMessage)));

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().AddOpeningAsync(110, AnnualLeave, Request(1m)));

        Assert.That(ex!.Message, Is.EqualTo(LeaveAdjustmentMessages.BalanceConflict));
    }

    [Test]
    public void U11_AnyOtherSaveFailure_IsAFault()
    {
        AgreeingBalance(accrued: 80m, used: 4m);
        _balanceRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateException("save failed", new InvalidOperationException("The INSERT statement conflicted with the CHECK constraint \"CK_LeaveLedgerEntries_Reason\".")));

        Assert.ThrowsAsync<DbUpdateException>(() => CreateSut().AddAdjustmentAsync(E1, AnnualLeave, Request(1m)));
    }

    // ---------- U12: reversal ----------

    [Test]
    public async Task U12_ReversingAnAdjustment_WritesTheExactNegative_AndMovesTheAdjustedAmountBack()
    {
        var balance = AgreeingBalance(accrued: 80m, used: 4m);
        var sut = CreateSut();
        await sut.AddAdjustmentAsync(E1, AnnualLeave, Request(76m, Utc(2026, 12, 3)));
        var adjustment = _ledger.Entries.Single(x => x.EntryType == LeaveLedgerEntryType.Adjustment);

        var result = await sut.ReverseAsync(adjustment.Id, Reverse("  Typed 76 instead of 7.60 hours by mistake. "));

        var reversal = _ledger.Entries.Single(x => x.EntryType == LeaveLedgerEntryType.Reversal);
        var inputs = Inputs(reversal);
        Assert.Multiple(() =>
        {
            Assert.That(reversal.Amount, Is.EqualTo(-76m));
            Assert.That(reversal.ReversesEntryId, Is.EqualTo(adjustment.Id));
            Assert.That(reversal.EffectiveDate, Is.EqualTo(adjustment.EffectiveDate));
            Assert.That(reversal.Source, Is.EqualTo(LeaveLedgerSource.ManualReversal));
            Assert.That(reversal.Reason, Is.EqualTo("Typed 76 instead of 7.60 hours by mistake."));
            Assert.That(reversal.LeaveBalance, Is.SameAs(balance));
            Assert.That(reversal.EmployeeId, Is.EqualTo(adjustment.EmployeeId));
            Assert.That(reversal.LeaveTypeId, Is.EqualTo(adjustment.LeaveTypeId));
            Assert.That(reversal.OrganizationId, Is.EqualTo(adjustment.OrganizationId));
            Assert.That(reversal.LeaveAccrualRunId, Is.Null);
            Assert.That(inputs.GetProperty("reversedEntryType").GetString(), Is.EqualTo("Adjustment"));
            Assert.That(inputs.GetProperty("reversedAmount").GetDecimal(), Is.EqualTo(76m));
            Assert.That(inputs.GetProperty("reversedRecordedAt").GetString(), Is.EqualTo("2026-12-22"));
            Assert.That(inputs.GetProperty("runKind").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(inputs.GetProperty("balanceBefore").GetDecimal(), Is.EqualTo(152m));
            Assert.That(inputs.GetProperty("balanceAfter").GetDecimal(), Is.EqualTo(76m));
            Assert.That(balance.AdjustedAmount, Is.EqualTo(0m));
            Assert.That(result.Message, Is.EqualTo("Reversal saved. Annual leave is now 76.00 hours."));
            AssertLedgerMatches(balance);
        });
    }

    [Test]
    public async Task U12_ReversingAManualOpening_MovesTheOpeningBalanceBack()
    {
        var balance = AgreeingBalance(accrued: 80m, used: 4m);
        var sut = CreateSut();
        await sut.AddOpeningAsync(E1, AnnualLeave, Request(12.50m));
        var opening = _ledger.Entries.Single(x => x.EntryType == LeaveLedgerEntryType.ManualOpening);

        await sut.ReverseAsync(opening.Id, Reverse(GoodReason));

        Assert.Multiple(() =>
        {
            Assert.That(_ledger.Entries.Single(x => x.EntryType == LeaveLedgerEntryType.Reversal).Amount, Is.EqualTo(-12.50m));
            Assert.That(balance.OpeningBalance, Is.EqualTo(0m));
            AssertLedgerMatches(balance);
        });
    }

    [Test]
    public async Task U12_ReversingTwice_AndReversingAReversal_AreRefused()
    {
        AgreeingBalance(accrued: 80m, used: 4m);
        var sut = CreateSut();
        await sut.AddAdjustmentAsync(E1, AnnualLeave, Request(5m));
        var adjustment = _ledger.Entries.Single(x => x.EntryType == LeaveLedgerEntryType.Adjustment);
        await sut.ReverseAsync(adjustment.Id, Reverse(GoodReason));
        var reversal = _ledger.Entries.Single(x => x.EntryType == LeaveLedgerEntryType.Reversal);
        var savesBefore = _saves;

        var twice = Assert.ThrowsAsync<BusinessRuleException>(() => sut.ReverseAsync(adjustment.Id, Reverse(GoodReason)));
        var ofReversal = Assert.ThrowsAsync<BusinessRuleException>(() => sut.ReverseAsync(reversal.Id, Reverse(GoodReason)));

        Assert.Multiple(() =>
        {
            Assert.That(twice!.Message, Is.EqualTo("This entry has already been reversed on 22 December 2026."));
            Assert.That(ofReversal!.Message, Is.EqualTo(LeaveAdjustmentMessages.CannotReverseReversal));
            Assert.That(_saves, Is.EqualTo(savesBefore), "nothing saved");
            Assert.That(_ledger.Entries.Count(x => x.EntryType == LeaveLedgerEntryType.Reversal), Is.EqualTo(1));
        });
    }

    [TestCase(LeaveLedgerEntryType.Opening, LeaveAdjustmentMessages.CannotReverseHistoryOpening)]
    [TestCase(LeaveLedgerEntryType.Accrual, LeaveAdjustmentMessages.CannotReverseRunEntry)]
    [TestCase(LeaveLedgerEntryType.CarryForward, LeaveAdjustmentMessages.CannotReverseRunEntry)]
    [TestCase(LeaveLedgerEntryType.YearEndClose, LeaveAdjustmentMessages.CannotReverseRunEntry)]
    [TestCase(LeaveLedgerEntryType.Forfeit, LeaveAdjustmentMessages.CannotReverseRunEntry)]
    [TestCase(LeaveLedgerEntryType.Taken, LeaveAdjustmentMessages.CannotReverseLeave)]
    [TestCase(LeaveLedgerEntryType.Refund, LeaveAdjustmentMessages.CannotReverseLeave)]
    public void U12_OtherEntryTypes_AreRefused_WithHowToFixInstead(LeaveLedgerEntryType type, string message)
    {
        AddBalance(accrued: 0m, used: 0m);
        var entry = AddEntry(type, type is LeaveLedgerEntryType.Taken or LeaveLedgerEntryType.YearEndClose ? -1m : 1m, Utc(2026, 12, 1));

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().ReverseAsync(entry.Id, Reverse(GoodReason)));

        Assert.That(ex!.Message, Is.EqualTo(message));
    }

    [Test]
    public void U12_AnEntryInAClosedLeaveYear_IsRefused()
    {
        var balance = AgreeingBalance(accrued: 80m, used: 4m, openingDate: Utc(2025, 6, 1));
        var old = AddEntry(LeaveLedgerEntryType.Adjustment, 2m, Utc(2026, 5, 1), reason: GoodReason);
        balance.AdjustedAmount = 2m;
        AddReset(Utc(2026, 7, 1));

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().ReverseAsync(old.Id, Reverse(GoodReason)));

        Assert.That(ex!.Message, Is.EqualTo(LeaveAdjustmentMessages.EntryInClosedYear));
    }

    [Test]
    public void U12_AnEntryThatDoesNotExist_IsNotFound_AndAReversalNeedsAReason()
    {
        AgreeingBalance(accrued: 80m, used: 4m);
        var adjustment = AddEntry(LeaveLedgerEntryType.Adjustment, 2m, Utc(2026, 12, 1), reason: GoodReason);

        var missing = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().ReverseAsync(98765, Reverse(GoodReason)));
        var noReason = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().ReverseAsync(adjustment.Id, Reverse("  ")));

        Assert.Multiple(() =>
        {
            Assert.That(missing!.Message, Is.EqualTo(LeaveAdjustmentMessages.EntryNotFound));
            Assert.That(noReason!.Message, Is.EqualTo(LeaveAdjustmentMessages.ReasonRequired));
        });
    }

    [Test]
    public async Task U12_AReversalBelowZero_NeedsTheFlag()
    {
        var balance = AgreeingBalance(accrued: 1m, used: 0m, leaveTypeId: PersonalLeave);
        var sut = CreateSut();
        await sut.AddOpeningAsync(E1, PersonalLeave, Request(5m));
        var opening = _ledger.Entries.Single(x => x.EntryType == LeaveLedgerEntryType.ManualOpening);
        await sut.AddAdjustmentAsync(E1, PersonalLeave, Request(-4m));

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => sut.ReverseAsync(opening.Id, Reverse(GoodReason)));
        Assert.That(ex!.Message, Is.EqualTo("This would leave the balance at -3.00 days. Confirm a negative balance to go ahead."));

        await sut.ReverseAsync(opening.Id, Reverse(GoodReason, allowNegative: true));
        Assert.Multiple(() =>
        {
            Assert.That(LeaveBalanceMath.Available(balance), Is.EqualTo(-3m));
            AssertLedgerMatches(balance);
        });
    }

    // ---------- The adjustments list (AC 29) ----------

    [Test]
    public async Task List_ShowsManualChangesNewestFirst_WithFlags_AndNames()
    {
        var balance = AgreeingBalance(accrued: 80m, used: 4m);
        var sut = CreateSut();
        await sut.AddAdjustmentAsync(E1, AnnualLeave, Request(7.60m, Utc(2026, 12, 3)));
        var adjustment = _ledger.Entries.Single(x => x.EntryType == LeaveLedgerEntryType.Adjustment);
        await sut.AddOpeningAsync(E1, AnnualLeave, Request(2m));
        await sut.ReverseAsync(adjustment.Id, Reverse("Typed against the wrong week by mistake."));

        var list = await sut.GetAdjustmentsAsync(E1, AnnualLeave);

        Assert.Multiple(() =>
        {
            Assert.That(list.EmployeeName, Is.EqualTo("Eli Report"));
            Assert.That(list.LeaveTypeName, Is.EqualTo("Annual leave"));
            Assert.That(list.UnitLabel, Is.EqualTo("hours"));
            Assert.That(list.HasBalance, Is.True);
            Assert.That(list.CurrentBalance, Is.EqualTo(LeaveBalanceMath.Available(balance)));
            Assert.That(list.LeaveYearLabel, Is.EqualTo("1 January – 31 December 2026"));
            Assert.That(list.EarliestDate, Is.EqualTo(new DateOnly(2026, 1, 1)));
            Assert.That(list.LatestDate, Is.EqualTo(new DateOnly(2026, 12, 22)));
            Assert.That(list.MaxAmount, Is.EqualTo(3000m));
            Assert.That(list.CanChange, Is.True);
            Assert.That(list.CanAddOpening, Is.False, "one live opening this leave year");
            Assert.That(list.CannotAddOpeningReason, Does.StartWith("This balance already has an opening balance"));
            Assert.That(list.Items.Select(x => x.Kind), Is.EqualTo(new[] { "Reversal", "ManualOpening", "Adjustment" }));
            Assert.That(list.Items.Select(x => x.Label), Is.EqualTo(new[] { "Reversed", "Opening balance (added)", "Adjusted" }));

            var reversal = list.Items[0];
            Assert.That(reversal.CanReverse, Is.False);
            Assert.That(reversal.CannotReverseReason, Is.EqualTo(LeaveAdjustmentMessages.CannotReverseReversal));
            Assert.That(reversal.RecordedByName, Is.EqualTo("Priya Shah"));

            var opening = list.Items[1];
            Assert.That(opening.CanReverse, Is.True);
            Assert.That(opening.IsReversed, Is.False);

            var adjusted = list.Items[2];
            Assert.That(adjusted.IsReversed, Is.True);
            Assert.That(adjusted.ReversedOnText, Is.EqualTo("22 December 2026"));
            Assert.That(adjusted.CanReverse, Is.False);
            Assert.That(adjusted.DateText, Is.EqualTo("3 December 2026"));
            Assert.That(adjusted.AmountText, Is.EqualTo("+7.60 hours"));
            Assert.That(adjusted.Reason, Is.EqualTo(GoodReason));
            Assert.That(adjusted.EntryId, Is.EqualTo(adjustment.Id));
        });
    }

    [Test]
    public async Task List_WithNoBalance_OffersAnOpeningOnly()
    {
        var list = await CreateSut().GetAdjustmentsAsync(E1, PersonalLeave);

        Assert.Multiple(() =>
        {
            Assert.That(list.HasBalance, Is.False);
            Assert.That(list.CurrentBalanceText, Is.EqualTo("0.00 days"));
            Assert.That(list.CanAddOpening, Is.True);
            Assert.That(list.CanChange, Is.False);
            Assert.That(list.CannotChangeReason, Is.EqualTo("There is no Personal leave balance yet. Add an opening balance first."));
            Assert.That(list.MaxAmount, Is.EqualTo(365m));
            Assert.That(list.Items, Is.Empty);
        });
    }

    [Test]
    public async Task List_ABalanceNotMatchingItsLedger_CannotBeChanged()
    {
        AddBalance(accrued: 80m, used: 4m);

        var list = await CreateSut().GetAdjustmentsAsync(E1, AnnualLeave);

        Assert.Multiple(() =>
        {
            Assert.That(list.CanChange, Is.False);
            Assert.That(list.CannotChangeReason, Is.EqualTo(LeaveAdjustmentMessages.HistoryNotComplete));
            Assert.That(list.CanAddOpening, Is.False);
        });
    }

    // ---------- U13: manual openings are not backfill openings ----------

    [Test]
    public async Task U13_AManualOpening_IsNotABackfillOpening_ForTheBackfill()
    {
        // A balance whose only entry is a manual opening, and the balance agrees with it.
        var balance = AddBalance(accrued: 0m, used: 0m);
        balance.OpeningBalance = 5m;
        balance.Employee = _employees[1];
        balance.LeaveType = _leaveTypes[0];
        AddEntry(LeaveLedgerEntryType.ManualOpening, 5m, Utc(2026, 12, 1), reason: GoodReason);

        var backfill = new LeaveLedgerService(
            _balanceRepository.Object,
            _ledger,
            Mock.Of<IIdentityContext>(x => x.GetCurrent() == new UserIdentitySnapshot { UserId = UserId }),
            new FixedTimeProvider(Today));
        var result = await backfill.BackfillAsync(new LeaveLedgerBackfillRequestModel { DryRun = true });

        Assert.Multiple(() =>
        {
            Assert.That(result.AlreadyHadOpening, Is.EqualTo(0), "a manual opening does not count as already done");
            Assert.That(result.NotNeeded, Is.EqualTo(1), "nothing left to explain");
        });
    }

    // ---------- Round 2, review C2: a manual opening equal to the carry never blocks the reset ----------

    [Test]
    public async Task C2_AManualOpeningEqualToTheCarry_DoesNotBlockTheYearReset()
    {
        // Opening 15 (manual) = CarryForward 15: the old reset bug's fingerprint, but explained by entries.
        var balance = AddBalance(accrued: 0m, used: 0m);
        balance.CarryForwardAmount = 15m;
        AddEntry(LeaveLedgerEntryType.CarryForward, 15m, Utc(2026, 1, 1));
        await CreateSut().AddOpeningAsync(E1, AnnualLeave, Request(15m, Utc(2026, 12, 1)));
        Assert.That(LeaveLedgerWriter.LooksDoubledFromOldReset(balance), Is.True, "the fingerprint is there");

        var result = await AccrualService().RunLeaveYearResetAsync(new RunLeaveYearResetRequestModel
        {
            OrganizationId = OrganizationId,
            LeaveYearStartDateUtc = Utc(2027, 1, 1),
        });

        Assert.Multiple(() =>
        {
            Assert.That(result.AlreadyReset, Is.False);
            Assert.That(result.BalancesReset, Is.EqualTo(1), "the reset ran");
        });
    }

    [Test]
    public void C2_TheOldFingerprintWithNoManualEntry_StillBlocksTheYearReset()
    {
        var balance = AddBalance(accrued: 0m, used: 0m);
        balance.OpeningBalance = 5m;
        balance.CarryForwardAmount = 5m;

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => AccrualService().RunLeaveYearResetAsync(new RunLeaveYearResetRequestModel
        {
            OrganizationId = OrganizationId,
            LeaveYearStartDateUtc = Utc(2027, 1, 1),
        }));

        Assert.That(ex!.Message, Does.StartWith("The leave-year reset was not run: 1 leave balance(s) still look doubled"));
    }

    [Test]
    public async Task C2_TheBackfill_DoesNotHoldBackABalanceWithAManualOpening()
    {
        var balance = AddBalance(accrued: 0m, used: 0m);
        balance.CarryForwardAmount = 15m;
        balance.Employee = _employees[1];
        balance.LeaveType = _leaveTypes[0];
        AddEntry(LeaveLedgerEntryType.CarryForward, 15m, Utc(2026, 1, 1));
        await CreateSut().AddOpeningAsync(E1, AnnualLeave, Request(15m, Utc(2026, 12, 1)));

        var backfill = new LeaveLedgerService(
            _balanceRepository.Object,
            _ledger,
            Mock.Of<IIdentityContext>(x => x.GetCurrent() == new UserIdentitySnapshot { UserId = UserId }),
            new FixedTimeProvider(Today));
        var result = await backfill.BackfillAsync(new LeaveLedgerBackfillRequestModel { DryRun = true });

        Assert.Multiple(() =>
        {
            Assert.That(result.FlaggedSkipped, Is.Empty, "never a flag only the backfill could clear");
            Assert.That(result.NotNeeded, Is.EqualTo(1));
        });
    }

    // ---------- Round 2, review C3: a reset run early closes the year before it ----------

    [Test]
    public async Task C3_AfterAnEarlyReset_ChangesDatedInTheClosedYear_AreRefused()
    {
        var balance = AgreeingBalance(accrued: 80m, used: 4m);
        var old = AddEntry(LeaveLedgerEntryType.Adjustment, 2m, Utc(2026, 12, 1), reason: GoodReason);
        balance.AdjustedAmount = 2m;
        AddReset(Utc(2026, 1, 1));
        AddReset(Utc(2027, 1, 1)); // run on 20 December, before the year ended
        var sut = CreateSut();

        var adjust = Assert.ThrowsAsync<BusinessRuleException>(() => sut.AddAdjustmentAsync(E1, AnnualLeave, Request(1m, Utc(2026, 12, 20))));
        var opening = Assert.ThrowsAsync<BusinessRuleException>(() => sut.AddOpeningAsync(E1, AnnualLeave, Request(1m, Today)));
        var reverse = Assert.ThrowsAsync<BusinessRuleException>(() => sut.ReverseAsync(old.Id, Reverse(GoodReason)));
        var list = await sut.GetAdjustmentsAsync(E1, AnnualLeave);

        const string closed = "The year reset for the leave year starting 1 January 2027 has already run, so the leave year before it is closed. Changes can be dated from 1 January 2027.";
        Assert.Multiple(() =>
        {
            Assert.That(adjust!.Message, Is.EqualTo(closed));
            Assert.That(opening!.Message, Is.EqualTo(closed));
            Assert.That(reverse!.Message, Is.EqualTo(LeaveAdjustmentMessages.EntryInClosedYear));
            Assert.That(list.CanChange, Is.False);
            Assert.That(list.CannotChangeReason, Is.EqualTo(closed));
            Assert.That(list.CanAddOpening, Is.False);
            Assert.That(list.Items.Single().CanReverse, Is.False);
            AssertNothingSaved();
        });
    }

    [Test]
    public void C3_TheCurrentLeaveYear_IsTheLatestResetsYear_WhenThatResetStartsAfterToday()
    {
        Assert.Multiple(() =>
        {
            Assert.That(LeaveAdjustmentRules.CurrentLeaveYear([Utc(2026, 1, 1), Utc(2027, 1, 1)], Today).Start, Is.EqualTo(Utc(2027, 1, 1)));
            Assert.That(LeaveAdjustmentRules.CurrentLeaveYear([Utc(2026, 1, 1)], Today).Start, Is.EqualTo(Utc(2026, 1, 1)));
            Assert.That(LeaveAdjustmentRules.CurrentLeaveYear([], Today).Start, Is.EqualTo(Utc(2026, 1, 1)));
            Assert.That(LeaveAdjustmentRules.CurrentLeaveYear([Utc(2026, 7, 1)], Today).Start, Is.EqualTo(Utc(2026, 7, 1)));
        });
    }

    // ---------- Round 2: worked example 4 to the end ----------

    [Test]
    public async Task Example4_OpeningForANewStarter_ThenTheDecemberAccrual_Is14_17()
    {
        _employees.Add(new Employee { Id = 110, OrganizationId = OrganizationId, FirstName = "Mia", LastName = "New", DateJoined = Utc(2026, 12, 1), IsActive = true });
        await CreateSut().AddOpeningAsync(110, PersonalLeave, Request(12.50m, Utc(2026, 12, 1), "Balance carried over from previous payroll system at transfer."));
        var balance = _balances.Single(x => x.EmployeeId == 110);
        balance.Id = 71;
        foreach (var entry in _ledger.Entries.Where(x => ReferenceEquals(x.LeaveBalance, balance)))
            entry.LeaveBalanceId = 71;
        _employees.RemoveAll(x => x.Id != 110);

        var rules = new List<LeavePolicyRule>
        {
            new()
            {
                Id = 9,
                OrganizationId = OrganizationId,
                LeaveTypeId = PersonalLeave,
                LeaveType = _leaveTypes[1],
                AccrualRatePerPeriod = 1.67m,
                AccrualFrequency = AccrualFrequency.Monthly,
                EnableProration = true,
                IsActive = true,
                EffectiveFromDateUtc = Utc(2026, 1, 1),
            },
        };
        await AccrualService(rules).RunAccrualAsync(new RunLeaveAccrualRequestModel { OrganizationId = OrganizationId, AsOfUtc = Utc(2026, 12, 31) });

        Assert.Multiple(() =>
        {
            Assert.That(LeaveBalanceMath.Available(balance), Is.EqualTo(14.17m));
            AssertLedgerMatches(balance);
        });
    }

    private LeaveAccrualService AccrualService(List<LeavePolicyRule>? rules = null)
    {
        var policies = new Mock<ILeavePolicyRuleRepository>();
        policies.Setup(x => x.GetQueryable()).Returns(() => (rules ?? []).BuildMock());
        var runs = new Mock<IBaseRepository<LeaveAccrualRun>>();
        runs.Setup(x => x.GetQueryable()).Returns(() => _runs.BuildMock());
        runs.Setup(x => x.AddAsync(It.IsAny<LeaveAccrualRun>(), It.IsAny<CancellationToken>()))
            .Callback<LeaveAccrualRun, CancellationToken>((run, _) =>
            {
                run.Id = 500 + _runs.Count;
                _runs.Add(run);
            })
            .Returns(Task.CompletedTask);
        var employees = new Mock<IBaseRepository<Employee>>();
        employees.Setup(x => x.GetQueryable()).Returns(() => _employees.BuildMock());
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
            new FixedTimeProvider(Today));
    }

    // ---------- helpers ----------

    private static DateTime Utc(int year, int month, int day) => new(year, month, day, 0, 0, 0, DateTimeKind.Utc);

    private static CreateLeaveBalanceAdjustmentRequestModel Request(
        decimal amount,
        DateTime? date = null,
        string? reason = GoodReason,
        bool allowNegative = false)
        => new()
        {
            Amount = amount,
            EffectiveDate = DateOnly.FromDateTime(date ?? Today),
            Reason = reason,
            AllowNegativeBalance = allowNegative,
        };

    private static ReverseLeaveLedgerEntryRequestModel Reverse(string? reason, bool allowNegative = false)
        => new() { Reason = reason, AllowNegativeBalance = allowNegative };

    private static JsonElement Inputs(LeaveLedgerEntry entry) => JsonDocument.Parse(entry.InputsJson!).RootElement;

    private LeaveBalance AddBalance(decimal accrued, decimal used, int leaveTypeId = AnnualLeave)
    {
        var balance = new LeaveBalance
        {
            Id = BalanceId,
            OrganizationId = OrganizationId,
            EmployeeId = E1,
            LeaveTypeId = leaveTypeId,
            AccruedAmount = accrued,
            UsedAmount = used,
            BalanceAsOfUtc = Utc(2026, 11, 30),
        };
        _balances.Add(balance);
        return balance;
    }

    /// <summary>A balance with one backfill opening that explains it, so it agrees with its ledger.</summary>
    private LeaveBalance AgreeingBalance(decimal accrued, decimal used, int leaveTypeId = AnnualLeave, DateTime? openingDate = null)
    {
        var balance = AddBalance(accrued, used, leaveTypeId);
        AddEntry(LeaveLedgerEntryType.Opening, accrued - used, openingDate ?? Utc(2026, 1, 1), leaveTypeId: leaveTypeId);
        return balance;
    }

    private LeaveLedgerEntry AddEntry(
        LeaveLedgerEntryType type,
        decimal amount,
        DateTime date,
        string? reason = null,
        int leaveTypeId = AnnualLeave)
    {
        var entry = new LeaveLedgerEntry
        {
            Id = _nextEntryId++,
            OrganizationId = OrganizationId,
            LeaveBalanceId = BalanceId,
            EmployeeId = E1,
            LeaveTypeId = leaveTypeId,
            EntryType = type,
            Amount = amount,
            EffectiveDate = date,
            RecordedAtUtc = date,
            Source = type is LeaveLedgerEntryType.ManualOpening or LeaveLedgerEntryType.Adjustment
                ? LeaveLedgerSource.ManualAdjustment
                : LeaveLedgerSource.Backfill,
            Reason = reason,
            InputsJson = type is LeaveLedgerEntryType.ManualOpening or LeaveLedgerEntryType.Adjustment
                ? $"{{\"v\":1,\"kind\":\"{type}\",\"recordedByEmployeeId\":{P1}}}"
                : null,
        };
        _ledger.Entries.Add(entry);
        return entry;
    }

    private void AddReset(DateTime start, bool voided = false)
        => _runs.Add(new LeaveAccrualRun
        {
            Id = _runs.Count + 1,
            OrganizationId = OrganizationId,
            RunKind = LeaveAccrualRunKind.YearReset,
            AsOfDate = start,
            PeriodStartDate = start,
            PeriodEndDate = start.AddYears(1).AddDays(-1),
            RecordsLedgerEntries = true,
            VoidedAtUtc = voided ? start.AddDays(1) : null,
            VoidReason = voided ? "Reset used the wrong cap." : null,
        });

    private void AssertLedgerMatches(LeaveBalance balance)
        => Assert.That(
            _ledger.Entries.Where(x => ReferenceEquals(x.LeaveBalance, balance) || x.LeaveBalanceId == balance.Id).Sum(x => x.Amount),
            Is.EqualTo(LeaveBalanceMath.Available(balance)),
            "the ledger sum equals the balance");

    private void AssertNothingSaved()
    {
        Assert.That(_saves, Is.EqualTo(0), "nothing saved");
        Assert.That(_ledger.Entries.Where(x => (x.Source == LeaveLedgerSource.ManualAdjustment || x.Source == LeaveLedgerSource.ManualReversal) && x.Id == 0), Is.Empty, "no new entry");
    }
}
