using EMS.Application.Services.Authorization;
using EMS.Application.UnitTests.Attendance;
using EMS.Application.UnitTests.Documents;
using EMS.Application.UnitTests.Leave;
using EMS.Domain.DbModels;
using EMS.Domain.Repositories.Interface;
using MockQueryable;
using Moq;
using Pukar.Shared.Authorization;

namespace EMS.Application.UnitTests.Authorization;

/// <summary>
/// B30 AC-3 and AC-11: <see cref="AdminLevelAccess"/> forwards to the one shared rule (<see cref="AdminRoles"/>), and the
/// leave, attendance and document admin checks all give ADMIN, ADMINISTRATOR and a lower-case administrator the same
/// answer. Role keys are normalised upstream by the identity context, but these tests pass raw values to prove the rule
/// normalises them itself. The employee and manager team services are covered in their own test files.
/// </summary>
public sealed class SharedAdminRuleTests
{
    private static readonly string?[] Keys =
        ["ADMIN", "admin", " Admin ", "ADMINISTRATOR", "Administrator", "administrator", "SuperAdmin", "Admins", "ADMIN_HR", "", "  ", null];

    [Test]
    public void AC3_AdminLevelAccess_GivesExactlyTheSharedRulesAnswers()
    {
        Assert.Multiple(() =>
        {
            Assert.That(AdminLevelAccess.AdminRoleKeys, Is.SameAs(AdminRoles.AdminRoleKeys));
            foreach (var key in Keys)
            {
                Assert.That(AdminLevelAccess.IsAdminRoleKey(key), Is.EqualTo(AdminRoles.IsAdminRoleKey(key)), $"IsAdminRoleKey({key})");
                Assert.That(AdminLevelAccess.NormalizeRoleKey(key), Is.EqualTo(AdminRoles.NormalizeRoleKey(key)), $"NormalizeRoleKey({key})");
                var keys = new[] { "EMPLOYEE", key ?? string.Empty };
                Assert.That(AdminLevelAccess.IsAdmin(keys), Is.EqualTo(AdminRoles.IsAdmin(keys)), $"IsAdmin([EMPLOYEE, {key}])");
            }
        });
    }

    [TestCase("ADMIN")]
    [TestCase("ADMINISTRATOR")]
    [TestCase("administrator")]
    [TestCase(" Administrator ")]
    public async Task AC11_LeaveAttendanceAndDocumentAdmin_AcceptEveryAdminName_WithoutAskingForMenus(string roleKey)
    {
        var (leave, leavePermissions, _) = LeaveAdminAccessServiceTests.CreateSut([roleKey]);
        var (attendance, attendancePermissions, _) = AttendanceAdminAccessServiceTests.CreateSut([roleKey]);
        var (document, documentPermissions, _) = DocumentAdminAccessServiceTests.CreateSut([roleKey]);

        var isLeaveAdmin = await leave.IsLeaveAdminAsync(CancellationToken.None);
        var isAdmin = await leave.IsAdminAsync(CancellationToken.None);
        var isAttendanceAdmin = await attendance.IsAttendanceAdminAsync(CancellationToken.None);
        var isDocumentAdmin = await document.IsDocumentAdminAsync(CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(isLeaveAdmin, Is.True, "leave admin");
            Assert.That(isAdmin, Is.True, "full admin (compliance, manual changes, run void)");
            Assert.That(isAttendanceAdmin, Is.True, "attendance admin");
            Assert.That(isDocumentAdmin, Is.True, "document admin");
        });
        foreach (var permissions in new[] { leavePermissions, attendancePermissions, documentPermissions })
        {
            permissions.Verify(
                x => x.IsMenuAllowedAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<int>(), It.IsAny<CancellationToken>()),
                Times.Never);
        }
    }

    [TestCase("HRACCESS")]
    [TestCase("SUPERADMIN")]
    [TestCase("ADMINS")]
    public async Task AC11_NonAdminKeys_WithoutTheAreaMenus_AreNotAdmins(string roleKey)
    {
        var (leave, _, _) = LeaveAdminAccessServiceTests.CreateSut([roleKey]);
        var (attendance, _, _) = AttendanceAdminAccessServiceTests.CreateSut([roleKey]);
        var (document, _, _) = DocumentAdminAccessServiceTests.CreateSut([roleKey]);

        var isLeaveAdmin = await leave.IsLeaveAdminAsync(CancellationToken.None);
        var isAdmin = await leave.IsAdminAsync(CancellationToken.None);
        var isAttendanceAdmin = await attendance.IsAttendanceAdminAsync(CancellationToken.None);
        var isDocumentAdmin = await document.IsDocumentAdminAsync(CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(isLeaveAdmin, Is.False);
            Assert.That(isAdmin, Is.False);
            Assert.That(isAttendanceAdmin, Is.False);
            Assert.That(isDocumentAdmin, Is.False);
        });
    }

    [Test]
    public async Task AC11_ALeaveAdmin_IsStillNotAFullAdmin()
    {
        var (leave, _, _) = LeaveAdminAccessServiceTests.CreateSut(["LEAVEOFFICER"], leaveAdminAllowed: true);

        var isLeaveAdmin = await leave.IsLeaveAdminAsync(CancellationToken.None);
        var isAdmin = await leave.IsAdminAsync(CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(isLeaveAdmin, Is.True);
            Assert.That(isAdmin, Is.False);
        });
    }

    // ---------------------------------------------------------------- PermissionEvaluator (no regression)

    private const int AdminMenuId = 11;
    private const int AdministratorMenuId = 12;
    private const string AdminCapability = "b30.admin.capability";
    private const string AdministratorCapability = "b30.administrator.capability";

    [TestCase("ADMIN")]
    [TestCase("administrator")]
    [TestCase("Administrator")]
    public async Task PermissionEvaluator_EachAdminRoleKey_InheritsTheOthersMenusAndCapabilities(string roleKey)
    {
        var evaluator = CreateEvaluator();
        IReadOnlyList<string> roleKeys = [roleKey];

        var menus = await evaluator.GetAllowedMenuIdsAsync(roleKeys, CancellationToken.None);
        var adminMenu = await evaluator.IsMenuAllowedAsync(roleKeys, AdminMenuId, CancellationToken.None);
        var administratorMenu = await evaluator.IsMenuAllowedAsync(roleKeys, AdministratorMenuId, CancellationToken.None);
        var adminCapability = await evaluator.HasCapabilityAsync(roleKeys, AdminCapability, CancellationToken.None);
        var administratorCapability = await evaluator.HasCapabilityAsync(roleKeys, AdministratorCapability, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(menus, Is.EquivalentTo(new[] { AdminMenuId, AdministratorMenuId }));
            Assert.That(adminMenu, Is.True);
            Assert.That(administratorMenu, Is.True);
            Assert.That(adminCapability, Is.True);
            Assert.That(administratorCapability, Is.True);
        });
    }

    [Test]
    public async Task PermissionEvaluator_ANonAdminRoleKey_GetsNeitherAdminsRows()
    {
        var evaluator = CreateEvaluator();
        IReadOnlyList<string> roleKeys = ["SUPERADMIN"];

        var menus = await evaluator.GetAllowedMenuIdsAsync(roleKeys, CancellationToken.None);
        var capability = await evaluator.HasCapabilityAsync(roleKeys, AdminCapability, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(menus, Is.Empty);
            Assert.That(capability, Is.False);
        });
    }

    private static PermissionEvaluator CreateEvaluator()
    {
        var menuRows = new List<RoleKeyPermission>
        {
            new() { Id = 1, RoleKey = "ADMIN", MenuId = AdminMenuId, Allowed = true },
            new() { Id = 2, RoleKey = "ADMINISTRATOR", MenuId = AdministratorMenuId, Allowed = true },
        };
        var capabilityRows = new List<RoleKeyCapability>
        {
            new() { Id = 1, RoleKey = "ADMIN", CapabilityKey = AdminCapability, Allowed = true },
            new() { Id = 2, RoleKey = "ADMINISTRATOR", CapabilityKey = AdministratorCapability, Allowed = true },
        };

        var permissions = new Mock<IBaseRepository<RoleKeyPermission>>();
        permissions.Setup(x => x.GetQueryable()).Returns(() => menuRows.BuildMock());
        var capabilities = new Mock<IBaseRepository<RoleKeyCapability>>();
        capabilities.Setup(x => x.GetQueryable()).Returns(() => capabilityRows.BuildMock());

        return new PermissionEvaluator(permissions.Object, capabilities.Object);
    }
}
