using EMS.Domain.Database;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Pukar.Usermanagement.Domain.Database;

namespace EMS.API.IntegrationTests.Harness;

/// <summary>
/// Base class for the B27 fixtures that need a real SQL Server: row-version clash protection, unique indexes,
/// case-insensitive matching and real transactions, none of which EF Core InMemory checks.
/// <list type="bullet">
/// <item>Opt-in: the server comes from the <see cref="ConnectionVariable"/> environment variable (a server-level
/// connection string). When it is not set, every test in the fixture is skipped before any host starts.</item>
/// <item>Each fixture gets two new databases, <c>ems_t_{guid}</c> and <c>um_t_{guid}</c>, created by applying every
/// migration with <c>MigrateAsync</c> (User Management first, then EMS, as Program.cs does in Development).
/// Then the real RBAC seed runs. Both databases are dropped after the fixture.</item>
/// <item>Seed rows with <see cref="Seed"/> (database-assigned ids). Never use <see cref="TestSeed"/> or explicit ids:
/// they are identity columns on SQL Server.</item>
/// <item>When the variable is set but a step fails, the fixture fails (never skips) with the step's name.
/// Connection strings and the password are never written to the output.</item>
/// </list>
/// </summary>
[Category(CategoryName)]
[NonParallelizable]
public abstract class SqlServerTestFixture : AccessTestFixture
{
    public const string CategoryName = "SqlServer";
    public const string ConnectionVariable = "EMS_TEST_SQLSERVER";
    public const string SkipMessage = "SQL Server tests need EMS_TEST_SQLSERVER; see README";

    private const string AppDatabasePrefix = "ems_t_";
    private const string UserManagementDatabasePrefix = "um_t_";

    private string? _serverConnectionString;
    private string? _appConnectionString;
    private string? _userManagementConnectionString;
    private SqlServerSeed? _seed;

    /// <summary>This fixture's EMS database name (<c>ems_t_{guid}</c>).</summary>
    protected string AppDatabaseName { get; } = $"{AppDatabasePrefix}{Guid.NewGuid():N}";

    /// <summary>This fixture's User Management database name (<c>um_t_{guid}</c>).</summary>
    protected string UserManagementDatabaseName { get; } = $"{UserManagementDatabasePrefix}{Guid.NewGuid():N}";

    /// <summary>Adds this fixture's rows and returns the ids SQL Server assigned.</summary>
    protected SqlServerSeed Seed
        => _seed ?? throw new InvalidOperationException("The SQL Server API has not been started for this fixture.");

    /// <summary>Connection string for <c>master</c> on the test server. Holds a password: never print it.</summary>
    protected string ServerConnectionString
        => _serverConnectionString ?? throw new InvalidOperationException("The SQL Server connection is not set.");

    /// <summary>Connection string for this fixture's EMS database. Holds a password: never print it.</summary>
    protected string AppConnectionString
        => _appConnectionString ?? throw new InvalidOperationException("The SQL Server connection is not set.");

    /// <summary>
    /// Extra test-only interceptors for this fixture's <c>AppDbContext</c>. Called once, before the host starts,
    /// with the EMS database's connection string.
    /// </summary>
    protected virtual IReadOnlyList<IInterceptor> CreateAppInterceptors(string appConnectionString) => [];

    /// <summary>
    /// Extra test-only interceptors for this fixture's <c>UserManagementDbContext</c> (B13). Called once, before the
    /// host starts, with the User Management database's connection string.
    /// </summary>
    protected virtual IReadOnlyList<IInterceptor> CreateUserManagementInterceptors(string umConnectionString) => [];

    protected sealed override async Task<EmsApiFactory> StartFactoryAsync()
    {
        var variable = Environment.GetEnvironmentVariable(ConnectionVariable);
        if (string.IsNullOrWhiteSpace(variable))
            Assert.Ignore(SkipMessage);

        var server = Step("read EMS_TEST_SQLSERVER", () => new SqlConnectionStringBuilder(variable!));
        _serverConnectionString = WithDatabase(server, "master");
        _appConnectionString = WithDatabase(server, AppDatabaseName);
        _userManagementConnectionString = WithDatabase(server, UserManagementDatabaseName);

        await StepAsync("connect to SQL Server", async () =>
        {
            await using var connection = new SqlConnection(_serverConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand("SELECT 1", connection);
            await command.ExecuteScalarAsync();
        });

        var factory = new EmsApiFactory(
            HostSettings,
            new SqlServerDatabaseOptions(
                _appConnectionString,
                _userManagementConnectionString,
                CreateAppInterceptors(_appConnectionString),
                CreateUserManagementInterceptors(_userManagementConnectionString)),
            ConfigureTestServices);
        try
        {
            Step("start the API host", () => factory.Services);

            await StepAsync("apply User Management migrations", () => MigrateAsync<UserManagementDbContext>(factory));
            await StepAsync("apply EMS migrations", () => MigrateAsync<AppDbContext>(factory));
            await StepAsync("check no migrations are pending", () => EnsureNothingPendingAsync(factory));
            await StepAsync("run the RBAC seed", () => TestSeed.RunRbacSeedAsync(factory.Services));
        }
        catch
        {
            await factory.DisposeAsync();
            throw;
        }

        _seed = new SqlServerSeed(factory);
        return factory;
    }

    protected sealed override async Task AfterApiStoppedAsync()
    {
        if (_serverConnectionString is null)
            return;

        // Pooled connections from the host would otherwise keep the databases in use.
        SqlConnection.ClearAllPools();
        await DropDatabaseAsync(AppDatabaseName);
        await DropDatabaseAsync(UserManagementDatabaseName);
    }

    private static async Task MigrateAsync<TContext>(EmsApiFactory factory)
        where TContext : DbContext
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<TContext>().Database.MigrateAsync();
    }

    private static async Task EnsureNothingPendingAsync(EmsApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var pending = new List<string>();
        pending.AddRange(await scope.ServiceProvider.GetRequiredService<UserManagementDbContext>().Database.GetPendingMigrationsAsync());
        pending.AddRange(await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.GetPendingMigrationsAsync());
        if (pending.Count > 0)
            throw new InvalidOperationException($"Migrations still pending: {string.Join(", ", pending)}.");
    }

    private async Task DropDatabaseAsync(string name)
    {
        try
        {
            await using var connection = new SqlConnection(_serverConnectionString);
            await connection.OpenAsync();
            // The name is generated by this class (prefix plus a GUID), so it is safe to put in the statement;
            // DROP DATABASE cannot take a parameter.
            var sql = $"""
                IF DB_ID(N'{name}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{name}];
                END
                """;
            await using var command = new SqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync();
        }
        catch (Exception ex) when (ex is SqlException or InvalidOperationException)
        {
            // A leftover database only clutters the (throwaway) server; it must not fail the run.
            TestContext.Progress.WriteLine($"Warning: could not drop test database {name}: {ex.Message}");
        }
    }

    private static string WithDatabase(SqlConnectionStringBuilder server, string database)
    {
        // Any Database / Initial Catalog in the variable is ignored: the harness names its own databases.
        var builder = new SqlConnectionStringBuilder(server.ConnectionString) { InitialCatalog = database };
        return builder.ConnectionString;
    }

    private static T Step<T>(string step, Func<T> action)
    {
        try
        {
            return action();
        }
        catch (Exception ex)
        {
            throw StepFailed(step, ex);
        }
    }

    private static async Task StepAsync(string step, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            throw StepFailed(step, ex);
        }
    }

    private static InvalidOperationException StepFailed(string step, Exception ex)
    {
        // Only exception types and messages are reported (SqlClient and EF Core never put the password in them);
        // the inner exception object is not attached, so nothing else can print the connection string.
        var messages = new List<string>();
        for (var current = ex; current is not null; current = current.InnerException)
            messages.Add($"{current.GetType().Name}: {current.Message}");

        return new InvalidOperationException(
            $"SQL Server test set-up failed at step '{step}' ({ConnectionVariable} is set, so this is a failure, not a skip). " +
            string.Join(" -> ", messages));
    }
}
