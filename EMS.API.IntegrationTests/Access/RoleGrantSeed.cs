using EMS.API.IntegrationTests.Harness;
using EMS.Application.Services.Employees;
using EMS.Domain.Database;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Pukar.Shared;
using Pukar.Usermanagement.Domain.Database;
using Pukar.Usermanagement.Domain.DbModels;

namespace EMS.API.IntegrationTests.Access;

/// <summary>
/// B28 rows for <see cref="RoleGrantAccessTests"/> (and the minimal rows for <see cref="RoleGrantWithoutRoleMetadataTests"/>
/// and <see cref="RoleGrantAuditFailureTests"/>), on top of <see cref="TestSeed"/>. Ids 28xx.
/// <list type="bullet">
/// <item>Roles: <c>HRACCESS</c> (capability <c>employees.access</c>), <c>HRMANAGE</c> (<c>employees.manage</c>),
/// <c>LEAVEADMIN</c>, <c>ATTADMIN</c> and <c>DOCADMIN</c> (the three admin-level menus), and the ordinary <c>ORD</c>,
/// <c>ORD2</c> and <c>ORDX</c> (no rights; an admin gives <c>ORDX</c> the documents.admin menu in AC-8).</item>
/// <item>Positions in O1: P-ADM grants ADMIN, P-LV grants LEAVEADMIN, P-ORD grants ORD, P-ORD2 grants ORD2, and P-CFG
/// (no roles, no employees) for the position roles screen.</item>
/// <item>ES (employee 2800), the employee the HR test users are linked to. Each test adds its own target employees
/// (<c>RoleGrantAccessTests.AddTargetAsync</c>), so no test depends on another.</item>
/// <item>User Management: every role above (plus ADMIN and ADMINISTRATOR) and two spare roles and a user for the
/// user-management screens.</item>
/// </list>
/// </summary>
public static class RoleGrantSeed
{
    public const string AdminRole = "ADMIN";
    public const string AdministratorRole = "ADMINISTRATOR";
    public const string HrAccessRole = "HRACCESS";
    public const string HrManageRole = "HRMANAGE";
    public const string LeaveAdminRole = "LEAVEADMIN";
    public const string AttendanceAdminRole = "ATTADMIN";
    public const string DocumentAdminRole = "DOCADMIN";
    public const string OrdinaryRole = "ORD";
    public const string OrdinaryRole2 = "ORD2";
    public const string OrdinaryRoleX = "ORDX";

    /// <summary>EMS-only role key for the role menu and capability screens (R9, R10).</summary>
    public const string ConfigRoleKey = "ORDCFG";

    public const int PositionAdmin = 2801;       // P-ADM
    public const int PositionLeaveAdmin = 2802;  // P-LV
    public const int PositionOrdinary = 2803;    // P-ORD
    public const int PositionOrdinary2 = 2804;   // P-ORD2
    public const int PositionConfig = 2805;      // P-CFG

    public const int MenuToUpdateId = 2801;
    public const int MenuToDeleteId = 2802;

    public const int UmRoleToUpdateId = 2898;
    public const int UmRoleToDeleteId = 2899;
    public const int UmUserForAdminScreensId = 2890;

    /// <summary>ES: the employee the HR test users are linked to (the "other" cases never target it).</summary>
    public static readonly SeededEmployee Es = new("ES", EmployeeId: 2800, UserId: 2800, FirstName: "Hana", LastName: "Resources");

    /// <summary>The roles each position grants.</summary>
    public static readonly IReadOnlyDictionary<int, string[]> PositionRoleKeys = new Dictionary<int, string[]>
    {
        [PositionAdmin] = [AdminRole],
        [PositionLeaveAdmin] = [LeaveAdminRole],
        [PositionOrdinary] = [OrdinaryRole],
        [PositionOrdinary2] = [OrdinaryRole2],
        [PositionConfig] = [],
    };

    /// <summary>User Management role ids, by normalised name.</summary>
    public static readonly IReadOnlyDictionary<string, int> UmRoleIds = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        [AdminRole] = 2801,
        [AdministratorRole] = 2802,
        [HrAccessRole] = 2803,
        [HrManageRole] = 2804,
        [LeaveAdminRole] = 2805,
        [AttendanceAdminRole] = 2806,
        [DocumentAdminRole] = 2807,
        [OrdinaryRole] = 2808,
        [OrdinaryRole2] = 2809,
        [OrdinaryRoleX] = 2810,
    };

    /// <summary>EMS rows for <see cref="RoleGrantAccessTests"/>.</summary>
    internal static async Task AddRowsAsync(AppDbContext db)
    {
        await AddMinimalRowsAsync(db);

        await GrantMenuAsync(db, LeaveAdminRole, "leave.admin");
        await GrantMenuAsync(db, AttendanceAdminRole, "attendance.admin");
        await GrantMenuAsync(db, DocumentAdminRole, "documents.admin");

        var now = DateTime.UtcNow;
        foreach (var (positionId, roleKeys) in PositionRoleKeys)
        {
            db.JobPositions.Add(new JobPosition
            {
                Id = positionId,
                OrganizationId = TestSeed.O1.Id,
                Title = $"B28 Position {positionId}",
                IsActive = true,
            });
            foreach (var roleKey in roleKeys)
                db.PositionRoles.Add(new PositionRole { JobPositionId = positionId, RoleKey = roleKey, CreatedAtUtc = now });
        }

        db.Employees.Add(NewEmployee(Es.EmployeeId, "es", positionId: null, Es.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        db.Menus.Add(new Menu { Id = MenuToUpdateId, Key = "b28.cfg", Label = "B28 Config", RoutePath = "/b28-cfg", SortOrder = 996 });
        db.Menus.Add(new Menu { Id = MenuToDeleteId, Key = "b28.del", Label = "B28 Delete", RoutePath = "/b28-del", SortOrder = 995 });
    }

    /// <summary>The HR capabilities only (no User Management roles), for the two small B28 fixtures.</summary>
    internal static Task AddMinimalRowsAsync(AppDbContext db)
    {
        db.RoleKeyCapabilities.Add(new RoleKeyCapability { RoleKey = HrAccessRole, CapabilityKey = EmployeeCapabilities.Access, Allowed = true });
        db.RoleKeyCapabilities.Add(new RoleKeyCapability { RoleKey = HrManageRole, CapabilityKey = EmployeeCapabilities.Manage, Allowed = true });
        return Task.CompletedTask;
    }

    /// <summary>User Management rows for <see cref="RoleGrantAccessTests"/>.</summary>
    internal static Task AddUserManagementRowsAsync(UserManagementDbContext db)
    {
        foreach (var (name, id) in UmRoleIds)
        {
            db.Roles.Add(new Role { Id = id, Name = name, NormalizedName = name, IsSystem = name is AdminRole or AdministratorRole });
        }

        db.Roles.Add(new Role { Id = UmRoleToUpdateId, Name = "B28UPDATE", NormalizedName = "B28UPDATE" });
        db.Roles.Add(new Role { Id = UmRoleToDeleteId, Name = "B28DELETE", NormalizedName = "B28DELETE" });

        const string email = "b28-um-user@example.com";
        db.Users.Add(new User
        {
            Id = UmUserForAdminScreensId,
            Email = email,
            NormalizedEmail = EmailNormalizer.Normalize(email),
            UserName = "B28 UM User",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow,
        });

        return Task.CompletedTask;
    }

    /// <summary>A new employee in O1. Pass <paramref name="id"/> 0 to let the database choose it (then give an email).</summary>
    internal static Employee NewEmployee(int id, string label, int? positionId, string? externalIdentityKey, string? email = null)
    {
        var now = DateTime.UtcNow;
        var number = id == 0 ? Guid.NewGuid().ToString("N")[..10] : id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return new Employee
        {
            Id = id,
            OrganizationId = TestSeed.O1.Id,
            JobPositionId = positionId,
            EmployeeNumber = $"T-B28-{number}",
            FirstName = "B28",
            LastName = label,
            Email = email ?? EmailFor(id),
            DateOfBirth = new DateTime(1990, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            DateJoined = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            EmploymentStatus = EmploymentStatus.Active,
            IsActive = true,
            IsArchived = false,
            ExternalIdentityKey = externalIdentityKey,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
    }

    internal static string EmailFor(int employeeId) => $"b28-{employeeId}@example.com";

    private static async Task GrantMenuAsync(AppDbContext db, string roleKey, string menuKey)
    {
        var menuId = await db.Menus.AsNoTracking()
            .Where(m => m.Key == menuKey)
            .Select(m => m.Id)
            .SingleAsync();

        db.RoleKeyPermissions.Add(new RoleKeyPermission { RoleKey = roleKey, MenuId = menuId, Allowed = true });
    }
}
