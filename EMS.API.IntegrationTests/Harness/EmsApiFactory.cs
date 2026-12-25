using System.Net.Http.Headers;
using EMS.API.Bootstrap;
using EMS.Application.Services.Employees;
using EMS.Domain.Database;
using EMS.Infrastructure.Persistence.Auditing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Pukar.Usermanagement.Application.Options;
using Pukar.Usermanagement.Application.Services.Auth;
using Pukar.Usermanagement.Application.Services.Email;
using Pukar.Usermanagement.Application.Services.Jwt;
using Pukar.Usermanagement.Domain.Database;
using Pukar.Usermanagement.Infrastructure.Services;

namespace EMS.API.IntegrationTests.Harness;

/// <summary>
/// Starts the real EMS.API in memory for access tests.
/// Sign-in, the global "must be signed in" rule, the AdminAccess policy and the EMS access services
/// are the production registrations. Only these are swapped: both databases (EF Core InMemory by default, or the
/// fixture's own SQL Server databases when <see cref="SqlServerDatabaseOptions"/> is given, see <see cref="SqlServerTestFixture"/>),
/// the background/seed hosted services, Mongo logging (turned off by setting) and the email sender.
/// The real role sync service is wrapped (not replaced) by a recorder, see <see cref="RoleSyncRecorder"/>.
/// A test-only startup filter lets a request choose its client IP (<see cref="TestClientIpStartupFilter"/>),
/// so rate-limit tests can act as several clients; production code never reads that header.
/// Each factory has its own temporary web root and private storage root (see <see cref="WebRootPath"/> and
/// <see cref="PrivateRootPath"/>), deleted again when the factory is disposed, so no test writes into the repository.
/// </summary>
public sealed class EmsApiFactory : WebApplicationFactory<Program>
{
    private const string Issuer = "Pukar.Usermanagement";
    private const string Audience = "ems";

    // Test-only signing keys. They are not real credentials and are only used by this in-memory host.
    private const string TestSigningKey = "ems-integration-tests-only-signing-key-not-a-secret";
    private const string UntrustedSigningKey = "a-different-key-the-ems-api-does-not-trust-0000";

    private static readonly Type[] HostedServicesToRemove =
    [
        typeof(EmsRbacSeedHostedService),
        typeof(RoleKeyBackfillHostedService),
        typeof(EmployeeScheduledChangeWorker),
        typeof(ScheduledChangeReminderWorker),
        typeof(DocumentExpiryNotificationWorker),
        typeof(IntegrationOutboxDispatcher),
        typeof(UserManagementSeedHostedService),
        typeof(UserManagementIdempotencyCleanupHostedService),
        typeof(PrivateFileMoveHostedService),
    ];

    private readonly string _appDatabaseName = $"ems-access-tests-{Guid.NewGuid():N}";
    private readonly string _userManagementDatabaseName = $"um-access-tests-{Guid.NewGuid():N}";
    private readonly IReadOnlyDictionary<string, string?> _settings;
    private readonly SqlServerDatabaseOptions? _sqlServer;
    private readonly Action<IServiceCollection>? _configureTestServices;
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"ems-tests-{Guid.NewGuid():N}");

    /// <param name="settings">
    /// Extra host settings for this host only, applied after the harness defaults
    /// (for example low <c>AuthRateLimiting</c> limits for a rate-limit fixture).
    /// </param>
    /// <param name="sqlServer">
    /// When given, both DbContexts use these SQL Server databases (B27) instead of InMemory. The factory never creates,
    /// migrates or seeds them: <see cref="SqlServerTestFixture"/> does that, and <see cref="InitialiseAsync"/> must not be called.
    /// </param>
    /// <param name="configureTestServices">
    /// Extra service changes for this host only, applied after the harness's own (for example a fake clock, B13).
    /// </param>
    public EmsApiFactory(
        IReadOnlyDictionary<string, string?>? settings = null,
        SqlServerDatabaseOptions? sqlServer = null,
        Action<IServiceCollection>? configureTestServices = null)
    {
        _settings = settings ?? new Dictionary<string, string?>();
        _sqlServer = sqlServer;
        _configureTestServices = configureTestServices;
        WebRootPath = Path.Combine(_tempRoot, "wwwroot");
        PrivateRootPath = Path.Combine(_tempRoot, "private");
        Directory.CreateDirectory(WebRootPath);
        Directory.CreateDirectory(PrivateRootPath);
    }

    /// <summary>This host's temporary web root (public static files). Deleted when the factory is disposed.</summary>
    public string WebRootPath { get; }

    /// <summary>This host's temporary <c>Storage:PrivateRoot</c>. Deleted when the factory is disposed.</summary>
    public string PrivateRootPath { get; }

    /// <summary>Starts the host and seeds <see cref="TestSeed"/>. Call once per fixture.</summary>
    public async Task InitialiseAsync(CancellationToken cancellationToken = default)
    {
        if (_sqlServer is not null)
            throw new InvalidOperationException("TestSeed uses explicit ids and cannot seed SQL Server; use SqlServerSeed.");

        await TestSeed.SeedAsync(Services, cancellationToken);
    }

    /// <summary>Every role sync the API has started in this host, oldest first.</summary>
    public RoleSyncRecorder RoleSyncs => Services.GetRequiredService<RoleSyncRecorder>();

    /// <summary>Runs <paramref name="query"/> against the EMS database in a new scope, e.g. to check that nothing changed.</summary>
    public async Task<T> QueryDatabaseAsync<T>(Func<AppDbContext, Task<T>> query)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await query(db);
    }

    /// <summary>Runs <paramref name="change"/> against the EMS database in a new scope, then saves. Use it to add a fixture's own rows.</summary>
    public async Task ChangeDatabaseAsync(Func<AppDbContext, Task> change)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await change(db);
        await db.SaveChangesAsync();
    }

    /// <summary>Runs <paramref name="query"/> against the User Management database in a new scope.</summary>
    public async Task<T> QueryUserManagementDatabaseAsync<T>(Func<UserManagementDbContext, Task<T>> query)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UserManagementDbContext>();
        return await query(db);
    }

    /// <summary>
    /// Runs <paramref name="change"/> against the User Management database in a new scope, then saves.
    /// The service provider is the same scope's, e.g. to hash a password with the registered <c>IPasswordHasher</c>.
    /// </summary>
    public async Task ChangeUserManagementDatabaseAsync(Func<UserManagementDbContext, IServiceProvider, Task> change)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<UserManagementDbContext>();
        await change(db, scope.ServiceProvider);
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Waits until the forgot-password background queue (B13) is empty and its worker has finished every item, polling
    /// with a time limit (never a fixed sleep). Fails the test when the limit passes first.
    /// </summary>
    public async Task WaitForPasswordResetQueueAsync(TimeSpan? timeout = null)
    {
        var queue = Services.GetRequiredService<IPasswordResetRequestQueue>();
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(30));
        while (queue.PendingCount > 0)
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail($"The password reset queue still had {queue.PendingCount} item(s) after the time limit.");
            await Task.Delay(TimeSpan.FromMilliseconds(20));
        }
    }

    /// <summary>A client that sends whatever token <paramref name="user"/> calls for.</summary>
    public HttpClient CreateClientAs(TestUser user)
    {
        var client = CreateAnonymousClient();
        var token = user.Token switch
        {
            TestTokenKind.None => null,
            TestTokenKind.Trusted => CreateTrustedAccessToken(user),
            TestTokenKind.UntrustedSigningKey => CreateUntrustedAccessToken(user),
            _ => throw new ArgumentOutOfRangeException(nameof(user), user.Token, "Unknown token kind."),
        };

        if (token is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        return client;
    }

    /// <summary>A client that sends no token.</summary>
    public HttpClient CreateAnonymousClient()
        => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        // Host settings are visible to Program.cs while it registers services, which matters because
        // AddUserManagementJwtAuthentication reads the Jwt section straight away.
        builder.UseSetting("Jwt:Issuer", Issuer);
        builder.UseSetting("Jwt:Audience", Audience);
        builder.UseSetting("Jwt:SigningKey", TestSigningKey);
        builder.UseSetting("ConnectionStrings:MongoLogs", string.Empty);
        // B14: no committed settings file holds a connection string any more, and the start-up check (R5) refuses to
        // start without both. The harness swaps the databases (InMemory or the fixture's SQL Server), so these
        // placeholders are never used to connect.
        builder.UseSetting("ConnectionStrings:DefaultConnection", "Server=harness-not-used;Database=ems");
        builder.UseSetting("ConnectionStrings:UserManagementDb", "Server=harness-not-used;Database=um");
        builder.UseSetting("SeedAdmin:Enabled", "false");
        builder.UseSetting("Smtp:Host", string.Empty);

        // Program.cs reads CORS origins from Cors:AllowedOrigins (B25) and refuses to start outside Development without one.
        builder.UseSetting("Cors:AllowedOrigins:0", "http://localhost");

        // Temporary public and private roots for this host only, so uploads never land in the repository.
        builder.UseSetting(WebHostDefaults.WebRootKey, WebRootPath);
        builder.UseSetting("Storage:PrivateRoot", PrivateRootPath);
        builder.UseSetting("Storage:MovePublicFilesOnStartup", "false");

        foreach (var (key, value) in _settings)
            builder.UseSetting(key, value);

        builder.ConfigureTestServices(services =>
        {
            RemoveHostedServices(services);
            RemoveDatabaseRegistrations(services);
            if (_sqlServer is null)
                UseInMemoryDatabases(services);
            else
                UseSqlServerDatabases(services, _sqlServer);

            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender, NoOpEmailSender>();

            RecordRoleSyncs(services);

            services.AddSingleton<IStartupFilter, TestClientIpStartupFilter>();

            _configureTestServices?.Invoke(services);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing)
            return;

        try
        {
            if (Directory.Exists(_tempRoot))
                Directory.Delete(_tempRoot, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A locked file only leaves a folder in the temp directory; it must not fail the test run.
        }
    }

    private static void RemoveHostedServices(IServiceCollection services)
    {
        // Remove by implementation type only: the framework's own web host service must stay.
        var toRemove = services
            .Where(d => d.ServiceType == typeof(IHostedService)
                        && d.ImplementationType is not null
                        && HostedServicesToRemove.Contains(d.ImplementationType))
            .ToList();

        foreach (var descriptor in toRemove)
            services.Remove(descriptor);
    }

    private static void RecordRoleSyncs(IServiceCollection services)
    {
        // The real service still does the work; the wrapper only notes each call first.
        services.RemoveAll<IEmployeeRoleSyncService>();
        services.AddSingleton<RoleSyncRecorder>();
        services.AddScoped<EmployeeRoleSyncService>();
        services.AddScoped<IEmployeeRoleSyncService>(sp => new RecordingEmployeeRoleSyncService(
            sp.GetRequiredService<EmployeeRoleSyncService>(),
            sp.GetRequiredService<RoleSyncRecorder>()));
    }

    private static void RemoveDatabaseRegistrations(IServiceCollection services)
    {
        // Both the options and EF Core's options-configuration registrations (added in EF Core 9) must go, or EF Core
        // reports that two database providers are registered.
        services.RemoveAll<DbContextOptions<AppDbContext>>();
        services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
        services.RemoveAll<DbContextOptions<UserManagementDbContext>>();
        services.RemoveAll<IDbContextOptionsConfiguration<UserManagementDbContext>>();
    }

    private void UseInMemoryDatabases(IServiceCollection services)
    {
        services.AddDbContext<AppDbContext>((sp, options) => options
            .AddInterceptors(sp.GetRequiredService<AuditSaveChangesInterceptor>())
            .UseInMemoryDatabase(_appDatabaseName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));

        services.AddDbContext<UserManagementDbContext>(options => options
            .UseInMemoryDatabase(_userManagementDatabaseName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));
    }

    private static void UseSqlServerDatabases(IServiceCollection services, SqlServerDatabaseOptions sqlServer)
    {
        // Mirrors Program.cs (AppDbContext with the audit interceptor) and UserManagementServiceCollectionExtensions
        // (UserManagementDbContext), each with its own migrations assembly. No InMemory warning suppression here.
        services.AddDbContext<AppDbContext>((sp, options) => options
            .AddInterceptors(sp.GetRequiredService<AuditSaveChangesInterceptor>())
            .AddInterceptors(sqlServer.AppInterceptors)
            .UseSqlServer(
                sqlServer.AppConnectionString,
                sql => sql.MigrationsAssembly(typeof(AppDbContext).Assembly.GetName().Name!)));

        services.AddDbContext<UserManagementDbContext>(options => options
            .AddInterceptors(sqlServer.UserManagementInterceptors ?? [])
            .UseSqlServer(
                sqlServer.UserManagementConnectionString,
                sql => sql.MigrationsAssembly(typeof(UserManagementDbContext).Assembly.GetName().Name!)));
    }

    private string CreateTrustedAccessToken(TestUser user)
    {
        using var scope = Services.CreateScope();
        var tokens = scope.ServiceProvider.GetRequiredService<IJwtTokenService>();
        return tokens.CreateAccessToken(
            user.UserId, user.Email, user.Description, user.RoleNames, DateTime.UtcNow, out _);
    }

    private static string CreateUntrustedAccessToken(TestUser user)
    {
        // Same issuing code, issuer and audience as the API, but a signing key the API does not know.
        var untrusted = new JwtTokenService(Microsoft.Extensions.Options.Options.Create(new JwtTokenOptions
        {
            Issuer = Issuer,
            Audience = Audience,
            SigningKey = UntrustedSigningKey,
        }));
        return untrusted.CreateAccessToken(
            user.UserId, user.Email, user.Description, user.RoleNames, DateTime.UtcNow, out _);
    }
}
