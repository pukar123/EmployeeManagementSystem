using Pukar.Shared;
using Pukar.Usermanagement.Application.Helpers;

namespace Pukar.Usermanagement.UnitTests.Application.SignIn;

/// <summary>
/// B13 round 2 (test report F1, review C1): the account lookup and every limiter key use one canonical email form,
/// so spellings that reach the same account (case, dotless ı, long ſ, full-width letters) share one counter.
/// </summary>
[TestFixture]
public sealed class EmailCanonicalFormTests
{
    private static readonly string[] AdminVariants =
    [
        "admin@localhost",
        "ADMIN@LOCALHOST",
        "  Admin@LocalHost ",
        "admın@localhost",          // dotless ı
        "admin@localhoſt",          // long ſ
        "admın@localhoſt",     // both
        "ａｄｍｉｎ@localhost", // full-width ａｄｍｉｎ
        "Ａdmin@LOCALHOST",          // full-width capital Ａ, mixed case
    ];

    [Test]
    public void B13_R2_EveryVariant_HasTheSameCanonicalForm_AsTheStoredNormalizedEmail()
    {
        Assert.That(AdminVariants.Select(EmailNormalizer.Normalize), Is.All.EqualTo("ADMIN@LOCALHOST"));
    }

    [Test]
    public void B13_R2_EveryVariant_SharesOneLimiterKey()
    {
        var keys = AdminVariants.Select(AuthEmailKey.For).Distinct().ToList();

        Assert.That(keys, Has.Count.EqualTo(1));
        Assert.That(keys[0], Is.Not.Null);
    }

    [Test]
    public void B13_R2_AsciiEmails_AreNormalisedExactlyAsBefore()
    {
        // Stored NormalizedEmail values were trim + ToUpperInvariant; for ASCII the canonical form is identical.
        foreach (var email in new[] { "person@example.com", " Mixed.Case@Ems-Tests.invalid ", "a+b_c-d@x.io" })
            Assert.That(EmailNormalizer.Normalize(email), Is.EqualTo(email.Trim().ToUpperInvariant()), email);
    }

    [Test]
    public void B13_R2_InvalidUnicode_DoesNotThrow()
    {
        Assert.That(EmailNormalizer.Normalize("a\uD800b@x.io"), Is.EqualTo("A\uD800B@X.IO"));
        Assert.That(AuthEmailKey.For("a\uD800b@x.io"), Has.Length.EqualTo(64));
    }
}
