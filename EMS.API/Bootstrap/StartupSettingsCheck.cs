using System.Text;
using Pukar.Shared;
using Pukar.Usermanagement.Application.Options;
using Pukar.Usermanagement.Application.Services.Password;

namespace EMS.API.Bootstrap;

/// <summary>
/// The start-up settings check (B14). <see cref="Run"/> is called straight after <c>WebApplication.CreateBuilder</c>,
/// before any service is registered or any database is touched, in every environment. It refuses to start the API
/// (rules R1 to R10 in the B14 requirements) when the signing key is missing, short or a published example, when an
/// RSA key is configured, when the EMS connection string is missing, when the seed admin would be created with a
/// missing, known or weak password, or when no CORS origin is set outside Development.
/// Messages name the setting and how to set it, and never contain the value.
/// </summary>
public static class StartupSettingsCheck
{
    public const int MinimumSigningKeyLength = 32;

    /// <summary>Any value containing this text is an example placeholder (any case).</summary>
    public const string ExampleMarker = "change-me";

    /// <summary>Signing keys that were committed to the repository or shipped as examples. Never accepted.</summary>
    public static readonly IReadOnlyList<string> KnownSigningKeys =
    [
        "dev-only-symmetric-signing-key-change-me-32+chars",
        "EMS_Dev_Signing_Key_At_Least_32_Chars!!",
        "change-me-use-a-long-random-32plus-char-secret",
        SecretsExamplePlaceholders.SigningKey,
    ];

    /// <summary>Seed admin passwords that were committed to the repository or shipped as examples. Never accepted.</summary>
    public static readonly IReadOnlyList<string> KnownSeedPasswords =
    [
        "Admin123!@#",
        "Admin123!",
        SecretsExamplePlaceholders.SeedAdminPassword,
    ];

    /// <summary>Used in Development when no origin is configured, so a fresh clone works with <c>npm run dev</c>.</summary>
    public static readonly IReadOnlyList<string> DevelopmentCorsOrigins =
    [
        "http://localhost:3000",
        "https://localhost:3000",
        "http://127.0.0.1:3000",
        "https://127.0.0.1:3000",
    ];

    /// <summary>Refuses to start (throws <see cref="StartupSettingsException"/>) on the first rule that fails.</summary>
    public static void Run(IConfiguration configuration, IHostEnvironment environment)
    {
        var problem = FindProblem(configuration, environment);
        if (problem is not null)
            throw new StartupSettingsException(problem);
    }

    /// <summary>The message of the first rule that fails, or null when the settings are fine.</summary>
    public static string? FindProblem(IConfiguration configuration, IHostEnvironment environment)
        => CheckSigningKey(configuration["Jwt:SigningKey"])
           ?? CheckNoRsaKey(configuration)
           ?? CheckDefaultConnection(configuration)
           ?? CheckSeedAdmin(configuration)
           ?? CheckCors(configuration, environment);

    /// <summary>
    /// The CORS origins for the web app (B25: read from <c>Cors:AllowedOrigins</c>). Blank entries are ignored.
    /// In Development, with none set, the local web app origins are used.
    /// </summary>
    public static string[] ReadCorsOrigins(IConfiguration configuration, IHostEnvironment environment)
    {
        var origins = (configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [])
            .Where(origin => !string.IsNullOrWhiteSpace(origin))
            .Select(origin => origin.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (origins.Length == 0 && environment.IsDevelopment())
            return DevelopmentCorsOrigins.ToArray();

        return origins;
    }

    /// <summary>R1, R2 and R3.</summary>
    public static string? CheckSigningKey(string? signingKey)
    {
        if (string.IsNullOrWhiteSpace(signingKey))
        {
            return "Jwt:SigningKey is required. "
                   + "Development: dotnet user-secrets set \"Jwt:SigningKey\" \"<random 32+ characters>\" --project EMS.API. "
                   + "Docker: set JWT_SIGNING_KEY in .env.";
        }

        // Characters are counted as Unicode characters (not UTF-16 code units), and the key must also be 32 UTF-8 bytes.
        var characters = signingKey.EnumerateRunes().Count();
        if (characters < MinimumSigningKeyLength || Encoding.UTF8.GetByteCount(signingKey) < MinimumSigningKeyLength)
        {
            return $"Jwt:SigningKey is too short ({characters} characters); use a random value of at least {MinimumSigningKeyLength} characters"
                   + HowToSet("Jwt:SigningKey", "JWT_SIGNING_KEY");
        }

        if (IsKnownOrExample(signingKey, KnownSigningKeys))
        {
            return "Jwt:SigningKey matches an example or previously published value and must not be used. Generate a new random key"
                   + HowToSet("Jwt:SigningKey", "JWT_SIGNING_KEY");
        }

        return null;
    }

    /// <summary>R4: tokens are issued with the symmetric key, so an RSA key would make them impossible to check.</summary>
    public static string? CheckNoRsaKey(IConfiguration configuration)
    {
        if (string.IsNullOrWhiteSpace(configuration["Jwt:SigningKeyPem"])
            && string.IsNullOrWhiteSpace(configuration["Jwt:SigningKeyPemFile"]))
        {
            return null;
        }

        return "Jwt:SigningKeyPem and Jwt:SigningKeyPemFile are not supported by EMS.API; "
               + "tokens are signed and checked with Jwt:SigningKey. Remove them.";
    }

    /// <summary>
    /// R5: both connection strings. No committed settings file holds one, so they always come from user secrets
    /// (Development), compose (Docker) or the environment. The User Management check in AddPukarUserManagement stays
    /// as well; this one runs first, so a missing value is a clean refusal.
    /// </summary>
    public static string? CheckDefaultConnection(IConfiguration configuration)
    {
        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("DefaultConnection")))
        {
            return "ConnectionStrings:DefaultConnection is required (EMS database). "
                   + "Development: dotnet user-secrets set \"ConnectionStrings:DefaultConnection\" \"<connection string>\" --project EMS.API. "
                   + "Docker: it is built from SQL_SA_PASSWORD in .env.";
        }

        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("UserManagementDb"))
            && string.IsNullOrWhiteSpace(configuration.GetConnectionString("UserManagement")))
        {
            return "ConnectionStrings:UserManagementDb is required (User Management database). "
                   + "Development: dotnet user-secrets set \"ConnectionStrings:UserManagementDb\" \"<connection string>\" --project EMS.API. "
                   + "Docker: it is built from SQL_SA_PASSWORD in .env.";
        }

        return null;
    }

    /// <summary>R6 to R9. Only when <c>SeedAdmin:Enabled</c> is true.</summary>
    public static string? CheckSeedAdmin(IConfiguration configuration)
    {
        if (!configuration.GetValue<bool>("SeedAdmin:Enabled"))
            return null;

        var password = configuration["SeedAdmin:Password"];
        if (string.IsNullOrWhiteSpace(password))
        {
            return "SeedAdmin:Enabled is true but SeedAdmin:Password is empty. "
                   + "Set it (Development: dotnet user-secrets set \"SeedAdmin:Password\" \"<your own password>\" --project EMS.API; "
                   + "Docker: SEED_ADMIN_PASSWORD in .env) or set SeedAdmin:Enabled to false.";
        }

        if (IsKnownOrExample(password, KnownSeedPasswords))
        {
            return "SeedAdmin:Password is a known default or example value. Choose your own password"
                   + HowToSet("SeedAdmin:Password", "SEED_ADMIN_PASSWORD");
        }

        var policy = configuration.GetSection(PasswordPolicyOptions.SectionName).Get<PasswordPolicyOptions>()
                     ?? new PasswordPolicyOptions();
        try
        {
            new PasswordPolicyValidator(Microsoft.Extensions.Options.Options.Create(policy)).ValidateOrThrow(password);
        }
        catch (BusinessRuleException ex)
        {
            // The validator's message names the rule (for example "at least 12 characters"), never the password.
            return $"SeedAdmin:Password does not meet the password policy: {ex.Message}"
                   + HowToSet("SeedAdmin:Password", "SEED_ADMIN_PASSWORD");
        }

        if (string.IsNullOrWhiteSpace(configuration["SeedAdmin:Email"]))
        {
            return "SeedAdmin:Email is required when SeedAdmin:Enabled is true"
                   + HowToSet("SeedAdmin:Email", "SEED_ADMIN_EMAIL");
        }

        return null;
    }

    /// <summary>R10 (B25).</summary>
    public static string? CheckCors(IConfiguration configuration, IHostEnvironment environment)
    {
        if (ReadCorsOrigins(configuration, environment).Length > 0)
            return null;

        return "Cors:AllowedOrigins must contain at least one origin outside Development. "
               + "Set Cors:AllowedOrigins:0 (environment variable Cors__AllowedOrigins__0), "
               + "or EMS_CORS_ORIGIN_0 in .env for Docker.";
    }

    private static bool IsKnownOrExample(string value, IReadOnlyList<string> knownValues)
    {
        var trimmed = value.Trim();
        return knownValues.Any(known => string.Equals(trimmed, known, StringComparison.Ordinal))
               || trimmed.Contains(ExampleMarker, StringComparison.OrdinalIgnoreCase);
    }

    private static string HowToSet(string settingKey, string dotEnvVariable)
        => $". Development: dotnet user-secrets set \"{settingKey}\" \"<value>\" --project EMS.API. Docker: set {dotEnvVariable} in .env.";
}
