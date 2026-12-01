using System.Runtime.Versioning;
using EMS.API.Bootstrap;
using EMS.API.IntegrationTests.Harness;
using EMS.API.IntegrationTests.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EMS.API.IntegrationTests.Startup;

/// <summary>
/// B14 I1 to I13: the real EMS.API host refuses to start with the settings rules of B14, starts with good ones
/// (including B25's Cors:AllowedOrigins in Production), and logs the W1 warning for old public files only when it should.
/// </summary>
[TestFixture]
public sealed class StartupRefusalTests
{
    private const string ExampleSigningKey = "dev-only-symmetric-signing-key-change-me-32+chars";

    [Test]
    public void I1_ExampleSigningKey_ApiDoesNotStart()
    {
        var message = RefusalMessage(new() { ["Jwt:SigningKey"] = ExampleSigningKey });

        Assert.That(message, Does.Contain("Jwt:SigningKey"));
        Assert.That(message, Does.Contain("example"));
        Assert.That(message, Does.Not.Contain(ExampleSigningKey));
    }

    [Test]
    public void I2_ThirtyOneCharacterKey_ApiDoesNotStart()
    {
        var message = RefusalMessage(new() { ["Jwt:SigningKey"] = "Zq8-Lm2-Xv9-Rt4-Wn7-Hy3-Kp6-Bc1" });

        Assert.That(message, Does.StartWith("Jwt:SigningKey is too short (31 characters)"));
    }

    [Test]
    public void I3_SeedEnabledWithKnownPassword_ApiDoesNotStart()
    {
        // The check runs before services are registered, so no database (and no user row) can exist yet.
        var message = RefusalMessage(new() { ["SeedAdmin:Enabled"] = "true", ["SeedAdmin:Password"] = "Admin123!@#" });

        Assert.That(message, Does.StartWith("SeedAdmin:Password is a known default or example value."));
    }

    [Test]
    public void I4_SeedEnabledWithEmptyPassword_ApiDoesNotStart()
    {
        var message = RefusalMessage(new() { ["SeedAdmin:Enabled"] = "true", ["SeedAdmin:Password"] = "" });

        Assert.That(message, Does.StartWith("SeedAdmin:Enabled is true but SeedAdmin:Password is empty."));
    }

    [TestCase("ConnectionStrings:DefaultConnection", "ConnectionStrings:DefaultConnection is required (EMS database).")]
    [TestCase("ConnectionStrings:UserManagementDb", "ConnectionStrings:UserManagementDb is required (User Management database).")]
    public void R5_BlankConnectionString_ApiDoesNotStart(string key, string expected)
    {
        // The committed settings files hold no connection string (B14 round 2), so the harness value is the only one.
        var message = RefusalMessage(new() { [key] = "" });

        Assert.That(message, Does.StartWith(expected));
    }

    [Test]
    public void R5_Development_WithoutUserSecrets_ApiDoesNotStart()
    {
        // appsettings.Development.json no longer satisfies R5 with a password-less connection string.
        var message = RefusalMessage(new()
        {
            ["environment"] = "Development",
            ["ConnectionStrings:DefaultConnection"] = "",
            ["Database:ApplyMigrationsOnStartup"] = "false",
        });

        Assert.That(message, Does.StartWith("ConnectionStrings:DefaultConnection is required (EMS database)."));
    }

    [Test]
    public void I5_SeedDisabledWithEmptyPassword_ApiStarts()
    {
        using var factory = new EmsApiFactory(new Dictionary<string, string?>
        {
            ["SeedAdmin:Enabled"] = "false",
            ["SeedAdmin:Password"] = "",
        });

        Assert.DoesNotThrow(() => _ = factory.Services);
    }

    [Test]
    public void I6_B25_ProductionWithCorsAllowedOrigins_ApiStarts()
    {
        // The harness sets Cors:AllowedOrigins:0.
        using var factory = new EmsApiFactory(new Dictionary<string, string?> { ["environment"] = "Production" });

        Assert.DoesNotThrow(() => _ = factory.Services);
        Assert.That(factory.Services.GetRequiredService<IWebHostEnvironment>().EnvironmentName, Is.EqualTo("Production"));
    }

    [Test]
    public void I7_B25_ProductionWithoutCorsOrigin_ApiDoesNotStart()
    {
        var message = RefusalMessage(new() { ["environment"] = "Production", ["Cors:AllowedOrigins:0"] = "" });

        Assert.That(message, Does.StartWith("Cors:AllowedOrigins must contain at least one origin outside Development."));
    }

    [Test]
    public void I9_W1_Production_MoveOff_OldEmployeeFile_LogsOneWarning()
    {
        var warnings = W1Warnings("Production", moveOnStartup: false, addOldFile: true);

        Assert.That(warnings, Has.Count.EqualTo(1));
        Assert.That(warnings[0], Does.StartWith("Old public files found under wwwroot/attachments (Employee: 1, Leave: 0)"));
        Assert.That(warnings[0], Does.Contain("Storage:MovePublicFilesOnStartup is false"));
    }

    [Test]
    public void I10_W1_Production_MoveOn_LogsNothing()
    {
        Assert.That(W1Warnings("Production", moveOnStartup: true, addOldFile: true), Is.Empty);
    }

    [Test]
    public void I10_W1_Production_NoOldFiles_LogsNothing()
    {
        Assert.That(W1Warnings("Production", moveOnStartup: false, addOldFile: false), Is.Empty);
    }

    [Test]
    public void I11_W1_Development_LogsNothing()
    {
        Assert.That(W1Warnings("Development", moveOnStartup: false, addOldFile: true), Is.Empty);
    }

    [Test]
    [Platform(Exclude = "Win", Reason = "Folder permissions are set with Unix file modes.")]
    [UnsupportedOSPlatform("windows")]
    public void I13_PrivateRootNotWritable_ApiDoesNotStart()
    {
        using var temp = new TempFolder();
        var privateRoot = temp.Combine("private");
        Directory.CreateDirectory(privateRoot);
        File.SetUnixFileMode(privateRoot, UnixFileMode.UserRead | UnixFileMode.UserExecute | UnixFileMode.GroupRead
                                          | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        try
        {
            if (CanWrite(privateRoot))
                Assert.Ignore("This user can write to a read-only folder (root), so the check cannot be shown here.");

            var message = RefusalMessage(new() { ["Storage:PrivateRoot"] = privateRoot });

            Assert.That(message, Does.StartWith($"Storage folder '{privateRoot}"));
            Assert.That(message, Does.Contain("is not writable by the API user"));
        }
        finally
        {
            File.SetUnixFileMode(privateRoot, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    /// <summary>Starts a host that must refuse, and returns the <see cref="StartupSettingsException"/> message.</summary>
    private static string RefusalMessage(Dictionary<string, string?> settings)
    {
        var factory = new EmsApiFactory(settings);
        try
        {
            var error = Assert.Catch(() => _ = factory.Services);
            var refusal = Flatten(error).OfType<StartupSettingsException>().FirstOrDefault();
            Assert.That(refusal, Is.Not.Null, $"Expected a start-up refusal. Got: {error}");
            return refusal!.Message;
        }
        finally
        {
            try
            {
                factory.Dispose();
            }
            catch (Exception)
            {
                // The host never started; disposing it may throw again. That is not part of these checks.
            }
        }
    }

    private static List<string> W1Warnings(string environment, bool moveOnStartup, bool addOldFile)
    {
        var recorder = new RecordingLogger<LegacyPublicFilesWarningHostedService>();
        using var factory = new EmsApiFactory(
            new Dictionary<string, string?>
            {
                ["environment"] = environment,
                ["Storage:MovePublicFilesOnStartup"] = moveOnStartup ? "true" : "false",
                // Development turns these on in appsettings.Development.json; the InMemory databases cannot migrate.
                ["Database:ApplyMigrationsOnStartup"] = "false",
                ["SeedAdmin:Enabled"] = "false",
            },
            configureTestServices: services =>
                services.AddSingleton<ILogger<LegacyPublicFilesWarningHostedService>>(recorder));

        if (addOldFile)
        {
            var folder = Path.Combine(factory.WebRootPath, "attachments", "Employee", "7", "Documents");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "old.pdf"), "%PDF-1.4 old public file");
        }

        _ = factory.Services;
        Assert.That(factory.Services.GetRequiredService<IWebHostEnvironment>().EnvironmentName, Is.EqualTo(environment));

        return recorder.Entries
            .Where(e => e.Level == LogLevel.Warning && e.Message.StartsWith("Old public files", StringComparison.Ordinal))
            .Select(e => e.Message)
            .ToList();
    }

    private static bool CanWrite(string folder)
    {
        try
        {
            var probe = Path.Combine(folder, "probe");
            File.WriteAllText(probe, "x");
            File.Delete(probe);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static IEnumerable<Exception> Flatten(Exception? error)
    {
        while (error is not null)
        {
            yield return error;
            if (error is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions.SelectMany(Flatten))
                    yield return inner;
                yield break;
            }

            error = error.InnerException;
        }
    }
}
