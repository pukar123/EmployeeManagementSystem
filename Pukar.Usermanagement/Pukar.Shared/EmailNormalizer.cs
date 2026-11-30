using System.Text;

namespace Pukar.Shared;

/// <summary>
/// The one canonical form of an email, used for the stored <c>NormalizedEmail</c>, every lookup and (B13) every
/// sign-in and password-reset limiter key: trimmed, Unicode NFKC-normalised, then upper-cased with the invariant culture
/// (and NFKC again, so the result is stable). This folds the spellings that the lookup treats as the same email into one
/// form: case (<c>a</c>/<c>A</c>), dotless <c>ı</c> (folded to <c>I</c>), long <c>ſ</c> (NFKC gives <c>s</c>),
/// full-width letters (<c>ａ</c> → <c>a</c>) and other compatibility characters.
/// For ASCII emails the result is the same as before B13 (trim and upper-case), so stored values do not change.
/// </summary>
public static class EmailNormalizer
{
    public static string Normalize(string email)
    {
        var trimmed = email.Trim();
        try
        {
            // .NET's invariant upper-casing leaves dotless ı (U+0131) as it is, although Unicode upper-cases it to I;
            // fold it explicitly so "admın" and "admin" are one email.
            var folded = trimmed.Normalize(NormalizationForm.FormKC).Replace('\u0131', 'i').ToUpperInvariant();
            return folded.Normalize(NormalizationForm.FormKC);
        }
        catch (ArgumentException)
        {
            // Text that is not valid Unicode (e.g. a lone surrogate) cannot be normalised. No real email contains it,
            // so the plain upper-cased form is enough; it can never match a stored account.
            return trimmed.ToUpperInvariant();
        }
    }
}
