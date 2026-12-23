using EMS.Application.DTOs.Compliance;
using EMS.Application.Services.Compliance;
using EMS.Application.Services.Employees;
using EMS.Application.Services.Leave;
using EMS.Application.UnitTests.Leave;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using Microsoft.Extensions.Logging;
using MockQueryable;
using Moq;
using Pukar.Shared;
using static EMS.Application.UnitTests.Compliance.ComplianceTestData;

namespace EMS.Application.UnitTests.Compliance;

/// <summary>B20 §6 (AC-39 to AC-49, AC-52): the "Manual leave changes" audit view.</summary>
public sealed class LeaveChangeAuditServiceTests
{
    private const int Priya = 301, ArchivedOnly = 302, EmailOnly = 303, Nobody = 304, BothRecords = 305;
    private const string AdjustmentReason = "Missed accrual in March, see ticket";

    private readonly List<LeaveLedgerEntry> _entries = [];
    private readonly List<LeaveAccrualRun> _runs = [];
    private readonly List<Employee> _employees = [];
    private readonly List<LeaveType> _leaveTypes = [];
    private readonly List<IReadOnlyList<int>> _gatewayCalls = [];
    private readonly RecordingLogger _logger = new();
    private LeaveLedgerEntry _opening = null!;
    private LeaveType _annual = null!;

    [SetUp]
    public void Seed()
    {
        // NUnit runs every test on one instance of the class, so each test starts from empty lists.
        _entries.Clear();
        _runs.Clear();
        _employees.Clear();
        _leaveTypes.Clear();
        _gatewayCalls.Clear();
        _logger.Messages.Clear();

        _annual = NewLeaveType(1, "Annual leave");
        var otherType = NewLeaveType(2, "Annual leave", organizationId: OtherOrg);
        _leaveTypes.AddRange([_annual, otherType]);

        var sam = Emp(10, "Sam");
        sam.LastName = "Lee";
        sam.EmployeeNumber = "E-SAM";
        var priya = Emp(11, "Priya", key: Key(Priya));
        priya.LastName = "Shah";
        var oldRecord = Emp(12, "Older", archived: true, key: Key(ArchivedOnly));
        oldRecord.ArchivedAtUtc = Utc(2025, 1, 1);
        var newRecord = Emp(13, "Newer", archived: true, key: Key(ArchivedOnly));
        newRecord.ArchivedAtUtc = Utc(2026, 1, 1);
        var archivedTwin = Emp(14, "Archived", archived: true, key: Key(BothRecords));
        var currentTwin = Emp(15, "Current", key: Key(BothRecords));
        var otherEmployee = Emp(16, "Other", organizationId: OtherOrg);
        _employees.AddRange([sam, priya, oldRecord, newRecord, archivedTwin, currentTwin, otherEmployee]);

        var samAnnual = NewBalance(1, sam, _annual);
        var otherBalance = NewBalance(2, otherEmployee, otherType);

        var adjustment = NewEntry(samAnnual, Priya, 2m, Utc(2026, 12, 20, 10, 15), reason: AdjustmentReason);
        adjustment.EffectiveDate = Utc(2026, 12, 1);
        _opening = NewEntry(samAnnual, ArchivedOnly, 5m, Utc(2026, 12, 18), LeaveLedgerEntryType.ManualOpening);
        var reversal = NewEntry(samAnnual, EmailOnly, -5m, Utc(2026, 12, 19), LeaveLedgerEntryType.Reversal, LeaveLedgerSource.ManualReversal, _opening.Id);
        _entries.AddRange(
        [
            adjustment,
            _opening,
            reversal,
            NewEntry(samAnnual, Nobody, 1m, Utc(2026, 12, 15)),
            NewEntry(samAnnual, BothRecords, 1m, Utc(2026, 12, 14)),
            NewEntry(samAnnual, Priya, 1m, Utc(2026, 12, 21), LeaveLedgerEntryType.Accrual, LeaveLedgerSource.AccrualRun),
            NewEntry(samAnnual, Priya, -1m, Utc(2026, 12, 21), LeaveLedgerEntryType.Reversal, LeaveLedgerSource.RunVoid, 1),
            NewEntry(samAnnual, Priya, 1m, Now.AddDays(-40)),
            NewEntry(otherBalance, Priya, 1m, Utc(2026, 12, 20)),
        ]);

        _runs.AddRange(
        [
            Run(1, Org, _annual, LeaveAccrualRunKind.Accrual, Utc(2026, 11, 1), Utc(2026, 11, 30), Utc(2026, 12, 21), Priya),
            Run(2, Org, null, LeaveAccrualRunKind.YearReset, Utc(2027, 1, 1), Utc(2027, 12, 31), Utc(2026, 12, 17), ArchivedOnly),
            Run(3, Org, _annual, LeaveAccrualRunKind.Accrual, Utc(2026, 10, 1), Utc(2026, 10, 31), null, null),
            Run(4, OtherOrg, otherType, LeaveAccrualRunKind.Accrual, Utc(2026, 11, 1), Utc(2026, 11, 30), Utc(2026, 12, 20), Priya),
        ]);
    }

    [Test]
    public async Task NoFilters_ShowsTheLast30Days_NewestFirst_OneRowPerVoidedRun()
    {
        var page = await Service().GetPageAsync(Query());

        Assert.Multiple(() =>
        {
            Assert.That(page.Items.Select(x => x.KindLabel), Is.EqualTo(new[]
            {
                "Run voided", "Adjustment", "Reversal", "Opening balance", "Run voided", "Adjustment", "Adjustment",
            }));
            Assert.That(page.TotalCount, Is.EqualTo(7));
            Assert.That(page.Page, Is.EqualTo(1));
            Assert.That(page.PageSize, Is.EqualTo(50));
            Assert.That(page.IsCapped, Is.False);
            Assert.That(page.CapMessage, Is.Null);
        });
    }

    [Test]
    public async Task AdjustmentRow_ShowsEveryField()
    {
        var page = await Service().GetPageAsync(Query());
        var row = page.Items[1];

        Assert.Multiple(() =>
        {
            Assert.That(row.KindLabel, Is.EqualTo("Adjustment"));
            Assert.That(row.WhenText, Is.EqualTo("20 December 2026, 10:15 (UTC)"));
            Assert.That(row.RecordedByName, Is.EqualTo("Priya Shah"));
            Assert.That(row.EmployeeName, Is.EqualTo("Sam Lee"));
            Assert.That(row.EmployeeNumber, Is.EqualTo("E-SAM"));
            Assert.That(row.LeaveTypeName, Is.EqualTo("Annual leave"));
            Assert.That(row.AmountText, Is.EqualTo("+2.00 days"));
            Assert.That(row.EffectiveDateText, Is.EqualTo("1 December 2026"));
            Assert.That(row.Reason, Is.EqualTo(AdjustmentReason));
            Assert.That(row.Note, Is.Null);
        });
    }

    [Test]
    public async Task ReversalRow_HasTheNote()
    {
        var page = await Service().GetPageAsync(Query());

        var reversal = page.Items.Single(x => x.KindLabel == "Reversal");
        Assert.That(reversal.Note, Is.EqualTo("Reverses a change recorded on 18 December 2026"));
        Assert.That(reversal.AmountText, Is.EqualTo("-5.00 days"));
    }

    [Test]
    public async Task VoidRows_AccrualAndYearReset()
    {
        var page = await Service().GetPageAsync(Query(kind: "void"));

        Assert.That(page.Items, Has.Count.EqualTo(2));
        var accrual = page.Items[0];
        var reset = page.Items[1];
        Assert.Multiple(() =>
        {
            Assert.That(accrual.KindLabel, Is.EqualTo("Run voided"));
            Assert.That(accrual.EmployeeName, Is.EqualTo("Everyone in the run"));
            Assert.That(accrual.EmployeeNumber, Is.Null);
            Assert.That(accrual.LeaveTypeName, Is.EqualTo("Annual leave"));
            Assert.That(accrual.EffectiveDateText, Is.EqualTo("Accrual for 1–30 November 2026"));
            Assert.That(accrual.RecordedByName, Is.EqualTo("Priya Shah"));
            Assert.That(accrual.Reason, Is.EqualTo("Run 1 used the wrong rate."));
            Assert.That(accrual.AmountText, Is.Null);
            Assert.That(reset.LeaveTypeName, Is.EqualTo("All leave types"));
            Assert.That(reset.EffectiveDateText, Is.EqualTo("Year reset from 1 January 2027"));
        });
    }

    [Test]
    public async Task PersonNames_FollowTheFourSteps_WithOneGatewayCall()
    {
        var page = await Service().GetPageAsync(Query(kind: "manual"));
        var byKind = page.Items.Select(x => x.RecordedByName).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(byKind, Is.EqualTo(new[] { "Priya Shah", "admin303@example.test", "Newer Tester", "Unknown user", "Current Tester" }));
            Assert.That(_gatewayCalls, Has.Count.EqualTo(1));
            Assert.That(_gatewayCalls[0], Is.EquivalentTo(new[] { EmailOnly, Nobody }));
            Assert.That(page.Items.Any(x => x.RecordedByName.Contains("User #", StringComparison.Ordinal)), Is.False);
        });
    }

    [TestCase("all", 7)]
    [TestCase("manual", 5)]
    [TestCase("opening", 1)]
    [TestCase("adjustment", 3)]
    [TestCase("reversal", 1)]
    [TestCase("void", 2)]
    [TestCase(" Manual ", 5)]
    public async Task KindFilter(string kind, int expected)
        => Assert.That((await Service().GetPageAsync(Query(kind: kind))).TotalCount, Is.EqualTo(expected));

    [Test]
    public async Task LeaveTypeFilter_LeavesOutYearResetVoids()
    {
        var page = await Service().GetPageAsync(Query(leaveTypeId: _annual.Id));

        Assert.That(page.TotalCount, Is.EqualTo(6));
        Assert.That(page.Items.Any(x => x.LeaveTypeName == "All leave types"), Is.False);
    }

    [Test]
    public async Task RecordedByFilter_MatchesChangesAndVoids()
    {
        var page = await Service().GetPageAsync(Query(recordedBy: Priya));

        Assert.That(page.Items.Select(x => x.KindLabel), Is.EqualTo(new[] { "Run voided", "Adjustment" }));
    }

    [TestCase("sam")]
    [TestCase("  LEE ")]
    [TestCase("Sam Lee")]
    [TestCase("e-sam")]
    public async Task EmployeeSearch_MatchesTheBalanceEmployee_AndLeavesOutEveryVoid(string search)
    {
        var page = await Service().GetPageAsync(Query(search: search));

        Assert.That(page.TotalCount, Is.EqualTo(5));
        Assert.That(page.Items.Any(x => x.KindLabel == "Run voided"), Is.False);
    }

    [Test]
    public async Task DateFilter_IsInclusiveByRecordedDate()
    {
        var page = await Service().GetPageAsync(Query(from: Utc(2026, 12, 17), to: Utc(2026, 12, 19)));

        Assert.That(page.Items.Select(x => x.KindLabel), Is.EqualTo(new[] { "Reversal", "Opening balance", "Run voided" }));
    }

    [Test]
    public async Task Paging_SecondPage()
    {
        var page = await Service().GetPageAsync(Query(page: 2, pageSize: 3));

        Assert.Multiple(() =>
        {
            Assert.That(page.Items.Select(x => x.KindLabel), Is.EqualTo(new[] { "Opening balance", "Run voided", "Adjustment" }));
            Assert.That(page.TotalCount, Is.EqualTo(7));
        });
    }

    [Test]
    public async Task OtherOrganizations_NeverAppear()
    {
        var page = await Service().GetPageAsync(Query(from: Utc(2026, 12, 20), to: Utc(2026, 12, 20)));

        Assert.That(page.TotalCount, Is.EqualTo(1), "only org 1's adjustment of 20 December");
    }

    [TestCase("2026-12-20", "2026-12-19", ComplianceMessages.FromAfterTo)]
    [TestCase("2026-12-20", "2026-12-24", ComplianceMessages.ToInFuture)]
    [TestCase("2025-12-21", "2026-12-23", "The dates can be at most 366 days apart.")]
    public void BadDates_AreRefused(string from, string to, string message)
    {
        var query = Query(from: DateTime.Parse(from, System.Globalization.CultureInfo.InvariantCulture), to: DateTime.Parse(to, System.Globalization.CultureInfo.InvariantCulture));

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => Service().GetPageAsync(query));
        Assert.That(ex!.Message, Is.EqualTo(message));
    }

    [Test]
    public async Task ExactlyThe366DayRange_IsAllowed()
        => Assert.That((await Service().GetPageAsync(Query(from: Utc(2025, 12, 22), to: Utc(2026, 12, 23)))).TotalCount, Is.GreaterThan(0));

    [TestCase(1, 101, "Page size must be between 1 and 100.")]
    [TestCase(1, 0, "Page size must be between 1 and 100.")]
    [TestCase(0, 50, ComplianceMessages.PageTooSmall)]
    [TestCase(21, 50, ComplianceMessages.NarrowTheDates)]
    [TestCase(11, 100, ComplianceMessages.NarrowTheDates)]
    public void BadPaging_IsRefused(int page, int pageSize, string message)
    {
        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => Service().GetPageAsync(Query(page: page, pageSize: pageSize)));
        Assert.That(ex!.Message, Is.EqualTo(message));
    }

    [TestCase(20, 50)]
    [TestCase(10, 100)]
    public async Task PagingAtTheCap_IsAllowed(int page, int pageSize)
        => Assert.That((await Service().GetPageAsync(Query(page: page, pageSize: pageSize))).Items, Is.Empty);

    [TestCase("x", ComplianceMessages.EmployeeSearchLength)]
    [TestCase("bogus-kind", ComplianceMessages.UnknownKind)]
    public void BadSearchOrKind_IsRefused(string value, string message)
    {
        var query = message == ComplianceMessages.UnknownKind ? Query(kind: value) : Query(search: value);

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => Service().GetPageAsync(query));
        Assert.That(ex!.Message, Is.EqualTo(message));
    }

    [Test]
    public async Task MoreThan1000Rows_IsCapped()
    {
        var balance = _entries[0].LeaveBalance;
        _entries.AddRange(Enumerable.Range(0, 1000).Select(i => NewEntry(balance, Priya, 1m, Utc(2026, 12, 1).AddMinutes(i))));

        var page = await Service().GetPageAsync(Query());

        Assert.Multiple(() =>
        {
            Assert.That(page.TotalCount, Is.EqualTo(1007));
            Assert.That(page.IsCapped, Is.True);
            Assert.That(page.CapMessage, Is.EqualTo("Showing the newest 1,000 changes. Narrow the dates to see older ones."));
            Assert.That(page.Items, Has.Count.EqualTo(50));
        });
    }

    [Test]
    public void Items_HoldNoIds()
    {
        var names = typeof(LeaveChangeAuditItemResponseModel).GetProperties().Select(p => p.Name).ToList();

        Assert.That(names.Where(n => n.EndsWith("Id", StringComparison.Ordinal) || n.EndsWith("Ids", StringComparison.Ordinal)), Is.Empty);
    }

    [Test]
    public async Task Logs_HoldCountsAndFilters_NeverReasons()
    {
        await Service().GetPageAsync(Query());

        Assert.That(_logger.Messages, Is.Not.Empty);
        Assert.That(_logger.Messages.Any(m => m.Contains("Missed accrual", StringComparison.Ordinal) || m.Contains("wrong rate", StringComparison.Ordinal)), Is.False);
    }

    [Test]
    public void NotAnAdmin_IsDenied()
    {
        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => Service(isAdmin: false).GetPageAsync(Query()));
        Assert.That(ex!.Message, Is.EqualTo(ComplianceMessages.Denied));
        Assert.ThrowsAsync<BusinessRuleException>(() => Service(isAdmin: false).GetOptionsAsync(Org, null, null));
    }

    [Test]
    public void UnknownOrganization_IsNotFound()
    {
        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => Service().GetPageAsync(new LeaveChangeAuditQueryModel { OrganizationId = 99 }));
        Assert.That(ex!.Message, Is.EqualTo(ComplianceMessages.OrganizationNotFound));
    }

    [Test]
    public async Task Options_ListThePeopleByName_AndTheOrganizationsLeaveTypes()
    {
        var options = await Service().GetOptionsAsync(Org, null, null);

        Assert.Multiple(() =>
        {
            Assert.That(options.People.Select(x => x.Label), Is.EqualTo(new[]
            {
                "admin303@example.test", "Current Tester", "Newer Tester", "Priya Shah", "Unknown user",
            }));
            Assert.That(options.People.Single(x => x.Label == "Priya Shah").Value, Is.EqualTo(Priya));
            Assert.That(options.LeaveTypes.Select(x => x.Label), Is.EqualTo(new[] { "Annual leave" }));
        });
    }

    private static LeaveChangeAuditQueryModel Query(
        string? kind = null,
        int? leaveTypeId = null,
        int? recordedBy = null,
        string? search = null,
        DateTime? from = null,
        DateTime? to = null,
        int page = 1,
        int pageSize = 50)
        => new()
        {
            OrganizationId = Org,
            Kind = kind,
            LeaveTypeId = leaveTypeId,
            RecordedByUserId = recordedBy,
            EmployeeSearch = search,
            From = from,
            To = to,
            Page = page,
            PageSize = pageSize,
        };

    private LeaveChangeAuditService Service(bool isAdmin = true)
    {
        var access = new Mock<ILeaveAdminAccessService>();
        access.Setup(a => a.IsAdminAsync(It.IsAny<CancellationToken>())).ReturnsAsync(isAdmin);
        var leaveTypes = new Mock<ILeaveTypeRepository>();
        leaveTypes.Setup(r => r.GetQueryable()).Returns(() => _leaveTypes.BuildMock());
        var gateway = new Mock<IEmployeeUserManagementGateway>();
        gateway.Setup(g => g.GetUsersByIdsAsync(It.IsAny<IReadOnlyList<int>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyList<int> ids, CancellationToken _) =>
            {
                _gatewayCalls.Add(ids.ToList());
                IReadOnlyDictionary<int, EmployeeLinkedUserSnapshot> users = ids.Contains(EmailOnly)
                    ? new Dictionary<int, EmployeeLinkedUserSnapshot> { [EmailOnly] = new() { Id = EmailOnly, Email = "admin303@example.test" } }
                    : new Dictionary<int, EmployeeLinkedUserSnapshot>();
                return users;
            });

        return new LeaveChangeAuditService(
            access.Object,
            Repository(new List<Organization> { new() { Id = Org, Name = "Org" }, new() { Id = OtherOrg, Name = "Other" } }).Object,
            Ledger(_entries),
            Repository(_runs).Object,
            Repository(_employees).Object,
            leaveTypes.Object,
            gateway.Object,
            new FixedTimeProvider(Now),
            _logger);
    }

    private static LeaveAccrualRun Run(
        int id,
        int organizationId,
        LeaveType? leaveType,
        LeaveAccrualRunKind kind,
        DateTime start,
        DateTime end,
        DateTime? voidedAt,
        int? voidedBy)
        => new()
        {
            Id = id,
            OrganizationId = organizationId,
            LeaveTypeId = leaveType?.Id,
            LeaveType = leaveType,
            RunKind = kind,
            PeriodStartDate = start,
            PeriodEndDate = end,
            AsOfDate = start,
            CompletedAtUtc = start,
            RecordsLedgerEntries = true,
            VoidedAtUtc = voidedAt,
            VoidedByUserId = voidedBy,
            VoidReason = voidedAt is null ? null : $"Run {id} used the wrong rate.",
        };

    private sealed class RecordingLogger : ILogger<LeaveChangeAuditService>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Messages.Add(formatter(state, exception));
    }
}
