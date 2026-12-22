using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EMS.API.IntegrationTests.Harness;
using EMS.Application.DTOs.Leave;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EMS.API.IntegrationTests.SqlServer;

/// <summary>
/// B19 S1 to S7 on a real SQL Server: the new columns, index and check constraints, the append-only trigger for the new
/// entry types, and that a clash while an adjustment or reversal saves is a 409 that saves nothing. Clashes come from
/// <see cref="OneShotClashInterceptor"/>; real races from <see cref="LeaveBalanceSaveBarrierInterceptor"/>. Each case
/// has its own rows, and ends with <see cref="LedgerAssert"/> and the "every reversal is an exact negative" check.
/// </summary>
public sealed class LeaveAdjustmentSqlServerTests : SqlServerTestFixture
{
    private const string Reason = "B19 SQL Server check: adjustment.";

    private static readonly JsonSerializerOptions ApiJson = new(JsonSerializerDefaults.Web);

    private OneShotClashInterceptor? _clash;
    private LeaveBalanceSaveBarrierInterceptor? _barrier;

    private SeededOrganization _org = null!;
    private int _leaveTypeId;
    private SeededEmployee _manager = null!;
    private int _schemaBalanceId;
    private int _clashBalanceId;
    private int _reverseRaceBalanceId;
    private int _approvalRaceBalanceId;
    private int _approvalRaceRequestId;
    private SeededOrganization _resetOrg = null!;
    private int _resetRaceBalanceId;

    // Its own organisation: a live year reset (in 2030) would make every other date "before the current leave year".
    private SeededOrganization _runOrg = null!;

    private OneShotClashInterceptor Clash => _clash ?? throw new InvalidOperationException("The clash interceptor was not created.");

    private LeaveBalanceSaveBarrierInterceptor Barrier => _barrier ?? throw new InvalidOperationException("The barrier interceptor was not created.");

    protected override IReadOnlyList<IInterceptor> CreateAppInterceptors(string appConnectionString)
    {
        _clash = new OneShotClashInterceptor(appConnectionString);
        _barrier = new LeaveBalanceSaveBarrierInterceptor();
        return [_clash, _barrier];
    }

    [OneTimeSetUp]
    public async Task SeedAsync()
    {
        await Seed.GrantMenuAsync(TestSeed.ManagerRoleKey, TestSeed.ManagerTeamMenuKey);
        _org = await Seed.AddOrganizationAsync("B19 Adjust Org");
        _leaveTypeId = await Seed.AddLeaveTypeAsync(_org, "B19 Adjust Leave");
        _manager = await Seed.AddEmployeeAsync(_org, "BM");
        _schemaBalanceId = await ConsistentBalanceAsync(await Seed.AddEmployeeAsync(_org, "BS"), _org, _leaveTypeId, 0m);
        _clashBalanceId = await ConsistentBalanceAsync(await Seed.AddEmployeeAsync(_org, "BC"), _org, _leaveTypeId, 10m);
        _reverseRaceBalanceId = await ConsistentBalanceAsync(await Seed.AddEmployeeAsync(_org, "BR"), _org, _leaveTypeId, 10m);
        var approvalEmployee = await Seed.AddEmployeeAsync(_org, "BA", _manager);
        _approvalRaceBalanceId = await ConsistentBalanceAsync(approvalEmployee, _org, _leaveTypeId, 10m);
        _approvalRaceRequestId = await Seed.AddPendingLeaveRequestAsync(approvalEmployee, _org, _leaveTypeId, Day(2027, 6, 1));

        _resetOrg = await Seed.AddOrganizationAsync("B19 Reset Race Org");
        var resetLeaveType = await Seed.AddLeaveTypeAsync(_resetOrg, "B19 Reset Race Leave");
        _resetRaceBalanceId = await ConsistentBalanceAsync(await Seed.AddEmployeeAsync(_resetOrg, "BY"), _resetOrg, resetLeaveType, 10m);

        _runOrg = await Seed.AddOrganizationAsync("B19 Run Check Org");
    }

    [TearDown]
    public void DisarmBarrier() => Barrier.Disarm();

    [Test]
    public async Task S1_AfterMigration_TheB19ColumnsIndexAndConstraintsExist()
    {
        var columns = await QueryStringsAsync(
            "SELECT COLUMN_NAME + '|' + DATA_TYPE + '|' + CAST(ISNULL(CHARACTER_MAXIMUM_LENGTH, -1) AS varchar(10)) + '|' + IS_NULLABLE " +
            "FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = 'org' AND " +
            "((TABLE_NAME = 'LeaveLedgerEntries' AND COLUMN_NAME IN ('Reason', 'ReversesEntryId')) OR " +
            "(TABLE_NAME = 'LeaveAccrualRuns' AND COLUMN_NAME IN ('VoidedAtUtc', 'VoidedByUserId', 'VoidReason'))) ORDER BY TABLE_NAME, COLUMN_NAME");
        var reverses = await QueryStringsAsync(
            "SELECT CAST(CAST(i.is_unique AS int) AS varchar(1)) + '|' + ISNULL(i.filter_definition, '') FROM sys.indexes i " +
            "WHERE i.object_id = OBJECT_ID(N'[org].[LeaveLedgerEntries]') AND i.name = 'UX_LeaveLedgerEntries_Reverses'");
        var foreignKey = await QueryStringsAsync(
            "SELECT fk.delete_referential_action_desc FROM sys.foreign_keys fk " +
            "WHERE fk.parent_object_id = OBJECT_ID(N'[org].[LeaveLedgerEntries]') AND fk.name = 'FK_LeaveLedgerEntries_LeaveLedgerEntries_ReversesEntryId'");
        var checks = await QueryStringsAsync(
            "SELECT name + '|' + definition FROM sys.check_constraints WHERE parent_object_id IN " +
            "(OBJECT_ID(N'[org].[LeaveLedgerEntries]'), OBJECT_ID(N'[org].[LeaveAccrualRuns]')) ORDER BY name");
        var runFilters = await QueryStringsAsync(
            "SELECT i.name + '|' + ISNULL(i.filter_definition, '') FROM sys.indexes i " +
            "WHERE i.object_id = OBJECT_ID(N'[org].[LeaveAccrualRuns]') AND i.is_unique = 1 AND i.is_primary_key = 0 ORDER BY i.name");

        Assert.Multiple(() =>
        {
            // LeaveAccrualRuns first, then LeaveLedgerEntries (ordered by table, then column, case-insensitively).
            Assert.That(columns, Is.EqualTo(new[]
            {
                "VoidedAtUtc|datetime2|-1|YES",
                "VoidedByUserId|int|-1|YES",
                "VoidReason|nvarchar|500|YES",
                "Reason|nvarchar|500|YES",
                "ReversesEntryId|bigint|-1|YES",
            }));
            Assert.That(reverses, Has.Count.EqualTo(1), "UX_LeaveLedgerEntries_Reverses exists");
            Assert.That(reverses[0], Does.StartWith("1|").And.Contain("ReversesEntryId").And.Contain("IS NOT NULL"), "unique and filtered");
            Assert.That(foreignKey, Is.EqualTo(new[] { "NO_ACTION" }), "the self foreign key never cascades");
            Assert.That(checks, Has.Some.StartWith("CK_LeaveLedgerEntries_Reversal|"));
            Assert.That(checks, Has.Some.StartWith("CK_LeaveLedgerEntries_Reason|"));
            Assert.That(checks, Has.Some.StartWith("CK_LeaveAccrualRuns_Void|"));
            Assert.That(checks.Single(x => x.StartsWith("CK_LeaveLedgerEntries_EntryType|", StringComparison.Ordinal)), Does.Contain("(10)"));
            Assert.That(runFilters, Has.Count.EqualTo(2));
            Assert.That(runFilters, Has.All.Contain("VoidedAtUtc").And.All.Contain("IS NULL"), "both B12 indexes are for live runs only");
        });
    }

    [Test]
    public async Task S2_RowsThatBreakAB19Rule_AreRefused_AndB19EntriesCannotBeChanged()
    {
        // Valid B19 rows that net to 0 on a balance of 0: an adjustment, its reversal, and a manual opening with its reversal.
        var adjustment = Entry(_schemaBalanceId, LeaveLedgerEntryType.Adjustment, 1m, Reason);
        var opening = Entry(_schemaBalanceId, LeaveLedgerEntryType.ManualOpening, 2m, Reason);
        await AddEntriesAsync(adjustment, opening);
        var reversal = Entry(_schemaBalanceId, LeaveLedgerEntryType.Reversal, -1m, Reason, reverses: adjustment.Id);
        await AddEntriesAsync(reversal, Entry(_schemaBalanceId, LeaveLedgerEntryType.Reversal, -2m, Reason, reverses: opening.Id));

        var reversalWithoutTarget = await RefusedAsync(Entry(_schemaBalanceId, LeaveLedgerEntryType.Reversal, -1m, Reason));
        var adjustmentWithoutReason = await RefusedAsync(Entry(_schemaBalanceId, LeaveLedgerEntryType.Adjustment, 1m, reason: null));
        var adjustmentShortReason = await RefusedAsync(Entry(_schemaBalanceId, LeaveLedgerEntryType.Adjustment, 1m, "123456789"));
        var zeroOpening = await RefusedAsync(Entry(_schemaBalanceId, LeaveLedgerEntryType.ManualOpening, 0m, Reason));
        var adjustmentPointingAtAnEntry = await RefusedAsync(Entry(_schemaBalanceId, LeaveLedgerEntryType.Adjustment, 1m, Reason, reverses: reversal.Id));
        var secondReversal = await RefusedAsync(Entry(_schemaBalanceId, LeaveLedgerEntryType.Reversal, -1m, Reason, reverses: adjustment.Id));

        var runId = await AddRunAsync(_runOrg.Id);
        var voidWithoutReason = Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(
            "UPDATE [org].[LeaveAccrualRuns] SET [VoidedAtUtc] = SYSUTCDATETIME() WHERE [Id] = @id", runId));

        var update = Assert.ThrowsAsync<SqlException>(() =>
            ExecuteAsync("UPDATE [org].[LeaveLedgerEntries] SET [Reason] = N'Changed afterwards, not allowed.' WHERE [Id] = @id", reversal.Id));
        var delete = Assert.ThrowsAsync<SqlException>(() =>
            ExecuteAsync("DELETE FROM [org].[LeaveLedgerEntries] WHERE [Id] = @id", opening.Id));

        Assert.Multiple(() =>
        {
            Assert.That(reversalWithoutTarget, Does.Contain("CK_LeaveLedgerEntries_Reversal"), "type 10 without ReversesEntryId");
            Assert.That(adjustmentWithoutReason, Does.Contain("CK_LeaveLedgerEntries_Reason"), "type 9 with no reason");
            Assert.That(adjustmentShortReason, Does.Contain("CK_LeaveLedgerEntries_Reason"), "type 9 with 9 characters");
            Assert.That(zeroOpening, Does.Contain("CK_LeaveLedgerEntries_AmountSign"), "type 8 with amount 0");
            Assert.That(adjustmentPointingAtAnEntry, Does.Contain("CK_LeaveLedgerEntries_Reversal"), "a non-reversal with ReversesEntryId");
            Assert.That(secondReversal, Does.Contain("UX_LeaveLedgerEntries_Reverses"), "an entry is reversed once only");
            Assert.That(voidWithoutReason!.Message, Does.Contain("CK_LeaveAccrualRuns_Void"), "a run voided without a reason");
            Assert.That(update!.Number, Is.EqualTo(51017), "UPDATE of a type 10 entry");
            Assert.That(delete!.Number, Is.EqualTo(51017), "DELETE of a type 8 entry");
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, _org.Id);
        await AssertReversalsMatchAsync();
    }

    [Test]
    public async Task S3_AdjustmentWhileTheBalanceClashes_Returns409_SavesNoEntryAndNoAuditRow_ThenSaves()
    {
        var path = AdjustPath(_clashBalanceId);
        var auditBefore = await LedgerAuditCountAsync();
        Clash.ArmBalanceTouch(_clashBalanceId);

        var body = await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Post, await path, HttpStatusCode.Conflict, Request(2m));
        var afterClash = await ManualEntryCountAsync(_clashBalanceId);
        var auditAfterClash = await LedgerAuditCountAsync();

        Assert.Multiple(() =>
        {
            Assert.That(Clash.FiredFor, Is.EqualTo(OneShotClashInterceptor.Target<LeaveBalance>(_clashBalanceId)), "the clash ran");
            Assert.That(body, Does.Contain("This leave balance changed while your change was saving. Nothing was saved."));
            Assert.That(afterClash, Is.EqualTo(0), "no entry");
            Assert.That(auditAfterClash, Is.EqualTo(auditBefore), "no ledger audit row");
        });

        await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Post, await path, HttpStatusCode.OK, Request(2m));
        var saved = await ManualEntryCountAsync(_clashBalanceId);
        var auditAfter = await LedgerAuditCountAsync();
        Assert.Multiple(() =>
        {
            Assert.That(saved, Is.EqualTo(1));
            Assert.That(auditAfter, Is.EqualTo(auditBefore + 1), "the saved adjustment is audited");
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, _org.Id);
        await AssertReversalsMatchAsync();
    }

    [Test]
    public async Task S4_TwoReversalsOfTheSameEntryAtOnce_OneIs409_AndExactlyOneReversalIsSaved()
    {
        await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Post, await AdjustPath(_reverseRaceBalanceId), HttpStatusCode.OK, Request(3m));
        var adjustmentId = await Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.AsNoTracking()
            .Where(x => x.LeaveBalanceId == _reverseRaceBalanceId && x.EntryType == LeaveLedgerEntryType.Adjustment)
            .Select(x => x.Id)
            .SingleAsync());
        var path = $"/api/LeaveAdjustments/entries/{adjustmentId}/reverse";
        var body = new ReverseLeaveLedgerEntryRequestModel { Reason = "B19 SQL Server check: reversed twice at once." };
        Barrier.Arm(_reverseRaceBalanceId, parties: 2);

        var results = await Task.WhenAll(
            SendAsync(TestUsers.Admin, HttpMethod.Post, path, body),
            SendAsync(TestUsers.Admin, HttpMethod.Post, path, body));

        var reversals = await Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.CountAsync(x => x.ReversesEntryId == adjustmentId));
        Assert.Multiple(() =>
        {
            Assert.That(Barrier.Arrived, Is.EqualTo(2), "both saves were held until both had read");
            Assert.That(results.Select(r => r.Status).OrderBy(s => (int)s), Is.EqualTo(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }),
                string.Join(" | ", results.Select(r => $"{(int)r.Status}: {r.Body}")));
            Assert.That(reversals, Is.EqualTo(1), "exactly one reversal");
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, _org.Id);
        await AssertReversalsMatchAsync();
    }

    [Test]
    public async Task S5_AdjustmentAndApprovalOnTheSameBalanceAtOnce_OneIs409_AndOneEntryIsSaved()
    {
        Barrier.Arm(_approvalRaceBalanceId, parties: 2);

        var results = await Task.WhenAll(
            SendAsync(TestUsers.Admin, HttpMethod.Post, await AdjustPath(_approvalRaceBalanceId), Request(1m)),
            SendAsync(TestUsers.Manager(_manager), HttpMethod.Post, $"/api/LeaveRequests/{_approvalRaceRequestId}/approve", new ApproveLeaveRequestRequestModel()));

        var newEntries = await Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.CountAsync(x =>
            x.LeaveBalanceId == _approvalRaceBalanceId && x.EntryType != LeaveLedgerEntryType.Opening));
        Assert.Multiple(() =>
        {
            Assert.That(Barrier.Arrived, Is.EqualTo(2));
            Assert.That(results.Select(r => r.Status).OrderBy(s => (int)s), Is.EqualTo(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }),
                string.Join(" | ", results.Select(r => $"{(int)r.Status}: {r.Body}")));
            Assert.That(newEntries, Is.EqualTo(1), "exactly one new entry (AC 61)");
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, _org.Id);
        await AssertReversalsMatchAsync();
    }

    [Test]
    public async Task S6_AdjustmentAndYearResetOfTheOrganisationAtOnce_OneIs409_AndNothingOfItIsSaved()
    {
        Barrier.Arm(_resetRaceBalanceId, parties: 2);

        var results = await Task.WhenAll(
            SendAsync(TestUsers.Admin, HttpMethod.Post, await AdjustPath(_resetRaceBalanceId), Request(1m)),
            SendAsync(TestUsers.Admin, HttpMethod.Post, "/api/LeaveOperations/year-reset/run", new RunLeaveYearResetRequestModel
            {
                OrganizationId = _resetOrg.Id,
                LeaveYearStartDateUtc = Day(2027, 7, 1),
            }));

        var adjustments = await Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.CountAsync(x =>
            x.LeaveBalanceId == _resetRaceBalanceId && x.EntryType == LeaveLedgerEntryType.Adjustment));
        var resetEntries = await Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.CountAsync(x =>
            x.LeaveBalanceId == _resetRaceBalanceId && x.Source == LeaveLedgerSource.YearReset));
        var resets = await Factory.QueryDatabaseAsync(db => db.LeaveAccrualRuns.CountAsync(x => x.OrganizationId == _resetOrg.Id));
        Assert.Multiple(() =>
        {
            Assert.That(Barrier.Arrived, Is.EqualTo(2));
            Assert.That(results.Select(r => r.Status).OrderBy(s => (int)s), Is.EqualTo(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }),
                string.Join(" | ", results.Select(r => $"{(int)r.Status}: {r.Body}")));
            Assert.That((adjustments == 1 && resetEntries == 0 && resets == 0) || (adjustments == 0 && resetEntries > 0 && resets == 1), Is.True,
                $"exactly one side saved (adjustments {adjustments}, reset entries {resetEntries}, resets {resets}) (AC 64)");
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, _resetOrg.Id);
        await AssertReversalsMatchAsync();
    }

    [Test]
    public async Task S7_EveryReversalSaved_IsTheExactNegativeOfItsOriginal_OnTheSameBalance()
    {
        var reversals = await Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.CountAsync(x => x.EntryType == LeaveLedgerEntryType.Reversal));

        Assert.That(reversals, Is.GreaterThan(0), "the earlier cases saved reversals");
        await AssertReversalsMatchAsync();
    }

    // ---------- helpers ----------

    private static DateTime Day(int year, int month, int day) => new(year, month, day, 0, 0, 0, DateTimeKind.Utc);

    private static CreateLeaveBalanceAdjustmentRequestModel Request(decimal amount) => new()
    {
        Amount = amount,
        EffectiveDate = DateOnly.FromDateTime(DateTime.UtcNow),
        Reason = Reason,
    };

    private Task<string> AdjustPath(int balanceId)
        => Factory.QueryDatabaseAsync(async db =>
        {
            var balance = await db.LeaveBalances.AsNoTracking().SingleAsync(x => x.Id == balanceId);
            return $"/api/LeaveAdjustments/employee/{balance.EmployeeId}/type/{balance.LeaveTypeId}/adjustment";
        });

    /// <summary>A balance of <paramref name="available"/> with a backfill opening that explains it (dated 1 January this year).</summary>
    private async Task<int> ConsistentBalanceAsync(SeededEmployee employee, SeededOrganization organization, int leaveTypeId, decimal available)
    {
        var balanceId = await Seed.AddLeaveBalanceAsync(employee, organization, leaveTypeId, available);
        await Factory.ChangeDatabaseAsync(db =>
        {
            db.LeaveLedgerEntries.Add(new LeaveLedgerEntry
            {
                OrganizationId = organization.Id,
                LeaveBalanceId = balanceId,
                EmployeeId = employee.EmployeeId,
                LeaveTypeId = leaveTypeId,
                EntryType = LeaveLedgerEntryType.Opening,
                Amount = available,
                EffectiveDate = new DateTime(DateTime.UtcNow.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                RecordedAtUtc = DateTime.UtcNow,
                Source = LeaveLedgerSource.Backfill,
            });
            return Task.CompletedTask;
        });
        return balanceId;
    }

    private async Task<int> AddRunAsync(int organizationId)
    {
        var run = new LeaveAccrualRun
        {
            OrganizationId = organizationId,
            RunKind = LeaveAccrualRunKind.YearReset,
            PeriodStartDate = Day(2030, 1, 1),
            PeriodEndDate = Day(2030, 12, 31),
            AsOfDate = Day(2030, 1, 1),
            CompletedAtUtc = DateTime.UtcNow,
            RecordsLedgerEntries = true,
        };
        await Factory.ChangeDatabaseAsync(db =>
        {
            db.LeaveAccrualRuns.Add(run);
            return Task.CompletedTask;
        });
        return run.Id;
    }

    private LeaveLedgerEntry Entry(int balanceId, LeaveLedgerEntryType type, decimal amount, string? reason, long? reverses = null)
        => new()
        {
            OrganizationId = _org.Id,
            LeaveBalanceId = balanceId,
            LeaveTypeId = _leaveTypeId,
            EntryType = type,
            Amount = amount,
            EffectiveDate = DateTime.UtcNow.Date,
            RecordedAtUtc = DateTime.UtcNow,
            Source = type == LeaveLedgerEntryType.Reversal ? LeaveLedgerSource.ManualReversal : LeaveLedgerSource.ManualAdjustment,
            Reason = reason,
            ReversesEntryId = reverses,
        };

    private Task AddEntriesAsync(params LeaveLedgerEntry[] entries)
        => Factory.ChangeDatabaseAsync(async db =>
        {
            foreach (var entry in entries)
            {
                entry.EmployeeId = await db.LeaveBalances.Where(b => b.Id == entry.LeaveBalanceId).Select(b => b.EmployeeId).SingleAsync();
                db.LeaveLedgerEntries.Add(entry);
            }
        });

    private async Task<string> RefusedAsync(LeaveLedgerEntry entry)
    {
        try
        {
            await AddEntriesAsync(entry);
        }
        catch (DbUpdateException ex)
        {
            return ex.InnerException?.Message ?? ex.Message;
        }

        Assert.Fail($"A {entry.EntryType} entry of {entry.Amount} was saved, but it should have been refused.");
        return string.Empty;
    }

    private Task<int> ManualEntryCountAsync(int balanceId)
        => Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.CountAsync(x =>
            x.LeaveBalanceId == balanceId && (x.Source == LeaveLedgerSource.ManualAdjustment || x.Source == LeaveLedgerSource.ManualReversal)));

    private Task<int> LedgerAuditCountAsync()
        => Factory.QueryDatabaseAsync(db => db.AuditTrailEntries.CountAsync(x => x.EntityName == nameof(LeaveLedgerEntry)));

    /// <summary>S7: no reversal differs from the exact negative of its original, or sits on another balance or date.</summary>
    private async Task AssertReversalsMatchAsync()
    {
        var mismatches = await QueryStringsAsync(
            "SELECT CAST(r.[Id] AS varchar(20)) FROM [org].[LeaveLedgerEntries] r " +
            "JOIN [org].[LeaveLedgerEntries] o ON o.[Id] = r.[ReversesEntryId] " +
            "WHERE r.[EntryType] = 10 AND (r.[Amount] <> -o.[Amount] OR r.[LeaveBalanceId] <> o.[LeaveBalanceId] OR r.[EffectiveDate] <> o.[EffectiveDate])");
        Assert.That(mismatches, Is.Empty, "every reversal is the exact negative of its original, on the same balance and date");
    }

    private async Task<(HttpStatusCode Status, string Body)> SendAsync(TestUser user, HttpMethod method, string path, object body)
    {
        using var client = Factory.CreateClientAs(user);
        using var request = new HttpRequestMessage(method, path)
        {
            Content = JsonContent.Create(body, body.GetType(), options: ApiJson),
        };
        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private async Task<List<string>> QueryStringsAsync(string sql)
    {
        var rows = new List<string>();
        await using var connection = new SqlConnection(AppConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            rows.Add(reader.GetString(0));
        return rows;
    }

    private async Task ExecuteAsync(string sql, long id)
    {
        await using var connection = new SqlConnection(AppConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add(new SqlParameter("@id", System.Data.SqlDbType.BigInt) { Value = id });
        await command.ExecuteNonQueryAsync();
    }
}
