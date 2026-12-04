using EMS.API.IntegrationTests.Harness;
using EMS.Domain.Database;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;

namespace EMS.API.IntegrationTests.Access;

/// <summary>
/// Extra rows for <see cref="LeaveLedgerTests"/> (B17), added on top of <see cref="TestSeed"/> and never changing O1,
/// M1, E1 or E2. Ids are fixed in the 92xx range, which no other seed uses (91xx is taken by the safe-upload fixture),
/// so cases can name them. Each case has its own organisation:
/// <list type="bullet">
/// <item>Approval org (9201): manager LM and employee LA (reports to LM) with 12.00 available and a pending 3-day
/// request; the balance has its opening entry, so it starts consistent.</item>
/// <item>Accrual org (9202): Monthly rule 1.67, proration on; employee AA joined in 2023. The new hire AC is added by the
/// case itself.</item>
/// <item>Reset org (9203): the B11 shapes R1 (15 available, cap 10), R2 (−3, cap 10) and R3 (15, no cap), each with an
/// opening entry.</item>
/// <item>Backfill org (9204): balances with no entries: BF1 (16.20 available), BF2 (0) and BF3 (opening 10 = carry 10,
/// the old doubling fingerprint).</item>
/// <item>Consistency org (9205): CS1 stored 13.00 with an opening of 13.00, and CS2, a pre-ledger 8.00 with no
/// entries.</item>
/// </list>
/// </summary>
public static class LeaveLedgerSeed
{
    public const int ApprovalOrganizationId = 9201;
    public const int AccrualOrganizationId = 9202;
    public const int ResetOrganizationId = 9203;
    public const int BackfillOrganizationId = 9204;
    public const int ConsistencyOrganizationId = 9205;

    public const int ApprovalLeaveTypeId = 9201;
    public const int AccrualLeaveTypeId = 9202;
    public const int CappedLeaveTypeId = 9203;
    public const int UncappedLeaveTypeId = 9204;
    public const int BackfillLeaveTypeId = 9205;
    public const int ConsistencyLeaveTypeId = 9206;

    public const int CappedRuleId = 9203;
    public const decimal AccrualRate = 1.67m;

    public static readonly SeededEmployee LM = new("LM", EmployeeId: 9210, UserId: 9260, FirstName: "Lee", LastName: "Manager");
    public static readonly SeededEmployee LA = new("LA", EmployeeId: 9211, UserId: 9261, FirstName: "Lia", LastName: "Approval");
    public static readonly SeededEmployee AA = new("AA", EmployeeId: 9221, UserId: 9271, FirstName: "Ari", LastName: "Accrual");
    public static readonly SeededEmployee AC = new("AC", EmployeeId: 9222, UserId: 9272, FirstName: "Cal", LastName: "NewHire");
    public static readonly SeededEmployee R1 = new("LR1", EmployeeId: 9231, UserId: 9281, FirstName: "Rae", LastName: "Capped");
    public static readonly SeededEmployee R2 = new("LR2", EmployeeId: 9232, UserId: 9282, FirstName: "Rex", LastName: "Negative");
    public static readonly SeededEmployee R3 = new("LR3", EmployeeId: 9233, UserId: 9283, FirstName: "Ria", LastName: "Uncapped");
    public static readonly SeededEmployee BF1 = new("BF1", EmployeeId: 9241, UserId: 9291, FirstName: "Bo", LastName: "Normal");
    public static readonly SeededEmployee BF2 = new("BF2", EmployeeId: 9242, UserId: 9292, FirstName: "Bea", LastName: "Zero");
    public static readonly SeededEmployee BF3 = new("BF3", EmployeeId: 9243, UserId: 9293, FirstName: "Ben", LastName: "Doubled");
    public static readonly SeededEmployee CS1 = new("CS1", EmployeeId: 9251, UserId: 9294, FirstName: "Cy", LastName: "Drift");
    public static readonly SeededEmployee CS2 = new("CS2", EmployeeId: 9252, UserId: 9295, FirstName: "Cora", LastName: "PreLedger");

    public const int BalanceLA = 9201;
    public const int BalanceR1 = 9231;
    public const int BalanceR2 = 9232;
    public const int BalanceR3 = 9233;
    public const int BalanceBF1 = 9241;
    public const int BalanceBF2 = 9242;
    public const int BalanceBF3 = 9243;
    public const int BalanceCS1 = 9251;
    public const int BalanceCS2 = 9252;

    public const int RequestLA = 9201;

    /// <summary>The new hire AC joined on 20 November 2026 (worked example E4).</summary>
    public static readonly DateTime NewHireJoined = new(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc);

    public static readonly DateTime LeaveYearStart = new(2027, 7, 1, 0, 0, 0, DateTimeKind.Utc);

    internal static Task AddRowsAsync(AppDbContext db)
    {
        var now = DateTime.UtcNow;
        var opened = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

        foreach (var (id, name) in new[]
                 {
                     (ApprovalOrganizationId, "B17 Approval Org"),
                     (AccrualOrganizationId, "B17 Accrual Org"),
                     (ResetOrganizationId, "B17 Reset Org"),
                     (BackfillOrganizationId, "B17 Backfill Org"),
                     (ConsistencyOrganizationId, "B17 Consistency Org"),
                 })
        {
            db.Organizations.Add(new Organization { Id = id, Name = name, IsActive = true });
        }

        AddLeaveType(db, ApprovalOrganizationId, ApprovalLeaveTypeId, "B17 Approval Leave", now);
        AddLeaveType(db, AccrualOrganizationId, AccrualLeaveTypeId, "B17 Accrual Leave", now);
        AddLeaveType(db, ResetOrganizationId, CappedLeaveTypeId, "B17 Capped Leave", now);
        AddLeaveType(db, ResetOrganizationId, UncappedLeaveTypeId, "B17 Uncapped Leave", now);
        AddLeaveType(db, BackfillOrganizationId, BackfillLeaveTypeId, "B17 Backfill Leave", now);
        AddLeaveType(db, ConsistencyOrganizationId, ConsistencyLeaveTypeId, "B17 Consistency Leave", now);

        AddRule(db, AccrualOrganizationId, AccrualLeaveTypeId, AccrualLeaveTypeId, AccrualRate, proration: true, limit: null, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), now);
        AddRule(db, ResetOrganizationId, CappedLeaveTypeId, CappedRuleId, 1m, proration: false, limit: 10m, new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc), now);
        AddRule(db, ResetOrganizationId, UncappedLeaveTypeId, UncappedLeaveTypeId, 1m, proration: false, limit: null, new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc), now);

        db.Employees.Add(NewEmployee(LM, ApprovalOrganizationId, managerId: null, now));
        db.Employees.Add(NewEmployee(LA, ApprovalOrganizationId, managerId: LM.EmployeeId, now));
        db.Employees.Add(NewEmployee(AA, AccrualOrganizationId, managerId: null, now));
        foreach (var employee in new[] { R1, R2, R3 })
            db.Employees.Add(NewEmployee(employee, ResetOrganizationId, managerId: null, now));
        foreach (var employee in new[] { BF1, BF2, BF3 })
            db.Employees.Add(NewEmployee(employee, BackfillOrganizationId, managerId: null, now));
        foreach (var employee in new[] { CS1, CS2 })
            db.Employees.Add(NewEmployee(employee, ConsistencyOrganizationId, managerId: null, now));

        // Opening / Accrued / Used / Carry; balances that start consistent get an opening entry equal to their available amount.
        AddBalance(db, BalanceLA, ApprovalOrganizationId, LA, ApprovalLeaveTypeId, 0m, 12m, 0m, 0m, now, opening: 12m, opened);
        AddBalance(db, BalanceR1, ResetOrganizationId, R1, CappedLeaveTypeId, 0m, 20m, 5m, 0m, now, opening: 15m, opened);
        AddBalance(db, BalanceR2, ResetOrganizationId, R2, CappedLeaveTypeId, 0m, 2m, 5m, 0m, now, opening: -3m, opened);
        AddBalance(db, BalanceR3, ResetOrganizationId, R3, UncappedLeaveTypeId, 0m, 20m, 5m, 0m, now, opening: 15m, opened);
        AddBalance(db, BalanceBF1, BackfillOrganizationId, BF1, BackfillLeaveTypeId, 0m, 14.20m, 3m, 5m, now, opening: null, opened);
        AddBalance(db, BalanceBF2, BackfillOrganizationId, BF2, BackfillLeaveTypeId, 0m, 0m, 0m, 0m, now, opening: null, opened);
        AddBalance(db, BalanceBF3, BackfillOrganizationId, BF3, BackfillLeaveTypeId, 10m, 4m, 1m, 10m, now, opening: null, opened);
        AddBalance(db, BalanceCS1, ConsistencyOrganizationId, CS1, ConsistencyLeaveTypeId, 0m, 13m, 0m, 0m, now, opening: 13m, opened);
        AddBalance(db, BalanceCS2, ConsistencyOrganizationId, CS2, ConsistencyLeaveTypeId, 8m, 0m, 0m, 0m, now, opening: null, opened);

        db.LeaveRequests.Add(new LeaveRequest
        {
            Id = RequestLA,
            OrganizationId = ApprovalOrganizationId,
            EmployeeId = LA.EmployeeId,
            LeaveTypeId = ApprovalLeaveTypeId,
            StartDateUtc = new DateTime(2027, 6, 1, 0, 0, 0, DateTimeKind.Utc),
            EndDateUtc = new DateTime(2027, 6, 3, 0, 0, 0, DateTimeKind.Utc),
            Unit = LeaveUnit.Days,
            RequestedAmount = 3m,
            Reason = "B17 seed",
            Status = LeaveRequestStatus.Pending,
            SubmittedAtUtc = now,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });

        return Task.CompletedTask;
    }

    /// <summary>The new hire AC (joined 20 November 2026), added to EMS after November was accrued (E4).</summary>
    internal static Task AddNewHireAsync(AppDbContext db)
    {
        if (db.Employees.Any(x => x.Id == AC.EmployeeId))
            return Task.CompletedTask;

        var employee = NewEmployee(AC, AccrualOrganizationId, managerId: null, DateTime.UtcNow);
        employee.DateJoined = NewHireJoined;
        db.Employees.Add(employee);
        return Task.CompletedTask;
    }

    private static void AddLeaveType(AppDbContext db, int organizationId, int leaveTypeId, string name, DateTime now)
        => db.LeaveTypes.Add(new LeaveType
        {
            Id = leaveTypeId,
            OrganizationId = organizationId,
            Name = name,
            Unit = LeaveUnit.Days,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });

    private static void AddRule(
        AppDbContext db,
        int organizationId,
        int leaveTypeId,
        int ruleId,
        decimal rate,
        bool proration,
        decimal? limit,
        DateTime effectiveFrom,
        DateTime now)
        => db.LeavePolicyRules.Add(new LeavePolicyRule
        {
            Id = ruleId,
            OrganizationId = organizationId,
            LeaveTypeId = leaveTypeId,
            AccrualRatePerPeriod = rate,
            AccrualFrequency = AccrualFrequency.Monthly,
            EnableProration = proration,
            MaximumCarryForward = limit,
            IsActive = true,
            EffectiveFromDateUtc = effectiveFrom,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });

    private static void AddBalance(
        AppDbContext db,
        int id,
        int organizationId,
        SeededEmployee employee,
        int leaveTypeId,
        decimal openingBalance,
        decimal accrued,
        decimal used,
        decimal carry,
        DateTime now,
        decimal? opening,
        DateTime opened)
    {
        db.LeaveBalances.Add(new LeaveBalance
        {
            Id = id,
            OrganizationId = organizationId,
            EmployeeId = employee.EmployeeId,
            LeaveTypeId = leaveTypeId,
            OpeningBalance = openingBalance,
            AccruedAmount = accrued,
            UsedAmount = used,
            AdjustedAmount = 0m,
            CarryForwardAmount = carry,
            BalanceAsOfUtc = new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc),
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });

        if (opening is null)
            return;

        db.LeaveLedgerEntries.Add(new LeaveLedgerEntry
        {
            Id = id,
            OrganizationId = organizationId,
            LeaveBalanceId = id,
            EmployeeId = employee.EmployeeId,
            LeaveTypeId = leaveTypeId,
            EntryType = LeaveLedgerEntryType.Opening,
            Amount = opening.Value,
            EffectiveDate = opened,
            RecordedAtUtc = now,
            Source = LeaveLedgerSource.Backfill,
        });
    }

    private static Employee NewEmployee(SeededEmployee seeded, int organizationId, int? managerId, DateTime now) => new()
    {
        Id = seeded.EmployeeId,
        OrganizationId = organizationId,
        DepartmentId = null,
        ManagerId = managerId,
        EmployeeNumber = $"T-{seeded.Label}-B17",
        FirstName = seeded.FirstName,
        LastName = seeded.LastName,
        Email = $"{seeded.Label.ToLowerInvariant()}.b17@ems-tests.invalid",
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
