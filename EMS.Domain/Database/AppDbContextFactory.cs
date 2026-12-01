using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

namespace EMS.Domain.Database;

/// <summary>
/// Design-time factory for the EF tools (EF always prefers it to the API host for <see cref="AppDbContext"/>).
/// <c>ConnectionStrings:DefaultConnection</c> is read, last one wins, from <c>EMS.API/appsettings.json</c> and
/// <c>appsettings.Development.json</c> (sibling folder), EMS.API's user secrets (the same <see cref="ApiUserSecretsId"/>),
/// then environment variables (<c>ConnectionStrings__DefaultConnection</c>). The committed files hold no connection
/// string (B14). When none is set, a password-less placeholder that points at no server is used, so commands that
/// need no database (<c>migrations add</c>, <c>migrations list --no-connect</c>, <c>has-pending-model-changes</c>)
/// still work, and <c>--connection</c> still replaces it.
/// </summary>
public sealed class AppDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    /// <summary>EMS.API's <c>UserSecretsId</c> (EMS.API.csproj). An architecture test keeps the two equal.</summary>
    public const string ApiUserSecretsId = "303355b6-3df5-48ff-aed6-3b7454782e1f";

    /// <summary>Used only when no connection string is configured. It names no real server and holds no password.</summary>
    public const string PlaceholderConnectionString =
        "Server=no-connection-string-configured;Database=EMSDevDB;TrustServerCertificate=True";

    public AppDbContext CreateDbContext(string[] args)
    {
        var baseDir = Directory.GetCurrentDirectory();
        var apiRoot = Path.GetFullPath(Path.Combine(baseDir, "..", "EMS.API"));
        if (!Directory.Exists(apiRoot))
            apiRoot = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "EMS.API"));
        if (!Directory.Exists(apiRoot))
            apiRoot = baseDir;

        var configuration = new ConfigurationBuilder()
            .SetBasePath(apiRoot)
            .AddJsonFile("appsettings.json", optional: true)
            .AddJsonFile("appsettings.Development.json", optional: true)
            .AddUserSecrets(ApiUserSecretsId)
            .AddEnvironmentVariables()
            .Build();

        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            Console.WriteLine(
                "AppDbContextFactory: no ConnectionStrings:DefaultConnection found (user secrets or environment); using a " +
                "placeholder. Commands that need a database must pass --connection or set the user secret.");
            connectionString = PlaceholderConnectionString;
        }

        var migrationsAssembly = typeof(AppDbContext).Assembly.GetName().Name
            ?? throw new InvalidOperationException("Could not resolve migrations assembly name.");

        var optionsBuilder = new DbContextOptionsBuilder<AppDbContext>();
        optionsBuilder.UseSqlServer(connectionString, sql => sql.MigrationsAssembly(migrationsAssembly));

        return new AppDbContext(optionsBuilder.Options);
    }
}
