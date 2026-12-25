using EMS.API.DesignTime;
using EMS.Domain.Database;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration.UserSecrets;

namespace EMS.API.IntegrationTests.Startup;

/// <summary>
/// B14 round 3: the EF design-time factories take the connection string from the environment (or user secrets), and
/// fall back to a password-less placeholder instead of throwing, so commands that need no database still work.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class DesignTimeFactoryTests
{
    private static readonly string[] Variables =
        ["ConnectionStrings__DefaultConnection", "ConnectionStrings__UserManagementDb", "UM_CONNECTION"];

    private readonly Dictionary<string, string?> _saved = new();

    [SetUp]
    public void ClearVariables()
    {
        foreach (var name in Variables)
        {
            _saved[name] = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    [TearDown]
    public void RestoreVariables()
    {
        foreach (var (name, value) in _saved)
            Environment.SetEnvironmentVariable(name, value);
    }

    [Test]
    public void AppDbContext_UsesTheEnvironmentVariable()
    {
        Environment.SetEnvironmentVariable("ConnectionStrings__DefaultConnection", "Server=from-env;Database=EMS_Env;TrustServerCertificate=True");

        using var db = new AppDbContextFactory().CreateDbContext([]);

        Assert.That(db.Database.GetConnectionString(), Does.Contain("from-env"));
    }

    [Test]
    public void UserManagementDbContext_UsesTheEnvironmentVariable()
    {
        Environment.SetEnvironmentVariable("ConnectionStrings__UserManagementDb", "Server=from-env;Database=UM_Env;TrustServerCertificate=True");

        using var db = new UserManagementDesignTimeDbContextFactory().CreateDbContext([]);

        Assert.That(db.Database.GetConnectionString(), Does.Contain("from-env"));
    }

    [Test]
    public void BothContexts_WithNothingConfigured_UseAPlaceholder_WithoutAPassword()
    {
        if (File.Exists(PathHelper.GetSecretsPathFromSecretsId(AppDbContextFactory.ApiUserSecretsId)))
            Assert.Ignore("This machine has EMS.API user secrets, so the placeholder is not used here.");

        using var app = new AppDbContextFactory().CreateDbContext([]);
        using var um = new UserManagementDesignTimeDbContextFactory().CreateDbContext([]);

        // B21: EF Core 10 rewrites the connection string (keyword names, an added Application Name), so the server,
        // database and certificate setting are compared, not the whole string.
        AssertSameTarget(app.Database.GetConnectionString(), AppDbContextFactory.PlaceholderConnectionString);
        AssertSameTarget(um.Database.GetConnectionString(), UserManagementDesignTimeDbContextFactory.PlaceholderConnectionString);
        Assert.That(app.Database.GetConnectionString(), Does.Not.Contain("Password"));
        Assert.That(um.Database.GetConnectionString(), Does.Not.Contain("Password"));
        Assert.That(AppDbContextFactory.PlaceholderConnectionString, Does.Not.Contain("Password"));
        Assert.That(UserManagementDesignTimeDbContextFactory.PlaceholderConnectionString, Does.Not.Contain("Password"));
    }

    private static void AssertSameTarget(string? actual, string expected)
    {
        var actualBuilder = new SqlConnectionStringBuilder(actual);
        var expectedBuilder = new SqlConnectionStringBuilder(expected);
        Assert.Multiple(() =>
        {
            Assert.That(actualBuilder.DataSource, Is.EqualTo(expectedBuilder.DataSource));
            Assert.That(actualBuilder.InitialCatalog, Is.EqualTo(expectedBuilder.InitialCatalog));
            Assert.That(actualBuilder.TrustServerCertificate, Is.EqualTo(expectedBuilder.TrustServerCertificate));
        });
    }
}
