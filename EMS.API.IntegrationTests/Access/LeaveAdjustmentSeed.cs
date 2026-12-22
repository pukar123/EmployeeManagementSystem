using EMS.API.IntegrationTests.Harness;
using EMS.Domain.Database;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;

namespace EMS.API.IntegrationTests.Access;

/// <summary>
/// Extra rows for the B19 balance adjustment tests, added on top of <see cref="TestSeed"/> and
/// <see cref="LeaveAccessSeed"/> (for its leave roles). Ids are fixed in the 71xx and 72xx ranges, which no other seed
/// uses. Every balance starts consistent with its ledger (a backfill opening dated 1 January of the current year), and
/// manual entries are dated today, so they sit in the current leave year (calendar years: no year reset is recorded).
/// <list type="bullet">
/// <item><see cref="AddAccessRowsAsync"/> (for <see cref="WhoCanDoWhatTests"/>): in O1, E1 (who reports to M1) has a
/// B19 Annual balance of 56 hours (opening 50 plus three +2.00 adjustments, one per reversal row), no balance for the
/// two "opening" leave types, and O1 has one live ledger-era accrual run with no entries (for the void rows).</item>
/// <item><see cref="AddRowsAsync"/> (for <see cref="LeaveAdjustmentTests"/>): organisation 7201 with one employee per
/// case, so the order of the cases does not matter.</item>
/// </list>
/// </summary>
public static class LeaveAdjustmentSeed
{
    // ---------- Access rows (O1) ----------

    public const int AccessAnnualLeaveTypeId = 7101;
    public const int AccessOpeningLeaveTypeA = 7102;
    public const int AccessOpeningLeaveTypeB = 7103;
    public const int AccessBalanceId = 7101;
    public const long AccessAdjustmentForLeaveAdmin = 7111;
    public const long AccessAdjustmentForAdmin = 7112;
    public const long AccessAdjustmentDenied = 7113;
    public const int AccessRunId = 7101;

    // ---------- Functional rows (organisation 7201) ----------

    public const int OrganizationId = 7201;
    public const int AnnualLeaveTypeId = 7201;
    public const int PersonalLeaveTypeId = 7202;

    /// <summary>
    /// AE3's own organisation and leave type: its balance deliberately does not match its ledger, so it is kept out of
    /// organisation 7201, which every case checks with <see cref="LedgerAssert"/>.
    /// </summary>
    public const int HistoryOrganizationId = 7202;
    public const int HistoryLeaveTypeId = 7203;

    public static readonly SeededEmployee AE1 = new("AE1", EmployeeId: 7211, UserId: 7261, FirstName: "Ada", LastName: "Adjust");
    public static readonly SeededEmployee AE2 = new("AE2", EmployeeId: 7212, UserId: 7262, FirstName: "Ben", LastName: "Negative");
    public static readonly SeededEmployee AE3 = new("AE3", EmployeeId: 7213, UserId: 7263, FirstName: "Cleo", LastName: "NoHistory");
    public static readonly SeededEmployee AE4 = new("AE4", EmployeeId: 7214, UserId: 7264, FirstName: "Dan", LastName: "NewStarter");
    public static readonly SeededEmployee AE5 = new("AE5", EmployeeId: 7215, UserId: 7265, FirstName: "Eva", LastName: "Archived");
    public static readonly SeededEmployee AE6 = new("AE6", EmployeeId: 7216, UserId: 7266, FirstName: "Finn", LastName: "Reversal");
    public static readonly SeededEmployee AE7 = new("AE7", EmployeeId: 7217, UserId: 7267, FirstName: "Gus", LastName: "Opening");
    public static readonly SeededEmployee AE8 = new("AE8", EmployeeId: 7218, UserId: 7268, FirstName: "Hal", LastName: "Checks");

    public const int BalanceAE1 = 7211;
    public const int BalanceAE2 = 7212;
    public const int BalanceAE3 = 7213;
    public const int BalanceAE5 = 7215;
    public const int BalanceAE6 = 7216;
    public const int BalanceAE7 = 7217;
    public const int BalanceAE8 = 7218;

    /// <summary>Today (UTC), the default effective date.</summary>
    public static DateTime Today => DateTime.UtcNow.Date;

    /// <summary>1 January of the current year: the current leave year's start (no reset recorded).</summary>
    public static DateTime YearStart => new(DateTime.UtcNow.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    internal static Task AddAccessRowsAsync(AppDbContext db)
    {
        var now = DateTime.UtcNow;
        AddLeaveType(db, TestSeed.O1.Id, AccessAnnualLeaveTypeId, "B19 Annual", LeaveUnit.Hours, now);
        AddLeaveType(db, TestSeed.O1.Id, AccessOpeningLeaveTypeA, "B19 Opening A", LeaveUnit.Days, now);
        AddLeaveType(db, TestSeed.O1.Id, AccessOpeningLeaveTypeB, "B19 Opening B", LeaveUnit.Days, now);

        AddBalance(db, AccessBalanceId, TestSeed.O1.Id, TestSeed.E1.EmployeeId, AccessAnnualLeaveTypeId, opening: 50m, accrued: 0m, used: 0m, now, adjusted: 6m);
        AddEntry(db, AccessBalanceId, TestSeed.O1.Id, AccessBalanceId, TestSeed.E1.EmployeeId, AccessAnnualLeaveTypeId, LeaveLedgerEntryType.Opening, 50m, YearStart, now);
        foreach (var id in new[] { AccessAdjustmentForLeaveAdmin, AccessAdjustmentForAdmin, AccessAdjustmentDenied })
            AddEntry(db, id, TestSeed.O1.Id, AccessBalanceId, TestSeed.E1.EmployeeId, AccessAnnualLeaveTypeId, LeaveLedgerEntryType.Adjustment, 2m, Today, now);

        db.LeaveAccrualRuns.Add(new LeaveAccrualRun
        {
            Id = AccessRunId,
            OrganizationId = TestSeed.O1.Id,
            LeaveTypeId = AccessAnnualLeaveTypeId,
            RunKind = LeaveAccrualRunKind.Accrual,
            AccrualFrequency = AccrualFrequency.Monthly,
            PeriodStartDate = YearStart,
            PeriodEndDate = YearStart.AddMonths(1).AddDays(-1),
            AsOfDate = YearStart,
            CompletedAtUtc = now,
            RecordsLedgerEntries = true,
        });

        return Task.CompletedTask;
    }

    internal static Task AddRowsAsync(AppDbContext db)
    {
        var now = DateTime.UtcNow;
        db.Organizations.Add(new Organization { Id = OrganizationId, Name = "B19 Adjust Org", IsActive = true });
        AddLeaveType(db, OrganizationId, AnnualLeaveTypeId, "Annual leave", LeaveUnit.Hours, now);
        AddLeaveType(db, OrganizationId, PersonalLeaveTypeId, "Personal leave", LeaveUnit.Days, now);

        foreach (var employee in new[] { AE1, AE2, AE4, AE6, AE7, AE8 })
            db.Employees.Add(NewEmployee(employee, archived: false, now));
        db.Employees.Add(NewEmployee(AE5, archived: true, now));
        db.Organizations.Add(new Organization { Id = HistoryOrganizationId, Name = "B19 Adjust History Org", IsActive = true });
        AddLeaveType(db, HistoryOrganizationId, HistoryLeaveTypeId, "Annual leave", LeaveUnit.Hours, now);
        var ae3 = NewEmployee(AE3, archived: false, now);
        ae3.OrganizationId = HistoryOrganizationId;
        db.Employees.Add(ae3);

        // Worked example 1: 80 accrued, 4 used, 76.00 available, explained by one backfill opening.
        AddConsistentBalance(db, BalanceAE1, AE1, AnnualLeaveTypeId, accrued: 80m, used: 4m, now);
        AddConsistentBalance(db, BalanceAE2, AE2, PersonalLeaveTypeId, accrued: 1m, used: 0m, now);
        AddBalance(db, BalanceAE3, HistoryOrganizationId, AE3.EmployeeId, HistoryLeaveTypeId, opening: 20m, accrued: 0m, used: 0m, now); // no entries
        AddConsistentBalance(db, BalanceAE5, AE5, AnnualLeaveTypeId, accrued: 5m, used: 0m, now);
        AddConsistentBalance(db, BalanceAE6, AE6, AnnualLeaveTypeId, accrued: 76m, used: 0m, now);
        AddConsistentBalance(db, BalanceAE7, AE7, AnnualLeaveTypeId, accrued: 10m, used: 0m, now);
        AddConsistentBalance(db, BalanceAE8, AE8, AnnualLeaveTypeId, accrued: 40m, used: 0m, now);

        return Task.CompletedTask;
    }

    private static void AddConsistentBalance(
        AppDbContext db, int id, SeededEmployee employee, int leaveTypeId, decimal accrued, decimal used, DateTime now)
    {
        AddBalance(db, id, OrganizationId, employee.EmployeeId, leaveTypeId, opening: 0m, accrued, used, now);
        AddEntry(db, id, OrganizationId, id, employee.EmployeeId, leaveTypeId, LeaveLedgerEntryType.Opening, accrued - used, YearStart, now);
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

    private static void AddBalance(
        AppDbContext db,
        int id,
        int organizationId,
        int employeeId,
        int leaveTypeId,
        decimal opening,
        decimal accrued,
        decimal used,
        DateTime now,
        decimal adjusted = 0m)
        => db.LeaveBalances.Add(new LeaveBalance
        {
            Id = id,
            OrganizationId = organizationId,
            EmployeeId = employeeId,
            LeaveTypeId = leaveTypeId,
            OpeningBalance = opening,
            AccruedAmount = accrued,
            UsedAmount = used,
            AdjustedAmount = adjusted,
            BalanceAsOfUtc = YearStart,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });

    private static void AddEntry(
        AppDbContext db,
        long id,
        int organizationId,
        int balanceId,
        int employeeId,
        int leaveTypeId,
        LeaveLedgerEntryType type,
        decimal amount,
        DateTime effectiveDate,
        DateTime now)
    {
        var manual = type == LeaveLedgerEntryType.Adjustment;
        db.LeaveLedgerEntries.Add(new LeaveLedgerEntry
        {
            Id = id,
            OrganizationId = organizationId,
            LeaveBalanceId = balanceId,
            EmployeeId = employeeId,
            LeaveTypeId = leaveTypeId,
            EntryType = type,
            Amount = amount,
            EffectiveDate = effectiveDate,
            RecordedAtUtc = now,
            Source = manual ? LeaveLedgerSource.ManualAdjustment : LeaveLedgerSource.Backfill,
            Reason = manual ? "B19 seed: an adjustment to reverse." : null,
            InputsJson = manual ? "{\"v\":1,\"kind\":\"Adjustment\",\"recordedByEmployeeId\":null}" : null,
        });
    }

    private static Employee NewEmployee(SeededEmployee seeded, bool archived, DateTime now) => new()
    {
        Id = seeded.EmployeeId,
        OrganizationId = OrganizationId,
        EmployeeNumber = $"T-{seeded.Label}-B19",
        FirstName = seeded.FirstName,
        LastName = seeded.LastName,
        Email = $"{seeded.Label.ToLowerInvariant()}.b19@ems-tests.invalid",
        DateOfBirth = new DateTime(1990, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        DateJoined = new DateTime(2023, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        EmploymentStatus = EmploymentStatus.Active,
        IsActive = !archived,
        IsArchived = archived,
        ExternalIdentityKey = seeded.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture),
        CreatedAtUtc = now,
        UpdatedAtUtc = now,
    };
}
