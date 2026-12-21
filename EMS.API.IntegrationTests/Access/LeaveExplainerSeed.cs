using EMS.API.IntegrationTests.Harness;
using EMS.Domain.Database;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;

namespace EMS.API.IntegrationTests.Access;

/// <summary>
/// Extra rows for the B18 balance explanation tests, added on top of <see cref="TestSeed"/> and
/// <see cref="LeaveAccessSeed"/> (for its leave roles) and never changing O1, M1, E1 or E2. Ids are fixed in the 94xx
/// range, which no other seed uses. Ledger entries are dated the first days of the current year, so the default
/// "current" leave year (calendar years: O1 records no year reset) lists them.
/// <list type="bullet">
/// <item>Annual leave (hours) in O1. E1: opening 40, accrual 2.92, taken 16 (approved by M1), partial refund 8, stored
/// 34.92. E2: opening 10, stored 10.</item>
/// <item>E3 reports to M1 and has 20 hours stored with no entries (the B17 backfill has not been run).</item>
/// <item>E4 reported to M1 but now reports to E2 (a former report); E5 reports to M1 but is archived. Both have 5
/// hours with an opening entry.</item>
/// <item>Personal leave (days): E1 has 7 stored but an opening entry of only 5 (does not add up).</item>
/// <item>Long service leave (days): nobody has a balance.</item>
/// </list>
/// </summary>
public static class LeaveExplainerSeed
{
    public const int AnnualLeaveTypeId = 9401;
    public const int PersonalLeaveTypeId = 9402;
    public const int LongServiceLeaveTypeId = 9403;

    public static readonly SeededEmployee E3 = new("E3", EmployeeId: 9411, UserId: 9461, FirstName: "Ezra", LastName: "NoHistory");
    public static readonly SeededEmployee E4 = new("E4", EmployeeId: 9412, UserId: 9462, FirstName: "Fay", LastName: "Former");
    public static readonly SeededEmployee E5 = new("E5", EmployeeId: 9413, UserId: 9463, FirstName: "Ari", LastName: "Archived");

    public const decimal E1AnnualBalance = 34.92m;

    /// <summary>The first day of the current (UTC) year: entries are dated from here.</summary>
    public static DateTime YearStart => new(DateTime.UtcNow.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    internal static Task AddRowsAsync(AppDbContext db)
    {
        var now = DateTime.UtcNow;
        var day = YearStart;

        AddLeaveType(db, AnnualLeaveTypeId, "Annual leave", LeaveUnit.Hours, now);
        AddLeaveType(db, PersonalLeaveTypeId, "Personal leave", LeaveUnit.Days, now);
        AddLeaveType(db, LongServiceLeaveTypeId, "Long service leave", LeaveUnit.Days, now);

        db.Employees.Add(NewEmployee(E3, TestSeed.M1.EmployeeId, archived: false, now));
        db.Employees.Add(NewEmployee(E4, TestSeed.E2.EmployeeId, archived: false, now));
        db.Employees.Add(NewEmployee(E5, TestSeed.M1.EmployeeId, archived: true, now));
        db.EmployeeManagerHistories.Add(new EmployeeManagerHistory
        {
            Id = 9401,
            EmployeeId = E4.EmployeeId,
            PreviousManagerId = TestSeed.M1.EmployeeId,
            NewManagerId = TestSeed.E2.EmployeeId,
            EffectiveFromUtc = now.AddDays(-30),
            Reason = "B18 seed: former report",
            CreatedAtUtc = now,
        });

        // E1, Annual leave: 40 + 2.92 - 16 + 8 = 34.92 (opening 40, accrued 2.92, used 16 - 8).
        AddBalance(db, 9401, TestSeed.E1, AnnualLeaveTypeId, opening: 40m, accrued: 2.92m, used: 8m, now);
        AddEntry(db, 9401, 9401, TestSeed.E1, AnnualLeaveTypeId, LeaveLedgerEntryType.Opening, 40m, day, LeaveLedgerSource.Backfill, now);
        var accrual = AddEntry(db, 9402, 9401, TestSeed.E1, AnnualLeaveTypeId, LeaveLedgerEntryType.Accrual, 2.92m, day.AddDays(1), LeaveLedgerSource.AccrualRun, now);
        accrual.PeriodStartDate = day;
        accrual.PeriodEndDate = day.AddMonths(1).AddDays(-1);
        accrual.InputsJson = "{\"v\":1,\"formula\":\"B12\",\"rate\":2.92,\"frequency\":\"Monthly\",\"enableProration\":true,\"prorated\":false}";
        var taken = AddEntry(db, 9403, 9401, TestSeed.E1, AnnualLeaveTypeId, LeaveLedgerEntryType.Taken, -16m, day.AddDays(2), LeaveLedgerSource.Approval, now);
        taken.InputsJson = Inputs(day, TestSeed.M1.EmployeeId);
        var refund = AddEntry(db, 9404, 9401, TestSeed.E1, AnnualLeaveTypeId, LeaveLedgerEntryType.Refund, 8m, day.AddDays(3), LeaveLedgerSource.Cancellation, now);
        refund.InputsJson = Inputs(day, reviewerEmployeeId: null);
        refund.Note = "Only 8.00 of 16.00 could be restored because the balance's used amount was lower (for example after a year reset).";

        // E2, Annual leave: opening 10.
        AddBalance(db, 9402, TestSeed.E2, AnnualLeaveTypeId, opening: 10m, accrued: 0m, used: 0m, now);
        AddEntry(db, 9405, 9402, TestSeed.E2, AnnualLeaveTypeId, LeaveLedgerEntryType.Opening, 10m, day, LeaveLedgerSource.Backfill, now);

        // E3: 20 stored, no entries (history not started).
        AddBalance(db, 9403, E3, AnnualLeaveTypeId, opening: 20m, accrued: 0m, used: 0m, now);

        // E1, Personal leave: 7 stored, opening entry only 5 (does not add up).
        AddBalance(db, 9404, TestSeed.E1, PersonalLeaveTypeId, opening: 7m, accrued: 0m, used: 0m, now);
        AddEntry(db, 9406, 9404, TestSeed.E1, PersonalLeaveTypeId, LeaveLedgerEntryType.Opening, 5m, day, LeaveLedgerSource.Backfill, now);

        // E4 (former report) and E5 (archived report): 5 each, consistent.
        AddBalance(db, 9405, E4, AnnualLeaveTypeId, opening: 5m, accrued: 0m, used: 0m, now);
        AddEntry(db, 9407, 9405, E4, AnnualLeaveTypeId, LeaveLedgerEntryType.Opening, 5m, day, LeaveLedgerSource.Backfill, now);
        AddBalance(db, 9406, E5, AnnualLeaveTypeId, opening: 5m, accrued: 0m, used: 0m, now);
        AddEntry(db, 9408, 9406, E5, AnnualLeaveTypeId, LeaveLedgerEntryType.Opening, 5m, day, LeaveLedgerSource.Backfill, now);

        return Task.CompletedTask;
    }

    private static string Inputs(DateTime day, int? reviewerEmployeeId)
    {
        var start = day.AddDays(1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var end = day.AddDays(2).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var reviewer = reviewerEmployeeId.HasValue
            ? $",\"reviewerEmployeeId\":{reviewerEmployeeId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}"
            : string.Empty;
        return $"{{\"v\":1,\"requestedAmount\":16,\"unit\":\"Hours\",\"startDate\":\"{start}\",\"endDate\":\"{end}\"{reviewer}}}";
    }

    private static void AddLeaveType(AppDbContext db, int id, string name, LeaveUnit unit, DateTime now)
        => db.LeaveTypes.Add(new LeaveType
        {
            Id = id,
            OrganizationId = TestSeed.O1.Id,
            Name = name,
            Unit = unit,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });

    private static void AddBalance(
        AppDbContext db, int id, SeededEmployee employee, int leaveTypeId, decimal opening, decimal accrued, decimal used, DateTime now)
        => db.LeaveBalances.Add(new LeaveBalance
        {
            Id = id,
            OrganizationId = TestSeed.O1.Id,
            EmployeeId = employee.EmployeeId,
            LeaveTypeId = leaveTypeId,
            OpeningBalance = opening,
            AccruedAmount = accrued,
            UsedAmount = used,
            BalanceAsOfUtc = YearStart,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });

    private static LeaveLedgerEntry AddEntry(
        AppDbContext db,
        long id,
        int balanceId,
        SeededEmployee employee,
        int leaveTypeId,
        LeaveLedgerEntryType type,
        decimal amount,
        DateTime effectiveDate,
        LeaveLedgerSource source,
        DateTime now)
    {
        var entry = new LeaveLedgerEntry
        {
            Id = id,
            OrganizationId = TestSeed.O1.Id,
            LeaveBalanceId = balanceId,
            EmployeeId = employee.EmployeeId,
            LeaveTypeId = leaveTypeId,
            EntryType = type,
            Amount = amount,
            EffectiveDate = effectiveDate,
            RecordedAtUtc = now,
            Source = source,
        };
        db.LeaveLedgerEntries.Add(entry);
        return entry;
    }

    private static Employee NewEmployee(SeededEmployee seeded, int? managerId, bool archived, DateTime now) => new()
    {
        Id = seeded.EmployeeId,
        OrganizationId = TestSeed.O1.Id,
        ManagerId = managerId,
        EmployeeNumber = $"T-{seeded.Label}-B18",
        FirstName = seeded.FirstName,
        LastName = seeded.LastName,
        Email = $"{seeded.Label.ToLowerInvariant()}.b18@ems-tests.invalid",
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
