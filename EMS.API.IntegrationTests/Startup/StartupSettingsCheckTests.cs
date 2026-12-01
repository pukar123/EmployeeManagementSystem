using EMS.API.Bootstrap;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace EMS.API.IntegrationTests.Startup;

/// <summary>
/// B14 U1 to U11: the start-up settings rules as plain unit tests (no host). Each case starts from settings that pass
/// and changes one thing. There is no EMS.API unit-test project, so these live with the integration tests.
/// </summary>
[TestFixture]
public sealed class StartupSettingsCheckTests
{
    private const string GoodKey = "Q3v9Zt7Lk2Wm8Rp4Xn6Bc1Hy5Jd0Fs3Gq7Te2Ua9";
    private const string GoodPassword = "My-0wn-Admin-Pw!";

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void U1_MissingSigningKey_IsR1(string? key)
    {
        var message = Problem(("Jwt:SigningKey", key));

        Assert.That(message, Does.StartWith("Jwt:SigningKey is required."));
        Assert.That(message, Does.Contain("dotnet user-secrets set \"Jwt:SigningKey\""));
        Assert.That(message, Does.Contain("JWT_SIGNING_KEY"));
    }

    [Test]
    public void U2_ThirtyOneCharacters_IsR2()
    {
        var message = Problem(("Jwt:SigningKey", new string('k', 31)));

        Assert.That(message, Does.StartWith("Jwt:SigningKey is too short (31 characters)"));
    }

    [Test]
    public void U2_ThirtyTwoAsciiCharacters_Passes()
    {
        Assert.That(Problem(("Jwt:SigningKey", new string('k', 32))), Is.Null);
    }

    [Test]
    public void U2_SixteenFourByteCharacters_IsR2_ByTheCharacterRule()
    {
        // 16 characters, 64 UTF-8 bytes (and 32 UTF-16 code units): too few characters.
        var key = string.Concat(Enumerable.Repeat("\U0001F600", 16));

        Assert.That(Problem(("Jwt:SigningKey", key)), Does.StartWith("Jwt:SigningKey is too short (16 characters)"));
    }

    [TestCase("dev-only-symmetric-signing-key-change-me-32+chars")]
    [TestCase("EMS_Dev_Signing_Key_At_Least_32_Chars!!")]
    [TestCase("change-me-use-a-long-random-32plus-char-secret")]
    [TestCase(SecretsExamplePlaceholders.SigningKey)]
    [TestCase("  EMS_Dev_Signing_Key_At_Least_32_Chars!!  ")]
    [TestCase("my-own-key-but-it-says-CHANGE-ME-0123456789")]
    public void U3_KnownOrExampleKey_IsR3(string key)
    {
        Assert.That(Problem(("Jwt:SigningKey", key)), Does.StartWith("Jwt:SigningKey matches an example or previously published value"));
    }

    [Test]
    public void U3_RandomKey_Passes()
    {
        Assert.That(Problem(), Is.Null);
    }

    [TestCase("Jwt:SigningKeyPem", "-----BEGIN PRIVATE KEY-----")]
    [TestCase("Jwt:SigningKeyPemFile", "secrets/key.pem")]
    public void U4_RsaKeySet_IsR4(string key, string value)
    {
        Assert.That(Problem((key, value)), Does.StartWith("Jwt:SigningKeyPem and Jwt:SigningKeyPemFile are not supported by EMS.API"));
    }

    [TestCase(null)]
    [TestCase(" ")]
    public void U5_BlankDefaultConnection_IsR5(string? value)
    {
        Assert.That(Problem(("ConnectionStrings:DefaultConnection", value)),
            Does.StartWith("ConnectionStrings:DefaultConnection is required (EMS database)."));
    }

    [Test]
    public void U5_MissingDefaultConnection_IsR5()
    {
        var configuration = ConfigurationWithout("ConnectionStrings:DefaultConnection");

        Assert.That(StartupSettingsCheck.FindProblem(configuration, new TestEnvironment("Development")),
            Does.StartWith("ConnectionStrings:DefaultConnection is required (EMS database)."));
    }

    [Test]
    public void U5_MissingUserManagementConnection_IsR5()
    {
        var configuration = ConfigurationWithout("ConnectionStrings:UserManagementDb");

        var message = StartupSettingsCheck.FindProblem(configuration, new TestEnvironment("Development"));
        Assert.That(message, Does.StartWith("ConnectionStrings:UserManagementDb is required (User Management database)."));
        Assert.That(message, Does.Contain("dotnet user-secrets set \"ConnectionStrings:UserManagementDb\""));
    }

    [Test]
    public void U5_R5_NamesTheUserSecretsCommandAndTheDotEnvVariable()
    {
        var message = Problem(("ConnectionStrings:DefaultConnection", ""));

        Assert.That(message, Does.Contain("dotnet user-secrets set \"ConnectionStrings:DefaultConnection\""));
        Assert.That(message, Does.Contain("SQL_SA_PASSWORD"));
    }

    [Test]
    public void U6_SeedDisabled_WithEmptyPassword_Passes()
    {
        Assert.That(Problem(("SeedAdmin:Enabled", "false"), ("SeedAdmin:Password", "")), Is.Null);
    }

    [Test]
    public void U6_SeedEnabled_WithOwnPassword_Passes()
    {
        Assert.That(Problem(("SeedAdmin:Enabled", "true"), ("SeedAdmin:Password", GoodPassword)), Is.Null);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("  ")]
    public void U7_SeedEnabled_WithEmptyPassword_IsR6(string? password)
    {
        Assert.That(Problem(("SeedAdmin:Enabled", "true"), ("SeedAdmin:Password", password)),
            Does.StartWith("SeedAdmin:Enabled is true but SeedAdmin:Password is empty."));
    }

    [TestCase("Admin123!@#")]
    [TestCase("Admin123!")]
    [TestCase("x-change-me-X1!aaaa")]
    [TestCase(SecretsExamplePlaceholders.SeedAdminPassword)]
    public void U8_KnownOrExamplePassword_IsR7(string password)
    {
        Assert.That(Problem(("SeedAdmin:Enabled", "true"), ("SeedAdmin:Password", password)),
            Does.StartWith("SeedAdmin:Password is a known default or example value."));
    }

    [Test]
    public void U9_WeakPassword_IsR8_AndNamesTheFailedRule()
    {
        var message = Problem(("SeedAdmin:Enabled", "true"), ("SeedAdmin:Password", "short1!A"));

        Assert.That(message, Does.StartWith("SeedAdmin:Password does not meet the password policy:"));
        Assert.That(message, Does.Contain("at least 12 characters"));
    }

    [Test]
    public void U9_PolicyIsReadFromSettings()
    {
        var message = Problem(
            ("SeedAdmin:Enabled", "true"),
            ("SeedAdmin:Password", GoodPassword),
            ("PasswordPolicy:MinimumLength", "30"));

        Assert.That(message, Does.Contain("at least 30 characters"));
    }

    [TestCase("")]
    [TestCase("  ")]
    public void U10_BlankEmail_IsR9(string email)
    {
        Assert.That(Problem(("SeedAdmin:Enabled", "true"), ("SeedAdmin:Password", GoodPassword), ("SeedAdmin:Email", email)),
            Does.StartWith("SeedAdmin:Email is required when SeedAdmin:Enabled is true"));
    }

    [Test]
    public void R10_NoCorsOrigin_OutsideDevelopment_IsRefused()
    {
        Assert.That(Problem("Production", ("Cors:AllowedOrigins:0", " ")),
            Does.StartWith("Cors:AllowedOrigins must contain at least one origin outside Development."));
    }

    [Test]
    public void R10_NoCorsOrigin_InDevelopment_UsesTheLocalWebAppOrigins()
    {
        var configuration = Configuration(("Cors:AllowedOrigins:0", null));

        Assert.That(StartupSettingsCheck.FindProblem(configuration, new TestEnvironment("Development")), Is.Null);
        Assert.That(StartupSettingsCheck.ReadCorsOrigins(configuration, new TestEnvironment("Development")),
            Does.Contain("http://localhost:3000"));
    }

    [Test]
    public void B25_CorsOrigins_AreReadFromCorsAllowedOrigins()
    {
        var configuration = Configuration(
            ("Cors:AllowedOrigins:0", "https://ems.example"),
            ("Cors:AllowedOrigins:1", " "),
            ("Cors:0", "http://ignored.example"));

        Assert.That(StartupSettingsCheck.ReadCorsOrigins(configuration, new TestEnvironment("Production")),
            Is.EqualTo(new[] { "https://ems.example" }));
    }

    [TestCaseSource(nameof(FailingSecrets))]
    public void U11_NoMessage_ContainsTheSecretValue(string key, string secret, (string, string?)[] extra)
    {
        var message = Problem(extra.Append((key, secret)).ToArray());

        Assert.That(message, Is.Not.Null, "The case must fail a rule.");
        Assert.That(message, Does.Not.Contain(secret.Trim()));
    }

    [Test]
    public void Run_ThrowsStartupSettingsException_WithTheMessage()
    {
        var configuration = Configuration(("Jwt:SigningKey", "too-short"));

        var error = Assert.Throws<StartupSettingsException>(
            () => StartupSettingsCheck.Run(configuration, new TestEnvironment("Production")));
        Assert.That(error!.Message, Does.StartWith("Jwt:SigningKey is too short"));
    }

    private static IEnumerable<TestCaseData> FailingSecrets()
    {
        var seedOn = new (string, string?)[] { ("SeedAdmin:Enabled", "true") };
        var none = Array.Empty<(string, string?)>();
        yield return new TestCaseData("Jwt:SigningKey", "Zq8#Lm2!Xv9@Rt4$Wn7%Hy3^Kp6&Bc1", none).SetName("U11 R2 short key");
        yield return new TestCaseData("Jwt:SigningKey", "dev-only-symmetric-signing-key-change-me-32+chars", none).SetName("U11 R3 known key");
        yield return new TestCaseData("Jwt:SigningKey", "Mine-but-Change-Me-7Hq2Lp9Xz4Vb8Nc3Kd6", none).SetName("U11 R3 change-me key");
        yield return new TestCaseData("Jwt:SigningKeyPem", "-----BEGIN PRIVATE KEY-----MIIEvQ", none).SetName("U11 R4 PEM");
        yield return new TestCaseData("SeedAdmin:Password", "Admin123!@#", seedOn).SetName("U11 R7 known password");
        yield return new TestCaseData("SeedAdmin:Password", "short1!A", seedOn).SetName("U11 R8 weak password");
        yield return new TestCaseData("SeedAdmin:Password", "nouppercase-but-long-1!", seedOn).SetName("U11 R8 no upper case");
    }

    private static string? Problem(params (string Key, string? Value)[] changes)
        => Problem("Production", changes);

    private static string? Problem(string environment, params (string Key, string? Value)[] changes)
        => StartupSettingsCheck.FindProblem(Configuration(changes), new TestEnvironment(environment));

    /// <summary>Settings that pass every rule, with <paramref name="changes"/> applied on top.</summary>
    private static IConfiguration Configuration(params (string Key, string? Value)[] changes)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Jwt:SigningKey"] = GoodKey,
            ["ConnectionStrings:DefaultConnection"] = "Server=localhost;Database=EMS;Integrated Security=true",
            ["ConnectionStrings:UserManagementDb"] = "Server=localhost;Database=UM;Integrated Security=true",
            ["SeedAdmin:Enabled"] = "false",
            ["SeedAdmin:Email"] = "admin@localhost",
            ["Cors:AllowedOrigins:0"] = "http://localhost:3000",
        };
        foreach (var (key, value) in changes)
            settings[key] = value;

        return new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
    }

    /// <summary>Passing settings with <paramref name="key"/> not present at all (not even as null).</summary>
    private static IConfiguration ConfigurationWithout(string key)
    {
        var complete = Configuration();
        var settings = complete.AsEnumerable()
            .Where(pair => pair.Value is not null && !string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        return new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
    }

    private sealed class TestEnvironment : IHostEnvironment
    {
        public TestEnvironment(string environmentName)
        {
            EnvironmentName = environmentName;
        }

        public string EnvironmentName { get; set; }

        public string ApplicationName { get; set; } = "EMS.API";

        public string ContentRootPath { get; set; } = Path.GetTempPath();

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
