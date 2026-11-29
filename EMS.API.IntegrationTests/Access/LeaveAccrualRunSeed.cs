using EMS.API.IntegrationTests.Harness;
using EMS.Domain.Database;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;

namespace EMS.API.IntegrationTests.Access;

/// <summary>
/// Extra rows for <see cref="LeaveAccrualRunTests"/> (B12), added on top of <see cref="TestSeed"/> and never changing
/// O1, M1, E1 or E2. Ids are fixed in the 93xx range, which no other seed uses, so cases can name them.
/// <list type="bullet">
/// <item>OA, an organisation for the accrual cases: one Monthly rule (2 days, no proration) for LT-A, employee A1 with a
/// balance and A2 without one (the first run creates it).</item>
/// <item>OB, an organisation for the reset and guard cases: one Monthly rule for LT-B and employee B1 with a balance.</item>
/// </list>
/// </summary>
public static class LeaveAccrualRunSeed
{
    public const int AccrualOrganizationId = 9301;
    public const int ResetOrganizationId = 9302;
    public const int AccrualLeaveTypeId = 9301;
    public const int ResetLeaveTypeId = 9302;
    public const string AccrualLeaveTypeName = "B12 Annual Leave";
    public const decimal AccrualRate = 2m;

    public static readonly SeededEmployee A1 = new("A1", EmployeeId: 9311, UserId: 9361, FirstName: "Ada", LastName: "Accrual");
    public static readonly SeededEmployee A2 = new("A2", EmployeeId: 9312, UserId: 9362, FirstName: "Abe", LastName: "NoBalance");
    public static readonly SeededEmployee B1 = new("B1", EmployeeId: 9321, UserId: 9371, FirstName: "Bea", LastName: "Reset");

    public const int BalanceA1 = 9301;
    public const int BalanceB1 = 9302;

    internal static Task AddRowsAsync(AppDbContext db)
    {
        var now = DateTime.UtcNow;

        db.Organizations.Add(new Organization { Id = AccrualOrganizationId, Name = "B12 Accrual Org", IsActive = true });
        db.Organizations.Add(new Organization { Id = ResetOrganizationId, Name = "B12 Reset Org", IsActive = true });

        AddLeaveTypeWithRule(db, AccrualOrganizationId, AccrualLeaveTypeId, AccrualLeaveTypeName, now);
        AddLeaveTypeWithRule(db, ResetOrganizationId, ResetLeaveTypeId, "B12 Reset Leave", now);

        db.Employees.Add(NewEmployee(A1, AccrualOrganizationId, now));
        db.Employees.Add(NewEmployee(A2, AccrualOrganizationId, now));
        db.Employees.Add(NewEmployee(B1, ResetOrganizationId, now));

        db.LeaveBalances.Add(NewBalance(BalanceA1, AccrualOrganizationId, A1, AccrualLeaveTypeId, accrued: 0m, used: 0m, now));
        db.LeaveBalances.Add(NewBalance(BalanceB1, ResetOrganizationId, B1, ResetLeaveTypeId, accrued: 10m, used: 2m, now));

        return Task.CompletedTask;
    }

    private static void AddLeaveTypeWithRule(AppDbContext db, int organizationId, int leaveTypeId, string name, DateTime now)
    {
        db.LeaveTypes.Add(new LeaveType
        {
            Id = leaveTypeId,
            OrganizationId = organizationId,
            Name = name,
            Unit = LeaveUnit.Days,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });
        db.LeavePolicyRules.Add(new LeavePolicyRule
        {
            Id = leaveTypeId,
            OrganizationId = organizationId,
            LeaveTypeId = leaveTypeId,
            AccrualRatePerPeriod = AccrualRate,
            AccrualFrequency = AccrualFrequency.Monthly,
            EnableProration = false,
            IsActive = true,
            EffectiveFromDateUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });
    }

    private static LeaveBalance NewBalance(
        int id, int organizationId, SeededEmployee employee, int leaveTypeId, decimal accrued, decimal used, DateTime now) => new()
    {
        Id = id,
        OrganizationId = organizationId,
        EmployeeId = employee.EmployeeId,
        LeaveTypeId = leaveTypeId,
        OpeningBalance = 0m,
        AccruedAmount = accrued,
        UsedAmount = used,
        AdjustedAmount = 0m,
        CarryForwardAmount = 0m,
        BalanceAsOfUtc = new DateTime(2026, 10, 31, 0, 0, 0, DateTimeKind.Utc),
        CreatedAtUtc = now,
        UpdatedAtUtc = now,
    };

    private static Employee NewEmployee(SeededEmployee seeded, int organizationId, DateTime now) => new()
    {
        Id = seeded.EmployeeId,
        OrganizationId = organizationId,
        DepartmentId = null,
        ManagerId = null,
        EmployeeNumber = $"T-{seeded.Label}-B12",
        FirstName = seeded.FirstName,
        LastName = seeded.LastName,
        Email = $"{seeded.Label.ToLowerInvariant()}.b12@ems-tests.invalid",
        DateOfBirth = new DateTime(1990, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        DateJoined = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        EmploymentStatus = EmploymentStatus.Active,
        IsActive = true,
        IsArchived = false,
        ExternalIdentityKey = seeded.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture),
        CreatedAtUtc = now,
        UpdatedAtUtc = now,
    };
}
