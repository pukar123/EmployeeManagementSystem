using EMS.API.IntegrationTests.Harness;
using EMS.Domain.Database;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;

namespace EMS.API.IntegrationTests.Access;

/// <summary>
/// Extra rows for <see cref="LeaveRunVoidTests"/> (B19), on top of <see cref="TestSeed"/>. Ids are fixed in the 73xx
/// range, which no other seed uses. Each case has its own organisation:
/// <list type="bullet">
/// <item>Accrual org (7301): Monthly rule 2.92 hours, proration on; VA1 and VA2 joined in 2023. The new hire VA3 is
/// added by the case. A run recorded before the ledger (<c>RecordsLedgerEntries</c> = 0) for an old period.</item>
/// <item>Reset org (7302): cap 40 hours; worked example 6's year-end amounts VR1 50, VR2 -4 and VR3 90, each explained by
/// a backfill opening.</item>
/// <item>Blocked-by-run org (7303) and blocked-by-approval org (7304): one balance of 12 days each (no cap); 7304 has a
/// manager and a pending 3-day request.</item>
/// </list>
/// </summary>
public static class LeaveRunVoidSeed
{
    public const int AccrualOrganizationId = 7301;
    public const int ResetOrganizationId = 7302;
    public const int BlockedByRunOrganizationId = 7303;
    public const int BlockedByApprovalOrganizationId = 7304;

    public const int AccrualLeaveTypeId = 7301;
    public const int ResetLeaveTypeId = 7302;
    public const int BlockedByRunLeaveTypeId = 7303;
    public const int BlockedByApprovalLeaveTypeId = 7304;

    public const int PreLedgerRunId = 7301;
    public const decimal AccrualRate = 2.92m;

    public static readonly SeededEmployee VA1 = new("VA1", EmployeeId: 7311, UserId: 7361, FirstName: "Ann", LastName: "One");
    public static readonly SeededEmployee VA2 = new("VA2", EmployeeId: 7312, UserId: 7362, FirstName: "Eve", LastName: "Two");
    public static readonly SeededEmployee VA3 = new("VA3", EmployeeId: 7313, UserId: 7363, FirstName: "Sam", LastName: "NewHire");
    public static readonly SeededEmployee VR1 = new("VR1", EmployeeId: 7321, UserId: 7371, FirstName: "Rae", LastName: "Capped");
    public static readonly SeededEmployee VR2 = new("VR2", EmployeeId: 7322, UserId: 7372, FirstName: "Rex", LastName: "Deficit");
    public static readonly SeededEmployee VR3 = new("VR3", EmployeeId: 7323, UserId: 7373, FirstName: "Ria", LastName: "Big");
    public static readonly SeededEmployee VB1 = new("VB1", EmployeeId: 7331, UserId: 7381, FirstName: "Bo", LastName: "Blocked");
    public static readonly SeededEmployee VM = new("VM", EmployeeId: 7340, UserId: 7390, FirstName: "Max", LastName: "Manager");
    public static readonly SeededEmployee VP1 = new("VP1", EmployeeId: 7341, UserId: 7391, FirstName: "Pia", LastName: "Pending");

    public const int BalanceVR1 = 7321;
    public const int BalanceVR2 = 7322;
    public const int BalanceVR3 = 7323;
    public const int BalanceVB1 = 7331;
    public const int BalanceVP1 = 7341;
    public const int RequestVP1 = 7341;

    /// <summary>The leave year the reset cases reset: 1 January next year.</summary>
    public static DateTime NextLeaveYearStart => new(DateTime.UtcNow.Year + 1, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static DateTime YearStart => new(DateTime.UtcNow.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    internal static Task AddRowsAsync(AppDbContext db)
    {
        var now = DateTime.UtcNow;
        foreach (var (id, name) in new[]
                 {
                     (AccrualOrganizationId, "B19 Void Accrual Org"),
                     (ResetOrganizationId, "B19 Void Reset Org"),
                     (BlockedByRunOrganizationId, "B19 Reset Blocked By Run Org"),
                     (BlockedByApprovalOrganizationId, "B19 Reset Blocked By Approval Org"),
                 })
        {
            db.Organizations.Add(new Organization { Id = id, Name = name, IsActive = true });
        }

        AddLeaveType(db, AccrualOrganizationId, AccrualLeaveTypeId, "Annual leave", LeaveUnit.Hours, now);
        AddLeaveType(db, ResetOrganizationId, ResetLeaveTypeId, "Annual leave", LeaveUnit.Hours, now);
        AddLeaveType(db, BlockedByRunOrganizationId, BlockedByRunLeaveTypeId, "Annual leave", LeaveUnit.Days, now);
        AddLeaveType(db, BlockedByApprovalOrganizationId, BlockedByApprovalLeaveTypeId, "Annual leave", LeaveUnit.Days, now);

        var ruleStart = YearStart.AddYears(-1);
        AddRule(db, AccrualOrganizationId, AccrualLeaveTypeId, 7301, AccrualRate, cap: null, ruleStart, now);
        AddRule(db, ResetOrganizationId, ResetLeaveTypeId, 7302, AccrualRate, cap: 40m, ruleStart, now);
        AddRule(db, BlockedByRunOrganizationId, BlockedByRunLeaveTypeId, 7303, 1m, cap: null, ruleStart, now);

        db.Employees.Add(NewEmployee(VA1, AccrualOrganizationId, null, now));
        db.Employees.Add(NewEmployee(VA2, AccrualOrganizationId, null, now));
        foreach (var employee in new[] { VR1, VR2, VR3 })
            db.Employees.Add(NewEmployee(employee, ResetOrganizationId, null, now));
        db.Employees.Add(NewEmployee(VB1, BlockedByRunOrganizationId, null, now));
        db.Employees.Add(NewEmployee(VM, BlockedByApprovalOrganizationId, null, now));
        db.Employees.Add(NewEmployee(VP1, BlockedByApprovalOrganizationId, VM.EmployeeId, now));

        // A run recorded before the ledger (docs/leave-accrual-runs-backfill.md): it can never be voided.
        var oldPeriod = YearStart.AddYears(-1);
        db.LeaveAccrualRuns.Add(new LeaveAccrualRun
        {
            Id = PreLedgerRunId,
            OrganizationId = AccrualOrganizationId,
            LeaveTypeId = AccrualLeaveTypeId,
            RunKind = LeaveAccrualRunKind.Accrual,
            AccrualFrequency = AccrualFrequency.Monthly,
            PeriodStartDate = oldPeriod,
            PeriodEndDate = oldPeriod.AddMonths(1).AddDays(-1),
            AsOfDate = oldPeriod,
            CompletedAtUtc = oldPeriod.AddDays(1),
            RecordsLedgerEntries = false,
        });

        // Worked example 6's year-end amounts.
        AddConsistentBalance(db, BalanceVR1, ResetOrganizationId, VR1, ResetLeaveTypeId, 50m, now);
        AddConsistentBalance(db, BalanceVR2, ResetOrganizationId, VR2, ResetLeaveTypeId, -4m, now);
        AddConsistentBalance(db, BalanceVR3, ResetOrganizationId, VR3, ResetLeaveTypeId, 90m, now);
        AddConsistentBalance(db, BalanceVB1, BlockedByRunOrganizationId, VB1, BlockedByRunLeaveTypeId, 12m, now);
        AddConsistentBalance(db, BalanceVP1, BlockedByApprovalOrganizationId, VP1, BlockedByApprovalLeaveTypeId, 12m, now);

        db.LeaveRequests.Add(new LeaveRequest
        {
            Id = RequestVP1,
            OrganizationId = BlockedByApprovalOrganizationId,
            EmployeeId = VP1.EmployeeId,
            LeaveTypeId = BlockedByApprovalLeaveTypeId,
            StartDateUtc = NextLeaveYearStart.AddDays(40),
            EndDateUtc = NextLeaveYearStart.AddDays(42),
            Unit = LeaveUnit.Days,
            RequestedAmount = 3m,
            Reason = "B19 seed",
            Status = LeaveRequestStatus.Pending,
            SubmittedAtUtc = now,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });

        return Task.CompletedTask;
    }

    /// <summary>The new hire VA3, who joined on the first day of the current month, added after the month was accrued.</summary>
    internal static Task AddNewHireAsync(AppDbContext db)
    {
        if (db.Employees.Any(x => x.Id == VA3.EmployeeId))
            return Task.CompletedTask;

        var today = DateTime.UtcNow.Date;
        var employee = NewEmployee(VA3, AccrualOrganizationId, null, DateTime.UtcNow);
        employee.DateJoined = new DateTime(today.Year, today.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        db.Employees.Add(employee);
        return Task.CompletedTask;
    }

    private static void AddLeaveType(AppDbContext db, int organizationId, int id, string name, LeaveUnit unit, DateTime now)
        => db.LeaveTypes.Add(new LeaveType
        {
            Id = id,
            OrganizationId = organizationId,
            Name = name,
            Unit = unit,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });

    private static void AddRule(
        AppDbContext db, int organizationId, int leaveTypeId, int ruleId, decimal rate, decimal? cap, DateTime effectiveFrom, DateTime now)
        => db.LeavePolicyRules.Add(new LeavePolicyRule
        {
            Id = ruleId,
            OrganizationId = organizationId,
            LeaveTypeId = leaveTypeId,
            AccrualRatePerPeriod = rate,
            AccrualFrequency = AccrualFrequency.Monthly,
            EnableProration = true,
            MaximumCarryForward = cap,
            IsActive = true,
            EffectiveFromDateUtc = effectiveFrom,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });

    private static void AddConsistentBalance(
        AppDbContext db, int id, int organizationId, SeededEmployee employee, int leaveTypeId, decimal available, DateTime now)
    {
        db.LeaveBalances.Add(new LeaveBalance
        {
            Id = id,
            OrganizationId = organizationId,
            EmployeeId = employee.EmployeeId,
            LeaveTypeId = leaveTypeId,
            OpeningBalance = available,
            BalanceAsOfUtc = YearStart,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });
        db.LeaveLedgerEntries.Add(new LeaveLedgerEntry
        {
            Id = id,
            OrganizationId = organizationId,
            LeaveBalanceId = id,
            EmployeeId = employee.EmployeeId,
            LeaveTypeId = leaveTypeId,
            EntryType = LeaveLedgerEntryType.Opening,
            Amount = available,
            EffectiveDate = YearStart,
            RecordedAtUtc = now.AddMinutes(-5),
            Source = LeaveLedgerSource.Backfill,
        });
    }

    private static Employee NewEmployee(SeededEmployee seeded, int organizationId, int? managerId, DateTime now) => new()
    {
        Id = seeded.EmployeeId,
        OrganizationId = organizationId,
        ManagerId = managerId,
        EmployeeNumber = $"T-{seeded.Label}-B19",
        FirstName = seeded.FirstName,
        LastName = seeded.LastName,
        Email = $"{seeded.Label.ToLowerInvariant()}.b19@ems-tests.invalid",
        DateOfBirth = new DateTime(1990, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        DateJoined = new DateTime(2023, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        EmploymentStatus = EmploymentStatus.Active,
        IsActive = true,
        IsArchived = false,
        ExternalIdentityKey = seeded.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture),
        CreatedAtUtc = now,
        UpdatedAtUtc = now,
    };
}
