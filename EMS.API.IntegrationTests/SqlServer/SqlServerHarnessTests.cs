using EMS.API.IntegrationTests.Harness;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace EMS.API.IntegrationTests.SqlServer;

/// <summary>
/// B27-01: the SQL Server harness itself. Both databases exist on the server, every EMS and User Management migration
/// is applied (none pending), and the real RBAC seed ran.
/// </summary>
public sealed class SqlServerHarnessTests : SqlServerTestFixture
{
    [Test]
    public async Task B27_01_BothDatabasesExist_AllMigrationsApplied_RbacSeedPresent()
    {
        var ems = await Factory.QueryDatabaseAsync(async db => new
        {
            db.Database.ProviderName,
            Database = db.Database.GetDbConnection().Database,
            Known = db.Database.GetMigrations().ToList(),
            Applied = (await db.Database.GetAppliedMigrationsAsync()).ToList(),
            AdminMenus = await db.RoleKeyPermissions.CountAsync(p => p.RoleKey == TestSeed.AdminRoleKey && p.Allowed),
            AdminCapabilities = await db.RoleKeyCapabilities.CountAsync(c => c.RoleKey == TestSeed.AdminRoleKey && c.Allowed),
        });
        var um = await Factory.QueryUserManagementDatabaseAsync(async db => new
        {
            db.Database.ProviderName,
            Database = db.Database.GetDbConnection().Database,
            Known = db.Database.GetMigrations().ToList(),
            Applied = (await db.Database.GetAppliedMigrationsAsync()).ToList(),
        });
        var onServer = await CountDatabasesOnServerAsync(AppDatabaseName, UserManagementDatabaseName);

        Assert.Multiple(() =>
        {
            Assert.That(ems.ProviderName, Is.EqualTo("Microsoft.EntityFrameworkCore.SqlServer"), "EMS provider");
            Assert.That(um.ProviderName, Is.EqualTo("Microsoft.EntityFrameworkCore.SqlServer"), "User Management provider");
            Assert.That(ems.Database, Is.EqualTo(AppDatabaseName).And.StartsWith("ems_t_"), "EMS database name");
            Assert.That(um.Database, Is.EqualTo(UserManagementDatabaseName).And.StartsWith("um_t_"), "User Management database name");
            Assert.That(onServer, Is.EqualTo(2), "Both test databases must exist on the server.");

            Assert.That(ems.Known, Is.Not.Empty, "EMS migrations found");
            Assert.That(ems.Applied, Is.EqualTo(ems.Known), "Every EMS migration must be applied, in order.");
            Assert.That(um.Known, Is.Not.Empty, "User Management migrations found");
            Assert.That(um.Applied, Is.EqualTo(um.Known), "Every User Management migration must be applied, in order.");

            Assert.That(ems.AdminMenus, Is.GreaterThan(0), "RBAC seed: ADMIN menus");
            Assert.That(ems.AdminCapabilities, Is.GreaterThan(0), "RBAC seed: ADMIN capabilities");
        });

        TestContext.Progress.WriteLine(
            $"B27-01: {ems.Applied.Count} EMS and {um.Applied.Count} User Management migrations applied.");
    }

    private async Task<int> CountDatabasesOnServerAsync(string first, string second)
    {
        await using var connection = new SqlConnection(ServerConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand("SELECT COUNT(*) FROM sys.databases WHERE name IN (@first, @second)", connection);
        command.Parameters.AddWithValue("@first", first);
        command.Parameters.AddWithValue("@second", second);
        return (int)(await command.ExecuteScalarAsync())!;
    }
}
