using EMS.Domain.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Pukar.Usermanagement.Domain.Database;

namespace EMS.API.DesignTime;

/// <summary>
/// Design-time factory for the EF tools with <c>--startup-project EMS.API</c> and <c>--context UserManagementDbContext</c>
/// (B14 round 3). EF finds design-time factories only in the startup project and the context's own project, so UM's
/// own factory (in Pukar.Usermanagement.Infrastructure) is never used from here, and without this one EF had to start
/// the whole API host, which refuses to start without a signing key, both connection strings and a seed password.
/// The connection string is read like <see cref="AppDbContextFactory"/>: <c>UM_CONNECTION</c>, then EMS.API's user
/// secrets, then environment variables (<c>ConnectionStrings__UserManagementDb</c>). When none is set, a password-less
/// placeholder that points at no server is used, so <c>migrations add</c> and <c>migrations list --no-connect</c> work
/// and <c>--connection</c> still replaces it.
/// </summary>
public sealed class UserManagementDesignTimeDbContextFactory : IDesignTimeDbContextFactory<UserManagementDbContext>
{
    public const string PlaceholderConnectionString =
        "Server=no-connection-string-configured;Database=UserManagementDb;TrustServerCertificate=True";

    public UserManagementDbContext CreateDbContext(string[] args)
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets(AppDbContextFactory.ApiUserSecretsId)
            .AddEnvironmentVariables()
            .Build();

        var connectionString = Environment.GetEnvironmentVariable("UM_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
            connectionString = configuration.GetConnectionString("UserManagementDb");
        if (string.IsNullOrWhiteSpace(connectionString))
            connectionString = configuration.GetConnectionString("UserManagement");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            Console.WriteLine(
                "UserManagementDesignTimeDbContextFactory: no ConnectionStrings:UserManagementDb found (user secrets or " +
                "environment); using a placeholder. Commands that need a database must pass --connection or set the user secret.");
            connectionString = PlaceholderConnectionString;
        }

        var options = new DbContextOptionsBuilder<UserManagementDbContext>()
            .UseSqlServer(
                connectionString,
                sql => sql.MigrationsAssembly(typeof(UserManagementDbContext).Assembly.GetName().Name!))
            .Options;

        return new UserManagementDbContext(options);
    }
}
