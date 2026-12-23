using System.Net;
using System.Text.Json;
using EMS.API.IntegrationTests.Harness;
using EMS.Application.DTOs.Leave;
using EMS.Application.Services.Leave;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace EMS.API.IntegrationTests.Access;

/// <summary>
/// B20 §6 (AC-39 to AC-49, AC-52): an opening, an adjustment and its reversal through the real B19 endpoints, an
/// accrual run and its void, then the "Manual leave changes" view. The changes are made by an admin linked to Priya
/// Shah; the void by an admin with no employee, so "Recorded by" falls back to the login's email. A second
/// organisation holds 1,001 changes for the cap and must never show in the first.
/// </summary>
[TestFixture]
public sealed class LeaveChangeAuditTests : AccessTestFixture
{
    private const int AuditOrganizationId = 9811;
    private const int CapOrganizationId = 9812;
    private const int LeaveTypeId = 9811;
    private const string AdjustmentReason = "Missed accrual in March, see ticket";
    private const string VoidReason = "B20 audit check: the run used the wrong rate.";
    private const string VoidAdminEmail = "void.admin@ems-tests.invalid";

    private static readonly SeededEmployee Sam = new("SAM", EmployeeId: 9821, UserId: 9871, FirstName: "Sam", LastName: "Lee");
    private static readonly SeededEmployee Priya = new("PRIYA", EmployeeId: 9822, UserId: 9872, FirstName: "Priya", LastName: "Shah");

    private static readonly TestUser PriyaAdmin = TestUsers.LinkedTo(Priya, "Admin");
    private static readonly TestUser VoidAdmin = TestUsers.Admin;

    private static DateTime Today => DateTime.UtcNow.Date;

    private static string Changes(string query = "") => $"/api/Compliance/leave-changes?organizationId={AuditOrganizationId}{query}";

    [OneTimeSetUp]
    public async Task MakeChangesAsync()
    {
        await Factory.ChangeDatabaseAsync(AddRowsAsync);
        await Factory.ChangeUserManagementDatabaseAsync((db, _) =>
        {
            db.Users.Add(ComplianceSeed.NewUser(VoidAdmin.UserId, VoidAdminEmail, active: true));
            return Task.CompletedTask;
        });

        var balancePath = $"/api/LeaveAdjustments/employee/{Sam.EmployeeId}/type/{LeaveTypeId}";
        var effective = DateOnly.FromDateTime(Today);
        await ExpectStatusAsync(PriyaAdmin, HttpMethod.Post, balancePath + "/opening", HttpStatusCode.OK,
            new CreateLeaveBalanceAdjustmentRequestModel { Amount = 5m, EffectiveDate = effective, Reason = "Leave brought over from the old system." });
        await ExpectStatusAsync(PriyaAdmin, HttpMethod.Post, balancePath + "/adjustment", HttpStatusCode.OK,
            new CreateLeaveBalanceAdjustmentRequestModel { Amount = 2m, EffectiveDate = effective, Reason = AdjustmentReason });

        var adjustmentId = await Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.AsNoTracking()
            .Where(x => x.OrganizationId == AuditOrganizationId && x.EntryType == LeaveLedgerEntryType.Adjustment)
            .Select(x => x.Id)
            .SingleAsync());
        await ExpectStatusAsync(PriyaAdmin, HttpMethod.Post, $"/api/LeaveAdjustments/entries/{adjustmentId}/reverse", HttpStatusCode.OK,
            new ReverseLeaveLedgerEntryRequestModel { Reason = "Entered against the wrong month." });

        await ExpectStatusAsync(VoidAdmin, HttpMethod.Post, "/api/LeaveOperations/accrual/run", HttpStatusCode.OK,
            new RunLeaveAccrualRequestModel { OrganizationId = AuditOrganizationId, AsOfUtc = Today });
        var runId = await Factory.QueryDatabaseAsync(db => db.LeaveAccrualRuns.AsNoTracking()
            .Where(x => x.OrganizationId == AuditOrganizationId)
            .Select(x => x.Id)
            .SingleAsync());
        await ExpectStatusAsync(VoidAdmin, HttpMethod.Post, $"/api/LeaveOperations/runs/{runId}/void", HttpStatusCode.OK,
            new VoidLeaveRunRequestModel { Reason = VoidReason });
    }

    [Test]
    public async Task NoFilters_ShowsTheChangesAndTheVoid_NewestFirst()
    {
        var page = await GetJsonAsync(Changes());
        var items = page.GetProperty("items").EnumerateArray().ToList();

        Assert.Multiple(() =>
        {
            Assert.That(items.Select(x => x.GetProperty("kindLabel").GetString()), Is.EqualTo(new[] { "Run voided", "Reversal", "Adjustment", "Opening balance" }));
            Assert.That(page.GetProperty("totalCount").GetInt32(), Is.EqualTo(4), "one row for the void, none for its reversal entries");
            Assert.That(page.GetProperty("page").GetInt32(), Is.EqualTo(1));
            Assert.That(page.GetProperty("pageSize").GetInt32(), Is.EqualTo(50));
            Assert.That(page.GetProperty("isCapped").GetBoolean(), Is.False);
        });
    }

    [Test]
    public async Task AdjustmentRow_ShowsWhoWhatAndWhy()
    {
        var row = Item(await GetJsonAsync(Changes("&kind=adjustment")), 0);

        Assert.Multiple(() =>
        {
            Assert.That(row.GetProperty("kindLabel").GetString(), Is.EqualTo("Adjustment"));
            Assert.That(row.GetProperty("recordedByName").GetString(), Is.EqualTo("Priya Shah"));
            Assert.That(row.GetProperty("employeeName").GetString(), Is.EqualTo("Sam Lee"));
            Assert.That(row.GetProperty("employeeNumber").GetString(), Is.EqualTo("B20-SAM"));
            Assert.That(row.GetProperty("leaveTypeName").GetString(), Is.EqualTo("Annual leave"));
            Assert.That(row.GetProperty("amountText").GetString(), Is.EqualTo("+2.00 days"));
            Assert.That(row.GetProperty("effectiveDateText").GetString(), Is.EqualTo(LeaveAmountText.Date(Today)));
            Assert.That(row.GetProperty("reason").GetString(), Is.EqualTo(AdjustmentReason));
            Assert.That(row.GetProperty("whenText").GetString(), Does.EndWith("(UTC)"));
        });
    }

    [Test]
    public async Task ReversalRow_SaysWhatItReverses()
    {
        var row = Item(await GetJsonAsync(Changes("&kind=reversal")), 0);

        Assert.That(row.GetProperty("note").GetString(), Is.EqualTo($"Reverses a change recorded on {LeaveAmountText.Date(Today)}"));
        Assert.That(row.GetProperty("amountText").GetString(), Is.EqualTo("-2.00 days"));
    }

    [Test]
    public async Task VoidRow_IsOneRowForTheWholeRun_ByTheAdminsEmail()
    {
        var page = await GetJsonAsync(Changes("&kind=void"));
        var row = Item(page, 0);

        Assert.Multiple(() =>
        {
            Assert.That(page.GetProperty("totalCount").GetInt32(), Is.EqualTo(1));
            Assert.That(row.GetProperty("kindLabel").GetString(), Is.EqualTo("Run voided"));
            Assert.That(row.GetProperty("employeeName").GetString(), Is.EqualTo("Everyone in the run"));
            Assert.That(row.GetProperty("employeeNumber").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(row.GetProperty("leaveTypeName").GetString(), Is.EqualTo("Annual leave"));
            Assert.That(row.GetProperty("effectiveDateText").GetString(),
                Is.EqualTo($"Accrual for {LeaveAccrualPeriod.ForAccrual(AccrualFrequency.Monthly, Today).Describe()}"));
            Assert.That(row.GetProperty("recordedByName").GetString(), Is.EqualTo(VoidAdminEmail));
            Assert.That(row.GetProperty("reason").GetString(), Is.EqualTo(VoidReason));
        });
    }

    [TestCase("&kind=manual", 3)]
    [TestCase("&kind=opening", 1)]
    [TestCase("&employeeSearch=sam", 3)]
    [TestCase("&employeeSearch=B20-SAM", 3)]
    [TestCase("&leaveTypeId=9811", 4)]
    [TestCase("&recordedByUserId=9872", 3)]
    public async Task Filters_ReturnOnlyMatchingRows(string query, int expected)
    {
        var page = await GetJsonAsync(Changes(query));

        Assert.That(page.GetProperty("totalCount").GetInt32(), Is.EqualTo(expected), query);
        if (query.Contains("employeeSearch", StringComparison.Ordinal))
            Assert.That(page.GetProperty("items").EnumerateArray().Any(x => x.GetProperty("kindLabel").GetString() == "Run voided"), Is.False);
    }

    [Test]
    public async Task BadFilters_Are400_WithAPlainMessage()
    {
        string Date(DateTime value) => value.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var cases = new (string Query, string Message)[]
        {
            ($"&from={Date(Today)}&to={Date(Today.AddDays(-1))}", "The From date must be on or before the To date."),
            ($"&to={Date(Today.AddDays(1))}", "The To date cannot be later than today."),
            ($"&from={Date(Today.AddDays(-367))}&to={Date(Today)}", "The dates can be at most 366 days apart."),
            ("&pageSize=101", "Page size must be between 1 and 100."),
            ("&page=21&pageSize=50", "Only the newest 1,000 changes can be paged through. Narrow the dates to see older ones."),
            ("&kind=everything", "Type must be all, manual, opening, adjustment, reversal or void."),
        };

        foreach (var (query, message) in cases)
        {
            var body = await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Get, Changes(query), HttpStatusCode.BadRequest);
            Assert.That(body, Does.Contain(message), query);
        }
    }

    [Test]
    public async Task MoreThan1000Changes_IsCapped_AndNeverShowsInTheOtherOrganization()
    {
        var page = await GetJsonAsync($"/api/Compliance/leave-changes?organizationId={CapOrganizationId}&pageSize=100&page=10");

        Assert.Multiple(() =>
        {
            Assert.That(page.GetProperty("totalCount").GetInt32(), Is.EqualTo(1001));
            Assert.That(page.GetProperty("isCapped").GetBoolean(), Is.True);
            Assert.That(page.GetProperty("capMessage").GetString(), Is.EqualTo("Showing the newest 1,000 changes. Narrow the dates to see older ones."));
            Assert.That(page.GetProperty("items").GetArrayLength(), Is.EqualTo(100));
        });
    }

    [Test]
    public async Task Json_HoldsNoIds_AndOptionsUseIdsOnlyAsValues()
    {
        using var client = Factory.CreateClientAs(TestUsers.Admin);
        using var response = await client.GetAsync(Changes());
        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        var itemKeys = json.RootElement.GetProperty("items").EnumerateArray().SelectMany(x => x.EnumerateObject().Select(p => p.Name)).Distinct().ToList();

        var options = await GetJsonAsync($"/api/Compliance/leave-changes/options?organizationId={AuditOrganizationId}");
        var people = options.GetProperty("people").EnumerateArray().ToList();

        Assert.Multiple(() =>
        {
            Assert.That(response.Headers.CacheControl?.NoStore, Is.True, "Cache-Control: no-store");
            Assert.That(itemKeys.Where(k => k.EndsWith("Id", StringComparison.OrdinalIgnoreCase) || k.EndsWith("Ids", StringComparison.OrdinalIgnoreCase)), Is.Empty);
            Assert.That(itemKeys, Is.Not.Empty);
            Assert.That(people.SelectMany(x => x.EnumerateObject().Select(p => p.Name)).Distinct(), Is.EquivalentTo(new[] { "value", "label" }));
            Assert.That(people.Select(x => x.GetProperty("label").GetString()), Is.EquivalentTo(new[] { "Priya Shah", VoidAdminEmail }));
            Assert.That(options.GetProperty("leaveTypes").EnumerateArray().Select(x => x.GetProperty("label").GetString()), Is.EqualTo(new[] { "Annual leave" }));
        });
    }

    private static JsonElement Item(JsonElement page, int index) => page.GetProperty("items")[index];

    private async Task<JsonElement> GetJsonAsync(string path)
    {
        var body = await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Get, path, HttpStatusCode.OK);
        return ParseJson(body, TestUsers.Admin, HttpMethod.Get, path);
    }

    private static Task AddRowsAsync(EMS.Domain.Database.AppDbContext db)
    {
        var now = DateTime.UtcNow;
        db.Organizations.Add(new Organization { Id = AuditOrganizationId, Name = "B20 Audit Org", IsActive = true });
        db.Organizations.Add(new Organization { Id = CapOrganizationId, Name = "B20 Cap Org", IsActive = true });
        foreach (var (id, organizationId) in new[] { (LeaveTypeId, AuditOrganizationId), (9812, CapOrganizationId) })
        {
            db.LeaveTypes.Add(new LeaveType
            {
                Id = id,
                OrganizationId = organizationId,
                Name = "Annual leave",
                Unit = LeaveUnit.Days,
                IsActive = true,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            });
        }

        db.LeavePolicyRules.Add(new LeavePolicyRule
        {
            Id = 9811,
            OrganizationId = AuditOrganizationId,
            LeaveTypeId = LeaveTypeId,
            AccrualRatePerPeriod = 1m,
            AccrualFrequency = AccrualFrequency.Monthly,
            EnableProration = false,
            IsActive = true,
            EffectiveFromDateUtc = new DateTime(now.Year - 1, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });

        db.Employees.Add(NewEmployee(Sam, AuditOrganizationId, "B20-SAM", now));
        db.Employees.Add(NewEmployee(Priya, AuditOrganizationId, "B20-PRIYA", now));
        var capEmployee = new SeededEmployee("CAP", EmployeeId: 9823, UserId: 9873, FirstName: "Cap", LastName: "Person");
        db.Employees.Add(NewEmployee(capEmployee, CapOrganizationId, "B20-CAP", now));

        var balance = new LeaveBalance
        {
            Id = 9823,
            OrganizationId = CapOrganizationId,
            EmployeeId = capEmployee.EmployeeId,
            LeaveTypeId = 9812,
            AdjustedAmount = 1001m,
            BalanceAsOfUtc = now,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        db.LeaveBalances.Add(balance);
        for (var i = 0; i < 1001; i++)
        {
            db.LeaveLedgerEntries.Add(new LeaveLedgerEntry
            {
                Id = 9_812_000 + i,
                OrganizationId = CapOrganizationId,
                LeaveBalanceId = balance.Id,
                EmployeeId = capEmployee.EmployeeId,
                LeaveTypeId = 9812,
                EntryType = LeaveLedgerEntryType.Adjustment,
                Source = LeaveLedgerSource.ManualAdjustment,
                Amount = 1m,
                EffectiveDate = now.Date,
                RecordedAtUtc = now.AddMinutes(-i),
                RecordedByUserId = capEmployee.UserId,
                Reason = "B20 cap check: one of many changes.",
            });
        }

        return Task.CompletedTask;
    }

    private static Employee NewEmployee(SeededEmployee seeded, int organizationId, string number, DateTime now) => new()
    {
        Id = seeded.EmployeeId,
        OrganizationId = organizationId,
        EmployeeNumber = number,
        FirstName = seeded.FirstName,
        LastName = seeded.LastName,
        Email = $"{seeded.Label.ToLowerInvariant()}.b20@ems-tests.invalid",
        DateOfBirth = new DateTime(1990, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        DateJoined = new DateTime(2023, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        EmploymentStatus = EmploymentStatus.Active,
        IsActive = true,
        ExternalIdentityKey = seeded.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture),
        CreatedAtUtc = now,
        UpdatedAtUtc = now,
    };
}
