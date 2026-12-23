using EMS.API.IntegrationTests.Harness;
using EMS.Domain.Database;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Pukar.Usermanagement.Domain.Database;
using Pukar.Usermanagement.Domain.DbModels;

namespace EMS.API.IntegrationTests.Access;

/// <summary>
/// B20: rows for the compliance tests, on top of <see cref="TestSeed"/> (O1, with M1 managing E1, and E2 with no
/// manager). Ids are fixed in the 98xx range, which no other seed uses. A small version of the §12.1 seeds, so every
/// check has something to count through the real API:
/// <list type="bullet">
/// <item>Users 1001 to 1003 (M1, E1, E2) exist in User Management and are active; user 9863 (Dan) is disabled.</item>
/// <item>Nina (no manager, no login), Pete (Preboarding, manager M1, an identity key of only spaces), Dan (manager M1,
/// disabled login) and Archie (archived, no manager, no login, never counted).</item>
/// <item>For E1: a document expiring in 10 days, one that expired 3 days ago and one with no expiry date; a leave
/// request waiting 10 days and one from yesterday; an onboarding task 2 days overdue and one due tomorrow.</item>
/// <item>Leave type 9801 with a Monthly rule since 2020 and no accrual run, so the last completed month is missing.</item>
/// <item>M1 (user 1001) and E1 (user 1002) each added a day to the other's balance (one reciprocal pair), and M1 also
/// added 10 days to E1 (11 days gross: large).</item>
/// </list>
/// Expected counts are in <see cref="ExpectedCounts"/>.
/// </summary>
public static class ComplianceSeed
{
    public const string DocumentAdminRole = "B20DocumentOfficer";
    public const string AttendanceAdminRole = "B20AttendanceOfficer";
    public const string ComplianceMenuOnlyRole = "B20ComplianceMenuOnly";

    public const int LeaveTypeId = 9801;
    public const int DisabledUserId = 9863;

    public static readonly IReadOnlyDictionary<string, int> ExpectedCounts = new Dictionary<string, int>
    {
        ["employees-without-manager"] = 2, // E2 and Nina; M1 manages E1, Pete and Dan (top of the line)
        ["documents-expiring-soon"] = 1,
        ["documents-expired"] = 1,
        ["leave-accrual-missed"] = 1,
        ["leave-requests-waiting"] = 1,
        ["employees-without-login"] = 2, // Nina and Pete
        ["employees-login-disabled"] = 1, // Dan
        ["onboarding-tasks-overdue"] = 1,
        ["leave-adjustments-reciprocal"] = 1,
        ["leave-adjustments-many"] = 0,
        ["leave-adjustments-large"] = 1, // M1: 1 + 10 days
    };

    /// <summary>Roles for the "who can do what" rows: admins of other areas, and a role with only the compliance menu.</summary>
    internal static async Task AddAccessRolesAsync(AppDbContext db)
    {
        await GrantMenuAsync(db, DocumentAdminRole, "documents.admin");
        await GrantMenuAsync(db, AttendanceAdminRole, "attendance.admin");
        await GrantMenuAsync(db, ComplianceMenuOnlyRole, "compliance");
    }

    internal static Task AddRowsAsync(AppDbContext db)
    {
        var now = DateTime.UtcNow;
        var today = now.Date;
        var o1 = TestSeed.O1.Id;

        db.Employees.AddRange(
            NewEmployee(9801, "Nina", "NoManager", EmploymentStatus.Active, managerId: null, key: null, archived: false, now),
            NewEmployee(9802, "Pete", "Preboard", EmploymentStatus.Preboarding, TestSeed.M1.EmployeeId, key: "  ", archived: false, now),
            NewEmployee(9803, "Dan", "Disabled", EmploymentStatus.Active, TestSeed.M1.EmployeeId, key: "9863", archived: false, now),
            NewEmployee(9804, "Archie", "Archived", EmploymentStatus.Active, managerId: null, key: null, archived: true, now));

        var documentType = new DocumentType { Id = 9801, Name = "B20 Visa", IsActive = true };
        db.DocumentTypes.Add(documentType);
        AddDocument(db, 9801, today.AddDays(10), now);
        AddDocument(db, 9802, today.AddDays(-3), now);
        AddDocument(db, 9803, null, now);

        db.LeaveTypes.Add(new LeaveType
        {
            Id = LeaveTypeId,
            OrganizationId = o1,
            Name = "B20 Annual leave",
            Unit = LeaveUnit.Days,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });
        db.LeavePolicyRules.Add(new LeavePolicyRule
        {
            Id = 9801,
            OrganizationId = o1,
            LeaveTypeId = LeaveTypeId,
            AccrualRatePerPeriod = 1m,
            AccrualFrequency = AccrualFrequency.Monthly,
            IsActive = true,
            EffectiveFromDateUtc = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });

        AddRequest(db, 9801, now.AddDays(-10), now);
        AddRequest(db, 9802, now.AddDays(-1), now);

        db.TaskItems.AddRange(
            NewTask(9801, now.AddDays(-2), now),
            NewTask(9802, now.AddDays(1), now));

        var managerBalance = NewBalance(9801, TestSeed.M1.EmployeeId, now);
        var reportBalance = NewBalance(9802, TestSeed.E1.EmployeeId, now);
        db.LeaveBalances.AddRange(managerBalance, reportBalance);
        db.LeaveLedgerEntries.AddRange(
            NewEntry(98_001, reportBalance, TestSeed.M1.UserId, 1m, now.AddDays(-2)),
            NewEntry(98_002, managerBalance, TestSeed.E1.UserId, 1m, now.AddDays(-2)),
            NewEntry(98_003, reportBalance, TestSeed.M1.UserId, 10m, now.AddDays(-1)));
        reportBalance.AdjustedAmount = 11m;
        managerBalance.AdjustedAmount = 1m;

        return Task.CompletedTask;
    }

    internal static Task AddUsersAsync(UserManagementDbContext db, IServiceProvider services)
    {
        foreach (var employee in new[] { TestSeed.M1, TestSeed.E1, TestSeed.E2 })
            db.Users.Add(NewUser(employee.UserId, $"{employee.Label.ToLowerInvariant()}@ems-tests.invalid", active: true));
        db.Users.Add(NewUser(DisabledUserId, "dan.disabled@ems-tests.invalid", active: false));
        return Task.CompletedTask;
    }

    internal static User NewUser(int id, string email, bool active) => new()
    {
        Id = id,
        Email = email,
        NormalizedEmail = email.ToUpperInvariant(),
        PasswordHash = "not-a-real-hash",
        UserName = email,
        IsActive = active,
        CreatedAtUtc = DateTime.UtcNow,
    };

    private static async Task GrantMenuAsync(AppDbContext db, string roleName, string menuKey)
    {
        var menuId = await db.Menus.AsNoTracking().Where(m => m.Key == menuKey).Select(m => m.Id).SingleAsync();
        db.RoleKeyPermissions.Add(new RoleKeyPermission { RoleKey = roleName.ToUpperInvariant(), MenuId = menuId, Allowed = true });
    }

    private static Employee NewEmployee(
        int id,
        string firstName,
        string lastName,
        EmploymentStatus status,
        int? managerId,
        string? key,
        bool archived,
        DateTime now) => new()
    {
        Id = id,
        OrganizationId = TestSeed.O1.Id,
        ManagerId = managerId,
        EmployeeNumber = $"B20-{id}",
        FirstName = firstName,
        LastName = lastName,
        Email = $"{firstName.ToLowerInvariant()}.{id}@ems-tests.invalid",
        DateOfBirth = new DateTime(1990, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        DateJoined = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        EmploymentStatus = status,
        IsActive = true,
        IsArchived = archived,
        ArchivedAtUtc = archived ? now.AddDays(-30) : null,
        ExternalIdentityKey = key,
        CreatedAtUtc = now,
        UpdatedAtUtc = now,
    };

    private static void AddDocument(AppDbContext db, int id, DateTime? expiry, DateTime now)
    {
        db.Documents.Add(new Document
        {
            Id = id,
            DocumentTypeId = 9801,
            Name = $"B20 document {id}",
            ExpiryDate = expiry,
            FileKind = DocumentFileKind.Pdf,
            OriginalFileName = $"b20-{id}.pdf",
            ContentType = "application/pdf",
            StoredRelativePath = $"Employee/{TestSeed.E1.EmployeeId}/Documents/b20-{id}.pdf",
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });
        db.EmployeeDocuments.Add(new EmployeeDocument
        {
            Id = id,
            DocumentId = id,
            EmployeeId = TestSeed.E1.EmployeeId,
            IsActive = true,
            IsDeleted = false,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        });
    }

    private static void AddRequest(AppDbContext db, int id, DateTime submitted, DateTime now)
        => db.LeaveRequests.Add(new LeaveRequest
        {
            Id = id,
            OrganizationId = TestSeed.O1.Id,
            EmployeeId = TestSeed.E1.EmployeeId,
            LeaveTypeId = LeaveTypeId,
            StartDateUtc = now.Date.AddDays(30 + id - 9800),
            EndDateUtc = now.Date.AddDays(30 + id - 9800),
            Unit = LeaveUnit.Days,
            RequestedAmount = 1m,
            Reason = "B20 seed",
            Status = LeaveRequestStatus.Pending,
            SubmittedAtUtc = submitted,
            CreatedAtUtc = submitted,
            UpdatedAtUtc = submitted,
        });

    private static TaskItem NewTask(int id, DateTime due, DateTime now) => new()
    {
        Id = id,
        EmployeeId = TestSeed.E1.EmployeeId,
        OrganizationId = TestSeed.O1.Id,
        Title = $"B20 onboarding task {id}",
        Status = TaskWorkflowStatus.Assigned,
        AssignedAtUtc = now.AddDays(-5),
        DueAtUtc = due,
        EmployeeOnboardingChecklistId = 9801,
        CreatedAtUtc = now,
        UpdatedAtUtc = now,
    };

    private static LeaveBalance NewBalance(int id, int employeeId, DateTime now) => new()
    {
        Id = id,
        OrganizationId = TestSeed.O1.Id,
        EmployeeId = employeeId,
        LeaveTypeId = LeaveTypeId,
        BalanceAsOfUtc = now,
        CreatedAtUtc = now,
        UpdatedAtUtc = now,
    };

    private static LeaveLedgerEntry NewEntry(long id, LeaveBalance balance, int userId, decimal amount, DateTime recordedAt) => new()
    {
        Id = id,
        OrganizationId = balance.OrganizationId,
        LeaveBalance = balance,
        LeaveBalanceId = balance.Id,
        EmployeeId = balance.EmployeeId,
        LeaveTypeId = balance.LeaveTypeId,
        EntryType = LeaveLedgerEntryType.Adjustment,
        Source = LeaveLedgerSource.ManualAdjustment,
        Amount = amount,
        EffectiveDate = recordedAt.Date,
        RecordedAtUtc = recordedAt,
        RecordedByUserId = userId,
        Reason = "B20 seed: manual change for the checks.",
    };
}
