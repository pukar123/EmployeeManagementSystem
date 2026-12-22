using System.Net;
using System.Text.Json;
using EMS.API.IntegrationTests.Harness;
using EMS.Application.DTOs.Leave;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace EMS.API.IntegrationTests.Access;

/// <summary>
/// B19: manual openings, adjustments and reversals through the real API on InMemory (organisation 7201,
/// <see cref="LeaveAdjustmentSeed"/>), each case on its own employee. The leave admin is linked to M1 (Mia Manager,
/// in O1), so the "Why this balance?" sentences carry a name. Every case ends with <see cref="LedgerAssert"/>. InMemory
/// enforces no unique index, check constraint or trigger: <c>SqlServer/LeaveAdjustmentSqlServerTests</c> proves those.
/// </summary>
[TestFixture]
public sealed class LeaveAdjustmentTests : AccessTestFixture
{
    private const string GoodReason = "Time in lieu for working the 28 November stocktake.";

    private static TestUser LeaveAdmin => TestUsers.LinkedTo(TestSeed.M1, LeaveAccessSeed.LeaveOfficerRole);

    private static string Adjustments(SeededEmployee employee, int leaveTypeId)
        => $"/api/LeaveAdjustments/employee/{employee.EmployeeId}/type/{leaveTypeId}";

    private static string Adjust(SeededEmployee employee, int leaveTypeId = LeaveAdjustmentSeed.AnnualLeaveTypeId)
        => Adjustments(employee, leaveTypeId) + "/adjustment";

    private static string Opening(SeededEmployee employee, int leaveTypeId)
        => Adjustments(employee, leaveTypeId) + "/opening";

    private static string Reverse(long entryId) => $"/api/LeaveAdjustments/entries/{entryId}/reverse";

    private static string Explanation(SeededEmployee employee, int leaveTypeId = LeaveAdjustmentSeed.AnnualLeaveTypeId)
        => $"/api/LeaveBalances/employee/{employee.EmployeeId}/type/{leaveTypeId}/explanation";

    [OneTimeSetUp]
    public async Task AddRowsAsync()
    {
        await Factory.ChangeDatabaseAsync(db => LeaveAccessSeed.AddRowsAsync(db, Factory.PrivateRootPath));
        await Factory.ChangeDatabaseAsync(LeaveAdjustmentSeed.AddRowsAsync);
    }

    // ---------- AC 1, 51, 57: adjustment, explanation and audit ----------

    [Test]
    public async Task B19_I1_Adjustment_IsOneEntry_ShowsWithItsReason_AndIsAudited()
    {
        var user = LeaveAdmin;
        var body = await ExpectStatusAsync(user, HttpMethod.Post, Adjust(LeaveAdjustmentSeed.AE1), HttpStatusCode.OK, Request(7.60m, reason: "  " + GoodReason + "\n"));
        var json = ParseJson(body, user, HttpMethod.Post, Adjust(LeaveAdjustmentSeed.AE1));

        var entry = (await EntriesAsync(LeaveAdjustmentSeed.BalanceAE1)).Single(x => x.EntryType == LeaveLedgerEntryType.Adjustment);
        var balance = await BalanceAsync(LeaveAdjustmentSeed.BalanceAE1);
        Assert.Multiple(() =>
        {
            Assert.That(json.GetProperty("message").GetString(), Is.EqualTo("Adjustment saved. Annual leave is now 83.60 hours."), body);
            Assert.That(json.GetProperty("balanceBefore").GetDecimal(), Is.EqualTo(76m));
            Assert.That(json.GetProperty("balanceAfterText").GetString(), Is.EqualTo("83.60 hours"));
            Assert.That(entry.Amount, Is.EqualTo(7.60m));
            Assert.That(entry.Reason, Is.EqualTo(GoodReason), "trimmed");
            Assert.That(entry.Source, Is.EqualTo(LeaveLedgerSource.ManualAdjustment));
            Assert.That(entry.RecordedByUserId, Is.EqualTo(user.UserId));
            Assert.That(entry.EffectiveDate, Is.EqualTo(LeaveAdjustmentSeed.Today));
            Assert.That(balance.AdjustedAmount, Is.EqualTo(7.60m));
            Assert.That(balance.AccruedAmount, Is.EqualTo(80m));
        });

        // AC 51: "Why this balance?" shows the line with the name and the reason (and a manager would see the same).
        var explanationBody = await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Get, Explanation(LeaveAdjustmentSeed.AE1), HttpStatusCode.OK);
        var line = ParseJson(explanationBody, TestUsers.Admin, HttpMethod.Get, Explanation(LeaveAdjustmentSeed.AE1))
            .GetProperty("lines").EnumerateArray().Single(x => x.GetProperty("entryType").GetString() == "Adjustment");
        Assert.Multiple(() =>
        {
            Assert.That(line.GetProperty("entryLabel").GetString(), Is.EqualTo("Adjusted"));
            Assert.That(line.GetProperty("description").GetString(), Is.EqualTo("Balance increased by Mia Manager."), explanationBody);
            Assert.That(line.GetProperty("reason").GetString(), Is.EqualTo(GoodReason));
            Assert.That(line.GetProperty("amountText").GetString(), Is.EqualTo("+7.60 hours"));
            Assert.That(line.GetProperty("runningTotalText").GetString(), Is.EqualTo("83.60 hours"));
            Assert.That(explanationBody, Does.Not.Contain("\"entryId\"").And.Not.Contain("Id\":"), "no ids (B18 §2.3)");
        });

        // AC 57: the ledger entry and the balance change are both in the audit trail, with the actor.
        var audits = await AuditRowsAsync(LeaveAdjustmentSeed.BalanceAE1);
        var ledgerAudit = audits.Single(x => x.EntityName == nameof(LeaveLedgerEntry));
        var balanceAudit = audits.Single(x => x.EntityName == nameof(LeaveBalance) && x.Action == "Modified");
        Assert.Multiple(() =>
        {
            Assert.That(ledgerAudit.Action, Is.EqualTo("Added"));
            Assert.That(ledgerAudit.NewValuesJson, Does.Contain("\"EntryType\":9").And.Contain("\"Amount\":7.60").And.Contain("\"EffectiveDate\"").And.Contain(GoodReason));
            Assert.That(ledgerAudit.ActorUserId, Is.EqualTo(user.UserId));
            Assert.That(ledgerAudit.ActorEmail, Is.EqualTo(user.Email));
            Assert.That(ledgerAudit.ActorUserName, Is.Not.Null.And.Not.Empty);
            Assert.That(balanceAudit.ActorUserId, Is.EqualTo(user.UserId));
            Assert.That(balanceAudit.NewValuesJson, Does.Contain("\"AdjustedAmount\":7.60"));
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, LeaveAdjustmentSeed.OrganizationId);
    }

    // ---------- AC 4, 5, 7: manual openings ----------

    [Test]
    public async Task B19_I2_Openings_CreateABalance_AddToABackfillOpening_AndOnlyOnePerLeaveYear()
    {
        var user = TestUsers.Unlinked(LeaveAccessSeed.LeaveOfficerRole);
        await ExpectStatusAsync(user, HttpMethod.Post, Opening(LeaveAdjustmentSeed.AE4, LeaveAdjustmentSeed.PersonalLeaveTypeId), HttpStatusCode.OK,
            Request(12.50m, reason: "Balance carried over from previous payroll system at transfer."));
        await ExpectStatusAsync(user, HttpMethod.Post, Opening(LeaveAdjustmentSeed.AE7, LeaveAdjustmentSeed.AnnualLeaveTypeId), HttpStatusCode.OK, Request(5m));
        var second = await ExpectStatusAsync(user, HttpMethod.Post, Opening(LeaveAdjustmentSeed.AE4, LeaveAdjustmentSeed.PersonalLeaveTypeId), HttpStatusCode.BadRequest, Request(1m));

        var created = await Factory.QueryDatabaseAsync(db => db.LeaveBalances.AsNoTracking()
            .SingleAsync(x => x.EmployeeId == LeaveAdjustmentSeed.AE4.EmployeeId && x.LeaveTypeId == LeaveAdjustmentSeed.PersonalLeaveTypeId));
        var createdEntries = await EntriesAsync(created.Id);
        var ae7 = await BalanceAsync(LeaveAdjustmentSeed.BalanceAE7);
        Assert.Multiple(() =>
        {
            Assert.That(created.OpeningBalance, Is.EqualTo(12.50m), "AC 4");
            Assert.That(created.AccruedAmount + created.UsedAmount + created.AdjustedAmount + created.CarryForwardAmount, Is.EqualTo(0m));
            Assert.That(createdEntries.Select(x => x.EntryType), Is.EqualTo(new[] { LeaveLedgerEntryType.ManualOpening }));
            Assert.That(createdEntries[0].Amount, Is.EqualTo(12.50m));
            Assert.That(ae7.OpeningBalance, Is.EqualTo(5m), "AC 7: added to the backfill opening's balance");
            Assert.That(ae7.AccruedAmount, Is.EqualTo(10m));
            Assert.That(second, Does.Contain("already has an opening balance for this leave year"), "AC 5");
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, LeaveAdjustmentSeed.OrganizationId);
    }

    // ---------- AC 18, 20, 21, 29, 52, 58: reversal ----------

    [Test]
    public async Task B19_I3_Reversal_FixesATypingError_OnceOnly_AndShowsInTheListAndExplanation()
    {
        var user = LeaveAdmin;
        await ExpectStatusAsync(user, HttpMethod.Post, Adjust(LeaveAdjustmentSeed.AE6), HttpStatusCode.OK, Request(76m));
        var mistake = (await EntriesAsync(LeaveAdjustmentSeed.BalanceAE6)).Single(x => x.EntryType == LeaveLedgerEntryType.Adjustment);

        const string reverseReason = "Typed 76 instead of 7.60 hours by mistake.";
        var reversed = await ExpectStatusAsync(user, HttpMethod.Post, Reverse(mistake.Id), HttpStatusCode.OK, new ReverseLeaveLedgerEntryRequestModel { Reason = reverseReason });
        var twice = await ExpectStatusAsync(user, HttpMethod.Post, Reverse(mistake.Id), HttpStatusCode.BadRequest, new ReverseLeaveLedgerEntryRequestModel { Reason = reverseReason });
        var reversal = (await EntriesAsync(LeaveAdjustmentSeed.BalanceAE6)).Single(x => x.EntryType == LeaveLedgerEntryType.Reversal);
        var ofReversal = await ExpectStatusAsync(user, HttpMethod.Post, Reverse(reversal.Id), HttpStatusCode.BadRequest, new ReverseLeaveLedgerEntryRequestModel { Reason = reverseReason });
        var noReason = await ExpectStatusAsync(user, HttpMethod.Post, Reverse(mistake.Id), HttpStatusCode.BadRequest, new ReverseLeaveLedgerEntryRequestModel { Reason = " " });

        var balance = await BalanceAsync(LeaveAdjustmentSeed.BalanceAE6);
        Assert.Multiple(() =>
        {
            Assert.That(reversed, Does.Contain("Reversal saved. Annual leave is now 76.00 hours."));
            Assert.That(reversal.Amount, Is.EqualTo(-76m), "AC 18");
            Assert.That(reversal.ReversesEntryId, Is.EqualTo(mistake.Id));
            Assert.That(reversal.EffectiveDate, Is.EqualTo(mistake.EffectiveDate));
            Assert.That(reversal.Source, Is.EqualTo(LeaveLedgerSource.ManualReversal));
            Assert.That(reversal.Reason, Is.EqualTo(reverseReason));
            Assert.That(balance.AdjustedAmount, Is.EqualTo(0m));
            Assert.That(twice, Does.Contain("already been reversed"), "AC 20");
            Assert.That(ofReversal, Does.Contain("A reversal can't be reversed. Make a new adjustment instead."), "AC 21");
            Assert.That(noReason, Does.Contain("A reason is required."), "AC 24");
        });

        // AC 29: the list flags the reversed adjustment and offers no reverse for the reversal; ids only as entryId.
        var listBody = await ExpectStatusAsync(user, HttpMethod.Get, Adjustments(LeaveAdjustmentSeed.AE6, LeaveAdjustmentSeed.AnnualLeaveTypeId), HttpStatusCode.OK);
        var list = ParseJson(listBody, user, HttpMethod.Get, "list");
        var items = list.GetProperty("items").EnumerateArray().ToList();
        Assert.Multiple(() =>
        {
            Assert.That(items.Select(x => x.GetProperty("kind").GetString()), Is.EqualTo(new[] { "Reversal", "Adjustment" }), listBody);
            Assert.That(items[1].GetProperty("isReversed").GetBoolean(), Is.True);
            Assert.That(items[1].GetProperty("reversedOnText").GetString(), Is.Not.Null.And.Not.Empty);
            Assert.That(items[1].GetProperty("canReverse").GetBoolean(), Is.False);
            Assert.That(items[0].GetProperty("canReverse").GetBoolean(), Is.False);
            Assert.That(items[0].GetProperty("recordedByName").GetString(), Is.EqualTo("Mia Manager"));
            Assert.That(list.GetProperty("canChange").GetBoolean(), Is.True);
            Assert.That(list.GetProperty("canAddOpening").GetBoolean(), Is.True);
            Assert.That(IdNames(list), Is.EqualTo(new[] { "entryId" }), "no ids but entryId (for the reverse call)");
        });

        // AC 52: the reversal line uses the template; the original line's note says when it was reversed.
        var explanationBody = await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Get, Explanation(LeaveAdjustmentSeed.AE6), HttpStatusCode.OK);
        var lines = ParseJson(explanationBody, TestUsers.Admin, HttpMethod.Get, "explanation").GetProperty("lines").EnumerateArray().ToList();
        var original = lines.Single(x => x.GetProperty("entryType").GetString() == "Adjustment");
        var reversalLine = lines.Single(x => x.GetProperty("entryType").GetString() == "Reversal");
        Assert.Multiple(() =>
        {
            Assert.That(original.GetProperty("note").GetString(), Does.StartWith("Reversed on "), explanationBody);
            Assert.That(reversalLine.GetProperty("description").GetString(), Does.StartWith("Reverses the adjustment made on ").And.EndWith("(+76.00 hours) by Mia Manager."));
            Assert.That(reversalLine.GetProperty("reason").GetString(), Is.EqualTo(reverseReason));
        });

        // AC 58: the reversal is audited with ReversesEntryId.
        var audits = await AuditRowsAsync(LeaveAdjustmentSeed.BalanceAE6);
        Assert.That(
            audits.Where(x => x.EntityName == nameof(LeaveLedgerEntry)).Select(x => x.NewValuesJson),
            Has.Some.Contain($"\"ReversesEntryId\":{mistake.Id}"));
        await LedgerAssert.MatchesBalancesAsync(Factory, LeaveAdjustmentSeed.OrganizationId);
    }

    // ---------- AC 8 to 12, 14 to 17: rules ----------

    [Test]
    public async Task B19_I4_ReasonAmountAndDateRules_Are400_AndSaveNothing()
    {
        var user = LeaveAdmin;
        var path = Adjust(LeaveAdjustmentSeed.AE8);
        var before = (await EntriesAsync(LeaveAdjustmentSeed.BalanceAE8)).Count;

        var cases = new (CreateLeaveBalanceAdjustmentRequestModel Body, string Message)[]
        {
            (Request(1m, reason: ""), "A reason is required."),
            (Request(1m, reason: "   123456789   "), "Please give a reason of at least 10 characters."),
            (Request(1m, reason: new string('r', 501)), "The reason can be at most 500 characters."),
            (Request(0m), "The amount can't be zero."),
            (Request(0.001m), "Use at most 2 decimal places."),
            (Request(1.234m), "Use at most 2 decimal places."),
            (Request(3000.01m), "An adjustment can be at most 3,000.00 hours."),
            (Request(1m, LeaveAdjustmentSeed.Today.AddDays(1)), "The date can't be in the future."),
            (Request(1m, LeaveAdjustmentSeed.YearStart.AddDays(-1)), "The date must be in the current leave year"),
        };
        foreach (var (requestBody, message) in cases)
        {
            var body = await ExpectStatusAsync(user, HttpMethod.Post, path, HttpStatusCode.BadRequest, requestBody);
            Assert.That(body, Does.Contain(message));
        }

        // 10 characters after trimming and exactly 3,000.00 hours are accepted.
        await ExpectStatusAsync(user, HttpMethod.Post, path, HttpStatusCode.OK, Request(3000m, reason: "  1234567890  "));
        await ExpectStatusAsync(user, HttpMethod.Post, path, HttpStatusCode.OK, Request(-3000m));

        var after = await EntriesAsync(LeaveAdjustmentSeed.BalanceAE8);
        Assert.Multiple(() =>
        {
            Assert.That(after, Has.Count.EqualTo(before + 2), "only the two valid changes were saved");
            Assert.That(after.Single(x => x.Amount == 3000m).Reason, Is.EqualTo("1234567890"));
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, LeaveAdjustmentSeed.OrganizationId);
    }

    [Test]
    public async Task B19_I5_ANegativeResult_NeedsTheConfirmation()
    {
        var user = LeaveAdmin;
        var path = Adjust(LeaveAdjustmentSeed.AE2, LeaveAdjustmentSeed.PersonalLeaveTypeId);

        var refused = await ExpectStatusAsync(user, HttpMethod.Post, path, HttpStatusCode.BadRequest,
            Request(-3m, reason: "Three days of leave in advance agreed with manager."));
        await ExpectStatusAsync(user, HttpMethod.Post, path, HttpStatusCode.OK,
            Request(-3m, reason: "Three days of leave in advance agreed with manager.", allowNegative: true));

        var balance = await BalanceAsync(LeaveAdjustmentSeed.BalanceAE2);
        Assert.Multiple(() =>
        {
            Assert.That(refused, Does.Contain("This would leave the balance at -2.00 days. Confirm a negative balance to go ahead."));
            Assert.That(balance.AdjustedAmount, Is.EqualTo(-3m));
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, LeaveAdjustmentSeed.OrganizationId);
    }

    [Test]
    public async Task B19_I6_HistoryNotComplete_Archived_NoBalance_AndNotFound()
    {
        var user = LeaveAdmin;

        var history = await ExpectStatusAsync(user, HttpMethod.Post, Adjust(LeaveAdjustmentSeed.AE3, LeaveAdjustmentSeed.HistoryLeaveTypeId), HttpStatusCode.BadRequest, Request(1m));
        var archived = await ExpectStatusAsync(user, HttpMethod.Post, Adjust(LeaveAdjustmentSeed.AE5), HttpStatusCode.BadRequest, Request(1m));
        var noBalance = await ExpectStatusAsync(user, HttpMethod.Post, Adjust(LeaveAdjustmentSeed.AE1, LeaveAdjustmentSeed.PersonalLeaveTypeId), HttpStatusCode.BadRequest, Request(1m));
        var otherOrgType = await ExpectStatusAsync(user, HttpMethod.Post, Adjust(LeaveAdjustmentSeed.AE1, LeaveAccessSeed.LeaveTypeId), HttpStatusCode.NotFound, Request(1m));
        var noEmployee = await ExpectStatusAsync(user, HttpMethod.Post, $"/api/LeaveAdjustments/employee/7299999/type/{LeaveAdjustmentSeed.AnnualLeaveTypeId}/adjustment", HttpStatusCode.NotFound, Request(1m));
        var own = await ExpectStatusAsync(TestUsers.LinkedTo(LeaveAdjustmentSeed.AE1, LeaveAccessSeed.LeaveOfficerRole), HttpMethod.Post, Adjust(LeaveAdjustmentSeed.AE1), HttpStatusCode.Forbidden, Request(1m));

        Assert.Multiple(() =>
        {
            Assert.That(history, Does.Contain("history is not complete yet"), "AC 15");
            Assert.That(archived, Does.Contain("Restore the employee"), "AC 16");
            Assert.That(noBalance, Does.Contain("Add an opening balance first."), "AC 17");
            Assert.That(otherOrgType, Does.Contain("Leave type was not found."));
            Assert.That(noEmployee, Does.Contain("Employee was not found."));
            Assert.That(own, Is.Empty, "403 with no body (AC 48)");
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, LeaveAdjustmentSeed.OrganizationId);
    }

    // ---------- helpers ----------

    private static CreateLeaveBalanceAdjustmentRequestModel Request(
        decimal amount,
        DateTime? date = null,
        string? reason = GoodReason,
        bool allowNegative = false)
        => new()
        {
            Amount = amount,
            EffectiveDate = DateOnly.FromDateTime(date ?? LeaveAdjustmentSeed.Today),
            Reason = reason,
            AllowNegativeBalance = allowNegative,
        };

    private Task<List<LeaveLedgerEntry>> EntriesAsync(int balanceId)
        => Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.AsNoTracking()
            .Where(x => x.LeaveBalanceId == balanceId)
            .OrderBy(x => x.Id)
            .ToListAsync());

    private Task<LeaveBalance> BalanceAsync(int balanceId)
        => Factory.QueryDatabaseAsync(db => db.LeaveBalances.AsNoTracking().SingleAsync(x => x.Id == balanceId));

    /// <summary>The audit rows of one balance and of the ledger entries written on it.</summary>
    private Task<List<AuditTrailEntry>> AuditRowsAsync(int balanceId)
        => Factory.QueryDatabaseAsync(async db =>
        {
            var rows = await db.AuditTrailEntries.AsNoTracking()
                .Where(x => x.EntityName == nameof(LeaveBalance) || x.EntityName == nameof(LeaveLedgerEntry))
                .ToListAsync();
            return rows
                .Where(x => (x.EntityName == nameof(LeaveBalance) && x.EntityKey.Contains($":{balanceId}}}", StringComparison.Ordinal))
                            || (x.EntityName == nameof(LeaveLedgerEntry)
                                && (x.NewValuesJson ?? string.Empty).Contains($"\"LeaveBalanceId\":{balanceId}", StringComparison.Ordinal)))
                .ToList();
        });

    /// <summary>Every property name in the JSON that is an id ("id" or ending in "Id").</summary>
    private static List<string> IdNames(JsonElement element)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        Collect(element);
        return names.OrderBy(x => x, StringComparer.Ordinal).ToList();

        void Collect(JsonElement value)
        {
            if (value.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in value.EnumerateObject())
                {
                    if (property.Name == "id" || property.Name.EndsWith("Id", StringComparison.Ordinal))
                        names.Add(property.Name);
                    Collect(property.Value);
                }
            }
            else if (value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in value.EnumerateArray())
                    Collect(item);
            }
        }
    }
}
