using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EMS.API.IntegrationTests.Harness;
using EMS.Application.DTOs.Leave;
using EMS.Domain.Database;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace EMS.API.IntegrationTests.SqlServer;

/// <summary>
/// B19 S8 to S13 on a real SQL Server: a run void is one transaction (a clash saves none of it), two voids of the same
/// run cannot both save, the filtered unique indexes allow one voided and one live run per period, a reset void blocked
/// by a real approval, and the migration's Down. Each case has its own organisation and ends with
/// <see cref="LedgerAssert"/> and the "every reversal is an exact negative" check.
/// </summary>
public sealed class LeaveRunVoidSqlServerTests : SqlServerTestFixture
{
    private const string VoidReason = "B19 SQL Server check: wrong rate in this run.";
    private const string LastB17Migration = "20261205120000_AddLeaveLedger";

    private static readonly JsonSerializerOptions ApiJson = new(JsonSerializerDefaults.Web);
    private static readonly DateTime AsOf = new(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime LeaveYearStart = new(2027, 7, 1, 0, 0, 0, DateTimeKind.Utc);

    private OneShotClashInterceptor? _clash;
    private LeaveBalanceSaveBarrierInterceptor? _barrier;

    private SeededOrganization _clashOrg = null!;
    private int _clashBalanceId;
    private SeededOrganization _raceOrg = null!;
    private int _raceBalanceId;
    private SeededOrganization _emptyRunOrg = null!;
    private SeededOrganization _catchUpOrg = null!;
    private int _catchUpLeaveTypeId;
    private SeededOrganization _rerunOrg = null!;
    private int _rerunLeaveTypeId;
    private SeededOrganization _resetOrg = null!;
    private SeededOrganization _approvalOrg = null!;
    private SeededEmployee _manager = null!;
    private int _approvalRequestId;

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

        (_clashOrg, _, _clashBalanceId) = await AccrualOrgAsync("B19 Void Clash Org", "VC");
        (_raceOrg, _, _raceBalanceId) = await AccrualOrgAsync("B19 Void Race Org", "VR");
        (_rerunOrg, _rerunLeaveTypeId, _) = await AccrualOrgAsync("B19 Void Rerun Org", "VN");
        (_catchUpOrg, _catchUpLeaveTypeId, _) = await AccrualOrgAsync("B19 Void Catch-up Org", "VK");
        _emptyRunOrg = await Seed.AddOrganizationAsync("B19 Empty Run Org");

        _resetOrg = await Seed.AddOrganizationAsync("B19 Reset Void Org");
        var resetLeaveType = await Seed.AddLeaveTypeAsync(_resetOrg, "B19 Reset Void Leave");
        await Seed.AddLeavePolicyRuleAsync(_resetOrg, resetLeaveType, 1m, maximumCarryForward: 10m);
        await ConsistentBalanceAsync(await Seed.AddEmployeeAsync(_resetOrg, "RA"), _resetOrg, resetLeaveType, 15m);
        await ConsistentBalanceAsync(await Seed.AddEmployeeAsync(_resetOrg, "RB"), _resetOrg, resetLeaveType, 4m);

        _approvalOrg = await Seed.AddOrganizationAsync("B19 Reset Approval Org");
        var approvalLeaveType = await Seed.AddLeaveTypeAsync(_approvalOrg, "B19 Reset Approval Leave");
        _manager = await Seed.AddEmployeeAsync(_approvalOrg, "RM");
        var employee = await Seed.AddEmployeeAsync(_approvalOrg, "RE", _manager);
        await ConsistentBalanceAsync(employee, _approvalOrg, approvalLeaveType, 12m);
        _approvalRequestId = await Seed.AddPendingLeaveRequestAsync(employee, _approvalOrg, approvalLeaveType, LeaveYearStart.AddDays(10));
    }

    [TearDown]
    public void DisarmBarrier() => Barrier.Disarm();

    [Test]
    public async Task S8_AccrualVoidWhileABalanceClashes_Returns409_SavesNoReversal_TheRunStaysLive_ThenVoids()
    {
        var runId = await AccrueAsync(_clashOrg);
        Clash.ArmBalanceTouch(_clashBalanceId);

        var body = await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Post, VoidPath(runId), HttpStatusCode.Conflict, VoidBody());
        var reversalsAfterClash = await ReversalCountAsync(_clashOrg.Id);
        var runAfterClash = await RunAsync(runId);

        Assert.Multiple(() =>
        {
            Assert.That(Clash.FiredFor, Is.EqualTo(OneShotClashInterceptor.Target<LeaveBalance>(_clashBalanceId)), "the clash ran");
            Assert.That(body, Does.Contain("Some leave balances changed while the void was saving. Nothing was saved."));
            Assert.That(reversalsAfterClash, Is.EqualTo(0), "no reversal");
            Assert.That(runAfterClash.VoidedAtUtc, Is.Null, "the run is still live");
        });

        await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Post, VoidPath(runId), HttpStatusCode.OK, VoidBody());
        var reversals = await ReversalCountAsync(_clashOrg.Id);
        var voided = await RunAsync(runId);
        Assert.Multiple(() =>
        {
            Assert.That(reversals, Is.EqualTo(2), "one per accrual entry");
            Assert.That(voided.VoidedAtUtc, Is.Not.Null);
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, _clashOrg.Id);
        await AssertReversalsMatchAsync();
    }

    [Test]
    public async Task S9_TwoVoidsOfTheSameRunAtOnce_OneIs409_AndExactlyOneSetOfReversalsIsSaved()
    {
        var runId = await AccrueAsync(_raceOrg);
        // Round 2: held on the run itself, so the second void is refused by the run's own check (row version and
        // VoidedAtUtc), whichever balance it reaches.
        Barrier.ArmRun(runId, parties: 2);

        var results = await Task.WhenAll(
            SendAsync(TestUsers.Admin, HttpMethod.Post, VoidPath(runId), VoidBody()),
            SendAsync(TestUsers.Admin, HttpMethod.Post, VoidPath(runId), VoidBody()));

        var reversals = await ReversalCountAsync(_raceOrg.Id);
        Assert.Multiple(() =>
        {
            Assert.That(Barrier.Arrived, Is.EqualTo(2), "both voids had read the run before either saved");
            Assert.That(results.Select(r => r.Status).OrderBy(s => (int)s), Is.EqualTo(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }),
                string.Join(" | ", results.Select(r => $"{(int)r.Status}: {r.Body}")));
            Assert.That(reversals, Is.EqualTo(2), "one set of reversals (AC 63)");
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, _raceOrg.Id);
        await AssertReversalsMatchAsync();
    }

    [Test]
    public async Task S9b_TwoVoidsOfARunWithNoEntriesAtOnce_TheRunsOwnCheckMakesOneA409()
    {
        // No entries, so no balance is in either save: only the run's row version and VoidedAtUtc can refuse one.
        var leaveTypeId = await Seed.AddLeaveTypeAsync(_emptyRunOrg, "B19 Empty Run Leave");
        var run = new LeaveAccrualRun
        {
            OrganizationId = _emptyRunOrg.Id,
            LeaveTypeId = leaveTypeId,
            RunKind = LeaveAccrualRunKind.Accrual,
            AccrualFrequency = AccrualFrequency.Monthly,
            PeriodStartDate = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc),
            PeriodEndDate = new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc),
            AsOfDate = AsOf,
            CompletedAtUtc = DateTime.UtcNow,
            RecordsLedgerEntries = true,
        };
        await Factory.ChangeDatabaseAsync(db =>
        {
            db.LeaveAccrualRuns.Add(run);
            return Task.CompletedTask;
        });
        var runId = run.Id;
        Barrier.ArmRun(runId, parties: 2);

        var results = await Task.WhenAll(
            SendAsync(TestUsers.Admin, HttpMethod.Post, VoidPath(runId), VoidBody()),
            SendAsync(TestUsers.Admin, HttpMethod.Post, VoidPath(runId), VoidBody()));

        var voidedAudits = await Factory.QueryDatabaseAsync(db => db.AuditTrailEntries.CountAsync(x =>
            x.EntityName == nameof(LeaveAccrualRun) && x.Action == "Modified" && x.EntityKey == "{\"Id\":" + runId + "}"));
        Assert.Multiple(() =>
        {
            Assert.That(Barrier.Arrived, Is.EqualTo(2), "both voids had read the run before either saved");
            Assert.That(results.Select(r => r.Status).OrderBy(s => (int)s), Is.EqualTo(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }),
                string.Join(" | ", results.Select(r => $"{(int)r.Status}: {r.Body}")));
            Assert.That(voidedAudits, Is.EqualTo(1), "only one void saved");
        });
    }

    [Test]
    public async Task S14_AVoidAndACatchUpIntoTheSameRunAtOnce_OneIs409_AndNoAccrualOutlivesItsVoidedRun()
    {
        // Review C1: the catch-up is for an employee whose balance the void never loads.
        var runId = await AccrueAsync(_catchUpOrg);
        var newcomer = await Seed.AddEmployeeAsync(_catchUpOrg, "VKX");
        var newcomerBalanceId = await Seed.AddLeaveBalanceAsync(newcomer, _catchUpOrg, _catchUpLeaveTypeId, 0m);
        Barrier.ArmRun(runId, parties: 2);

        var results = await Task.WhenAll(
            SendAsync(TestUsers.Admin, HttpMethod.Post, "/api/LeaveOperations/accrual/run", new RunLeaveAccrualRequestModel
            {
                OrganizationId = _catchUpOrg.Id,
                AsOfUtc = AsOf,
            }),
            SendAsync(TestUsers.Admin, HttpMethod.Post, VoidPath(runId), VoidBody()));

        var run = await RunAsync(runId);
        var newcomerEntries = await Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.CountAsync(x =>
            x.LeaveBalanceId == newcomerBalanceId && x.EntryType == LeaveLedgerEntryType.Accrual));
        Assert.Multiple(() =>
        {
            Assert.That(Barrier.Arrived, Is.EqualTo(2), "the catch-up and the void both touch the run");
            Assert.That(results.Select(r => r.Status).OrderBy(s => (int)s), Is.EqualTo(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }),
                string.Join(" | ", results.Select(r => $"{(int)r.Status}: {r.Body}")));
            Assert.That(run.VoidedAtUtc is null ? newcomerEntries == 1 : newcomerEntries == 0, Is.True,
                $"either the catch-up saved and the run is live, or the void saved and there is no catch-up (voided: {run.VoidedAtUtc is not null}, entries: {newcomerEntries})");
        });
        await AssertNoLiveAccrualOnAVoidedRunAsync();
        await LedgerAssert.MatchesBalancesAsync(Factory, _catchUpOrg.Id);
        await AssertReversalsMatchAsync();
    }

    [Test]
    public async Task S10_VoidThenReRunThePeriod_TwoRunRows_AndASecondLiveRunIsStillRefused()
    {
        var runId = await AccrueAsync(_rerunOrg);
        await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Post, VoidPath(runId), HttpStatusCode.OK, VoidBody());
        await AccrueAsync(_rerunOrg);

        var runs = await Factory.QueryDatabaseAsync(db => db.LeaveAccrualRuns.AsNoTracking()
            .Where(x => x.OrganizationId == _rerunOrg.Id && x.RunKind == LeaveAccrualRunKind.Accrual)
            .ToListAsync());
        var live = runs.Single(x => x.VoidedAtUtc == null);

        // A direct insert of a second live run for the same period: the filtered unique index still refuses it.
        var duplicate = Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(
            "INSERT INTO [org].[LeaveAccrualRuns] ([OrganizationId], [LeaveTypeId], [RunKind], [AccrualFrequency], [PeriodStartDate], " +
            "[PeriodEndDate], [AsOfDate], [EmployeesProcessed], [BalancesCreated], [BalancesUpdated], [CompletedAtUtc], [RecordsLedgerEntries]) " +
            "VALUES (@organizationId, @leaveTypeId, 1, 1, @start, @end, @start, 0, 0, 0, SYSUTCDATETIME(), 1)",
            new SqlParameter("@organizationId", System.Data.SqlDbType.Int) { Value = _rerunOrg.Id },
            new SqlParameter("@leaveTypeId", System.Data.SqlDbType.Int) { Value = _rerunLeaveTypeId },
            new SqlParameter("@start", System.Data.SqlDbType.Date) { Value = live.PeriodStartDate },
            new SqlParameter("@end", System.Data.SqlDbType.Date) { Value = live.PeriodEndDate }));

        Assert.Multiple(() =>
        {
            Assert.That(runs, Has.Count.EqualTo(2), "the voided run and the new live run (AC 32)");
            Assert.That(runs.Count(x => x.VoidedAtUtc != null), Is.EqualTo(1));
            Assert.That(runs.Select(x => x.PeriodStartDate).Distinct().Count(), Is.EqualTo(1), "the same period");
            Assert.That(duplicate!.Message, Does.Contain("UX_LeaveAccrualRuns_Accrual_Period"));
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, _rerunOrg.Id);
        await AssertReversalsMatchAsync();
    }

    [Test]
    public async Task S11_ResetVoidThenReRunTheSameLeaveYear_TheResetIndexAllowsIt()
    {
        await ResetAsync(_resetOrg, HttpStatusCode.OK);
        var resetId = await Factory.QueryDatabaseAsync(db => db.LeaveAccrualRuns.AsNoTracking()
            .Where(x => x.OrganizationId == _resetOrg.Id && x.RunKind == LeaveAccrualRunKind.YearReset)
            .Select(x => x.Id)
            .SingleAsync());

        await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Post, VoidPath(resetId), HttpStatusCode.OK, VoidBody());
        var afterVoid = await Factory.QueryDatabaseAsync(db => db.LeaveBalances.AsNoTracking()
            .Where(x => x.OrganizationId == _resetOrg.Id).OrderBy(x => x.Id).ToListAsync());
        var rerun = await ResetAsync(_resetOrg, HttpStatusCode.OK);
        var resets = await Factory.QueryDatabaseAsync(db => db.LeaveAccrualRuns.AsNoTracking()
            .Where(x => x.OrganizationId == _resetOrg.Id && x.RunKind == LeaveAccrualRunKind.YearReset)
            .ToListAsync());

        Assert.Multiple(() =>
        {
            Assert.That(afterVoid.Select(x => x.OpeningBalance + x.AccruedAmount + x.AdjustedAmount + x.CarryForwardAmount - x.UsedAmount),
                Is.EqualTo(new[] { 15m, 4m }), "back to the year-end amounts");
            Assert.That(afterVoid.All(x => x.CarryForwardAmount == 0m), Is.True);
            Assert.That(rerun.GetProperty("alreadyReset").GetBoolean(), Is.False, "AC 41");
            Assert.That(resets, Has.Count.EqualTo(2));
            Assert.That(resets.Count(x => x.VoidedAtUtc == null), Is.EqualTo(1));
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, _resetOrg.Id);
        await AssertReversalsMatchAsync();
    }

    [Test]
    public async Task S12_ResetVoid_IsRefusedAfterARealApproval()
    {
        await ResetAsync(_approvalOrg, HttpStatusCode.OK);
        await ExpectStatusAsync(TestUsers.Manager(_manager), HttpMethod.Post, $"/api/LeaveRequests/{_approvalRequestId}/approve", HttpStatusCode.OK, new ApproveLeaveRequestRequestModel());
        var resetId = await Factory.QueryDatabaseAsync(db => db.LeaveAccrualRuns.AsNoTracking()
            .Where(x => x.OrganizationId == _approvalOrg.Id && x.RunKind == LeaveAccrualRunKind.YearReset)
            .Select(x => x.Id)
            .SingleAsync());

        var body = await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Post, VoidPath(resetId), HttpStatusCode.BadRequest, VoidBody());

        var reset = await RunAsync(resetId);
        var reversals = await ReversalCountAsync(_approvalOrg.Id);
        Assert.Multiple(() =>
        {
            Assert.That(body, Does.Contain("Leave has changed since this year reset"));
            Assert.That(reset.VoidedAtUtc, Is.Null);
            Assert.That(reversals, Is.EqualTo(0));
        });
        await LedgerAssert.MatchesBalancesAsync(Factory, _approvalOrg.Id);
    }

    [Test]
    public async Task S13_MigrationDown_RestoresTheB17Shape_OnADatabaseWithoutB19Rows_AndRefusesOnceTheyExist()
    {
        var name = $"ems_t_{Guid.NewGuid():N}";
        var connectionString = new SqlConnectionStringBuilder(AppConnectionString) { InitialCatalog = name }.ConnectionString;
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(connectionString, sql => sql.MigrationsAssembly(typeof(AppDbContext).Assembly.GetName().Name!))
            .Options;
        try
        {
            await using (var db = new AppDbContext(options))
            {
                await db.Database.MigrateAsync();
                await db.GetService<IMigrator>().MigrateAsync(LastB17Migration);
            }

            var checksDown = await QueryStringsAsync(connectionString,
                "SELECT name + '|' + definition FROM sys.check_constraints WHERE parent_object_id IN " +
                "(OBJECT_ID(N'[org].[LeaveLedgerEntries]'), OBJECT_ID(N'[org].[LeaveAccrualRuns]')) ORDER BY name");
            var columnsDown = await QueryStringsAsync(connectionString,
                "SELECT COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = 'org' AND COLUMN_NAME IN " +
                "('Reason', 'ReversesEntryId', 'RowVersion', 'VoidedAtUtc', 'VoidedByUserId', 'VoidReason') AND TABLE_NAME IN ('LeaveLedgerEntries', 'LeaveAccrualRuns')");
            var filtersDown = await QueryStringsAsync(connectionString,
                "SELECT ISNULL(filter_definition, '') FROM sys.indexes WHERE object_id = OBJECT_ID(N'[org].[LeaveAccrualRuns]') AND is_unique = 1 AND is_primary_key = 0");
            var triggerDown = await QueryStringsAsync(connectionString,
                "SELECT name FROM sys.triggers WHERE parent_id = OBJECT_ID(N'[org].[LeaveLedgerEntries]')");

            Assert.Multiple(() =>
            {
                Assert.That(columnsDown, Is.Empty, "the B19 columns are gone");
                Assert.That(checksDown.Select(x => x.Split('|')[0]), Is.EqualTo(new[]
                {
                    "CK_LeaveAccrualRuns_KindLeaveType",
                    "CK_LeaveAccrualRuns_PeriodOrder",
                    "CK_LeaveLedgerEntries_AccrualPeriod",
                    "CK_LeaveLedgerEntries_AmountSign",
                    "CK_LeaveLedgerEntries_Cause",
                    "CK_LeaveLedgerEntries_EntryType",
                }));
                Assert.That(checksDown.Single(x => x.StartsWith("CK_LeaveLedgerEntries_EntryType|", StringComparison.Ordinal)), Does.Contain("(7)"));
                Assert.That(filtersDown, Has.Count.EqualTo(2));
                Assert.That(filtersDown, Has.None.Contain("VoidedAtUtc"), "the B12 filters are back");
                Assert.That(triggerDown, Is.EqualTo(new[] { "TR_LeaveLedgerEntries_AppendOnly" }), "the trigger is untouched");
            });

            // Up again, add a voided run, and Down must refuse with 51019 (nothing changes).
            await using (var db = new AppDbContext(options))
            {
                await db.Database.MigrateAsync();
                var organization = new Organization { Name = "B19 Down Org", IsActive = true };
                db.Organizations.Add(organization);
                await db.SaveChangesAsync();
                db.LeaveAccrualRuns.Add(new LeaveAccrualRun
                {
                    OrganizationId = organization.Id,
                    RunKind = LeaveAccrualRunKind.YearReset,
                    PeriodStartDate = LeaveYearStart,
                    PeriodEndDate = LeaveYearStart.AddYears(1).AddDays(-1),
                    AsOfDate = LeaveYearStart,
                    CompletedAtUtc = DateTime.UtcNow,
                    RecordsLedgerEntries = true,
                    VoidedAtUtc = DateTime.UtcNow,
                    VoidReason = VoidReason,
                });
                await db.SaveChangesAsync();
            }

            Exception? refused = null;
            await using (var db = new AppDbContext(options))
            {
                try
                {
                    await db.GetService<IMigrator>().MigrateAsync(LastB17Migration);
                }
                catch (Exception ex)
                {
                    refused = ex;
                }
            }

            var stillThere = await QueryStringsAsync(connectionString,
                "SELECT COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = 'org' AND TABLE_NAME = 'LeaveAccrualRuns' AND COLUMN_NAME = 'VoidReason'");
            Assert.Multiple(() =>
            {
                Assert.That(refused, Is.Not.Null, "Down must refuse once B19 rows exist");
                Assert.That(Messages(refused), Does.Contain("Leave adjustments or voided runs exist"));
                Assert.That(stillThere, Is.EqualTo(new[] { "VoidReason" }), "nothing was changed");
            });
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await DropDatabaseAsync(name);
        }
    }

    // ---------- helpers ----------

    private static string VoidPath(int runId) => $"/api/LeaveOperations/runs/{runId}/void";

    private static VoidLeaveRunRequestModel VoidBody() => new() { Reason = VoidReason, AllowNegativeBalance = true };

    private static string Messages(Exception? ex)
    {
        var messages = new List<string>();
        for (var current = ex; current is not null; current = current.InnerException)
            messages.Add(current.Message);
        return string.Join(" | ", messages);
    }

    /// <summary>An organisation with a Monthly rule of 2 and two employees with consistent balances of 0.</summary>
    private async Task<(SeededOrganization Organization, int LeaveTypeId, int FirstBalanceId)> AccrualOrgAsync(string label, string prefix)
    {
        var organization = await Seed.AddOrganizationAsync(label);
        var leaveTypeId = await Seed.AddLeaveTypeAsync(organization, label + " Leave");
        await Seed.AddLeavePolicyRuleAsync(organization, leaveTypeId, 2m);
        var first = await Seed.AddLeaveBalanceAsync(await Seed.AddEmployeeAsync(organization, prefix + "1"), organization, leaveTypeId, 0m);
        await Seed.AddLeaveBalanceAsync(await Seed.AddEmployeeAsync(organization, prefix + "2"), organization, leaveTypeId, 0m);
        return (organization, leaveTypeId, first);
    }

    private async Task ConsistentBalanceAsync(SeededEmployee employee, SeededOrganization organization, int leaveTypeId, decimal available)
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
                EffectiveDate = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                RecordedAtUtc = DateTime.UtcNow.AddMinutes(-5),
                Source = LeaveLedgerSource.Backfill,
            });
            return Task.CompletedTask;
        });
    }

    /// <summary>Runs accrual as of 20 November 2026 and returns the organisation's live ledger-era run id.</summary>
    private async Task<int> AccrueAsync(SeededOrganization organization)
    {
        await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Post, "/api/LeaveOperations/accrual/run", HttpStatusCode.OK, new RunLeaveAccrualRequestModel
        {
            OrganizationId = organization.Id,
            AsOfUtc = AsOf,
        });
        return await Factory.QueryDatabaseAsync(db => db.LeaveAccrualRuns.AsNoTracking()
            .Where(x => x.OrganizationId == organization.Id && x.RunKind == LeaveAccrualRunKind.Accrual && x.VoidedAtUtc == null)
            .Select(x => x.Id)
            .SingleAsync());
    }

    private async Task<JsonElement> ResetAsync(SeededOrganization organization, HttpStatusCode expected)
    {
        const string path = "/api/LeaveOperations/year-reset/run";
        var body = await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Post, path, expected, new RunLeaveYearResetRequestModel
        {
            OrganizationId = organization.Id,
            LeaveYearStartDateUtc = LeaveYearStart,
        });
        return ParseJson(body, TestUsers.Admin, HttpMethod.Post, path);
    }

    private Task<LeaveAccrualRun> RunAsync(int runId)
        => Factory.QueryDatabaseAsync(db => db.LeaveAccrualRuns.AsNoTracking().SingleAsync(x => x.Id == runId));

    private Task<int> ReversalCountAsync(int organizationId)
        => Factory.QueryDatabaseAsync(db => db.LeaveLedgerEntries.CountAsync(x =>
            x.OrganizationId == organizationId && x.EntryType == LeaveLedgerEntryType.Reversal));

    /// <summary>Review C1: every Accrual entry of a voided run has been reversed.</summary>
    private async Task AssertNoLiveAccrualOnAVoidedRunAsync()
    {
        var orphans = await QueryStringsAsync(AppConnectionString,
            "SELECT CAST(e.[Id] AS varchar(20)) FROM [org].[LeaveLedgerEntries] e " +
            "JOIN [org].[LeaveAccrualRuns] r ON r.[Id] = e.[LeaveAccrualRunId] " +
            "WHERE r.[VoidedAtUtc] IS NOT NULL AND e.[EntryType] = 2 " +
            "AND NOT EXISTS (SELECT 1 FROM [org].[LeaveLedgerEntries] x WHERE x.[ReversesEntryId] = e.[Id])");
        Assert.That(orphans, Is.Empty, "no live accrual is left on a voided run");
    }

    private async Task AssertReversalsMatchAsync()
    {
        var mismatches = await QueryStringsAsync(AppConnectionString,
            "SELECT CAST(r.[Id] AS varchar(20)) FROM [org].[LeaveLedgerEntries] r " +
            "JOIN [org].[LeaveLedgerEntries] o ON o.[Id] = r.[ReversesEntryId] " +
            "WHERE r.[EntryType] = 10 AND (r.[Amount] <> -o.[Amount] OR r.[LeaveBalanceId] <> o.[LeaveBalanceId] OR r.[EffectiveDate] <> o.[EffectiveDate])");
        Assert.That(mismatches, Is.Empty, "every reversal is the exact negative of its original, on the same balance and date (S7)");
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

    private static async Task<List<string>> QueryStringsAsync(string connectionString, string sql)
    {
        var rows = new List<string>();
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            rows.Add(reader.GetString(0));
        return rows;
    }

    private async Task ExecuteAsync(string sql, params SqlParameter[] parameters)
    {
        await using var connection = new SqlConnection(AppConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.AddRange(parameters);
        await command.ExecuteNonQueryAsync();
    }

    private async Task DropDatabaseAsync(string name)
    {
        try
        {
            await using var connection = new SqlConnection(ServerConnectionString);
            await connection.OpenAsync();
            // The name is generated here (prefix plus a GUID), so it is safe in the statement; DROP DATABASE takes no parameter.
            var sql = $"""
                IF DB_ID(N'{name}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{name}];
                END
                """;
            await using var command = new SqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync();
        }
        catch (SqlException ex)
        {
            TestContext.Progress.WriteLine($"Warning: could not drop test database {name}: {ex.Message}");
        }
    }
}
