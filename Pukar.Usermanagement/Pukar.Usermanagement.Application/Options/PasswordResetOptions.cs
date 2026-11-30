namespace Pukar.Usermanagement.Application.Options;

public sealed class PasswordResetOptions
{
    public const string SectionName = "PasswordReset";

    public int TokenExpirationMinutes { get; set; } = 30;

    public int RequestCooldownSeconds { get; set; } = 60;

    /// <summary>
    /// Most reset emails one account (one inbox) is sent per hour, whatever address the requests come from (B13 round 2;
    /// restores B05's cross-address cap). Checked silently by the background worker, so the request still answers 204
    /// at once and the answer never shows whether the email exists. At least 1.
    /// </summary>
    public int MaxEmailsPerHour { get; set; } = 3;

    /// <summary>
    /// Most forgot-password requests waiting for the background worker (B13). A request that arrives when the
    /// queue is full is dropped with a warning; the caller still gets 204. At least 1.
    /// </summary>
    public int QueueCapacity { get; set; } = 100;
}
