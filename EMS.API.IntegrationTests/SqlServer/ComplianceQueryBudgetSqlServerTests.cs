using System.Globalization;
using System.Net;
using System.Text.Json;
using EMS.API.IntegrationTests.Harness;
using EMS.Application.Services.Compliance;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EMS.API.IntegrationTests.SqlServer;

/// <summary>
/// B20 S1 and S2 on a real SQL Server (AC-50, AC-55). Two organisations hold the same rows, one at 1× and one at 10×.
/// Every check runs against both with a command-counting interceptor: the number of commands per check is the same and
/// within the §10 budget (2 for the accrual check, 1 for every other; the User Management lookup of the login check
/// goes to the other database and is not counted), and every count is exactly ten times larger. This also proves each
/// query translates on SQL Server (the identity-key joins, GroupBy, Sum of Abs and the EXISTS filters). Then the audit
/// view sends the same number of commands for a page of 3 and a page of 30.
/// </summary>
public sealed class ComplianceQueryBudgetSqlServerTests : SqlServerTestFixture
{
    private static int _nextKey = 760_000;

    private CommandCountingInterceptor? _counter;
    private SeededOrganization _small = null!;
    private SeededOrganization _large = null!;

    private CommandCountingInterceptor Counter => _counter ?? throw new InvalidOperationException("The counter was not created.");

    /// <summary>The §10 budget for the checks this seed knows. A check not listed here may use one query (round 2, D1).</summary>
    private static readonly IReadOnlyDictionary<string, int> Budgets = new Dictionary<string, int>
    {
        ["leave-accrual-missed"] = 2,
    };

    /// <summary>The checks this seed gives something to count (each ten times more at 10×). Others are only budget-checked.</summary>
    private static readonly HashSet<string> Seeded =
    [
        "employees-without-manager", "documents-expiring-soon", "documents-expired", "leave-accrual-missed",
        "leave-requests-waiting", "employees-without-login", "employees-login-disabled", "onboarding-tasks-overdue",
        "leave-adjustments-reciprocal", "leave-adjustments-many", "leave-adjustments-large",
    ];

    // Round 2 (Tester D1): a throwaway check registered in this test host only, in no list above, proves a new check
    // needs no edit here.
    protected override void ConfigureTestServices(IServiceCollection services)
        => services.AddScoped<IComplianceCheck, ThrowawayCheck>();

    protected override IReadOnlyList<IInterceptor> CreateAppInterceptors(string appConnectionString)
    {
        _counter = new CommandCountingInterceptor();
        return [_counter];
    }

    [OneTimeSetUp]
    public async Task SeedAsync()
    {
        _small = await SeedOrganizationAsync("B20 Budget 1x", 1);
        _large = await SeedOrganizationAsync("B20 Budget 10x", 10);
    }

    [Test]
    public async Task S1_EveryCheck_SendsTheSameCommandsAt1xAnd10x_WithinTheBudget()
    {
        var small = await RunChecksAsync(_small.Id);
        var large = await RunChecksAsync(_large.Id);
        var report = string.Join("; ", small.Select(x => $"{x.Key}: {x.Value.Commands}/{large[x.Key].Commands} commands, counts {x.Value.Count}/{large[x.Key].Count}"));
        TestContext.Progress.WriteLine(report);

        Assert.Multiple(() =>
        {
            Assert.That(small.Keys, Is.EquivalentTo(large.Keys));
            Assert.That(small.ContainsKey(ThrowawayCheck.CheckKey), Is.True, "the throwaway check ran too");
            foreach (var (key, result) in small)
            {
                var budget = Budgets.GetValueOrDefault(key, 1);
                Assert.That(large[key].Commands, Is.EqualTo(result.Commands), $"{key}: the commands grew with the data. {report}");
                Assert.That(result.Commands, Is.LessThanOrEqualTo(budget), $"{key}: over the §10 budget. {report}");
                if (!Seeded.Contains(key))
                    continue;
                Assert.That(result.Count, Is.GreaterThan(0), $"{key}: the seed should give it something to count. {report}");
                Assert.That(large[key].Count, Is.EqualTo(result.Count * 10), $"{key}: the count should scale with the seed. {report}");
            }
        });
    }

    [Test]
    public async Task S2_AuditView_SendsTheSameCommandsForAPageOf3AndOf30()
    {
        var empty = await CountAuditRequestAsync(3, "&kind=void&employeeSearch=nobody-matches", expectReversal: false);
        var three = await CountAuditRequestAsync(3);
        var thirty = await CountAuditRequestAsync(30);
        TestContext.Progress.WriteLine(
            $"Audit view: {empty.Commands} commands for no rows, {three.Commands} for {three.Rows} rows, {thirty.Commands} for {thirty.Rows} rows.");

        Assert.Multiple(() =>
        {
            Assert.That(empty.Rows, Is.EqualTo(0));
            Assert.That(three.Rows, Is.EqualTo(3));
            Assert.That(thirty.Rows, Is.EqualTo(30));
            Assert.That(thirty.Commands, Is.EqualTo(three.Commands));
            // Round 2 (Tester O1): an empty page runs the organisation check, 2 counts and 2 page queries (5); a page with
            // rows adds at most the people's names and the reversed entries' dates, so at most 7 database round trips.
            Assert.That(three.Commands - empty.Commands, Is.LessThanOrEqualTo(2), "names and reversed dates only");
        });
    }

    private async Task<Dictionary<string, (int Commands, int Count)>> RunChecksAsync(int organizationId)
    {
        using var scope = Factory.Services.CreateScope();
        var options = scope.ServiceProvider.GetRequiredService<IOptions<ComplianceCheckOptions>>().Value;
        var now = DateTime.UtcNow;
        var context = new ComplianceCheckContext(organizationId, now, now.Date, options);
        var results = new Dictionary<string, (int, int)>();
        foreach (var check in scope.ServiceProvider.GetServices<IComplianceCheck>().OrderBy(x => x.SortOrder))
        {
            Counter.Reset();
            var outcome = await check.RunAsync(context, CancellationToken.None);
            results[check.Key] = (Counter.Count, outcome.Count);
        }

        return results;
    }

    private async Task<(int Commands, int Rows)> CountAuditRequestAsync(int pageSize, string extra = "", bool expectReversal = true)
    {
        using var client = Factory.CreateClientAs(TestUsers.Admin);
        Counter.Reset();
        using var response = await client.GetAsync($"/api/Compliance/leave-changes?organizationId={_large.Id}&pageSize={pageSize}{extra}");
        var commands = Counter.Count;
        var body = await response.Content.ReadAsStringAsync();
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
        using var json = JsonDocument.Parse(body);
        var items = json.RootElement.GetProperty("items");
        if (expectReversal)
            Assert.That(items.EnumerateArray().Any(x => x.GetProperty("kindLabel").GetString() == "Reversal"), Is.True, "the page holds a reversal");
        return (commands, items.GetArrayLength());
    }

    /// <summary>
    /// <paramref name="scale"/> copies of one group: a manager M and report R (both linked to numeric logins with no
    /// User Management user), N with no manager and no login, P (Preboarding, no login), D1 (a key that is not a number),
    /// D2 (a numeric key with no user); a document expiring soon and one expired; a leave type with no accrual run, one
    /// with a live run for the last month and a voided run; a waiting leave request; an overdue onboarding task; M and R
    /// adding leave to each other, M making 23 manual changes including 10 days and 80 hours; one reversal.
    /// </summary>
    private async Task<SeededOrganization> SeedOrganizationAsync(string label, int scale)
    {
        var organization = await Seed.AddOrganizationAsync(label);
        var now = DateTime.UtcNow;
        var lastMonth = ComplianceRules.LastCompletedAccrualPeriod(AccrualFrequency.Monthly, now.Date);
        var groups = new List<(LeaveBalance Manager, LeaveBalance Report, LeaveBalance ReportHours, int ManagerUser, int ReportUser)>();

        await Factory.ChangeDatabaseAsync(db =>
        {
            var suffix = Guid.NewGuid().ToString("N")[..6];
            var documentType = new DocumentType { Name = $"B20 Visa {suffix}", IsActive = true };
            var template = new OnboardingChecklistTemplate
            {
                OrganizationId = organization.Id,
                Name = $"B20 Onboarding {suffix}",
                IsActive = true,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            };
            db.DocumentTypes.Add(documentType);
            db.OnboardingChecklistTemplates.Add(template);

            for (var i = 0; i < scale; i++)
            {
                var tag = $"{suffix}-{i}";
                var managerUser = NextKey();
                var reportUser = NextKey();
                var m = NewEmployee(organization.Id, $"M{tag}", EmploymentStatus.Active, Key(managerUser), now);
                var r = NewEmployee(organization.Id, $"R{tag}", EmploymentStatus.Active, Key(reportUser), now);
                r.Manager = m;
                var n = NewEmployee(organization.Id, $"N{tag}", EmploymentStatus.Active, null, now);
                var p = NewEmployee(organization.Id, $"P{tag}", EmploymentStatus.Preboarding, null, now);
                p.Manager = m;
                var d1 = NewEmployee(organization.Id, $"D1{tag}", EmploymentStatus.Active, $"not-a-number-{tag}", now);
                var d2 = NewEmployee(organization.Id, $"D2{tag}", EmploymentStatus.Active, Key(NextKey()), now);
                db.Employees.AddRange(m, r, n, p, d1, d2);

                db.Documents.Add(NewDocument(documentType, r, now.Date.AddDays(5), tag, now));
                db.Documents.Add(NewDocument(documentType, r, now.Date.AddDays(-5), tag + "x", now));

                var days = NewLeaveType(organization.Id, $"Days {tag}", LeaveUnit.Days, now);
                var hours = NewLeaveType(organization.Id, $"Hours {tag}", LeaveUnit.Hours, now);
                var accrued = NewLeaveType(organization.Id, $"Accrued {tag}", LeaveUnit.Days, now);
                db.LeaveTypes.AddRange(days, hours, accrued);
                db.LeavePolicyRules.Add(NewRule(organization.Id, days, now));
                db.LeavePolicyRules.Add(NewRule(organization.Id, accrued, now));
                db.LeaveAccrualRuns.Add(NewRun(organization.Id, accrued, lastMonth.Start, lastMonth.End, voided: false, managerUser, now));
                db.LeaveAccrualRuns.Add(NewRun(organization.Id, accrued, lastMonth.Start.AddMonths(-1), lastMonth.Start.AddDays(-1), voided: true, managerUser, now));

                db.LeaveRequests.Add(new LeaveRequest
                {
                    OrganizationId = organization.Id,
                    Employee = r,
                    LeaveType = days,
                    StartDateUtc = now.Date.AddDays(40),
                    EndDateUtc = now.Date.AddDays(40),
                    Unit = LeaveUnit.Days,
                    RequestedAmount = 1m,
                    Reason = "B20 seed",
                    Status = LeaveRequestStatus.Pending,
                    SubmittedAtUtc = now.AddDays(-10),
                    CreatedAtUtc = now.AddDays(-10),
                    UpdatedAtUtc = now.AddDays(-10),
                });

                var checklist = new EmployeeOnboardingChecklist { Employee = r, Template = template, GeneratedAtUtc = now };
                db.EmployeeOnboardingChecklists.Add(checklist);
                db.TaskItems.Add(new TaskItem
                {
                    Employee = r,
                    OrganizationId = organization.Id,
                    Title = $"B20 task {tag}",
                    Status = TaskWorkflowStatus.Assigned,
                    AssignedAtUtc = now.AddDays(-5),
                    DueAtUtc = now.AddDays(-2),
                    EmployeeOnboardingChecklist = checklist,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now,
                });

                var managerBalance = NewBalance(organization.Id, m, days, now);
                var reportBalance = NewBalance(organization.Id, r, days, now);
                var reportHours = NewBalance(organization.Id, r, hours, now);
                db.LeaveBalances.AddRange(managerBalance, reportBalance, reportHours);
                groups.Add((managerBalance, reportBalance, reportHours, managerUser, reportUser));
            }

            return Task.CompletedTask;
        });

        // Ledger entries name their employee and leave type by id only (no navigation), so they are added once the
        // balances have their ids. The first entry of each group is kept, to be reversed.
        var firstEntries = new List<LeaveLedgerEntry>();
        await Factory.ChangeDatabaseAsync(db =>
        {
            foreach (var group in groups)
            {
                var first = NewEntry(group.Report, group.ManagerUser, 1m, LeaveLedgerEntryType.Adjustment, now.AddDays(-1));
                firstEntries.Add(first);
                db.LeaveLedgerEntries.AddRange(
                    first,
                    NewEntry(group.Manager, group.ReportUser, 1m, LeaveLedgerEntryType.Adjustment, now.AddDays(-1)),
                    NewEntry(group.Report, group.ManagerUser, 10m, LeaveLedgerEntryType.Adjustment, now.AddDays(-1)),
                    NewEntry(group.ReportHours, group.ManagerUser, 80m, LeaveLedgerEntryType.ManualOpening, now.AddDays(-1)));
                for (var j = 0; j < 20; j++)
                    db.LeaveLedgerEntries.Add(NewEntry(group.Report, group.ManagerUser, 1m, LeaveLedgerEntryType.Adjustment, now.AddDays(-2).AddMinutes(j)));
            }

            return Task.CompletedTask;
        });

        // The reversals need the ids SQL Server gave the entries they reverse.
        await Factory.ChangeDatabaseAsync(db =>
        {
            foreach (var original in firstEntries)
            {
                db.LeaveLedgerEntries.Add(new LeaveLedgerEntry
                {
                    OrganizationId = original.OrganizationId,
                    LeaveBalanceId = original.LeaveBalanceId,
                    EmployeeId = original.EmployeeId,
                    LeaveTypeId = original.LeaveTypeId,
                    EntryType = LeaveLedgerEntryType.Reversal,
                    Source = LeaveLedgerSource.ManualReversal,
                    Amount = -original.Amount,
                    EffectiveDate = original.EffectiveDate,
                    RecordedAtUtc = now,
                    RecordedByUserId = original.RecordedByUserId,
                    ReversesEntryId = original.Id,
                    Reason = "B20 seed: reversed the first change.",
                });
            }

            return Task.CompletedTask;
        });

        return organization;
    }

    private static int NextKey() => Interlocked.Increment(ref _nextKey);

    private static string Key(int userId) => userId.ToString(CultureInfo.InvariantCulture);

    private static Employee NewEmployee(int organizationId, string label, EmploymentStatus status, string? key, DateTime now) => new()
    {
        OrganizationId = organizationId,
        EmployeeNumber = $"B20-{label}",
        FirstName = label,
        LastName = "Budget",
        Email = $"{label.ToLowerInvariant()}@ems-tests.invalid",
        DateOfBirth = new DateTime(1990, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        DateJoined = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        EmploymentStatus = status,
        IsActive = true,
        ExternalIdentityKey = key,
        CreatedAtUtc = now,
        UpdatedAtUtc = now,
    };

    private static Document NewDocument(DocumentType type, Employee owner, DateTime expiry, string tag, DateTime now)
    {
        var document = new Document
        {
            DocumentType = type,
            Name = $"B20 document {tag}",
            ExpiryDate = expiry,
            FileKind = DocumentFileKind.Pdf,
            OriginalFileName = $"b20-{tag}.pdf",
            ContentType = "application/pdf",
            StoredRelativePath = $"Employee/unassigned/Documents/b20-{tag}.pdf",
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        document.EmployeeDocuments.Add(new EmployeeDocument { Employee = owner, IsActive = true, CreatedAtUtc = now, UpdatedAtUtc = now });
        return document;
    }

    private static LeaveType NewLeaveType(int organizationId, string name, LeaveUnit unit, DateTime now) => new()
    {
        OrganizationId = organizationId,
        Name = name,
        Unit = unit,
        IsActive = true,
        CreatedAtUtc = now,
        UpdatedAtUtc = now,
    };

    private static LeavePolicyRule NewRule(int organizationId, LeaveType type, DateTime now) => new()
    {
        OrganizationId = organizationId,
        LeaveType = type,
        AccrualRatePerPeriod = 1m,
        AccrualFrequency = AccrualFrequency.Monthly,
        IsActive = true,
        EffectiveFromDateUtc = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        CreatedAtUtc = now,
        UpdatedAtUtc = now,
    };

    private static LeaveAccrualRun NewRun(int organizationId, LeaveType type, DateTime start, DateTime end, bool voided, int userId, DateTime now) => new()
    {
        OrganizationId = organizationId,
        LeaveType = type,
        RunKind = LeaveAccrualRunKind.Accrual,
        AccrualFrequency = AccrualFrequency.Monthly,
        PeriodStartDate = start,
        PeriodEndDate = end,
        AsOfDate = end,
        CompletedAtUtc = now.AddDays(-3),
        CompletedByUserId = userId,
        RecordsLedgerEntries = true,
        VoidedAtUtc = voided ? now.AddDays(-1) : null,
        VoidedByUserId = voided ? userId : null,
        VoidReason = voided ? "B20 seed: the run used the wrong rate." : null,
    };

    private static LeaveBalance NewBalance(int organizationId, Employee employee, LeaveType type, DateTime now) => new()
    {
        OrganizationId = organizationId,
        Employee = employee,
        LeaveType = type,
        BalanceAsOfUtc = now,
        CreatedAtUtc = now,
        UpdatedAtUtc = now,
    };

    /// <summary>An entry on a balance that is already saved (ids only, so the saved balance is not added again).</summary>
    private static LeaveLedgerEntry NewEntry(LeaveBalance balance, int userId, decimal amount, LeaveLedgerEntryType type, DateTime recordedAt) => new()
    {
        OrganizationId = balance.OrganizationId,
        LeaveBalanceId = balance.Id,
        EmployeeId = balance.EmployeeId,
        LeaveTypeId = balance.LeaveTypeId,
        EntryType = type,
        Source = LeaveLedgerSource.ManualAdjustment,
        Amount = amount,
        EffectiveDate = recordedAt.Date,
        RecordedAtUtc = recordedAt,
        RecordedByUserId = userId,
        Reason = "B20 seed: a manual change for the budget check.",
    };

    /// <summary>Round 2 (D1): a throwaway check that exists only in this test host.</summary>
    private sealed class ThrowawayCheck : IComplianceCheck
    {
        public const string CheckKey = "throwaway-budget-check";

        public string Key => CheckKey;

        public int SortOrder => 999;

        public ComplianceSeverity Severity => ComplianceSeverity.Notice;

        public string Area => "People";

        public ComplianceCheckText Describe(ComplianceCheckContext context)
            => new("Throwaway check", "This check proves a new check needs no test edits.", "/compliance", "Open the page");

        public Task<ComplianceCheckOutcome> RunAsync(ComplianceCheckContext context, CancellationToken cancellationToken)
            => Task.FromResult(new ComplianceCheckOutcome(0, ComplianceText.Count(0, "thing", "things"), Describe(context)));
    }
}
