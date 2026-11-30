using System.Security.Cryptography;
using System.Text;
using Pukar.Shared;

namespace Pukar.Usermanagement.Application.Helpers;

/// <summary>
/// The in-memory key for an email in the auth limits and the sign-in lockout store: SHA-256 hex (upper case,
/// 64 characters) of the canonical email (<see cref="EmailNormalizer.Normalize"/>, the same form the account lookup uses),
/// so every spelling that reaches one account shares one key (B13 round 2). Raw emails are never used as keys or logged.
/// </summary>
public static class AuthEmailKey
{
    /// <summary>Longest email that gets a key (the RFC 5321 path limit is 320 characters).</summary>
    public const int MaxEmailLength = 320;

    /// <summary>
    /// The key for <paramref name="email"/>, or null when the email is blank or (in canonical form) longer than
    /// <see cref="MaxEmailLength"/>, which means "keep no counter for this email".
    /// </summary>
    public static string? For(string? email)
    {
        if (email is null || email.Length > MaxEmailLength * 4)
            return null;

        var canonical = EmailNormalizer.Normalize(email);
        if (canonical.Length == 0 || canonical.Length > MaxEmailLength)
            return null;

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }
}
