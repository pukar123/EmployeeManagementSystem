using System.Reflection;
using EMS.Application.DTOs.Leave;
using EMS.Application.Services.EmployeePortal;
using EMS.Application.Services.Leave;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using MockQueryable;
using Moq;
using Pukar.Shared;

namespace EMS.Application.UnitTests.Leave;

/// <summary>
/// B18 U21 to U30: <see cref="LeaveBalanceExplanationService"/> with in-memory repositories and a fixed clock
/// (21 December 2026 unless a test says otherwise). E1 (id 102) is the employee; M1 (id 101) approves leave.
/// </summary>
public class LeaveBalanceExplanationServiceTests
{
    private const int OrganizationId = 1;
    private const int OtherOrganizationId = 2;
    private const int E1 = 102;
    private const int M1 = 101;
    private const int AnnualLeave = 3;
    private const int PersonalLeave = 4;
    private const int OtherOrgLeave = 5;
    private const int BalanceId = 70;

    private List<Employee> _employees = null!;
    private List<LeaveType> _leaveTypes = null!;
    private List<LeaveBalance> _balances = null!;
    private List<LeaveAccrualRun> _runs = null!;
    private FakeLeaveLedgerRepository _ledger = null!;
    private Mock<ILeaveEmployeeAccessService> _access = null!;
    private Mock<ILinkedEmployeeService> _linked = null!;
    private DateTime _today;
    private long _nextEntryId;

    [SetUp]
    public void SetUp()
    {
        _employees =
        [
            new Employee { Id = M1, OrganizationId = OrganizationId, FirstName = "Mia", LastName = "Manager" },
            new Employee { Id = E1, OrganizationId = OrganizationId, FirstName = "Eli", LastName = "Report" },
        ];
        _leaveTypes =
        [
            new LeaveType { Id = AnnualLeave, OrganizationId = OrganizationId, Name = "Annual leave", Unit = LeaveUnit.Hours },
            new LeaveType { Id = PersonalLeave, OrganizationId = OrganizationId, Name = "Personal leave", Unit = LeaveUnit.Days },
            new LeaveType { Id = OtherOrgLeave, OrganizationId = OtherOrganizationId, Name = "Other leave", Unit = LeaveUnit.Days },
        ];
        _balances = [];
        _runs = [];
        _ledger = new FakeLeaveLedgerRepository();
        _access = new Mock<ILeaveEmployeeAccessService>();
        _access.Setup(x => x.EnsureCanViewEmployeeLeaveAsync(It.IsAny<int>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _linked = new Mock<ILinkedEmployeeService>();
        _linked.Setup(x => x.TryGetLinkedEmployeeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(_employees[1]);
        _today = Utc(2026, 12, 21);
        _nextEntryId = 1;
    }

    private LeaveBalanceExplanationService CreateSut()
    {
        var employees = new Mock<IBaseRepository<Employee>>();
        employees.Setup(x => x.GetQueryable()).Returns(() => _employees.BuildMock());
        var leaveTypes = new Mock<ILeaveTypeRepository>();
        leaveTypes.Setup(x => x.GetQueryable()).Returns(() => _leaveTypes.BuildMock());
        var balances = new Mock<ILeaveBalanceRepository>();
        balances.Setup(x => x.GetQueryable()).Returns(() => _balances.BuildMock());
        var runs = new Mock<IBaseRepository<LeaveAccrualRun>>();
        runs.Setup(x => x.GetQueryable()).Returns(() => _runs.BuildMock());

        return new LeaveBalanceExplanationService(
            _access.Object,
            _linked.Object,
            employees.Object,
            leaveTypes.Object,
            balances.Object,
            _ledger,
            runs.Object,
            new FixedTimeProvider(_today.AddHours(10)));
    }

    // ---------- U21: running total ----------

    [Test]
    public async Task U21_RunningTotal_EndsAtTheStoredBalance()
    {
        AddBalance(opening: 40m, accrued: 2.92m, used: 8m);
        AddEntry(LeaveLedgerEntryType.Opening, 40m, Utc(2026, 1, 1));
        AddEntry(LeaveLedgerEntryType.Accrual, 2.92m, Utc(2026, 10, 31), period: (Utc(2026, 10, 1), Utc(2026, 10, 31)),
            json: "{\"v\":1,\"rate\":2.92,\"frequency\":\"Monthly\",\"prorated\":false}");
        AddEntry(LeaveLedgerEntryType.Taken, -16m, Utc(2026, 11, 5),
            json: $"{{\"v\":1,\"startDate\":\"2026-11-03\",\"endDate\":\"2026-11-04\",\"reviewerEmployeeId\":{M1}}}");
        AddEntry(LeaveLedgerEntryType.Refund, 8m, Utc(2026, 11, 10),
            json: "{\"v\":1,\"startDate\":\"2026-11-03\",\"endDate\":\"2026-11-04\"}");

        var result = await CreateSut().GetMineAsync(AnnualLeave, null);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(LeaveBalanceExplanationStatus.Ready));
            Assert.That(result.Message, Is.Null);
            Assert.That(result.EmployeeName, Is.EqualTo("Eli Report"));
            Assert.That(result.LeaveTypeName, Is.EqualTo("Annual leave"));
            Assert.That(result.UnitLabel, Is.EqualTo("hours"));
            Assert.That(result.Lines.Select(x => x.EntryType), Is.EqualTo(new[] { "Opening", "Accrual", "Taken", "Refund" }));
            Assert.That(result.Lines.Select(x => x.RunningTotal), Is.EqualTo(new[] { 40m, 42.92m, 26.92m, 34.92m }));
            Assert.That(result.Lines.Select(x => x.AmountText), Is.EqualTo(new[] { "+40.00 hours", "+2.92 hours", "-16.00 hours", "+8.00 hours" }));
            Assert.That(result.Lines[2].Description, Is.EqualTo("Leave taken from 3 to 4 November 2026, approved by Mia Manager."));
            Assert.That(result.Lines[1].DateText, Is.EqualTo("31 October 2026"));
            Assert.That(result.Lines[1].Date, Is.EqualTo(new DateOnly(2026, 10, 31)));
            Assert.That(result.ClosingTotal, Is.EqualTo(34.92m));
            Assert.That(result.CurrentBalance, Is.EqualTo(34.92m));
            Assert.That(result.ClosingTotalText, Is.EqualTo("34.92 hours"));
            Assert.That(result.CurrentBalanceText, Is.EqualTo("34.92 hours"));
            Assert.That(result.BroughtForward, Is.EqualTo(0m));
            Assert.That(result.BroughtForwardText, Is.Null);
            Assert.That(result.LinesTruncated, Is.False);
        });
    }

    // ---------- U22: ordering ----------

    [Test]
    public async Task U22_Ordering_OpeningFirstOnItsDate_ThenInsertOrder()
    {
        AddBalance(opening: 0m, accrued: 0m, used: 0m, carry: 5m);
        // Inserted out of order on purpose; ids give the insert order B17 wrote them in.
        AddEntry(LeaveLedgerEntryType.Accrual, 8m, Utc(2026, 1, 1), id: 1);
        AddEntry(LeaveLedgerEntryType.YearEndClose, -5m, Utc(2026, 12, 31), id: 6);
        AddEntry(LeaveLedgerEntryType.Opening, 0m, Utc(2026, 1, 1), id: 2);
        AddEntry(LeaveLedgerEntryType.Forfeit, -3m, Utc(2026, 12, 31), id: 5);
        AddEntry(LeaveLedgerEntryType.CarryForward, 5m, Utc(2027, 1, 1), id: 7);

        var result = await CreateSut().GetMineAsync(AnnualLeave, "all");

        Assert.Multiple(() =>
        {
            Assert.That(
                result.Lines.Select(x => x.EntryType),
                Is.EqualTo(new[] { "Opening", "Accrual", "Forfeit", "YearEndClose", "CarryForward" }));
            Assert.That(result.Lines.Select(x => x.RunningTotal), Is.EqualTo(new[] { 0m, 8m, 5m, 0m, 5m }));
            Assert.That(result.ClosingTotal, Is.EqualTo(result.CurrentBalance));
            Assert.That(result.LeaveYear.Value, Is.EqualTo("all"));
            Assert.That(result.LeaveYear.Label, Is.EqualTo("All entries"));
        });
    }

    // ---------- U23: leave years ----------

    [Test]
    public async Task U23_NoResets_CalendarYears_CurrentByDefault()
    {
        AddBalance(opening: 0m, accrued: 3m, used: 0m);
        AddEntry(LeaveLedgerEntryType.Accrual, 1m, Utc(2025, 5, 31));
        AddEntry(LeaveLedgerEntryType.Accrual, 2m, Utc(2026, 5, 31));

        var result = await CreateSut().GetMineAsync(AnnualLeave, null);

        Assert.Multiple(() =>
        {
            Assert.That(result.LeaveYear.Value, Is.EqualTo("current"));
            Assert.That(result.LeaveYear.Label, Is.EqualTo("1 January – 31 December 2026"));
            Assert.That(result.LeaveYear.IsCurrent, Is.True);
            Assert.That(result.LeaveYears.Select(x => x.Value), Is.EqualTo(new[] { "current", "2025-01-01", "all" }));
            Assert.That(
                result.LeaveYears.Select(x => x.Label),
                Is.EqualTo(new[] { "1 January – 31 December 2026 (this year)", "1 January – 31 December 2025", "All entries" }));
            Assert.That(result.LeaveYears.Select(x => x.IsCurrent), Is.EqualTo(new[] { true, false, false }));
            Assert.That(result.Lines.Select(x => x.Amount), Is.EqualTo(new[] { 2m }));
            Assert.That(result.BroughtForward, Is.EqualTo(1m));
            Assert.That(result.ClosingTotal, Is.EqualTo(3m));
        });
    }

    [Test]
    public async Task U23_AC6_WithResets_YearsRunFromResetToReset()
    {
        _today = Utc(2027, 3, 1);
        AddReset(Utc(2026, 1, 1));
        AddReset(Utc(2027, 1, 1));
        AddResetYearEntries();

        var sut = CreateSut();
        var current = await sut.GetMineAsync(AnnualLeave, "current");
        var year2026 = await sut.GetMineAsync(AnnualLeave, "2026-01-01");
        var before = await sut.GetMineAsync(AnnualLeave, "before");
        var all = await sut.GetMineAsync(AnnualLeave, "all");

        Assert.Multiple(() =>
        {
            Assert.That(current.LeaveYear.Label, Is.EqualTo("1 January – 31 December 2027"));
            Assert.That(current.Lines.Select(x => x.EntryType), Is.EqualTo(new[] { "CarryForward", "Accrual" }));
            Assert.That(current.BroughtForward, Is.EqualTo(0m), "0 after a recorded reset");
            Assert.That(current.ClosingTotal, Is.EqualTo(7m));
            Assert.That(current.ClosingTotal, Is.EqualTo(current.CurrentBalance));
            Assert.That(current.LeaveYears.Select(x => x.Value), Is.EqualTo(new[] { "current", "2026-01-01", "before", "all" }));
            Assert.That(
                current.LeaveYears.Select(x => x.Label),
                Is.EqualTo(new[]
                {
                    "1 January – 31 December 2027 (this year)",
                    "1 January – 31 December 2026",
                    "Before 1 January 2026",
                    "All entries",
                }));

            Assert.That(year2026.LeaveYear.Value, Is.EqualTo("2026-01-01"));
            Assert.That(year2026.LeaveYear.IsCurrent, Is.False);
            Assert.That(year2026.Lines.Select(x => x.EntryType), Is.EqualTo(new[] { "Accrual", "Forfeit", "YearEndClose" }));
            Assert.That(year2026.BroughtForward, Is.EqualTo(10m));
            Assert.That(year2026.ClosingTotal, Is.EqualTo(0m), "the balance at the end of that leave year");

            Assert.That(before.LeaveYear.Label, Is.EqualTo("Before 1 January 2026"));
            Assert.That(before.Lines.Select(x => x.EntryType), Is.EqualTo(new[] { "Opening" }));

            Assert.That(all.Lines, Has.Count.EqualTo(6));
            Assert.That(all.ClosingTotal, Is.EqualTo(7m));
        });
    }

    [Test]
    public async Task U23_AfterTheLatestReset_YearsCarryOnAYearAtATime()
    {
        _today = Utc(2028, 8, 1);
        AddReset(Utc(2026, 7, 1));
        AddBalance(opening: 0m, accrued: 0m, used: 0m);

        var result = await CreateSut().GetMineAsync(AnnualLeave, null);

        Assert.That(result.LeaveYear.Label, Is.EqualTo("1 July 2028 – 30 June 2029"));
    }

    // ---------- U24: brought forward ----------

    [Test]
    public async Task U24_BroughtForwardRow_OnlyWhenNotZero()
    {
        _today = Utc(2027, 3, 1);
        AddReset(Utc(2026, 1, 1));
        AddReset(Utc(2027, 1, 1));
        AddResetYearEntries();

        var sut = CreateSut();
        var current = await sut.GetMineAsync(AnnualLeave, null);
        var year2026 = await sut.GetMineAsync(AnnualLeave, "2026-01-01");

        Assert.Multiple(() =>
        {
            Assert.That(current.BroughtForwardText, Is.Null);
            Assert.That(current.BroughtForwardAmountText, Is.Null);
            Assert.That(year2026.BroughtForwardText, Is.EqualTo("Brought forward from earlier"));
            Assert.That(year2026.BroughtForwardAmountText, Is.EqualTo("10.00 hours"));
            Assert.That(year2026.Lines.First().RunningTotal, Is.EqualTo(15m));
        });
    }

    // ---------- U25: 500-line cap ----------

    [Test]
    public async Task U25_MoreThan500Lines_FoldsTheOldestIntoBroughtForward()
    {
        AddBalance(opening: 0m, accrued: 505m, used: 0m, leaveTypeId: PersonalLeave);
        for (var i = 0; i < 505; i++)
            AddEntry(LeaveLedgerEntryType.Accrual, 1m, Utc(2025, 1, 1).AddDays(i), balanceId: BalanceId);

        var result = await CreateSut().GetMineAsync(PersonalLeave, "all");

        Assert.Multiple(() =>
        {
            Assert.That(result.Lines, Has.Count.EqualTo(500));
            Assert.That(result.LinesTruncated, Is.True);
            Assert.That(result.BroughtForward, Is.EqualTo(5m));
            Assert.That(result.BroughtForwardText, Is.EqualTo("Earlier entries (5) total 5.00 days"));
            Assert.That(result.Lines[0].Date, Is.EqualTo(DateOnly.FromDateTime(Utc(2025, 1, 6))), "the newest 500, oldest first");
            Assert.That(result.Lines.Select(x => x.Date), Is.Ordered);
            Assert.That(result.Lines[0].RunningTotal, Is.EqualTo(6m));
            Assert.That(result.ClosingTotal, Is.EqualTo(505m));
            Assert.That(result.ClosingTotal, Is.EqualTo(result.CurrentBalance));
        });
    }

    // ---------- U26: states ----------

    [Test]
    public async Task U26_NoBalance()
    {
        var result = await CreateSut().GetMineAsync(AnnualLeave, null);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(LeaveBalanceExplanationStatus.NoBalance));
            Assert.That(result.Message, Is.EqualTo("There is no Annual leave balance yet. It starts with the first accrual or opening balance."));
            Assert.That(result.CurrentBalance, Is.EqualTo(0m));
            Assert.That(result.Lines, Is.Empty);
            Assert.That(result.ClosingTotal, Is.EqualTo(0m));
            Assert.That(result.LeaveYears.Select(x => x.Value), Is.EqualTo(new[] { "current", "all" }));
        });
    }

    [Test]
    public async Task U26_HistoryNotStarted_WithEntries_AddsOneNotYetItemisedLine()
    {
        AddBalance(opening: 73.08m, accrued: 2.92m, used: 0m);
        AddEntry(LeaveLedgerEntryType.Accrual, 2.92m, Utc(2026, 10, 31));

        var result = await CreateSut().GetMineAsync(AnnualLeave, null);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(LeaveBalanceExplanationStatus.HistoryNotStarted));
            Assert.That(
                result.Message,
                Is.EqualTo("Your balance of 76.00 hours is correct. The detailed history starts once your leave administrator finishes a one-off setup, so earlier changes are shown as one line for now."));
            Assert.That(result.Lines.Select(x => x.EntryType), Is.EqualTo(new[] { "NotYetItemised", "Accrual" }));
            Assert.That(result.Lines[0].EntryLabel, Is.EqualTo("Not yet itemised"));
            Assert.That(result.Lines[0].Description, Is.EqualTo("Balance before the detailed history started (not yet itemised)."));
            Assert.That(result.Lines[0].Amount, Is.EqualTo(73.08m));
            Assert.That(result.Lines[0].Date, Is.EqualTo(new DateOnly(2026, 10, 31)), "dated the earliest entry");
            Assert.That(result.ClosingTotal, Is.EqualTo(76m));
            Assert.That(result.CurrentBalance, Is.EqualTo(76m));
        });
    }

    [Test]
    public async Task U26_HistoryNotStarted_NoEntries_DatedTheBalanceAsOfDate_ForAManager()
    {
        _linked.Setup(x => x.TryGetLinkedEmployeeAsync(It.IsAny<CancellationToken>())).ReturnsAsync(_employees[0]);
        var balance = AddBalance(opening: 20m, accrued: 0m, used: 0m);
        balance.BalanceAsOfUtc = Utc(2026, 12, 1, 13);

        var result = await CreateSut().GetForEmployeeAsync(E1, AnnualLeave, null);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(LeaveBalanceExplanationStatus.HistoryNotStarted));
            Assert.That(result.Message, Does.StartWith("This balance of 20.00 hours is correct."));
            Assert.That(result.Lines, Has.Count.EqualTo(1));
            Assert.That(result.Lines[0].Date, Is.EqualTo(new DateOnly(2026, 12, 1)));
            Assert.That(result.Lines[0].AmountText, Is.EqualTo("+20.00 hours"));
            Assert.That(result.ClosingTotal, Is.EqualTo(20m));
        });
    }

    [Test]
    public async Task U26_DoesNotAddUp_NamesBothTotals()
    {
        AddBalance(opening: 7m, accrued: 0m, used: 0m);
        AddEntry(LeaveLedgerEntryType.Opening, 5m, Utc(2026, 2, 1));

        var result = await CreateSut().GetMineAsync(AnnualLeave, null);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(LeaveBalanceExplanationStatus.DoesNotAddUp));
            Assert.That(
                result.Message,
                Is.EqualTo("These entries add up to 5.00 hours, but the balance is 7.00 hours. Please ask your leave administrator to check it."));
            Assert.That(result.ClosingTotal, Is.EqualTo(5m), "the ledger total, not the balance");
            Assert.That(result.CurrentBalance, Is.EqualTo(7m));
        });
    }

    [Test]
    public async Task U26_ReadyWithoutOpening_AndZeroWithNoEntries()
    {
        AddBalance(opening: 0m, accrued: 2m, used: 0m);
        AddEntry(LeaveLedgerEntryType.Accrual, 2m, Utc(2026, 3, 31));
        AddBalance(opening: 0m, accrued: 0m, used: 0m, leaveTypeId: PersonalLeave, id: BalanceId + 1);

        var sut = CreateSut();
        var ready = await sut.GetMineAsync(AnnualLeave, null);
        var zero = await sut.GetMineAsync(PersonalLeave, null);

        Assert.Multiple(() =>
        {
            Assert.That(ready.Status, Is.EqualTo(LeaveBalanceExplanationStatus.Ready));
            Assert.That(ready.ClosingTotal, Is.EqualTo(2m));
            Assert.That(zero.Status, Is.EqualTo(LeaveBalanceExplanationStatus.Ready));
            Assert.That(zero.Message, Is.Null);
            Assert.That(zero.Lines, Is.Empty);
            Assert.That(zero.CurrentBalanceText, Is.EqualTo("0.00 days"));
        });
    }

    [Test]
    public async Task U26_DoesNotAddUp_ForAManagerOrAdmin_DoesNotSayAskYourLeaveAdministrator()
    {
        _linked.Setup(x => x.TryGetLinkedEmployeeAsync(It.IsAny<CancellationToken>())).ReturnsAsync((Employee?)null);
        AddBalance(opening: 7m, accrued: 0m, used: 0m);
        AddEntry(LeaveLedgerEntryType.Opening, 5m, Utc(2026, 2, 1));

        var result = await CreateSut().GetForEmployeeAsync(E1, AnnualLeave, null);

        Assert.That(
            result.Message,
            Is.EqualTo("These entries add up to 5.00 hours, but the balance is 7.00 hours. The leave ledger consistency check lists this balance so it can be reviewed."));
    }

    [Test]
    public async Task U26_HistoryNotStarted_YearFull_FoldsTheNotYetItemisedLine()
    {
        AddBalance(opening: 10m, accrued: 500m, used: 0m, leaveTypeId: PersonalLeave);
        for (var i = 0; i < 500; i++)
            AddEntry(LeaveLedgerEntryType.Accrual, 1m, Utc(2026, 1, 1).AddDays(i % 300));

        var result = await CreateSut().GetMineAsync(PersonalLeave, null);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(LeaveBalanceExplanationStatus.HistoryNotStarted));
            Assert.That(result.Lines, Has.Count.EqualTo(500));
            Assert.That(result.Lines.Any(x => x.EntryType == "NotYetItemised"), Is.False);
            Assert.That(result.LinesTruncated, Is.True);
            Assert.That(result.BroughtForward, Is.EqualTo(10m));
            Assert.That(result.BroughtForwardText, Is.EqualTo("Earlier entries (1) total 10.00 days"));
            Assert.That(result.ClosingTotal, Is.EqualTo(510m));
        });
    }

    // ---------- Round 2, review C1: entries dated after the current year's end ----------

    [Test]
    public async Task C1_ResetRunEarly_CurrentViewStillEndsAtTheBalance()
    {
        // Today is 28 December 2026; the reset for 1 January 2027 has already been run (it was the first one recorded).
        _today = Utc(2026, 12, 28);
        AddReset(Utc(2027, 1, 1));
        AddBalance(opening: 0m, accrued: 0m, used: 0m, carry: 5m);
        AddEntry(LeaveLedgerEntryType.Opening, 8m, Utc(2026, 1, 1));
        AddEntry(LeaveLedgerEntryType.Forfeit, -3m, Utc(2026, 12, 31));
        AddEntry(LeaveLedgerEntryType.YearEndClose, -5m, Utc(2026, 12, 31));
        AddEntry(LeaveLedgerEntryType.CarryForward, 5m, Utc(2027, 1, 1));

        var result = await CreateSut().GetMineAsync(AnnualLeave, null);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(LeaveBalanceExplanationStatus.Ready));
            Assert.That(result.Lines.Last().EntryType, Is.EqualTo("CarryForward"));
            Assert.That(result.Lines.Last().DateText, Is.EqualTo("1 January 2027"), "labelled with its own date");
            Assert.That(result.ClosingTotal, Is.EqualTo(5m));
            Assert.That(result.ClosingTotal, Is.EqualTo(result.CurrentBalance));
        });
    }

    [Test]
    public async Task C1_ResetRunEarly_AfterEarlierResets_CurrentViewStillEndsAtTheBalance()
    {
        _today = Utc(2026, 12, 28);
        AddReset(Utc(2026, 1, 1));
        AddReset(Utc(2027, 1, 1));
        AddBalance(opening: 0m, accrued: 0m, used: 0m, carry: 5m);
        AddEntry(LeaveLedgerEntryType.CarryForward, 8m, Utc(2026, 1, 1));
        AddEntry(LeaveLedgerEntryType.Forfeit, -3m, Utc(2026, 12, 31));
        AddEntry(LeaveLedgerEntryType.YearEndClose, -5m, Utc(2026, 12, 31));
        AddEntry(LeaveLedgerEntryType.CarryForward, 5m, Utc(2027, 1, 1));

        var sut = CreateSut();
        var current = await sut.GetMineAsync(AnnualLeave, null);
        var byStart = await sut.GetMineAsync(AnnualLeave, "2026-01-01");

        Assert.Multiple(() =>
        {
            Assert.That(current.LeaveYear.Label, Is.EqualTo("1 January – 31 December 2026"));
            Assert.That(current.Lines.Select(x => x.EntryType), Is.EqualTo(new[] { "CarryForward", "Forfeit", "YearEndClose", "CarryForward" }));
            Assert.That(current.ClosingTotal, Is.EqualTo(current.CurrentBalance));
            Assert.That(byStart.LeaveYear.Value, Is.EqualTo("current"), "picking this year's start is the current view");
            Assert.That(byStart.ClosingTotal, Is.EqualTo(5m));
            Assert.That(current.LeaveYears.Select(x => x.Value), Does.Contain("2027-01-01"), "the next year can still be picked on its own");
        });
    }

    [Test]
    public async Task Round2_Before_IsRejectedWhenNotOffered()
    {
        _today = Utc(2027, 3, 1);
        AddReset(Utc(2026, 1, 1));
        AddBalance(opening: 0m, accrued: 2m, used: 0m);
        AddEntry(LeaveLedgerEntryType.Accrual, 2m, Utc(2026, 3, 31));

        var sut = CreateSut();
        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => sut.GetMineAsync(AnnualLeave, "before"));
        var current = await sut.GetMineAsync(AnnualLeave, null);

        Assert.Multiple(() =>
        {
            Assert.That(ex!.Message, Is.EqualTo("Leave year was not recognised."));
            Assert.That(current.LeaveYears.Select(x => x.Value), Has.None.EqualTo("before"));
        });
    }

    // ---------- U27: access first ----------

    [Test]
    public void U27_AccessDenied_BeforeAnyDataIsRead()
    {
        _access.Setup(x => x.EnsureCanViewEmployeeLeaveAsync(E1, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new BusinessRuleException(LeaveAccessMessages.Denied));
        var employees = new Mock<IBaseRepository<Employee>>(MockBehavior.Strict);
        var leaveTypes = new Mock<ILeaveTypeRepository>(MockBehavior.Strict);
        var balances = new Mock<ILeaveBalanceRepository>(MockBehavior.Strict);
        var ledger = new Mock<ILeaveLedgerRepository>(MockBehavior.Strict);
        var runs = new Mock<IBaseRepository<LeaveAccrualRun>>(MockBehavior.Strict);
        var linked = new Mock<ILinkedEmployeeService>(MockBehavior.Strict);
        var sut = new LeaveBalanceExplanationService(
            _access.Object, linked.Object, employees.Object, leaveTypes.Object, balances.Object, ledger.Object, runs.Object, TimeProvider.System);

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => sut.GetForEmployeeAsync(E1, AnnualLeave, "not-a-year"));

        Assert.That(ex!.Message, Is.EqualTo(LeaveAccessMessages.Denied), "403 wins over a bad leave year");
        _access.Verify(x => x.EnsureCanViewEmployeeLeaveAsync(E1, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public void U27_Me_UnlinkedUser_IsDenied()
    {
        _linked.Setup(x => x.TryGetLinkedEmployeeAsync(It.IsAny<CancellationToken>())).ReturnsAsync((Employee?)null);

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().GetMineAsync(AnnualLeave, null));

        Assert.That(ex!.Message, Is.EqualTo(LeaveAccessMessages.Denied));
    }

    [Test]
    public void U27_NotFound_AfterTheAccessCheck()
    {
        var sut = CreateSut();

        var noEmployee = Assert.ThrowsAsync<BusinessRuleException>(() => sut.GetForEmployeeAsync(999, AnnualLeave, null));
        var otherOrgType = Assert.ThrowsAsync<BusinessRuleException>(() => sut.GetForEmployeeAsync(E1, OtherOrgLeave, null));
        var noType = Assert.ThrowsAsync<BusinessRuleException>(() => sut.GetForEmployeeAsync(E1, 999, null));

        Assert.Multiple(() =>
        {
            Assert.That(noEmployee!.Message, Is.EqualTo("Employee was not found."));
            Assert.That(otherOrgType!.Message, Is.EqualTo("Leave type was not found."));
            Assert.That(noType!.Message, Is.EqualTo("Leave type was not found."));
        });
    }

    // ---------- U28: bad leave year ----------

    [TestCase("last-year")]
    [TestCase("2026-13-01")]
    [TestCase("2026-02-01")]
    [TestCase("before")]
    public void U28_UnrecognisedLeaveYear_IsABusinessRule(string leaveYear)
    {
        // No resets recorded, so "before" is not offered and 1 February is not a leave-year start.
        AddBalance(opening: 1m, accrued: 0m, used: 0m);

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().GetMineAsync(AnnualLeave, leaveYear));

        Assert.That(ex!.Message, Is.EqualTo("Leave year was not recognised."));
    }

    // ---------- U29: no ids ----------

    [Test]
    public void U29_ResponseTypes_HaveNoIdProperties()
    {
        var types = new[]
        {
            typeof(LeaveBalanceExplanationResponseModel),
            typeof(LeaveBalanceExplanationLineResponseModel),
            typeof(LeaveBalanceExplanationYearResponseModel),
        };

        var offenders = types
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => $"{t.Name}.{p.Name}"))
            .Where(name => name.EndsWith("Id", StringComparison.Ordinal)
                           || name.EndsWith("Ids", StringComparison.Ordinal)
                           || name.Contains("Json", StringComparison.Ordinal)
                           || name.Contains("RecordedAt", StringComparison.Ordinal)
                           || name.EndsWith(".Source", StringComparison.Ordinal))
            .ToList();

        Assert.That(offenders, Is.Empty);
    }

    // ---------- U30: notes ----------

    [Test]
    public async Task U30_BackfillReviewNoteIsHidden_PartialRefundNoteIsShown()
    {
        AddBalance(opening: 10m, accrued: 0m, used: 0m);
        var opening = AddEntry(LeaveLedgerEntryType.Opening, 2m, Utc(2026, 1, 1));
        opening.Note = LeaveLedgerMessages.FlaggedAcceptedNote;
        AddEntry(LeaveLedgerEntryType.Accrual, 8m, Utc(2026, 2, 28));
        AddEntry(LeaveLedgerEntryType.Taken, -8m, Utc(2026, 3, 2));
        var refund = AddEntry(LeaveLedgerEntryType.Refund, 8m, Utc(2026, 3, 9));
        refund.Note = LeaveLedgerMessages.PartialRefundNote(8m, 16m);

        var result = await CreateSut().GetMineAsync(AnnualLeave, null);

        Assert.Multiple(() =>
        {
            Assert.That(result.Lines[0].Note, Is.Null);
            Assert.That(result.Lines[3].Note, Does.StartWith("Only 8.00 of 16.00 could be restored"));
            Assert.That(result.Lines.Select(x => x.Note).Count(x => x is not null), Is.EqualTo(1));
        });
    }

    // ---------- B19: reasons, reversals and voided resets ----------

    [Test]
    public async Task B19_ReasonsShowOnManualLines_ReversedOriginalsGetANote_AndTheTotalStillEndsAtTheBalance()
    {
        _today = Utc(2026, 12, 22);
        var balance = AddBalance(opening: 76m, accrued: 0m, used: 0m);
        balance.AdjustedAmount = 7.60m;
        AddEntry(LeaveLedgerEntryType.Opening, 76m, Utc(2026, 1, 1));
        var mistake = AddEntry(LeaveLedgerEntryType.Adjustment, 76m, Utc(2026, 12, 3),
            json: $"{{\"v\":1,\"kind\":\"Adjustment\",\"recordedByEmployeeId\":{M1}}}");
        mistake.Reason = "Time in lieu for the stocktake.";
        mistake.RecordedAtUtc = Utc(2026, 12, 3, 9);
        var reversal = AddEntry(LeaveLedgerEntryType.Reversal, -76m, Utc(2026, 12, 3),
            json: $"{{\"v\":1,\"reversedEntryType\":\"Adjustment\",\"reversedAmount\":76,\"reversedRecordedAt\":\"2026-12-03\",\"recordedByEmployeeId\":{M1}}}");
        reversal.Reason = "Typed 76 instead of 7.60 hours by mistake.";
        reversal.ReversesEntryId = mistake.Id;
        reversal.RecordedAtUtc = Utc(2026, 12, 4, 9);
        var right = AddEntry(LeaveLedgerEntryType.Adjustment, 7.60m, Utc(2026, 12, 3),
            json: "{\"v\":1,\"kind\":\"Adjustment\",\"recordedByEmployeeId\":null}");
        right.Reason = "Time in lieu for the stocktake.";

        var result = await CreateSut().GetMineAsync(AnnualLeave, null);

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(LeaveBalanceExplanationStatus.Ready));
            Assert.That(result.Lines.Select(x => x.EntryType), Is.EqualTo(new[] { "Opening", "Adjustment", "Reversal", "Adjustment" }));
            Assert.That(result.Lines.Select(x => x.Reason), Is.EqualTo(new[]
            {
                null,
                "Time in lieu for the stocktake.",
                "Typed 76 instead of 7.60 hours by mistake.",
                "Time in lieu for the stocktake.",
            }));
            Assert.That(result.Lines[1].EntryLabel, Is.EqualTo("Adjusted"));
            Assert.That(result.Lines[1].Description, Is.EqualTo("Balance increased by Mia Manager."));
            Assert.That(result.Lines[1].Note, Is.EqualTo("Reversed on 4 December 2026."));
            Assert.That(result.Lines[2].Description, Is.EqualTo("Reverses the adjustment made on 3 December 2026 (+76.00 hours) by Mia Manager."));
            Assert.That(result.Lines[2].Note, Is.Null);
            Assert.That(result.Lines[3].Description, Is.EqualTo("Balance increased by a leave administrator."));
            Assert.That(result.Lines[3].Note, Is.Null);
            Assert.That(result.Lines.Select(x => x.RunningTotal), Is.EqualTo(new[] { 76m, 152m, 76m, 83.60m }));
            Assert.That(result.ClosingTotal, Is.EqualTo(result.CurrentBalance));
            Assert.That(result.CurrentBalance, Is.EqualTo(83.60m));
        });
    }

    [Test]
    public async Task B19_AReversedPartialRefund_JoinsBothNotes()
    {
        _today = Utc(2026, 12, 22);
        AddBalance(opening: 10m, accrued: 0m, used: 0m);
        AddEntry(LeaveLedgerEntryType.Opening, 2m, Utc(2026, 1, 1));
        var refund = AddEntry(LeaveLedgerEntryType.Refund, 8m, Utc(2026, 3, 9));
        refund.Note = LeaveLedgerMessages.PartialRefundNote(8m, 16m);
        // A reversal row pointing at it (only the note is under test here; refunds are never reversed from the UI).
        var reversal = AddEntry(LeaveLedgerEntryType.Reversal, -8m, Utc(2026, 3, 9));
        reversal.ReversesEntryId = refund.Id;
        reversal.RecordedAtUtc = Utc(2026, 12, 20, 9);
        AddEntry(LeaveLedgerEntryType.Adjustment, 8m, Utc(2026, 3, 9));

        var result = await CreateSut().GetMineAsync(AnnualLeave, null);

        Assert.That(result.Lines[1].Note, Is.EqualTo("Only 8.00 of 16.00 could be restored because the balance's used amount was lower (for example after a year reset). Reversed on 20 December 2026."));
    }

    [Test]
    public async Task B19_AVoidedReset_IsNotALeaveYearBoundary()
    {
        _today = Utc(2026, 12, 22);
        _runs.Add(new LeaveAccrualRun
        {
            Id = 40,
            OrganizationId = OrganizationId,
            RunKind = LeaveAccrualRunKind.YearReset,
            AsOfDate = Utc(2026, 7, 1),
            PeriodStartDate = Utc(2026, 7, 1),
            PeriodEndDate = Utc(2027, 6, 30),
            VoidedAtUtc = Utc(2026, 7, 2),
            VoidReason = "Reset used the wrong cap.",
        });
        AddBalance(opening: 5m, accrued: 0m, used: 0m);
        AddEntry(LeaveLedgerEntryType.Opening, 5m, Utc(2026, 3, 1));

        var result = await CreateSut().GetMineAsync(AnnualLeave, null);

        Assert.Multiple(() =>
        {
            Assert.That(result.LeaveYear.Label, Is.EqualTo("1 January – 31 December 2026"), "calendar years, as if the reset never happened");
            Assert.That(result.LeaveYears.Select(x => x.Value), Has.None.EqualTo("before"));
        });
    }

    // ---------- helpers ----------

    private static DateTime Utc(int year, int month, int day, int hour = 0) => new(year, month, day, hour, 0, 0, DateTimeKind.Utc);

    private void AddReset(DateTime start)
        => _runs.Add(new LeaveAccrualRun
        {
            Id = _runs.Count + 1,
            OrganizationId = OrganizationId,
            RunKind = LeaveAccrualRunKind.YearReset,
            AsOfDate = start,
            PeriodStartDate = start,
            PeriodEndDate = start.AddYears(1).AddDays(-1),
        });

    /// <summary>
    /// 2025 opening 10 (before the first reset), 2026 accrual 5, year end 15 with a cap of 5 (forfeit 10, close 5),
    /// 2027 carry forward 5 and accrual 2: a stored balance of 7.
    /// </summary>
    private void AddResetYearEntries()
    {
        AddBalance(opening: 0m, accrued: 2m, used: 0m, carry: 5m);
        AddEntry(LeaveLedgerEntryType.Opening, 10m, Utc(2025, 6, 1));
        AddEntry(LeaveLedgerEntryType.Accrual, 5m, Utc(2026, 3, 31));
        AddEntry(LeaveLedgerEntryType.Forfeit, -10m, Utc(2026, 12, 31));
        AddEntry(LeaveLedgerEntryType.YearEndClose, -5m, Utc(2026, 12, 31));
        AddEntry(LeaveLedgerEntryType.CarryForward, 5m, Utc(2027, 1, 1));
        AddEntry(LeaveLedgerEntryType.Accrual, 2m, Utc(2027, 1, 31));
    }

    private LeaveBalance AddBalance(
        decimal opening,
        decimal accrued,
        decimal used,
        decimal carry = 0m,
        int leaveTypeId = AnnualLeave,
        int id = BalanceId)
    {
        var balance = new LeaveBalance
        {
            Id = id,
            OrganizationId = OrganizationId,
            EmployeeId = E1,
            LeaveTypeId = leaveTypeId,
            OpeningBalance = opening,
            AccruedAmount = accrued,
            UsedAmount = used,
            CarryForwardAmount = carry,
            BalanceAsOfUtc = Utc(2026, 11, 30),
        };
        _balances.Add(balance);
        return balance;
    }

    private LeaveLedgerEntry AddEntry(
        LeaveLedgerEntryType type,
        decimal amount,
        DateTime date,
        long? id = null,
        (DateTime Start, DateTime End)? period = null,
        string? json = null,
        int balanceId = BalanceId)
    {
        var entry = new LeaveLedgerEntry
        {
            Id = id ?? _nextEntryId,
            OrganizationId = OrganizationId,
            LeaveBalanceId = balanceId,
            EmployeeId = E1,
            LeaveTypeId = AnnualLeave,
            EntryType = type,
            Amount = amount,
            EffectiveDate = date,
            RecordedAtUtc = date,
            Source = LeaveLedgerSource.Backfill,
            PeriodStartDate = period?.Start,
            PeriodEndDate = period?.End,
            InputsJson = json,
        };
        _nextEntryId = Math.Max(_nextEntryId, entry.Id) + 1;
        _ledger.Entries.Add(entry);
        return entry;
    }
}
