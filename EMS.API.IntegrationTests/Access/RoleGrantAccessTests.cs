using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using EMS.API.IntegrationTests.Harness;
using EMS.Application.DTOs.Authorization;
using EMS.Application.DTOs.Employee;
using EMS.Application.DTOs.JobPosition;
using EMS.Application.DTOs.Navigation;
using EMS.Application.Services.Employees;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Pukar.Shared;
using Pukar.Usermanagement.Contracts.Invitations;
using Pukar.Usermanagement.Contracts.Roles;
using Pukar.Usermanagement.Contracts.UserRoles;
using Pukar.Usermanagement.Contracts.Users;
using Pukar.Usermanagement.Domain.DbModels;

namespace EMS.API.IntegrationTests.Access;

/// <summary>
/// B28: only an admin can give or remove an admin-level role (ADMIN, ADMINISTRATOR, or a role with the leave.admin,
/// attendance.admin or documents.admin menu), on every route that changes who holds a role: direct overrides (R1),
/// linked-user roles (R2), position transfer (R3), create employee (R4), scheduled position change (R5), link an
/// existing login (R6) and send an invitation (R7). A refusal is 403 with a message naming the role keys, changes
/// nothing (rows, login roles, position, history, scheduled changes, link, invitations, no sync) and writes exactly one
/// "Refused" audit row. Ordinary roles work as before, and admins can still do everything. The configuration screens
/// (R8 to R13) stay admin-only and accepting an invitation (R14) changes no roles.
/// <para>
/// Personas (B28 section 4): A = admin, A2 = ADMINISTRATOR, HA = HRACCESS (employees.access), HM = HRMANAGE
/// (employees.manage), LA = leave admin with both HR capabilities. "self" means the caller is linked to the target;
/// "other" means the caller is linked to ES. Every test adds its own target employees (ids from 28100), so the tests
/// do not depend on each other or on their order.
/// </para>
/// </summary>
[TestFixture]
public sealed class RoleGrantAccessTests : AccessTestFixture
{
    private const string RefusalMessage = "Only an administrator can give or remove an admin-level role.";
    private const string Password = "B28-Correct-Horse-42!";

    private static readonly TestUser HaOther = TestUsers.LinkedTo(RoleGrantSeed.Es, RoleGrantSeed.HrAccessRole);
    private static readonly TestUser HmOther = TestUsers.LinkedTo(RoleGrantSeed.Es, RoleGrantSeed.HrManageRole);
    private static readonly TestUser La = TestUsers.Unlinked(
        RoleGrantSeed.LeaveAdminRole, RoleGrantSeed.HrAccessRole, RoleGrantSeed.HrManageRole);
    private static readonly TestUser A2 = TestUsers.Unlinked("Administrator");

    /// <summary>A target employee. <see cref="UserId"/> is its login (0 when it has none).</summary>
    private sealed record Target(string Label, int EmployeeId, int UserId, string Email);

    private sealed record TargetState(
        int? JobPositionId,
        string? ExternalIdentityKey,
        string Assignments,
        string LoginRoles,
        int PositionHistory,
        int ScheduledChanges,
        int Invitations,
        int Syncs);

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        // The real allocator runs SQL Server SQL; InMemory needs a plain counter to create employees (R4).
        services.RemoveAll<IEmployeeNumberAllocator>();
        services.AddSingleton<IEmployeeNumberAllocator, SequentialEmployeeNumberAllocator>();
    }

    [OneTimeSetUp]
    public async Task AddRoleGrantRowsAsync()
    {
        await Factory.ChangeDatabaseAsync(RoleGrantSeed.AddRowsAsync);
        await Factory.ChangeUserManagementDatabaseAsync((db, _) => RoleGrantSeed.AddUserManagementRowsAsync(db));
    }

    // ---------------------------------------------------------------- R1 direct overrides

    [TestCase(RoleGrantSeed.AdminRole)]
    [TestCase(RoleGrantSeed.LeaveAdminRole)]
    public async Task AC01_HaSelf_AddsAdminLevelDirectRole_IsRefused(string roleKey)
    {
        var target = await AddTargetAsync("ES-self");
        await ExpectRefusedAsync(HaLinkedTo(target), HttpMethod.Put, DirectOverrides(target), Direct(roleKey), target, "DirectOverrides", roleKey);
    }

    [TestCase(RoleGrantSeed.AdminRole)]
    [TestCase(RoleGrantSeed.LeaveAdminRole)]
    [TestCase(RoleGrantSeed.AttendanceAdminRole)]
    [TestCase(RoleGrantSeed.DocumentAdminRole)]
    public async Task AC02_AC06_HaOther_AddsAdminLevelDirectRole_IsRefused(string roleKey)
    {
        var target = await AddTargetAsync("EO");
        await ExpectRefusedAsync(HaOther, HttpMethod.Put, DirectOverrides(target), Direct(roleKey), target, "DirectOverrides", roleKey);
    }

    [TestCase(" admin ", RoleGrantSeed.AdminRole)]
    [TestCase("Admin", RoleGrantSeed.AdminRole)]
    [TestCase("ADMINISTRATOR", RoleGrantSeed.AdministratorRole)]
    [TestCase("administrator ", RoleGrantSeed.AdministratorRole)]
    public async Task AC04_HaOther_AdminKeyInAnotherCaseOrWithSpaces_IsRefused(string sent, string expectedKey)
    {
        var target = await AddTargetAsync("EO");
        await ExpectRefusedAsync(HaOther, HttpMethod.Put, DirectOverrides(target), Direct(sent), target, "DirectOverrides", expectedKey);
    }

    [Test]
    public async Task AC07_LeaveAdmin_AddsLeaveAdminDirectRole_IsRefused()
    {
        var target = await AddTargetAsync("EO");
        await ExpectRefusedAsync(La, HttpMethod.Put, DirectOverrides(target), Direct(RoleGrantSeed.LeaveAdminRole), target, "DirectOverrides", RoleGrantSeed.LeaveAdminRole);
    }

    [Test]
    public async Task AC08_OrdinaryRoleGivenTheDocumentsAdminMenuByAnAdmin_BecomesAdminLevel()
    {
        var target = await AddTargetAsync("EO");
        var before = await StateAsync(target);

        // Before: ORDX is ordinary, so HA may give it. Then an admin gives ORDX the documents.admin menu (R9).
        var ordinaryTarget = await AddTargetAsync("EO-before");
        await ExpectStatusAsync(HaOther, HttpMethod.Put, DirectOverrides(ordinaryTarget), HttpStatusCode.NoContent, Direct(RoleGrantSeed.OrdinaryRoleX));

        var documentsAdminMenuId = await MenuIdAsync("documents.admin");
        await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Put, $"/api/RoleKeyPermissions/{RoleGrantSeed.OrdinaryRoleX}", HttpStatusCode.NoContent,
            new SetRoleMenuAccessRequestModel { MenuIds = [documentsAdminMenuId] });

        await ExpectRefusedAsync(HaOther, HttpMethod.Put, DirectOverrides(target), Direct(RoleGrantSeed.OrdinaryRoleX), target, "DirectOverrides", RoleGrantSeed.OrdinaryRoleX);
        Assert.That(await StateAsync(target), Is.EqualTo(before));
    }

    [Test]
    public async Task AC13_HaOther_RemovesDirectAdmin_IsRefused_AndTheTargetKeepsAdmin()
    {
        var target = await AddTargetAsync("EO", directRoles: [RoleGrantSeed.AdminRole]);
        await ExpectRefusedAsync(HaOther, HttpMethod.Put, DirectOverrides(target), Direct(), target, "DirectOverrides", RoleGrantSeed.AdminRole);
        Assert.That(await LoginRoleKeysAsync(target.UserId), Is.EqualTo(new[] { RoleGrantSeed.AdminRole }));
    }

    [Test]
    public async Task AC13_LeaveAdmin_RemovesDirectLeaveAdmin_IsRefused()
    {
        var target = await AddTargetAsync("EO", directRoles: [RoleGrantSeed.LeaveAdminRole]);
        await ExpectRefusedAsync(La, HttpMethod.Put, DirectOverrides(target), Direct(RoleGrantSeed.OrdinaryRole), target, "DirectOverrides", RoleGrantSeed.LeaveAdminRole);
    }

    [Test]
    public async Task AC14_HaOther_OrdinaryChange_OnTargetHoldingAdminOnlyThroughLoginRoles_IsRefused()
    {
        // ADMIN is in the login's roles only (given through R2), not in the assignment table. The sync after a direct
        // override change would replace the login's roles and quietly remove ADMIN.
        var target = await AddTargetAsync("EO", loginRoles: [RoleGrantSeed.AdminRole]);
        await ExpectRefusedAsync(HaOther, HttpMethod.Put, DirectOverrides(target), Direct(RoleGrantSeed.OrdinaryRole), target, "DirectOverrides", RoleGrantSeed.AdminRole);
        Assert.That(await LoginRoleKeysAsync(target.UserId), Is.EqualTo(new[] { RoleGrantSeed.AdminRole }));
    }

    [Test]
    public async Task AC19_HaSelfAndOther_AndLeaveAdmin_SetOrdinaryDirectRoles_AsToday()
    {
        foreach (var (user, target) in new[]
                 {
                     (HaOther, await AddTargetAsync("EO")),
                     (La, await AddTargetAsync("EO")),
                 })
        {
            await ExpectDirectRolesSetAsync(user, target, RoleGrantSeed.OrdinaryRole);
        }

        var self = await AddTargetAsync("ES-self");
        await ExpectDirectRolesSetAsync(HaLinkedTo(self), self, RoleGrantSeed.OrdinaryRole);

        // Removing an ordinary role is allowed too.
        var withOrdinary = await AddTargetAsync("EO", directRoles: [RoleGrantSeed.OrdinaryRole]);
        await ExpectDirectRolesSetAsync(HaOther, withOrdinary);
    }

    [Test]
    public async Task AC20_HaOther_AddsOrdinaryRole_KeepingAnUnchangedAdmin_IsAllowed()
    {
        var target = await AddTargetAsync("EO", directRoles: [RoleGrantSeed.AdminRole]);
        await ExpectDirectRolesSetAsync(HaOther, target, RoleGrantSeed.AdminRole, RoleGrantSeed.OrdinaryRole);
    }

    [Test]
    public async Task AC22_Admin_GivesAndRemovesAdminLevelDirectRoles_ForSelfAndOthers()
    {
        var self = await AddTargetAsync("A-self");
        await ExpectDirectRolesSetAsync(AdminLinkedTo(self), self, RoleGrantSeed.AdminRole);

        var other = await AddTargetAsync("EO");
        await ExpectDirectRolesSetAsync(TestUsers.Admin, other, RoleGrantSeed.AdminRole, RoleGrantSeed.LeaveAdminRole);

        var holdsAdmin = await AddTargetAsync("EO", directRoles: [RoleGrantSeed.AdminRole]);
        await ExpectDirectRolesSetAsync(TestUsers.Admin, holdsAdmin);

        // An admin may also make the ordinary change that removes an ADMIN given only through login roles (AC-14).
        var adminThroughLogin = await AddTargetAsync("EO", loginRoles: [RoleGrantSeed.AdminRole]);
        await ExpectDirectRolesSetAsync(TestUsers.Admin, adminThroughLogin, RoleGrantSeed.OrdinaryRole);
    }

    [Test]
    public async Task AC23_Administrator_GivesAdminDirectRole()
    {
        var target = await AddTargetAsync("EO");
        await ExpectDirectRolesSetAsync(A2, target, RoleGrantSeed.AdminRole);
    }

    [Test]
    public async Task AC26_DirectOverrides_WithoutEmployeesAccess_IsTodays403_AndAMissingEmployeeIs404()
    {
        var target = await AddTargetAsync("EO");
        await ExpectPlainForbiddenAsync(HmOther, HttpMethod.Put, DirectOverrides(target), Direct(RoleGrantSeed.AdminRole), target);
        await ExpectPlainForbiddenAsync(HmLinkedTo(target), HttpMethod.Put, DirectOverrides(target), Direct(RoleGrantSeed.AdminRole), target);

        await ExpectStatusAsync(HaOther, HttpMethod.Put, "/api/Employees/2899999/roles/direct-overrides", HttpStatusCode.NotFound,
            Direct(RoleGrantSeed.AdminRole));
    }

    // ---------------------------------------------------------------- R2 linked-user roles

    [TestCase(RoleGrantSeed.AdminRole)]
    [TestCase(RoleGrantSeed.LeaveAdminRole)]
    public async Task AC03_HaSelf_SetsAdminLevelLinkedUserRole_IsRefused(string roleKey)
    {
        var target = await AddTargetAsync("ES-self");
        await ExpectRefusedAsync(HaLinkedTo(target), HttpMethod.Put, LinkedUserRoles(target), Linked(roleKey), target, "LinkedUserRoles", roleKey);
    }

    [TestCase(RoleGrantSeed.AdminRole)]
    [TestCase(RoleGrantSeed.LeaveAdminRole)]
    [TestCase(RoleGrantSeed.AttendanceAdminRole)]
    [TestCase(RoleGrantSeed.DocumentAdminRole)]
    public async Task AC03_AC06_HaOther_SetsAdminLevelLinkedUserRole_IsRefused(string roleKey)
    {
        var target = await AddTargetAsync("EO");
        await ExpectRefusedAsync(HaOther, HttpMethod.Put, LinkedUserRoles(target), Linked(roleKey), target, "LinkedUserRoles", roleKey);
    }

    [Test]
    public async Task AC07_LeaveAdmin_SetsLeaveAdminLinkedUserRole_IsRefused()
    {
        var target = await AddTargetAsync("EO");
        await ExpectRefusedAsync(La, HttpMethod.Put, LinkedUserRoles(target), Linked(RoleGrantSeed.LeaveAdminRole), target, "LinkedUserRoles", RoleGrantSeed.LeaveAdminRole);
    }

    [Test]
    public async Task AC16_HaOther_RemovesLeaveAdminFromLinkedUserRoles_IsRefused()
    {
        var target = await AddTargetAsync("EO", loginRoles: [RoleGrantSeed.LeaveAdminRole]);
        await ExpectRefusedAsync(HaOther, HttpMethod.Put, LinkedUserRoles(target), Linked(RoleGrantSeed.OrdinaryRole), target, "LinkedUserRoles", RoleGrantSeed.LeaveAdminRole);
    }

    [Test]
    public async Task AC16_HaOtherAndLeaveAdmin_RemoveAdminFromLinkedUserRoles_AreRefused()
    {
        var target = await AddTargetAsync("EO", loginRoles: [RoleGrantSeed.AdminRole]);
        await ExpectRefusedAsync(HaOther, HttpMethod.Put, LinkedUserRoles(target), Linked(), target, "LinkedUserRoles", RoleGrantSeed.AdminRole);
        await ExpectRefusedAsync(La, HttpMethod.Put, LinkedUserRoles(target), Linked(), target, "LinkedUserRoles", RoleGrantSeed.AdminRole);
    }

    [Test]
    public async Task AC19_HaSelfAndOther_AndLeaveAdmin_SetOrdinaryLinkedUserRoles_AsToday()
    {
        var other = await AddTargetAsync("EO");
        await ExpectLinkedRolesSetAsync(HaOther, other, RoleGrantSeed.OrdinaryRole);

        var self = await AddTargetAsync("ES-self");
        await ExpectLinkedRolesSetAsync(HaLinkedTo(self), self, RoleGrantSeed.OrdinaryRole);

        var forLeaveAdmin = await AddTargetAsync("EO", loginRoles: [RoleGrantSeed.OrdinaryRole]);
        await ExpectLinkedRolesSetAsync(La, forLeaveAdmin, RoleGrantSeed.OrdinaryRole2);
    }

    [Test]
    public async Task AC22_Admin_GivesAndRemovesAdminLevelLinkedUserRoles()
    {
        var self = await AddTargetAsync("A-self");
        await ExpectLinkedRolesSetAsync(AdminLinkedTo(self), self, RoleGrantSeed.AdminRole);

        var other = await AddTargetAsync("EO");
        await ExpectLinkedRolesSetAsync(TestUsers.Admin, other, RoleGrantSeed.AdminRole, RoleGrantSeed.LeaveAdminRole);

        var holdsAdmin = await AddTargetAsync("EO", loginRoles: [RoleGrantSeed.AdminRole]);
        await ExpectLinkedRolesSetAsync(TestUsers.Admin, holdsAdmin);
    }

    [Test]
    public async Task AC26_LinkedUserRoles_WithoutEmployeesAccess_IsTodays403()
    {
        var target = await AddTargetAsync("EO");
        await ExpectPlainForbiddenAsync(HmOther, HttpMethod.Put, LinkedUserRoles(target), Linked(RoleGrantSeed.AdminRole), target);
    }

    // ---------------------------------------------------------------- R3 position transfer

    [TestCase(RoleGrantSeed.PositionAdmin, RoleGrantSeed.AdminRole)]
    [TestCase(RoleGrantSeed.PositionLeaveAdmin, RoleGrantSeed.LeaveAdminRole)]
    public async Task AC09_HmSelfAndOther_TransferIntoAdminLevelPosition_IsRefused(int positionId, string roleKey)
    {
        var self = await AddTargetAsync("ES-self");
        await ExpectRefusedAsync(HmLinkedTo(self), HttpMethod.Post, TransferPosition(self), Transfer(positionId), self, "PositionTransfer", roleKey);

        var other = await AddTargetAsync("EO");
        await ExpectRefusedAsync(HmOther, HttpMethod.Post, TransferPosition(other), Transfer(positionId), other, "PositionTransfer", roleKey);
    }

    [Test]
    public async Task AC09_LeaveAdmin_TransfersIntoLeaveAdminPosition_IsRefused()
    {
        var target = await AddTargetAsync("EO");
        await ExpectRefusedAsync(La, HttpMethod.Post, TransferPosition(target), Transfer(RoleGrantSeed.PositionLeaveAdmin), target, "PositionTransfer", RoleGrantSeed.LeaveAdminRole);
    }

    [TestCase(RoleGrantSeed.PositionOrdinary)]
    [TestCase(0)] // 0: remove the position (NewJobPositionId = null)
    public async Task AC15_HmAndLeaveAdmin_MoveAnAdminOutOfTheAdminPosition_AreRefused(int newPosition)
    {
        int? newPositionId = newPosition == 0 ? null : newPosition;
        var target = await AddTargetAsync("EO", positionId: RoleGrantSeed.PositionAdmin);
        await ExpectRefusedAsync(HmOther, HttpMethod.Post, TransferPosition(target), Transfer(newPositionId), target, "PositionTransfer", RoleGrantSeed.AdminRole);
        await ExpectRefusedAsync(La, HttpMethod.Post, TransferPosition(target), Transfer(newPositionId), target, "PositionTransfer", RoleGrantSeed.AdminRole);
        Assert.That(await LoginRoleKeysAsync(target.UserId), Is.EqualTo(new[] { RoleGrantSeed.AdminRole }));
    }

    [Test]
    public async Task AC21_HmSelfAndOther_AndLeaveAdmin_TransferBetweenOrdinaryPositions_AsToday()
    {
        var self = await AddTargetAsync("ES-self", positionId: RoleGrantSeed.PositionOrdinary);
        await ExpectTransferredAsync(HmLinkedTo(self), self, RoleGrantSeed.PositionOrdinary2);

        var other = await AddTargetAsync("EO", positionId: RoleGrantSeed.PositionOrdinary);
        await ExpectTransferredAsync(HmOther, other, RoleGrantSeed.PositionOrdinary2);

        var forLeaveAdmin = await AddTargetAsync("EO", positionId: RoleGrantSeed.PositionOrdinary);
        await ExpectTransferredAsync(La, forLeaveAdmin, RoleGrantSeed.PositionOrdinary2);
    }

    [Test]
    public async Task AC22_AC23_AdminAndAdministrator_TransferIntoAndOutOfTheAdminPosition()
    {
        var self = await AddTargetAsync("A-self");
        await ExpectTransferredAsync(AdminLinkedTo(self), self, RoleGrantSeed.PositionAdmin);

        var other = await AddTargetAsync("EO");
        await ExpectTransferredAsync(TestUsers.Admin, other, RoleGrantSeed.PositionLeaveAdmin);

        var forAdministrator = await AddTargetAsync("EO");
        await ExpectTransferredAsync(A2, forAdministrator, RoleGrantSeed.PositionAdmin);

        var inAdminPosition = await AddTargetAsync("EO", positionId: RoleGrantSeed.PositionAdmin);
        await ExpectTransferredAsync(TestUsers.Admin, inAdminPosition, RoleGrantSeed.PositionOrdinary);
    }

    [Test]
    public async Task AC26_Transfer_WithoutEmployeesManage_IsTodays403_AndAMissingEmployeeIs404()
    {
        var target = await AddTargetAsync("EO");
        await ExpectPlainForbiddenAsync(HaOther, HttpMethod.Post, TransferPosition(target), Transfer(RoleGrantSeed.PositionAdmin), target);

        await ExpectStatusAsync(HmOther, HttpMethod.Post, "/api/Employees/2899999/transfers/position", HttpStatusCode.NotFound,
            Transfer(RoleGrantSeed.PositionAdmin));
    }

    // ---------------------------------------------------------------- R4 create employee

    [TestCase(RoleGrantSeed.PositionAdmin, RoleGrantSeed.AdminRole)]
    [TestCase(RoleGrantSeed.PositionLeaveAdmin, RoleGrantSeed.LeaveAdminRole)]
    public async Task AC10_HmAndLeaveAdmin_CreateEmployeeInAdminLevelPosition_IsRefused_AndNothingIsWritten(int positionId, string roleKey)
    {
        await ExpectCreateRefusedAsync(HmOther, positionId, roleKey);
        await ExpectCreateRefusedAsync(La, positionId, roleKey);
    }

    [Test]
    public async Task AC21_HmAndLeaveAdmin_CreateEmployeeInOrdinaryPosition_AsToday()
    {
        await ExpectCreatedAsync(HmOther, RoleGrantSeed.PositionOrdinary);
        await ExpectCreatedAsync(La, RoleGrantSeed.PositionOrdinary);
    }

    [Test]
    public async Task AC22_Admin_CreatesEmployeeInAdminPosition()
    {
        await ExpectCreatedAsync(TestUsers.Admin, RoleGrantSeed.PositionAdmin);
    }

    [Test]
    public async Task AC26_CreateEmployee_WithoutEmployeesManage_IsTodays403()
    {
        var email = NewEmail();
        var auditBefore = await AuditCountAsync();

        await ExpectStatusAsync(HaOther, HttpMethod.Post, "/api/Employees", HttpStatusCode.Forbidden, NewEmployee(RoleGrantSeed.PositionAdmin, email));

        var employeesWithEmail = await EmployeeCountWithEmailAsync(email);
        var auditAfter = await AuditCountAsync();
        Assert.Multiple(() =>
        {
            Assert.That(employeesWithEmail, Is.Zero);
            Assert.That(auditAfter, Is.EqualTo(auditBefore), "A capability refusal writes no guard audit row.");
        });
    }

    [Test]
    public async Task R2_Outbox_GivesAnAdminCreatedEmployeeTheLoginAndAdmin_AndQueuesNothingForANonAdmin()
    {
        // Reviewer 4: the outbox's identity provisioning goes straight to the invitation port (no second check). It is
        // queued only by employee creation, so a non-admin's refused create queues nothing for it to act on.
        var adminEmail = NewEmail();
        var hmEmail = NewEmail();
        await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Post, "/api/Employees", HttpStatusCode.Created,
            NewEmployee(RoleGrantSeed.PositionAdmin, adminEmail));
        var outboxBefore = await Factory.QueryDatabaseAsync(db => db.IntegrationOutboxMessages.AsNoTracking().CountAsync());

        await ExpectStatusAsync(HmOther, HttpMethod.Post, "/api/Employees", HttpStatusCode.Forbidden,
            NewEmployee(RoleGrantSeed.PositionAdmin, hmEmail));
        var outboxAfterRefusal = await Factory.QueryDatabaseAsync(db => db.IntegrationOutboxMessages.AsNoTracking().CountAsync());
        var refusalsBefore = await Factory.QueryDatabaseAsync(db => db.AuditTrailEntries.AsNoTracking()
            .CountAsync(a => a.EntityName == "EmployeeRoleGrant"));

        await RunOutboxAsync();

        var externalKey = await Factory.QueryDatabaseAsync(db => db.Employees.AsNoTracking()
            .Where(e => e.Email == adminEmail)
            .Select(e => e.ExternalIdentityKey)
            .SingleAsync());
        var refusalsAfter = await Factory.QueryDatabaseAsync(db => db.AuditTrailEntries.AsNoTracking()
            .CountAsync(a => a.EntityName == "EmployeeRoleGrant"));
        string[] loginRoles = int.TryParse(externalKey, CultureInfo.InvariantCulture, out var loginId)
            ? await LoginRoleKeysAsync(loginId)
            : [];
        var hmLogins = await UserCountWithEmailAsync(hmEmail);
        Assert.Multiple(() =>
        {
            Assert.That(outboxAfterRefusal, Is.EqualTo(outboxBefore), "A refused create queues no outbox message.");
            Assert.That(externalKey, Is.Not.Null, "The outbox links the new login to the employee.");
            Assert.That(loginRoles, Is.EqualTo(new[] { RoleGrantSeed.AdminRole }), "The outbox sync gives the login the position's ADMIN.");
            Assert.That(refusalsAfter, Is.EqualTo(refusalsBefore), "The outbox path writes no Refused row.");
            Assert.That(hmLogins, Is.Zero, "No login is created for the refused employee.");
        });
    }

    // ---------------------------------------------------------------- R5 scheduled position change

    [TestCase(RoleGrantSeed.PositionAdmin, RoleGrantSeed.AdminRole)]
    [TestCase(RoleGrantSeed.PositionLeaveAdmin, RoleGrantSeed.LeaveAdminRole)]
    public async Task AC11_HmSelfAndOther_AndLeaveAdmin_ScheduleIntoAdminLevelPosition_IsRefused(int positionId, string roleKey)
    {
        var self = await AddTargetAsync("ES-self");
        await ExpectRefusedAsync(HmLinkedTo(self), HttpMethod.Post, ScheduledChanges(self), Schedule(positionId), self, "ScheduledPositionChange", roleKey);

        var other = await AddTargetAsync("EO");
        await ExpectRefusedAsync(HmOther, HttpMethod.Post, ScheduledChanges(other), Schedule(positionId), other, "ScheduledPositionChange", roleKey);
        await ExpectRefusedAsync(La, HttpMethod.Post, ScheduledChanges(other), Schedule(positionId), other, "ScheduledPositionChange", roleKey);
    }

    [Test]
    public async Task AC21_AC22_OrdinarySchedulesByHm_AndAdminSchedulesIntoTheAdminPosition_AreStored()
    {
        var self = await AddTargetAsync("ES-self");
        await ExpectScheduledAsync(HmLinkedTo(self), self, RoleGrantSeed.PositionOrdinary);

        var other = await AddTargetAsync("EO");
        await ExpectScheduledAsync(HmOther, other, RoleGrantSeed.PositionOrdinary);

        var adminSelf = await AddTargetAsync("A-self");
        await ExpectScheduledAsync(AdminLinkedTo(adminSelf), adminSelf, RoleGrantSeed.PositionAdmin);

        var adminOther = await AddTargetAsync("EO");
        await ExpectScheduledAsync(TestUsers.Admin, adminOther, RoleGrantSeed.PositionLeaveAdmin);
    }

    [Test]
    public async Task AC12_AnAdminsScheduledMoveIntoTheAdminPosition_IsAppliedWhenDue_WithoutASignedInUser()
    {
        // Round 2: the applier checks again as the scheduler, so the scheduler is a real login that holds ADMIN.
        var scheduler = await AddTargetAsync("A-scheduler", loginRoles: [RoleGrantSeed.AdminRole]);
        var target = await AddTargetAsync("EO", positionId: RoleGrantSeed.PositionOrdinary);
        var changeId = await AddDueScheduledMoveAsync(target, RoleGrantSeed.PositionAdmin, scheduler.UserId);
        var refusalsBefore = (await RefusalRowsAsync(Key(target))).Count;

        await RunScheduledChangesAsync();

        var state = await StateAsync(target);
        var (status, _) = await ScheduledChangeAsync(changeId);
        var refusalsAfter = (await RefusalRowsAsync(Key(target))).Count;
        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(EmployeeScheduledChangeStatus.Applied));
            Assert.That(state.JobPositionId, Is.EqualTo(RoleGrantSeed.PositionAdmin));
            Assert.That(state.LoginRoles, Is.EqualTo(RoleGrantSeed.AdminRole));
            Assert.That(refusalsAfter, Is.EqualTo(refusalsBefore));
        });
    }

    [Test]
    public async Task R2_AnAdminScheduledThroughTheApi_IsAppliedWhenDue()
    {
        var scheduler = await AddTargetAsync("A-scheduler", loginRoles: [RoleGrantSeed.AdminRole]);
        var admin = new TestUser($"Admin with a login holding ADMIN ({scheduler.Label})", scheduler.UserId, ["Admin"]);
        var target = await AddTargetAsync("EO", positionId: RoleGrantSeed.PositionOrdinary);
        await ExpectScheduledAsync(admin, target, RoleGrantSeed.PositionLeaveAdmin);
        await MakeScheduledChangesDueAsync(target);

        await RunScheduledChangesAsync();

        var state = await StateAsync(target);
        Assert.Multiple(() =>
        {
            Assert.That(state.JobPositionId, Is.EqualTo(RoleGrantSeed.PositionLeaveAdmin));
            Assert.That(state.LoginRoles, Is.EqualTo(RoleGrantSeed.LeaveAdminRole));
        });
    }

    [Test]
    public async Task R2_D1_SchedulingAMoveIntoTheCurrentPosition_Is400_AndNothingIsStored()
    {
        var target = await AddTargetAsync("EO", positionId: RoleGrantSeed.PositionAdmin);
        var before = await StateAsync(target);
        var auditBefore = await AuditCountAsync();

        var body = await ExpectStatusAsync(HmOther, HttpMethod.Post, ScheduledChanges(target), HttpStatusCode.BadRequest,
            Schedule(RoleGrantSeed.PositionAdmin));

        var after = await StateAsync(target);
        var auditAfter = await AuditCountAsync();
        Assert.Multiple(() =>
        {
            Assert.That(body, Does.Contain("does not change the current job position"));
            Assert.That(after, Is.EqualTo(before));
            Assert.That(auditAfter, Is.EqualTo(auditBefore));
        });
    }

    [Test]
    public async Task R2_D1_AStoredMoveIntoTheAdminPosition_ByANonAdmin_DoesNotReGrantAdminAfterADemotion()
    {
        // EO is in P-ADM. A move into P-ADM made by HM is already stored (as before round 2, when the same-position
        // schedule skipped the check). An admin then demotes EO to P-ORD. When the job runs, ADMIN must not come back.
        var hm = await AddTargetAsync("HM-scheduler", loginRoles: [RoleGrantSeed.HrManageRole]);
        var target = await AddTargetAsync("EO", positionId: RoleGrantSeed.PositionAdmin);
        var changeId = await AddDueScheduledMoveAsync(target, RoleGrantSeed.PositionAdmin, hm.UserId);
        await ExpectTransferredAsync(TestUsers.Admin, target, RoleGrantSeed.PositionOrdinary);

        await ExpectRefusedWhenAppliedAsync(target, changeId, hm.UserId, RoleGrantSeed.AdminRole);
        Assert.That((await StateAsync(target)).LoginRoles, Is.EqualTo(RoleGrantSeed.OrdinaryRole));
    }

    [Test]
    public async Task R2_D2_ANonAdminsMove_DoesNotRemoveAdminGivenSinceItWasScheduled()
    {
        // HM schedules EO P-ORD -> P-ORD2 (allowed). An admin then promotes EO to P-ADM. When the job runs, the move
        // would take ADMIN away, so it is refused and EO keeps P-ADM and ADMIN.
        var hm = await AddTargetAsync("HM-scheduler", loginRoles: [RoleGrantSeed.HrManageRole]);
        var hmUser = new TestUser($"HR manage user (HRMANAGE) with a login ({hm.Label})", hm.UserId, [RoleGrantSeed.HrManageRole]);
        var target = await AddTargetAsync("EO", positionId: RoleGrantSeed.PositionOrdinary);
        await ExpectScheduledAsync(hmUser, target, RoleGrantSeed.PositionOrdinary2);
        var changeId = await Factory.QueryDatabaseAsync(db => db.EmployeeScheduledChanges.AsNoTracking()
            .Where(c => c.EmployeeId == target.EmployeeId)
            .Select(c => c.Id)
            .SingleAsync());
        await MakeScheduledChangesDueAsync(target);
        await ExpectTransferredAsync(TestUsers.Admin, target, RoleGrantSeed.PositionAdmin);

        await ExpectRefusedWhenAppliedAsync(target, changeId, hm.UserId, RoleGrantSeed.AdminRole);
        var state = await StateAsync(target);
        Assert.Multiple(() =>
        {
            Assert.That(state.JobPositionId, Is.EqualTo(RoleGrantSeed.PositionAdmin));
            Assert.That(state.LoginRoles, Is.EqualTo(RoleGrantSeed.AdminRole));
        });
    }

    [Test]
    public async Task R2_AStoredMoveWithNoRecordedScheduler_IsReCheckedAsANonAdmin()
    {
        // Changes stored before the actor was recorded count as a non-admin's (fail closed).
        var target = await AddTargetAsync("EO", positionId: RoleGrantSeed.PositionOrdinary);
        var changeId = await AddDueScheduledMoveAsync(target, RoleGrantSeed.PositionAdmin, createdByUserId: null);

        await ExpectRefusedWhenAppliedAsync(target, changeId, expectedActorUserId: null, RoleGrantSeed.AdminRole);
    }

    [Test]
    public async Task R2_ANonAdminsOrdinaryMove_IsStillAppliedWhenDue()
    {
        var hm = await AddTargetAsync("HM-scheduler", loginRoles: [RoleGrantSeed.HrManageRole]);
        var target = await AddTargetAsync("EO", positionId: RoleGrantSeed.PositionOrdinary);
        var changeId = await AddDueScheduledMoveAsync(target, RoleGrantSeed.PositionOrdinary2, hm.UserId);

        await RunScheduledChangesAsync();

        var (status, _) = await ScheduledChangeAsync(changeId);
        var state = await StateAsync(target);
        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(EmployeeScheduledChangeStatus.Applied));
            Assert.That(state.JobPositionId, Is.EqualTo(RoleGrantSeed.PositionOrdinary2));
            Assert.That(state.LoginRoles, Is.EqualTo(RoleGrantSeed.OrdinaryRole2));
        });
    }

    // ---------------------------------------------------------------- R6 link an existing login

    [TestCase(RoleGrantSeed.PositionAdmin, RoleGrantSeed.AdminRole)]
    [TestCase(RoleGrantSeed.PositionLeaveAdmin, RoleGrantSeed.LeaveAdminRole)]
    public async Task AC17_HaAndLeaveAdmin_LinkALoginToAnEmployeeInAnAdminLevelPosition_IsRefused(int positionId, string roleKey)
    {
        var target = await AddTargetAsync("EN", positionId: positionId, linked: false);
        await ExpectRefusedAsync(HaOther, HttpMethod.Post, LinkUser(target), new LinkEmployeeUserRequestModel { UserId = target.UserId }, target, "LinkExistingLogin", roleKey);
        await ExpectRefusedAsync(La, HttpMethod.Post, LinkUser(target), new LinkEmployeeUserRequestModel { UserId = target.UserId }, target, "LinkExistingLogin", roleKey);
    }

    [Test]
    public async Task AC18_AC22_HaLinksForAnOrdinaryPosition_AndAdminForTheAdminPosition()
    {
        var ordinary = await AddTargetAsync("EN", positionId: RoleGrantSeed.PositionOrdinary, linked: false);
        await ExpectLinkedAsync(HaOther, ordinary);

        var admin = await AddTargetAsync("EN", positionId: RoleGrantSeed.PositionAdmin, linked: false);
        await ExpectLinkedAsync(TestUsers.Admin, admin);
    }

    [Test]
    public async Task AC26_LinkUser_ForAMissingEmployee_Is404()
    {
        await ExpectStatusAsync(HaOther, HttpMethod.Post, "/api/Employees/2899999/link-user", HttpStatusCode.NotFound,
            new LinkEmployeeUserRequestModel { UserId = RoleGrantSeed.UmUserForAdminScreensId });
    }

    // ---------------------------------------------------------------- R7 send an invitation

    [TestCase(RoleGrantSeed.PositionAdmin, RoleGrantSeed.AdminRole)]
    [TestCase(RoleGrantSeed.PositionLeaveAdmin, RoleGrantSeed.LeaveAdminRole)]
    public async Task AC17_HaAndLeaveAdmin_InviteAnEmployeeInAnAdminLevelPosition_IsRefused(int positionId, string roleKey)
    {
        var target = await AddTargetAsync("EN", positionId: positionId, hasLogin: false);
        await ExpectRefusedAsync(HaOther, HttpMethod.Post, Invitations(target), null, target, "SendInvitation", roleKey);
        await ExpectRefusedAsync(La, HttpMethod.Post, Invitations(target), null, target, "SendInvitation", roleKey);
        Assert.That(await UserCountWithEmailAsync(target.Email), Is.Zero, "No login may be created.");
    }

    [Test]
    public async Task AC18_AC22_HaInvitesForAnOrdinaryPosition_AndAdminForTheAdminPosition()
    {
        var ordinary = await AddTargetAsync("EN", positionId: RoleGrantSeed.PositionOrdinary, hasLogin: false);
        await ExpectInvitedAsync(HaOther, ordinary);

        var admin = await AddTargetAsync("EN", positionId: RoleGrantSeed.PositionAdmin, hasLogin: false);
        await ExpectInvitedAsync(TestUsers.Admin, admin);
    }

    // ---------------------------------------------------------------- Response and audit

    [Test]
    public async Task AC24_AC25_ARepeatedAttempt_IsRefusedAndAuditedAgain()
    {
        var target = await AddTargetAsync("EO");
        await ExpectRefusedAsync(HaOther, HttpMethod.Put, DirectOverrides(target), Direct(RoleGrantSeed.AdminRole), target, "DirectOverrides", RoleGrantSeed.AdminRole);
        await ExpectRefusedAsync(HaOther, HttpMethod.Put, DirectOverrides(target), Direct(RoleGrantSeed.AdminRole), target, "DirectOverrides", RoleGrantSeed.AdminRole);

        Assert.That(await RefusalRowsAsync(target.EmployeeId.ToString(CultureInfo.InvariantCulture)), Has.Count.EqualTo(2));
    }

    // ---------------------------------------------------------------- R8 to R13 configuration screens

    [Test]
    public async Task AC28_PositionRoles_AreAdminOnly()
    {
        var path = $"/api/JobPositions/{RoleGrantSeed.PositionConfig}/roles";
        await ExpectDeniedForNonAdminsAsync(HttpMethod.Put, path, new SetPositionRolesRequestModel { RoleKeys = [RoleGrantSeed.AdminRole] });
        Assert.That(await PositionRoleKeysAsync(RoleGrantSeed.PositionConfig), Is.Empty);

        await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Put, path, HttpStatusCode.NoContent,
            new SetPositionRolesRequestModel { RoleKeys = [RoleGrantSeed.OrdinaryRole] });
        Assert.That(await PositionRoleKeysAsync(RoleGrantSeed.PositionConfig), Is.EqualTo(new[] { RoleGrantSeed.OrdinaryRole }));
    }

    [Test]
    public async Task AC28_RoleMenusAndRoleCapabilities_AreAdminOnly()
    {
        var leaveAdminMenuId = await MenuIdAsync("leave.admin");
        var menusPath = $"/api/RoleKeyPermissions/{RoleGrantSeed.ConfigRoleKey}";
        var capabilitiesPath = $"/api/RoleKeyCapabilities/{RoleGrantSeed.ConfigRoleKey}";
        var menus = new SetRoleMenuAccessRequestModel { MenuIds = [leaveAdminMenuId] };
        var capabilities = new SetRoleCapabilityAccessRequestModel { CapabilityKeys = [EmployeeCapabilities.Access] };

        await ExpectDeniedForNonAdminsAsync(HttpMethod.Put, menusPath, menus);
        await ExpectDeniedForNonAdminsAsync(HttpMethod.Put, capabilitiesPath, capabilities);
        var menuRows = await Factory.QueryDatabaseAsync(db => db.RoleKeyPermissions.AsNoTracking().CountAsync(p => p.RoleKey == RoleGrantSeed.ConfigRoleKey));
        var capabilityRows = await Factory.QueryDatabaseAsync(db => db.RoleKeyCapabilities.AsNoTracking().CountAsync(c => c.RoleKey == RoleGrantSeed.ConfigRoleKey));
        Assert.Multiple(() =>
        {
            Assert.That(menuRows, Is.Zero);
            Assert.That(capabilityRows, Is.Zero);
        });

        await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Put, menusPath, HttpStatusCode.NoContent, menus);
        await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Put, capabilitiesPath, HttpStatusCode.NoContent, capabilities);
    }

    [Test]
    public async Task AC28_Menus_AreAdminOnly()
    {
        var update = $"/api/Menus/{RoleGrantSeed.MenuToUpdateId}";
        var delete = $"/api/Menus/{RoleGrantSeed.MenuToDeleteId}";
        var create = new CreateMenuRequestModel { Key = "leave.admin.b28", Label = "B28 New", RoutePath = "/b28-new", SortOrder = 997 };
        var change = new UpdateMenuRequestModel { Key = "b28.cfg", Label = "B28 Config Renamed", RoutePath = "/b28-cfg", SortOrder = 996 };

        await ExpectDeniedForNonAdminsAsync(HttpMethod.Post, "/api/Menus", create);
        await ExpectDeniedForNonAdminsAsync(HttpMethod.Put, update, change);
        await ExpectDeniedForNonAdminsAsync(HttpMethod.Delete, delete, null);
        var created = await Factory.QueryDatabaseAsync(db => db.Menus.AsNoTracking().AnyAsync(m => m.Key == "leave.admin.b28"));
        var stillThere = await Factory.QueryDatabaseAsync(db => db.Menus.AsNoTracking().AnyAsync(m => m.Id == RoleGrantSeed.MenuToDeleteId));
        Assert.Multiple(() =>
        {
            Assert.That(created, Is.False);
            Assert.That(stillThere, Is.True);
        });

        await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Post, "/api/Menus", HttpStatusCode.Created, create);
        await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Put, update, HttpStatusCode.OK, change);
        await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Delete, delete, HttpStatusCode.NoContent);
    }

    [Test]
    public async Task AC28_UserManagementUserAndRoleScreens_AreAdminOnly()
    {
        var userId = RoleGrantSeed.UmUserForAdminScreensId;
        var userRoles = $"/api/Users/{userId}/roles";
        var user = $"/api/Users/{userId}";
        var password = $"/api/Users/{userId}/password";
        var role = $"/api/Roles/{RoleGrantSeed.UmRoleToUpdateId}";
        var roleToDelete = $"/api/Roles/{RoleGrantSeed.UmRoleToDeleteId}";
        var giveAdmin = new AssignUserRolesRequestModel { RoleIds = [RoleGrantSeed.UmRoleIds[RoleGrantSeed.AdminRole]] };

        await ExpectDeniedForNonAdminsAsync(HttpMethod.Put, userRoles, giveAdmin);
        await ExpectDeniedForNonAdminsAsync(HttpMethod.Post, "/api/Users", new CreateUserRequestModel { Email = "b28-um-denied@example.com", Password = Password });
        await ExpectDeniedForNonAdminsAsync(HttpMethod.Put, user, new UpdateUserRequestModel { Email = "b28-um-user@example.com", IsActive = true });
        await ExpectDeniedForNonAdminsAsync(HttpMethod.Post, password, new AdminSetPasswordRequestModel { NewPassword = Password });
        await ExpectDeniedForNonAdminsAsync(HttpMethod.Post, "/api/Roles", new CreateRoleRequestModel { Name = "B28DENIED" });
        await ExpectDeniedForNonAdminsAsync(HttpMethod.Put, role, new UpdateRoleRequestModel { Name = "B28DENIED" });
        await ExpectDeniedForNonAdminsAsync(HttpMethod.Delete, roleToDelete, null);

        var umUserRoles = await LoginRoleKeysAsync(userId);
        var deniedUsers = await UserCountWithEmailAsync("b28-um-denied@example.com");
        var deniedRoleExists = await Factory.QueryUserManagementDatabaseAsync(db => db.Roles.AsNoTracking().AnyAsync(r => r.NormalizedName == "B28DENIED"));
        var roleToDeleteExists = await Factory.QueryUserManagementDatabaseAsync(db => db.Roles.AsNoTracking().AnyAsync(r => r.Id == RoleGrantSeed.UmRoleToDeleteId));
        Assert.Multiple(() =>
        {
            Assert.That(umUserRoles, Is.Empty);
            Assert.That(deniedUsers, Is.Zero);
            Assert.That(deniedRoleExists, Is.False);
            Assert.That(roleToDeleteExists, Is.True);
        });

        var admin = TestUsers.Admin;
        await ExpectStatusAsync(admin, HttpMethod.Put, userRoles, HttpStatusCode.NoContent,
            new AssignUserRolesRequestModel { RoleIds = [RoleGrantSeed.UmRoleIds[RoleGrantSeed.OrdinaryRole]] });
        await ExpectStatusAsync(admin, HttpMethod.Post, "/api/Users", HttpStatusCode.Created,
            new CreateUserRequestModel { Email = "b28-um-new@example.com", UserName = "B28 New", Password = Password });
        await ExpectStatusAsync(admin, HttpMethod.Put, user, HttpStatusCode.OK,
            new UpdateUserRequestModel { Email = "b28-um-user@example.com", UserName = "B28 UM User Renamed", IsActive = true });
        await ExpectStatusAsync(admin, HttpMethod.Post, password, HttpStatusCode.NoContent,
            new AdminSetPasswordRequestModel { NewPassword = Password, RequirePasswordChange = true });
        await ExpectStatusAsync(admin, HttpMethod.Post, "/api/Roles", HttpStatusCode.Created, new CreateRoleRequestModel { Name = "B28NEW" });
        await ExpectStatusAsync(admin, HttpMethod.Put, role, HttpStatusCode.OK, new UpdateRoleRequestModel { Name = "B28RENAMED" });
        await ExpectStatusAsync(admin, HttpMethod.Delete, roleToDelete, HttpStatusCode.NoContent);
    }

    /// <summary>
    /// B30 AC-25 (B28 R12 for A2, left for B30): a user whose role is <c>Administrator</c> uses the User Management user
    /// and role screens exactly as an Admin does. The test creates its own login and role, so it does not touch the
    /// rows the admin-only test above checks.
    /// </summary>
    [Test]
    public async Task B30_AC25_UserManagementUserAndRoleScreens_WorkForAdministrator()
    {
        const string email = "b30-um-a2@example.com";
        var created = await ExpectStatusAsync(A2, HttpMethod.Post, "/api/Users", HttpStatusCode.Created,
            new CreateUserRequestModel { Email = email, UserName = "B30 UM A2", Password = Password });
        var userId = ParseJson(created, A2, HttpMethod.Post, "/api/Users").GetProperty("id").GetInt32();

        await ExpectStatusAsync(A2, HttpMethod.Get, "/api/Users", HttpStatusCode.OK);
        await ExpectStatusAsync(A2, HttpMethod.Get, $"/api/Users/{userId}", HttpStatusCode.OK);
        await ExpectStatusAsync(A2, HttpMethod.Put, $"/api/Users/{userId}", HttpStatusCode.OK,
            new UpdateUserRequestModel { Email = email, UserName = "B30 UM A2 Renamed", IsActive = true });
        await ExpectStatusAsync(A2, HttpMethod.Post, $"/api/Users/{userId}/password", HttpStatusCode.NoContent,
            new AdminSetPasswordRequestModel { NewPassword = Password, RequirePasswordChange = true });
        await ExpectStatusAsync(A2, HttpMethod.Get, $"/api/Users/{userId}/roles", HttpStatusCode.OK);
        await ExpectStatusAsync(A2, HttpMethod.Put, $"/api/Users/{userId}/roles", HttpStatusCode.NoContent,
            new AssignUserRolesRequestModel { RoleIds = [RoleGrantSeed.UmRoleIds[RoleGrantSeed.OrdinaryRole]] });
        await ExpectStatusAsync(A2, HttpMethod.Get, "/api/Roles/metadata/v1", HttpStatusCode.OK);

        var role = await ExpectStatusAsync(A2, HttpMethod.Post, "/api/Roles", HttpStatusCode.Created, new CreateRoleRequestModel { Name = "B30A2NEW" });
        var roleId = ParseJson(role, A2, HttpMethod.Post, "/api/Roles").GetProperty("id").GetInt32();
        await ExpectStatusAsync(A2, HttpMethod.Put, $"/api/Roles/{roleId}", HttpStatusCode.OK, new UpdateRoleRequestModel { Name = "B30A2RENAMED" });
        await ExpectStatusAsync(A2, HttpMethod.Delete, $"/api/Roles/{roleId}", HttpStatusCode.NoContent);

        Assert.That(await LoginRoleKeysAsync(userId), Is.EqualTo(new[] { RoleGrantSeed.OrdinaryRole }));
    }

    [Test]
    public async Task AC28_InternalUserManagementRoles_RefuseAUserToken()
    {
        var path = $"/api/internal/v1/users/{RoleGrantSeed.UmUserForAdminScreensId}/roles";
        var body = new { roleKeys = new[] { RoleGrantSeed.AdminRole } };

        foreach (var user in new[] { HaOther, La, TestUsers.Admin })
        {
            var (status, responseBody) = await SendCaseAsync(user, HttpMethod.Put, path, body);
            Assert.That(status, Is.AnyOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden),
                $"{user.Description} -> PUT {path}: a user token must not reach the service-token route. Body starts: {responseBody}");
        }

        Assert.That(await LoginRoleKeysAsync(RoleGrantSeed.UmUserForAdminScreensId), Does.Not.Contain(RoleGrantSeed.AdminRole));
    }

    // ---------------------------------------------------------------- R14 accept invitation

    [Test]
    public async Task AC29_AcceptingAnInvitation_LeavesTheLoginsRolesUnchanged()
    {
        const string email = "b28-accept@example.com";
        var rawToken = $"b28-invite-{Guid.NewGuid():N}";
        var now = DateTime.UtcNow;
        var invitee = new User
        {
            Email = email,
            NormalizedEmail = EmailNormalizer.Normalize(email),
            UserName = "B28 Invitee",
            IsActive = false,
            CreatedAtUtc = now,
        };
        await Factory.ChangeUserManagementDatabaseAsync((db, _) =>
        {
            db.Users.Add(invitee);
            db.UserRoles.Add(new UserRole { User = invitee, RoleId = RoleGrantSeed.UmRoleIds[RoleGrantSeed.LeaveAdminRole] });
            db.AccountInvitations.Add(new AccountInvitation
            {
                User = invitee,
                ExternalCorrelationId = "employee:b28-accept",
                RecipientEmail = email,
                RecipientDisplayName = "B28 Invitee",
                TokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken))),
                ExpiresAtUtc = now.AddDays(7),
                CreatedAtUtc = now,
            });
            return Task.CompletedTask;
        });
        var userId = invitee.Id;

        await ExpectStatusAsync(TestUsers.Anonymous, HttpMethod.Post, "/api/invitations/accept", HttpStatusCode.NoContent,
            new AcceptInvitationRequestModel { Token = rawToken, NewPassword = Password });

        Assert.That(await LoginRoleKeysAsync(userId), Is.EqualTo(new[] { RoleGrantSeed.LeaveAdminRole }));
    }

    // ---------------------------------------------------------------- Helpers: refusals

    /// <summary>
    /// The B28 refusal: 403 with the message naming <paramref name="expectedRoleKeys"/>, nothing about the target
    /// changed (no sync either), and exactly one new audit row in the whole database, the "Refused" row for this route.
    /// </summary>
    private async Task ExpectRefusedAsync(
        TestUser user,
        HttpMethod method,
        string path,
        object? request,
        Target target,
        string route,
        params string[] expectedRoleKeys)
    {
        var key = target.EmployeeId.ToString(CultureInfo.InvariantCulture);
        var before = await StateAsync(target);
        var auditBefore = await AuditCountAsync();
        var refusalsBefore = (await RefusalRowsAsync(key)).Count;

        var body = await ExpectStatusAsync(user, method, path, HttpStatusCode.Forbidden, request);

        AssertRefusalMessage(body, user, method, path);
        var after = await StateAsync(target);
        var refusals = await RefusalRowsAsync(key);
        var auditAfter = await AuditCountAsync();
        Assert.Multiple(() =>
        {
            Assert.That(after, Is.EqualTo(before), $"{user.Description} -> {method} {path}: the target must not change.");
            Assert.That(auditAfter, Is.EqualTo(auditBefore + 1), $"{user.Description} -> {method} {path}: exactly one audit row.");
            Assert.That(refusals, Has.Count.EqualTo(refusalsBefore + 1), $"{user.Description} -> {method} {path}: one Refused row for the target.");
        });
        AssertRefusalRow(refusals[^1], user, route, expectedRoleKeys);
    }

    private async Task ExpectCreateRefusedAsync(TestUser user, int positionId, string roleKey)
    {
        var email = NewEmail();
        var auditBefore = await AuditCountAsync();
        var refusalsBefore = (await RefusalRowsAsync("new")).Count;
        var employeesBefore = await Factory.QueryDatabaseAsync(db => db.Employees.AsNoTracking().CountAsync());
        var historyBefore = await Factory.QueryDatabaseAsync(db => db.EmployeePositionHistories.AsNoTracking().CountAsync());
        var outboxBefore = await Factory.QueryDatabaseAsync(db => db.IntegrationOutboxMessages.AsNoTracking().CountAsync());

        var body = await ExpectStatusAsync(user, HttpMethod.Post, "/api/Employees", HttpStatusCode.Forbidden, NewEmployee(positionId, email));

        AssertRefusalMessage(body, user, HttpMethod.Post, "/api/Employees");
        var refusals = await RefusalRowsAsync("new");
        var withEmail = await EmployeeCountWithEmailAsync(email);
        var employeesAfter = await Factory.QueryDatabaseAsync(db => db.Employees.AsNoTracking().CountAsync());
        var historyAfter = await Factory.QueryDatabaseAsync(db => db.EmployeePositionHistories.AsNoTracking().CountAsync());
        var outboxAfter = await Factory.QueryDatabaseAsync(db => db.IntegrationOutboxMessages.AsNoTracking().CountAsync());
        var auditAfter = await AuditCountAsync();
        Assert.Multiple(() =>
        {
            Assert.That(withEmail, Is.Zero);
            Assert.That(employeesAfter, Is.EqualTo(employeesBefore));
            Assert.That(historyAfter, Is.EqualTo(historyBefore));
            Assert.That(outboxAfter, Is.EqualTo(outboxBefore));
            Assert.That(auditAfter, Is.EqualTo(auditBefore + 1));
            Assert.That(refusals, Has.Count.EqualTo(refusalsBefore + 1));
        });
        AssertRefusalRow(refusals[^1], user, "CreateEmployee", roleKey);
    }

    /// <summary>A refusal by the route's own capability check: today's bare 403, nothing changed, no guard audit row.</summary>
    private async Task ExpectPlainForbiddenAsync(TestUser user, HttpMethod method, string path, object? request, Target target)
    {
        var before = await StateAsync(target);
        var auditBefore = await AuditCountAsync();

        var body = await ExpectStatusAsync(user, method, path, HttpStatusCode.Forbidden, request);

        var after = await StateAsync(target);
        var auditAfter = await AuditCountAsync();
        Assert.Multiple(() =>
        {
            Assert.That(body, Is.Empty, $"{user.Description} -> {method} {path}: the capability refusal stays a bare 403.");
            Assert.That(after, Is.EqualTo(before));
            Assert.That(auditAfter, Is.EqualTo(auditBefore), "A capability refusal writes no guard audit row.");
        });
    }

    private async Task ExpectDeniedForNonAdminsAsync(HttpMethod method, string path, object? request)
    {
        foreach (var user in new[] { HaOther, HmOther, La })
            await ExpectStatusAsync(user, method, path, HttpStatusCode.Forbidden, request);
    }

    /// <summary>Round 2: the message is generic and never names roles (they can say what the target holds).</summary>
    private static void AssertRefusalMessage(string body, TestUser user, HttpMethod method, string path)
    {
        var message = ParseJson(body, user, method, path).GetProperty("message").GetString() ?? string.Empty;
        Assert.That(message, Is.EqualTo(RefusalMessage), BodyMessage(user, method, path, "message", "to be the B28 refusal", body));
    }

    /// <summary>The audit row keeps the detail: route, actor and the admin-level role keys.</summary>
    private static void AssertRefusalRow(AuditTrailEntry row, TestUser user, string route, params string[] expectedRoleKeys)
        => Assert.Multiple(() =>
        {
            Assert.That(row.Action, Is.EqualTo("Refused"));
            Assert.That(row.ActorUserId, Is.EqualTo(user.UserId));
            Assert.That(row.OldValuesJson, Is.Null);
            Assert.That(row.NewValuesJson, Does.Contain($"\"route\":\"{route}\""));
            foreach (var roleKey in expectedRoleKeys)
                Assert.That(row.NewValuesJson, Does.Contain($"\"{roleKey}\""), $"The audit row names {roleKey}.");
        });

    // ---------------------------------------------------------------- Helpers: allowed changes

    private async Task ExpectDirectRolesSetAsync(TestUser user, Target target, params string[] roleKeys)
    {
        var refusalsBefore = (await RefusalRowsAsync(target.EmployeeId.ToString(CultureInfo.InvariantCulture))).Count;

        await ExpectStatusAsync(user, HttpMethod.Put, DirectOverrides(target), HttpStatusCode.NoContent, Direct(roleKeys));

        var state = await StateAsync(target);
        var expected = string.Join(",", roleKeys.OrderBy(k => k, StringComparer.Ordinal));
        var refusalsAfter = (await RefusalRowsAsync(target.EmployeeId.ToString(CultureInfo.InvariantCulture))).Count;
        Assert.Multiple(() =>
        {
            Assert.That(state.Assignments, Is.EqualTo(string.Join(",", roleKeys.OrderBy(k => k, StringComparer.Ordinal).Select(k => $"DirectOverride:{k}"))));
            Assert.That(state.LoginRoles, Is.EqualTo(expected), $"{user.Description}: the sync gives the login the new roles.");
            Assert.That(state.Syncs, Is.EqualTo(1));
            Assert.That(refusalsAfter, Is.EqualTo(refusalsBefore), "An allowed change writes no Refused row.");
        });
    }

    private async Task ExpectLinkedRolesSetAsync(TestUser user, Target target, params string[] roleKeys)
    {
        await ExpectStatusAsync(user, HttpMethod.Put, LinkedUserRoles(target), HttpStatusCode.NoContent, Linked(roleKeys));

        Assert.That(
            await LoginRoleKeysAsync(target.UserId),
            Is.EqualTo(roleKeys.OrderBy(k => k, StringComparer.Ordinal).ToArray()),
            $"{user.Description} -> PUT {LinkedUserRoles(target)}: the login holds the new roles.");
    }

    private async Task ExpectTransferredAsync(TestUser user, Target target, int newPositionId)
    {
        await ExpectStatusAsync(user, HttpMethod.Post, TransferPosition(target), HttpStatusCode.OK, Transfer(newPositionId));

        var state = await StateAsync(target);
        Assert.Multiple(() =>
        {
            Assert.That(state.JobPositionId, Is.EqualTo(newPositionId));
            Assert.That(state.PositionHistory, Is.EqualTo(1));
            Assert.That(state.LoginRoles, Is.EqualTo(string.Join(",", RoleGrantSeed.PositionRoleKeys[newPositionId])));
            Assert.That(state.Syncs, Is.EqualTo(1));
        });
    }

    private async Task ExpectCreatedAsync(TestUser user, int positionId)
    {
        var email = NewEmail();

        await ExpectStatusAsync(user, HttpMethod.Post, "/api/Employees", HttpStatusCode.Created, NewEmployee(positionId, email));

        Assert.That(await EmployeeCountWithEmailAsync(email), Is.EqualTo(1));
    }

    private async Task ExpectScheduledAsync(TestUser user, Target target, int positionId)
    {
        await ExpectStatusAsync(user, HttpMethod.Post, ScheduledChanges(target), HttpStatusCode.OK, Schedule(positionId));

        Assert.That((await StateAsync(target)).ScheduledChanges, Is.EqualTo(1));
    }

    private async Task ExpectLinkedAsync(TestUser user, Target target)
    {
        await ExpectStatusAsync(user, HttpMethod.Post, LinkUser(target), HttpStatusCode.OK,
            new LinkEmployeeUserRequestModel { UserId = target.UserId });

        Assert.That((await StateAsync(target)).ExternalIdentityKey, Is.EqualTo(target.UserId.ToString(CultureInfo.InvariantCulture)));
    }

    private async Task ExpectInvitedAsync(TestUser user, Target target)
    {
        await ExpectStatusAsync(user, HttpMethod.Post, Invitations(target), HttpStatusCode.OK);

        var state = await StateAsync(target);
        Assert.Multiple(() =>
        {
            Assert.That(state.Invitations, Is.EqualTo(1));
            Assert.That(state.ExternalIdentityKey, Is.Not.Null, "The invited login is linked to the employee.");
        });
    }

    // ---------------------------------------------------------------- Helpers: scheduled changes

    /// <summary>
    /// Runs the job: the change is refused as its scheduler, so it is cancelled with a reason, nothing about the target
    /// changes (no sync either) and exactly one Refused audit row is written, with the scheduler as the actor.
    /// </summary>
    private async Task ExpectRefusedWhenAppliedAsync(Target target, int changeId, int? expectedActorUserId, params string[] expectedRoleKeys)
    {
        // The job's own status updates of the scheduled change are audited as usual, so they are left out of the count.
        var before = await StateAsync(target);
        var auditBefore = await AuditCountExceptScheduledChangesAsync();
        var refusalsBefore = (await RefusalRowsAsync(Key(target))).Count;

        await RunScheduledChangesAsync();

        var after = await StateAsync(target);
        var auditAfter = await AuditCountExceptScheduledChangesAsync();
        var refusals = await RefusalRowsAsync(Key(target));
        var (status, reason) = await ScheduledChangeAsync(changeId);
        Assert.Multiple(() =>
        {
            Assert.That(status, Is.EqualTo(EmployeeScheduledChangeStatus.Cancelled));
            Assert.That(reason, Does.StartWith("Refused when applied: " + RefusalMessage));
            Assert.That(after, Is.EqualTo(before), "The person's position and roles must stay as they were.");
            Assert.That(auditAfter, Is.EqualTo(auditBefore + 1), "Exactly one audit row.");
            Assert.That(refusals, Has.Count.EqualTo(refusalsBefore + 1));
        });
        var row = refusals[^1];
        Assert.Multiple(() =>
        {
            Assert.That(row.Action, Is.EqualTo("Refused"));
            Assert.That(row.ActorUserId, Is.EqualTo(expectedActorUserId));
            Assert.That(row.NewValuesJson, Does.Contain("\"route\":\"ScheduledPositionChangeApplied\""));
            foreach (var roleKey in expectedRoleKeys)
                Assert.That(row.NewValuesJson, Does.Contain($"\"{roleKey}\""));
        });
    }

    private async Task<int> AddDueScheduledMoveAsync(Target target, int positionId, int? createdByUserId)
    {
        var change = new EmployeeScheduledChange
        {
            EmployeeId = target.EmployeeId,
            ChangeType = EmployeeScheduledChangeType.TransferPosition,
            TargetReferenceId = positionId,
            EffectiveAtUtc = DateTime.UtcNow.AddMinutes(-5),
            Reason = "B28 scheduled move",
            Status = EmployeeScheduledChangeStatus.Pending,
            CreatedByUserId = createdByUserId,
            CreatedAtUtc = DateTime.UtcNow.AddDays(-1),
        };
        await Factory.ChangeDatabaseAsync(db =>
        {
            db.EmployeeScheduledChanges.Add(change);
            return Task.CompletedTask;
        });
        return change.Id;
    }

    /// <summary>Moves the target's pending changes into the past, so the job picks them up now.</summary>
    private Task MakeScheduledChangesDueAsync(Target target)
        => Factory.ChangeDatabaseAsync(async db =>
        {
            var changes = await db.EmployeeScheduledChanges
                .Where(c => c.EmployeeId == target.EmployeeId && c.Status == EmployeeScheduledChangeStatus.Pending)
                .ToListAsync();
            foreach (var change in changes)
                change.EffectiveAtUtc = DateTime.UtcNow.AddMinutes(-5);
        });

    /// <summary>Runs the integration outbox, as the background dispatcher does (no signed-in user), until it is empty.</summary>
    private async Task RunOutboxAsync()
    {
        for (var pass = 0; pass < 10; pass++)
        {
            using var scope = Factory.Services.CreateScope();
            var processor = scope.ServiceProvider.GetRequiredService<EMS.Application.Services.Integrations.IIntegrationOutboxProcessor>();
            if (await processor.ProcessPendingAsync() == 0)
                return;
        }
    }

    /// <summary>Runs the scheduled-change job once, as the background worker does (no signed-in user).</summary>
    private async Task RunScheduledChangesAsync()
    {
        using var scope = Factory.Services.CreateScope();
        var applier = scope.ServiceProvider.GetRequiredService<IEmployeeScheduledChangeApplier>();
        await applier.ApplyDueChangesAsync();
    }

    private Task<(EmployeeScheduledChangeStatus Status, string? Reason)> ScheduledChangeAsync(int changeId)
        => Factory.QueryDatabaseAsync(async db =>
        {
            var change = await db.EmployeeScheduledChanges.AsNoTracking().SingleAsync(c => c.Id == changeId);
            return (change.Status, change.FailureReason);
        });

    private static string Key(Target target) => target.EmployeeId.ToString(CultureInfo.InvariantCulture);

    // ---------------------------------------------------------------- Helpers: data

    /// <summary>
    /// Adds a target employee in O1. With <paramref name="hasLogin"/> it also gets a User Management login with the same
    /// email (active): linked to the employee (and holding <paramref name="loginRoles"/>, by default its direct plus
    /// position roles, as after a sync) or, with <paramref name="linked"/> false, an unlinked login with no roles (R6).
    /// </summary>
    private async Task<Target> AddTargetAsync(
        string label,
        int? positionId = null,
        string[]? directRoles = null,
        string[]? loginRoles = null,
        bool hasLogin = true,
        bool linked = true)
    {
        // Ids are left to the database: EF Core InMemory hands out the next id after the highest one it has seen, so
        // fixed ids would clash with the employees and logins the API creates during the tests (R4, R7, R12).
        var email = NewEmail();
        var direct = directRoles ?? [];
        var inherited = positionId is int p ? RoleGrantSeed.PositionRoleKeys[p] : [];

        var userId = 0;
        if (hasLogin)
        {
            var roles = loginRoles ?? (linked ? direct.Concat(inherited).Distinct().ToArray() : []);
            var user = new User
            {
                Email = email,
                NormalizedEmail = EmailNormalizer.Normalize(email),
                UserName = label,
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow,
            };
            await Factory.ChangeUserManagementDatabaseAsync((db, _) =>
            {
                db.Users.Add(user);
                foreach (var roleKey in roles)
                    db.UserRoles.Add(new UserRole { User = user, RoleId = RoleGrantSeed.UmRoleIds[roleKey] });
                return Task.CompletedTask;
            });
            userId = user.Id;
        }

        var externalKey = hasLogin && linked ? userId.ToString(CultureInfo.InvariantCulture) : null;
        var employee = RoleGrantSeed.NewEmployee(0, label, positionId, externalKey, email);
        await Factory.ChangeDatabaseAsync(db =>
        {
            db.Employees.Add(employee);
            var now = DateTime.UtcNow;
            foreach (var roleKey in direct)
            {
                db.EmployeeRoleAssignments.Add(new EmployeeRoleAssignment
                {
                    Employee = employee, RoleKey = roleKey, Source = EmployeeRoleSource.DirectOverride, CreatedAtUtc = now, UpdatedAtUtc = now,
                });
            }

            foreach (var roleKey in inherited)
            {
                db.EmployeeRoleAssignments.Add(new EmployeeRoleAssignment
                {
                    Employee = employee, RoleKey = roleKey, Source = EmployeeRoleSource.PositionInherited, JobPositionId = positionId,
                    CreatedAtUtc = now, UpdatedAtUtc = now,
                });
            }

            return Task.CompletedTask;
        });

        return new Target($"{label} ({employee.Id})", employee.Id, userId, email);
    }

    private async Task<TargetState> StateAsync(Target target)
    {
        var employee = await Factory.QueryDatabaseAsync(db => db.Employees.AsNoTracking()
            .Where(e => e.Id == target.EmployeeId)
            .Select(e => new { e.JobPositionId, e.ExternalIdentityKey })
            .SingleAsync());
        var assignments = await Factory.QueryDatabaseAsync(db => db.EmployeeRoleAssignments.AsNoTracking()
            .Where(a => a.EmployeeId == target.EmployeeId)
            .Select(a => new { a.Source, a.RoleKey })
            .ToListAsync());
        var history = await Factory.QueryDatabaseAsync(db => db.EmployeePositionHistories.AsNoTracking()
            .CountAsync(h => h.EmployeeId == target.EmployeeId));
        var scheduled = await Factory.QueryDatabaseAsync(db => db.EmployeeScheduledChanges.AsNoTracking()
            .CountAsync(c => c.EmployeeId == target.EmployeeId));
        var correlationId = $"employee:{target.EmployeeId.ToString(CultureInfo.InvariantCulture)}";
        var invitations = await Factory.QueryUserManagementDatabaseAsync(db => db.AccountInvitations.AsNoTracking()
            .CountAsync(i => i.ExternalCorrelationId == correlationId));
        var syncs = Factory.RoleSyncs.Calls.Count(c => c.Method == RoleSyncRecorder.SyncEmployeeMethod && c.Id == target.EmployeeId);

        return new TargetState(
            employee.JobPositionId,
            employee.ExternalIdentityKey,
            string.Join(",", assignments.Select(a => $"{a.Source}:{a.RoleKey}").OrderBy(x => x, StringComparer.Ordinal)),
            string.Join(",", await LoginRoleKeysAsync(target.UserId)),
            history,
            scheduled,
            invitations,
            syncs);
    }

    private async Task<string[]> LoginRoleKeysAsync(int userId)
    {
        var roleIds = await Factory.QueryUserManagementDatabaseAsync(db => db.UserRoles.AsNoTracking()
            .Where(ur => ur.UserId == userId)
            .Select(ur => ur.RoleId)
            .ToListAsync());
        var names = await Factory.QueryUserManagementDatabaseAsync(db => db.Roles.AsNoTracking()
            .Where(r => roleIds.Contains(r.Id))
            .Select(r => r.NormalizedName)
            .ToListAsync());
        return names.OrderBy(n => n, StringComparer.Ordinal).ToArray();
    }

    private Task<int> AuditCountAsync()
        => Factory.QueryDatabaseAsync(db => db.AuditTrailEntries.AsNoTracking().CountAsync());

    private Task<int> AuditCountExceptScheduledChangesAsync()
        => Factory.QueryDatabaseAsync(db => db.AuditTrailEntries.AsNoTracking()
            .CountAsync(a => a.EntityName != nameof(EmployeeScheduledChange)));

    private Task<List<AuditTrailEntry>> RefusalRowsAsync(string entityKey)
        => Factory.QueryDatabaseAsync(db => db.AuditTrailEntries.AsNoTracking()
            .Where(a => a.EntityName == "EmployeeRoleGrant" && a.EntityKey == entityKey)
            .OrderBy(a => a.Id)
            .ToListAsync());

    private Task<int> EmployeeCountWithEmailAsync(string email)
        => Factory.QueryDatabaseAsync(db => db.Employees.AsNoTracking().CountAsync(e => e.Email == email));

    private Task<int> UserCountWithEmailAsync(string email)
    {
        var normalized = EmailNormalizer.Normalize(email);
        return Factory.QueryUserManagementDatabaseAsync(db => db.Users.AsNoTracking().CountAsync(u => u.NormalizedEmail == normalized));
    }

    private Task<int> MenuIdAsync(string key)
        => Factory.QueryDatabaseAsync(db => db.Menus.AsNoTracking().Where(m => m.Key == key).Select(m => m.Id).SingleAsync());

    private Task<List<string>> PositionRoleKeysAsync(int positionId)
        => Factory.QueryDatabaseAsync(db => db.PositionRoles.AsNoTracking()
            .Where(r => r.JobPositionId == positionId)
            .Select(r => r.RoleKey)
            .ToListAsync());

    private static string NewEmail() => $"b28-new-{Guid.NewGuid():N}@example.com";

    // ---------------------------------------------------------------- Helpers: users, paths and bodies

    private static TestUser HaLinkedTo(Target target)
        => new($"HR access user (HRACCESS), linked to {target.Label}", target.UserId, [RoleGrantSeed.HrAccessRole]);

    private static TestUser HmLinkedTo(Target target)
        => new($"HR manage user (HRMANAGE), linked to {target.Label}", target.UserId, [RoleGrantSeed.HrManageRole]);

    private static TestUser AdminLinkedTo(Target target)
        => new($"Admin, linked to {target.Label}", target.UserId, ["Admin"]);

    private static string DirectOverrides(Target target) => $"/api/Employees/{target.EmployeeId}/roles/direct-overrides";

    private static string LinkedUserRoles(Target target) => $"/api/Employees/{target.EmployeeId}/linked-user/roles";

    private static string TransferPosition(Target target) => $"/api/Employees/{target.EmployeeId}/transfers/position";

    private static string ScheduledChanges(Target target) => $"/api/Employees/{target.EmployeeId}/scheduled-changes";

    private static string LinkUser(Target target) => $"/api/Employees/{target.EmployeeId}/link-user";

    private static string Invitations(Target target) => $"/api/Employees/{target.EmployeeId}/invitations";

    private static SetEmployeeDirectRolesRequestModel Direct(params string[] roleKeys) => new() { RoleKeys = roleKeys };

    private static AssignEmployeeUserRolesRequestModel Linked(params string[] roleKeys) => new() { RoleKeys = roleKeys };

    // Two days back: the transfer route refuses a date it counts as future in the business time zone, and "now" can
    // already count as tomorrow there (see the developer notes).
    private static TransferEmployeePositionRequestModel Transfer(int? newPositionId)
        => new() { NewJobPositionId = newPositionId, EffectiveFromUtc = DateTime.UtcNow.AddDays(-2), Reason = "B28" };

    private static CreateEmployeeScheduledChangeRequestModel Schedule(int positionId)
        => new()
        {
            ChangeType = EmployeeScheduledChangeType.TransferPosition,
            TargetReferenceId = positionId,
            EffectiveAtUtc = DateTime.UtcNow.AddDays(30),
            Reason = "B28",
        };

    private static CreateEmployeeRequestModel NewEmployee(int positionId, string email)
        => new()
        {
            OrganizationId = TestSeed.O1.Id,
            JobPositionId = positionId,
            FirstName = "B28",
            LastName = "New",
            Email = email,
            DateOfBirth = new DateTime(1990, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            DateJoined = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            EmploymentStatus = EmploymentStatus.Active,
        };
}
