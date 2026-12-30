using System.Net;
using EMS.API.IntegrationTests.Harness;
using EMS.Application.DTOs.Employee;
using EMS.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace EMS.API.IntegrationTests.Access;

/// <summary>
/// B28 AC-5: the role grant guard does not depend on User Management role metadata. This fixture's User Management
/// database has no roles at all, so the direct-overrides route skips its role-name check, and the guard still refuses
/// ADMIN for a non-admin (and still lets an ordinary role through).
/// </summary>
[TestFixture]
public sealed class RoleGrantWithoutRoleMetadataTests : AccessTestFixture
{
    private const int TargetEmployeeId = 2850;
    private const int OrdinaryTargetEmployeeId = 2851;

    private static readonly TestUser Ha = TestUsers.Unlinked(RoleGrantSeed.HrAccessRole);

    [OneTimeSetUp]
    public async Task AddRowsAsync()
    {
        await Factory.ChangeDatabaseAsync(async db =>
        {
            await RoleGrantSeed.AddMinimalRowsAsync(db);
            db.Employees.Add(RoleGrantSeed.NewEmployee(TargetEmployeeId, "no-metadata", positionId: null, externalIdentityKey: null));
            db.Employees.Add(RoleGrantSeed.NewEmployee(OrdinaryTargetEmployeeId, "no-metadata-ordinary", positionId: null, externalIdentityKey: null));
        });
    }

    [Test]
    public async Task AC05_HaAddsAdmin_WithNoRoleMetadata_IsRefused_AndNoRowIsAdded()
    {
        var path = $"/api/Employees/{TargetEmployeeId}/roles/direct-overrides";
        var hasRoles = await Factory.QueryUserManagementDatabaseAsync(db => db.Roles.AsNoTracking().AnyAsync());
        Assert.That(hasRoles, Is.False, "This fixture needs a User Management database with no roles.");

        var body = await ExpectStatusAsync(Ha, HttpMethod.Put, path, HttpStatusCode.Forbidden,
            new SetEmployeeDirectRolesRequestModel { RoleKeys = [RoleGrantSeed.AdminRole] });

        var message = ParseJson(body, Ha, HttpMethod.Put, path).GetProperty("message").GetString();
        var rows = await Factory.QueryDatabaseAsync(db => db.EmployeeRoleAssignments.AsNoTracking()
            .CountAsync(a => a.EmployeeId == TargetEmployeeId));
        var refusals = await Factory.QueryDatabaseAsync(db => db.AuditTrailEntries.AsNoTracking()
            .CountAsync(a => a.EntityName == "EmployeeRoleGrant" && a.EntityKey == "2850" && a.Action == "Refused"));
        Assert.Multiple(() =>
        {
            Assert.That(message, Is.EqualTo("Only an administrator can give or remove an admin-level role (ADMIN)."));
            Assert.That(rows, Is.Zero);
            Assert.That(refusals, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task AC05_HaAddsAnOrdinaryRole_WithNoRoleMetadata_WorksAsToday()
    {
        var path = $"/api/Employees/{OrdinaryTargetEmployeeId}/roles/direct-overrides";

        await ExpectStatusAsync(Ha, HttpMethod.Put, path, HttpStatusCode.NoContent,
            new SetEmployeeDirectRolesRequestModel { RoleKeys = [RoleGrantSeed.OrdinaryRole] });

        var rows = await Factory.QueryDatabaseAsync(db => db.EmployeeRoleAssignments.AsNoTracking()
            .Where(a => a.EmployeeId == OrdinaryTargetEmployeeId)
            .Select(a => new { a.RoleKey, a.Source })
            .ToListAsync());
        Assert.That(rows.Select(r => $"{r.Source}:{r.RoleKey}"), Is.EqualTo(new[] { $"{EmployeeRoleSource.DirectOverride}:{RoleGrantSeed.OrdinaryRole}" }));
    }
}
