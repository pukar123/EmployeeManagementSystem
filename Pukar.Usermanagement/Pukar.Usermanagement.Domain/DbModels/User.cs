namespace Pukar.Usermanagement.Domain.DbModels;

public class User
{
    public int Id { get; set; }

    /// <summary>Original email as entered (display).</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>Upper-invariant email for unique lookup.</summary>
    public string NormalizedEmail { get; set; } = string.Empty;

    public string PasswordHash { get; set; } = string.Empty;

    public string? UserName { get; set; }

    public bool IsActive { get; set; } = true;

    public bool MustChangePassword { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? LastLoginAtUtc { get; set; }

    /// <summary>Failed sign-ins in the current counting window (B13).</summary>
    public int FailedSignInCount { get; set; }

    /// <summary>Start of the current failed sign-in counting window, or null when no window is open.</summary>
    public DateTime? FailedSignInWindowStartUtc { get; set; }

    /// <summary>Most recent failed sign-in. History for support only; not used in lockout decisions.</summary>
    public DateTime? LastFailedSignInAtUtc { get; set; }

    /// <summary>Lockouts since the last successful sign-in or password reset (drives the lockout length).</summary>
    public int LockoutCount { get; set; }

    /// <summary>The account is locked for new password sign-ins while the current time is before this value.</summary>
    public DateTime? LockoutEndUtc { get; set; }

    public ICollection<RefreshToken> RefreshTokens { get; set; } = new List<RefreshToken>();

    public ICollection<UserRole> UserRoles { get; set; } = new List<UserRole>();
}

