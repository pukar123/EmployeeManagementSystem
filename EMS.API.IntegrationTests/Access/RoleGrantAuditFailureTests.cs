using System.Net;
using EMS.API.IntegrationTests.Harness;
using EMS.Application.DTOs.Employee;
using EMS.Domain.DbModels;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace EMS.API.IntegrationTests.Access;

/// <summary>
/// B28 AC-27: when the refused-attempt audit row cannot be written (<see cref="FailingAuditTrailRepository"/>), the
/// request is still refused with the 403 message and nothing changes.
/// </summary>
[TestFixture]
public sealed class RoleGrantAuditFailureTests : AccessTestFixture
{
    private const int TargetEmployeeId = 2860;

    private static readonly TestUser Ha = TestUsers.Unlinked(RoleGrantSeed.HrAccessRole);

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        services.RemoveAll<IBaseRepository<AuditTrailEntry>>();
        services.AddScoped<IBaseRepository<AuditTrailEntry>, FailingAuditTrailRepository>();
    }

    [OneTimeSetUp]
    public async Task AddRowsAsync()
    {
        await Factory.ChangeDatabaseAsync(async db =>
        {
            await RoleGrantSeed.AddMinimalRowsAsync(db);
            db.Employees.Add(RoleGrantSeed.NewEmployee(TargetEmployeeId, "audit-failure", positionId: null, externalIdentityKey: null));
        });
    }

    [Test]
    public async Task AC27_WhenTheAuditWriteFails_TheRequestIsStillRefused()
    {
        var path = $"/api/Employees/{TargetEmployeeId}/roles/direct-overrides";

        var body = await ExpectStatusAsync(Ha, HttpMethod.Put, path, HttpStatusCode.Forbidden,
            new SetEmployeeDirectRolesRequestModel { RoleKeys = [RoleGrantSeed.AdminRole] });

        var message = ParseJson(body, Ha, HttpMethod.Put, path).GetProperty("message").GetString();
        var rows = await Factory.QueryDatabaseAsync(db => db.EmployeeRoleAssignments.AsNoTracking()
            .CountAsync(a => a.EmployeeId == TargetEmployeeId));
        var refusals = await Factory.QueryDatabaseAsync(db => db.AuditTrailEntries.AsNoTracking()
            .CountAsync(a => a.EntityName == "EmployeeRoleGrant"));
        Assert.Multiple(() =>
        {
            Assert.That(message, Is.EqualTo("Only an administrator can give or remove an admin-level role (ADMIN)."));
            Assert.That(rows, Is.Zero);
            Assert.That(refusals, Is.Zero, "The failing audit repository wrote nothing.");
        });
    }
}
