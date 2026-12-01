namespace EMS.API.Bootstrap;

/// <summary>
/// The placeholder values in <c>EMS.API/secrets.example.json</c> (B14). The start-up check refuses them, and an
/// architecture test keeps these constants and the example file the same.
/// </summary>
public static class SecretsExamplePlaceholders
{
    public const string SigningKey = "change-me-paste-the-output-of-openssl-rand-base64-48";

    public const string SeedAdminPassword = "change-me-Your-Own-Admin-Password-1";
}
