using System.Security.Cryptography;
using System.Text;

namespace Pukar.Usermanagement.Application.Helpers;

/// <summary>
/// The in-memory key for an email in the auth limits and the sign-in lockout store: SHA-256 hex (upper case,
/// 64 characters) of the trimmed, lower-cased email. Raw emails are never used as keys or logged.
/// </summary>
public static class AuthEmailKey
{
    /// <summary>Longest email that gets a key (the RFC 5321 path limit is 320 characters).</summary>
    public const int MaxEmailLength = 320;

    /// <summary>
    /// The key for <paramref name="email"/>, or null when the email is blank or longer than
    /// <see cref="MaxEmailLength"/>, which means "keep no counter for this email".
    /// </summary>
    public static string? For(string? email)
    {
        if (email is null)
            return null;

        var normalized = email.Trim().ToLowerInvariant();
        if (normalized.Length == 0 || normalized.Length > MaxEmailLength)
            return null;

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
    }
}
