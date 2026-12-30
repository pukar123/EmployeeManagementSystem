using System.Text.Json;
using EMS.Application.Services.Authorization;
using EMS.Application.Services.Employees;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using Microsoft.Extensions.Logging.Abstractions;
using MockQueryable;
using Moq;

namespace EMS.Application.UnitTests.Authorization;

/// <summary>
/// B28 AC-31: the role grant guard. Admins are always allowed; a non-admin may not add or remove an admin-level role
/// (by key, by an admin-level menu, or by an admin-level capability), whatever the case or spaces; unchanged
/// admin-level roles do not block; a failed lookup refuses (fail closed); a failed audit write still refuses.
/// </summary>
public class RoleGrantGuardTests
{
    private const int LeaveAdminMenuId = 41;
    private const int LeaveAdminSettingsMenuId = 42;
    private const int DocumentAdminMenuId = 43;
    private const int CallerUserId = 501;

    [TestCase("ADMIN")]
    [TestCase("ADMINISTRATOR")]
    public async Task Admin_IsAllowed_ToAddAndRemoveAdminLevelRoles_WithoutLookupsOrAudit(string callerRole)
    {
        var context = new GuardContext([callerRole]);

        await context.Guard.EnsureAllowedAsync(
            RoleGrantRoute.DirectOverrides, NewEmployee(), null, ["LEAVEOFFICER"], ["ADMIN"], CancellationToken.None);

        context.Menus.Verify(x => x.GetQueryable(), Times.Never);
        Assert.That(context.AuditRows, Is.Empty);
    }

    [Test]
    public void NonAdmin_AddingAdmin_IsRefused_AndAuditedOnce()
    {
        var context = new GuardContext(["HRACCESS"]);
        var employee = NewEmployee(id: 7, externalIdentityKey: "900");

        var ex = Assert.ThrowsAsync<RoleGrantRefusedException>(() => context.Guard.EnsureAllowedAsync(
            RoleGrantRoute.DirectOverrides, employee, null, ["ORD"], ["ORD", "ADMIN"], CancellationToken.None));

        // The message is generic (it never names the target's roles); the audit row has the keys.
        Assert.That(ex!.Message, Is.EqualTo("Only an administrator can give or remove an admin-level role."));
        Assert.That(ex.AdminLevelRoleKeys, Is.EqualTo(new[] { "ADMIN" }));
        Assert.That(context.AuditRows, Has.Count.EqualTo(1));
        var row = context.AuditRows[0];
        Assert.Multiple(() =>
        {
            Assert.That(row.EntityName, Is.EqualTo("EmployeeRoleGrant"));
            Assert.That(row.EntityKey, Is.EqualTo("7"));
            Assert.That(row.Action, Is.EqualTo("Refused"));
            Assert.That(row.OldValuesJson, Is.Null);
            Assert.That(row.ActorUserId, Is.EqualTo(CallerUserId));
            Assert.That(row.CorrelationId, Is.EqualTo("corr-1"));
        });

        using var json = JsonDocument.Parse(row.NewValuesJson!);
        var values = json.RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(values.GetProperty("route").GetString(), Is.EqualTo("DirectOverrides"));
            Assert.That(values.GetProperty("employeeId").GetInt32(), Is.EqualTo(7));
            Assert.That(values.GetProperty("loginUserId").GetInt32(), Is.EqualTo(900));
            Assert.That(values.GetProperty("adminLevelAdded")[0].GetString(), Is.EqualTo("ADMIN"));
            Assert.That(values.GetProperty("adminLevelRemoved").GetArrayLength(), Is.EqualTo(0));
            Assert.That(values.GetProperty("isSelf").GetBoolean(), Is.False);
            Assert.That(values.GetProperty("checkFailed").GetBoolean(), Is.False);
        });
        context.Audit.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public void NonAdmin_RemovingAdmin_IsRefused_AndTheRowSaysRemoved()
    {
        var context = new GuardContext(["HRACCESS"]);

        Assert.ThrowsAsync<RoleGrantRefusedException>(() => context.Guard.EnsureAllowedAsync(
            RoleGrantRoute.PositionTransfer, NewEmployee(), null, ["ADMIN"], ["ORD"], CancellationToken.None));

        using var json = JsonDocument.Parse(context.AuditRows.Single().NewValuesJson!);
        Assert.That(json.RootElement.GetProperty("adminLevelRemoved")[0].GetString(), Is.EqualTo("ADMIN"));
        Assert.That(json.RootElement.GetProperty("route").GetString(), Is.EqualTo("PositionTransfer"));
    }

    [Test]
    public async Task NonAdmin_KeepingAnUnchangedAdminRole_AndAddingAnOrdinaryRole_IsAllowed()
    {
        var context = new GuardContext(["HRACCESS"]);

        await context.Guard.EnsureAllowedAsync(
            RoleGrantRoute.DirectOverrides, NewEmployee(), null, ["ADMIN"], ["ADMIN", "ORD"], CancellationToken.None);

        Assert.That(context.AuditRows, Is.Empty);
    }

    [Test]
    public async Task NonAdmin_ChangingOnlyOrdinaryRoles_IsAllowed()
    {
        var context = new GuardContext(["HRACCESS"]);

        await context.Guard.EnsureAllowedAsync(
            RoleGrantRoute.LinkedUserRoles, NewEmployee(), 900, ["ORD"], ["ORD2"], CancellationToken.None);

        Assert.That(context.AuditRows, Is.Empty);
    }

    [Test]
    public async Task NoChange_IsAllowed_WithoutLookups()
    {
        var context = new GuardContext(["HRACCESS"]);

        await context.Guard.EnsureAllowedAsync(
            RoleGrantRoute.DirectOverrides, NewEmployee(), null, ["admin", "ORD"], ["ORD", "ADMIN "], CancellationToken.None);

        context.Menus.Verify(x => x.GetQueryable(), Times.Never);
        Assert.That(context.AuditRows, Is.Empty);
    }

    [TestCase(" admin ")]
    [TestCase("Admin")]
    [TestCase("administrator")]
    public void NonAdmin_AdminKeyInAnyCaseOrWithSpaces_IsRefused(string roleKey)
    {
        var context = new GuardContext(["HRACCESS"]);

        var ex = Assert.ThrowsAsync<RoleGrantRefusedException>(() => context.Guard.EnsureAllowedAsync(
            RoleGrantRoute.DirectOverrides, NewEmployee(), null, [], [roleKey], CancellationToken.None));

        Assert.That(ex!.AdminLevelRoleKeys.Single(), Is.EqualTo(roleKey.Trim().ToUpperInvariant()));
    }

    [Test]
    public void NonAdmin_AddingARoleWithAnAdminLevelMenu_IsRefused()
    {
        var context = new GuardContext(["HRACCESS"]);
        context.Permissions.Add(new RoleKeyPermission { RoleKey = "LEAVEOFFICER", MenuId = LeaveAdminMenuId, Allowed = true });

        var ex = Assert.ThrowsAsync<RoleGrantRefusedException>(() => context.Guard.EnsureAllowedAsync(
            RoleGrantRoute.DirectOverrides, NewEmployee(), null, [], ["leaveofficer"], CancellationToken.None));

        Assert.That(ex!.AdminLevelRoleKeys, Is.EqualTo(new[] { "LEAVEOFFICER" }));
    }

    [Test]
    public void NonAdmin_AddingARoleWithTheDocumentAdminMenu_IsRefused()
    {
        var context = new GuardContext(["HRACCESS"]);
        context.Permissions.Add(new RoleKeyPermission { RoleKey = "ORDX", MenuId = DocumentAdminMenuId, Allowed = true });

        Assert.ThrowsAsync<RoleGrantRefusedException>(() => context.Guard.EnsureAllowedAsync(
            RoleGrantRoute.SendInvitation, NewEmployee(), null, [], ["ORDX"], CancellationToken.None));
    }

    [Test]
    public async Task NonAdmin_AddingARoleWithAnAdminLevelMenuThatIsNotAllowed_IsAllowed()
    {
        var context = new GuardContext(["HRACCESS"]);
        context.Permissions.Add(new RoleKeyPermission { RoleKey = "LEAVEOFFICER", MenuId = LeaveAdminMenuId, Allowed = false });

        await context.Guard.EnsureAllowedAsync(
            RoleGrantRoute.DirectOverrides, NewEmployee(), null, [], ["LEAVEOFFICER"], CancellationToken.None);

        Assert.That(context.AuditRows, Is.Empty);
    }

    [Test]
    public async Task NonAdmin_AddingARoleWithOnlyAChildMenu_IsAllowed()
    {
        // B28 N4: leave.admin.settings only shows a sidebar link; it is not admin-level.
        var context = new GuardContext(["HRACCESS"]);
        context.Permissions.Add(new RoleKeyPermission { RoleKey = "LEAVESETTINGS", MenuId = LeaveAdminSettingsMenuId, Allowed = true });

        await context.Guard.EnsureAllowedAsync(
            RoleGrantRoute.DirectOverrides, NewEmployee(), null, [], ["LEAVESETTINGS"], CancellationToken.None);

        Assert.That(context.AuditRows, Is.Empty);
    }

    [Test]
    public void NonAdmin_AddingARoleWithAnAdminLevelCapability_IsRefused()
    {
        // There is no admin-level capability today (N3), so the test adds one through the test-only constructor.
        var context = new GuardContext(["HRACCESS"], adminLevelCapabilityKeys: ["test.power"]);
        context.Capabilities.Add(new RoleKeyCapability { RoleKey = "POWERUSER", CapabilityKey = "test.power", Allowed = true });
        context.Capabilities.Add(new RoleKeyCapability { RoleKey = "HRUSER", CapabilityKey = "employees.access", Allowed = true });

        var ex = Assert.ThrowsAsync<RoleGrantRefusedException>(() => context.Guard.EnsureAllowedAsync(
            RoleGrantRoute.DirectOverrides, NewEmployee(), null, [], ["POWERUSER", "HRUSER"], CancellationToken.None));

        Assert.That(ex!.AdminLevelRoleKeys, Is.EqualTo(new[] { "POWERUSER" }));
    }

    [Test]
    public async Task EmployeesCapabilities_AreNotAdminLevel()
    {
        var context = new GuardContext(["HRACCESS"]);
        context.Capabilities.Add(new RoleKeyCapability { RoleKey = "HRUSER", CapabilityKey = "employees.access", Allowed = true });

        await context.Guard.EnsureAllowedAsync(
            RoleGrantRoute.DirectOverrides, NewEmployee(), null, [], ["HRUSER"], CancellationToken.None);

        Assert.That(context.AuditRows, Is.Empty);
    }

    [Test]
    public void WhenTheAdminLevelLookupFails_EveryChangedRoleCountsAsAdminLevel()
    {
        var context = new GuardContext(["HRACCESS"]);
        context.Menus.Setup(x => x.GetQueryable()).Throws(new InvalidOperationException("database unavailable"));

        var ex = Assert.ThrowsAsync<RoleGrantRefusedException>(() => context.Guard.EnsureAllowedAsync(
            RoleGrantRoute.DirectOverrides, NewEmployee(), null, ["ORD"], ["ORD2"], CancellationToken.None));

        Assert.That(ex!.AdminLevelRoleKeys, Is.EqualTo(new[] { "ORD", "ORD2" }));
        Assert.That(ex.Message, Is.EqualTo(RoleGrantMessages.CheckFailed), "Fail closed says the check failed, not that the roles are admin-level.");
        using var json = JsonDocument.Parse(context.AuditRows.Single().NewValuesJson!);
        Assert.That(json.RootElement.GetProperty("checkFailed").GetBoolean(), Is.True);
    }

    [Test]
    public void WhenTheAuditWriteFails_TheChangeIsStillRefused()
    {
        var context = new GuardContext(["HRACCESS"]);
        context.Audit
            .Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("audit table unavailable"));

        Assert.ThrowsAsync<RoleGrantRefusedException>(() => context.Guard.EnsureAllowedAsync(
            RoleGrantRoute.DirectOverrides, NewEmployee(), null, [], ["ADMIN"], CancellationToken.None));
    }

    [Test]
    public void SelfAndNewEmployee_AreRecordedInTheAuditRow()
    {
        var self = new GuardContext(["HRACCESS"]);
        Assert.ThrowsAsync<RoleGrantRefusedException>(() => self.Guard.EnsureAllowedAsync(
            RoleGrantRoute.DirectOverrides, NewEmployee(externalIdentityKey: "501"), null, [], ["ADMIN"], CancellationToken.None));
        using (var json = JsonDocument.Parse(self.AuditRows.Single().NewValuesJson!))
            Assert.That(json.RootElement.GetProperty("isSelf").GetBoolean(), Is.True);

        var create = new GuardContext(["HRMANAGE"]);
        Assert.ThrowsAsync<RoleGrantRefusedException>(() => create.Guard.EnsureAllowedAsync(
            RoleGrantRoute.CreateEmployee, null, null, [], ["ADMIN"], CancellationToken.None));
        Assert.That(create.AuditRows.Single().EntityKey, Is.EqualTo("new"));
    }

    [Test]
    public async Task HeldRoles_AreTheLoginsRoles_WhenTheEmployeeHasALogin_OtherwiseTheAssignmentRows()
    {
        var context = new GuardContext(["HRACCESS"]);
        context.Gateway
            .Setup(x => x.GetUserByIdAsync(900, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EmployeeLinkedUserSnapshot { Id = 900, Email = "eo@example.com" });
        context.Gateway
            .Setup(x => x.GetRoleKeysForUserAsync(900, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { "ADMIN" });
        context.Assignments.Add(new EmployeeRoleAssignment { EmployeeId = 8, RoleKey = "ord", Source = EmployeeRoleSource.DirectOverride });

        var withLogin = await context.Guard.GetHeldRoleKeysAsync(NewEmployee(id: 7, externalIdentityKey: "900"));
        var withoutLogin = await context.Guard.GetHeldRoleKeysAsync(NewEmployee(id: 8));

        Assert.That(withLogin, Is.EqualTo(new[] { "ADMIN" }));
        Assert.That(withoutLogin, Is.EqualTo(new[] { "ORD" }));
    }

    [Test]
    public async Task EffectiveRoles_AreTheDirectRolesPlusThePositionRoles()
    {
        var context = new GuardContext(["HRACCESS"]);
        context.Assignments.Add(new EmployeeRoleAssignment { EmployeeId = 7, RoleKey = "ORD", Source = EmployeeRoleSource.DirectOverride });
        context.Assignments.Add(new EmployeeRoleAssignment { EmployeeId = 7, RoleKey = "OLDPOS", Source = EmployeeRoleSource.PositionInherited, JobPositionId = 1 });
        context.PositionRoles.Add(new PositionRole { JobPositionId = 2, RoleKey = "admin" });

        var stored = await context.Guard.GetEffectiveRoleKeysAsync(7, 2);
        var given = await context.Guard.GetEffectiveRoleKeysAsync(7, null, ["ORD2"]);

        Assert.That(stored, Is.EquivalentTo(new[] { "ORD", "ADMIN" }));
        Assert.That(given, Is.EquivalentTo(new[] { "ORD2" }));
    }

    [Test]
    public async Task ScheduledChange_ByAnAdminScheduler_IsAllowed()
    {
        var context = new GuardContext([]);
        context.Gateway
            .Setup(x => x.GetRoleKeysForUserAsync(77, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { "Admin" });

        await context.Guard.EnsureScheduledChangeAllowedAsync(
            ScheduledChange(createdByUserId: 77), NewEmployee(), ["ORD"], ["ADMIN"], CancellationToken.None);

        Assert.That(context.AuditRows, Is.Empty);
    }

    [Test]
    public void ScheduledChange_ByANonAdminScheduler_IsRefused_AndAuditedAsTheScheduler()
    {
        // The signed-in caller (none in the background job) does not matter; the scheduler does.
        var context = new GuardContext(["ADMIN"]);
        context.Gateway
            .Setup(x => x.GetRoleKeysForUserAsync(78, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { "HRMANAGE" });

        Assert.ThrowsAsync<RoleGrantRefusedException>(() => context.Guard.EnsureScheduledChangeAllowedAsync(
            ScheduledChange(createdByUserId: 78), NewEmployee(id: 9), ["ADMIN"], ["ORD2"], CancellationToken.None));

        var row = context.AuditRows.Single();
        using var json = JsonDocument.Parse(row.NewValuesJson!);
        Assert.Multiple(() =>
        {
            Assert.That(row.ActorUserId, Is.EqualTo(78));
            Assert.That(row.ActorEmail, Is.EqualTo("scheduler@example.com"));
            Assert.That(row.CorrelationId, Is.EqualTo("scheduled-change:5"));
            Assert.That(json.RootElement.GetProperty("route").GetString(), Is.EqualTo("ScheduledPositionChangeApplied"));
            Assert.That(json.RootElement.GetProperty("adminLevelRemoved")[0].GetString(), Is.EqualTo("ADMIN"));
        });
    }

    [Test]
    public void ScheduledChange_WithNoRecordedScheduler_CountsAsANonAdmin()
    {
        var context = new GuardContext(["ADMIN"]);

        Assert.ThrowsAsync<RoleGrantRefusedException>(() => context.Guard.EnsureScheduledChangeAllowedAsync(
            ScheduledChange(createdByUserId: null), NewEmployee(), [], ["ADMIN"], CancellationToken.None));
    }

    [Test]
    public void ScheduledChange_WhenTheSchedulersRolesCannotBeRead_CountsAsANonAdmin()
    {
        var context = new GuardContext([]);
        context.Gateway
            .Setup(x => x.GetRoleKeysForUserAsync(79, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("user management unavailable"));

        Assert.ThrowsAsync<RoleGrantRefusedException>(() => context.Guard.EnsureScheduledChangeAllowedAsync(
            ScheduledChange(createdByUserId: 79), NewEmployee(), [], ["ADMIN"], CancellationToken.None));
    }

    [Test]
    public async Task ScheduledChange_ByANonAdmin_ChangingOnlyOrdinaryRoles_IsAllowed()
    {
        var context = new GuardContext([]);

        await context.Guard.EnsureScheduledChangeAllowedAsync(
            ScheduledChange(createdByUserId: null), NewEmployee(), ["ORD"], ["ORD2"], CancellationToken.None);

        Assert.That(context.AuditRows, Is.Empty);
    }

    private static EmployeeScheduledChange ScheduledChange(int? createdByUserId)
        => new()
        {
            Id = 5,
            ChangeType = EmployeeScheduledChangeType.TransferPosition,
            CreatedByUserId = createdByUserId,
            CreatedByEmail = createdByUserId is null ? null : "scheduler@example.com",
        };

    private static Employee NewEmployee(int id = 1, string? externalIdentityKey = null)
        => new() { Id = id, ExternalIdentityKey = externalIdentityKey };

    private sealed class GuardContext
    {
        public GuardContext(IReadOnlyList<string> callerRoles, IReadOnlyList<string>? adminLevelCapabilityKeys = null)
        {
            var identity = new Mock<IIdentityContext>();
            identity.Setup(x => x.GetCurrent()).Returns(new UserIdentitySnapshot { UserId = CallerUserId, RoleKeys = callerRoles });

            var auditContext = new Mock<IAuditContextAccessor>();
            auditContext.Setup(x => x.GetCurrentUser()).Returns(new UserIdentitySnapshot { UserId = CallerUserId, Email = "caller@example.com" });
            auditContext.Setup(x => x.GetCorrelationId()).Returns("corr-1");

            var menuRows = new List<Menu>
            {
                new() { Id = LeaveAdminMenuId, Key = "leave.admin" },
                new() { Id = LeaveAdminSettingsMenuId, Key = "leave.admin.settings" },
                new() { Id = DocumentAdminMenuId, Key = "documents.admin" },
            };
            Menus.Setup(x => x.GetQueryable()).Returns(() => menuRows.BuildMock());

            var permissions = new Mock<IBaseRepository<RoleKeyPermission>>();
            permissions.Setup(x => x.GetQueryable()).Returns(() => Permissions.BuildMock());
            var capabilities = new Mock<IBaseRepository<RoleKeyCapability>>();
            capabilities.Setup(x => x.GetQueryable()).Returns(() => Capabilities.BuildMock());
            var positionRoles = new Mock<IBaseRepository<PositionRole>>();
            positionRoles.Setup(x => x.GetQueryable()).Returns(() => PositionRoles.BuildMock());
            var assignments = new Mock<IBaseRepository<EmployeeRoleAssignment>>();
            assignments.Setup(x => x.GetQueryable()).Returns(() => Assignments.BuildMock());

            Audit
                .Setup(x => x.AddAsync(It.IsAny<AuditTrailEntry>(), It.IsAny<CancellationToken>()))
                .Callback<AuditTrailEntry, CancellationToken>((row, _) => AuditRows.Add(row))
                .Returns(Task.CompletedTask);

            Guard = new RoleGrantGuard(
                identity.Object,
                auditContext.Object,
                Menus.Object,
                permissions.Object,
                capabilities.Object,
                positionRoles.Object,
                assignments.Object,
                Audit.Object,
                Gateway.Object,
                NullLogger<RoleGrantGuard>.Instance,
                AdminLevelAccess.AdminLevelMenuKeys,
                adminLevelCapabilityKeys ?? AdminLevelAccess.AdminLevelCapabilityKeys);
        }

        public RoleGrantGuard Guard { get; }

        public Mock<IBaseRepository<Menu>> Menus { get; } = new();

        public Mock<IBaseRepository<AuditTrailEntry>> Audit { get; } = new();

        public Mock<IEmployeeUserManagementGateway> Gateway { get; } = new();

        public List<RoleKeyPermission> Permissions { get; } = [];

        public List<RoleKeyCapability> Capabilities { get; } = [];

        public List<PositionRole> PositionRoles { get; } = [];

        public List<EmployeeRoleAssignment> Assignments { get; } = [];

        public List<AuditTrailEntry> AuditRows { get; } = [];
    }
}
