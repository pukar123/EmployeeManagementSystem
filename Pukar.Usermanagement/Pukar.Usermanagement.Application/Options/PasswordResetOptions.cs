namespace Pukar.Usermanagement.Application.Options;

public sealed class PasswordResetOptions
{
    public const string SectionName = "PasswordReset";

    public int TokenExpirationMinutes { get; set; } = 30;

    public int RequestCooldownSeconds { get; set; } = 60;

    /// <summary>
    /// Most forgot-password requests waiting for the background worker (B13). A request that arrives when the
    /// queue is full is dropped with a warning; the caller still gets 204. At least 1.
    /// </summary>
    public int QueueCapacity { get; set; } = 100;
}
