using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Pukar.Usermanagement.API.RateLimiting;
using Pukar.Usermanagement.Application.Options;

namespace Pukar.Usermanagement.UnitTests.Api;

/// <summary>
/// B05 review C1: per-email counters are keyed on a fixed-length hash, and blank or over-long emails
/// get no counter, so a caller cannot make the server hold large keys.
/// </summary>
[TestFixture]
public sealed class AuthEmailRateLimiterTests
{
    // B13 round 2: the key is built from the canonical email (the account lookup's form, upper case), not a
    // separate lower-cased form, so every spelling that reaches one account shares one key.
    [Test]
    public void PartitionKey_IsTheSha256HexOfTheCanonicalEmail()
    {
        var expected = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("PERSON@EXAMPLE.COM")));

        var key = AuthEmailRateLimiter.PartitionKeyFor("  Person@Example.COM ");

        Assert.That(key, Is.EqualTo(expected));
        Assert.That(key, Has.Length.EqualTo(64));
        Assert.That(key, Does.Not.Contain("person"), "The raw email must never be the key.");
    }

    [Test]
    public void PartitionKey_IsTheSameForCaseAndSpaceVariants()
    {
        Assert.That(
            AuthEmailRateLimiter.PartitionKeyFor("A@X.com"),
            Is.EqualTo(AuthEmailRateLimiter.PartitionKeyFor(" a@x.com ")));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void PartitionKey_IsNullForABlankEmail(string? email)
    {
        Assert.That(AuthEmailRateLimiter.PartitionKeyFor(email), Is.Null);
    }

    [Test]
    public void PartitionKey_IsNullForAnEmailLongerThan320Characters()
    {
        var tooLong = new string('a', 321 - "@x.io".Length) + "@x.io";
        var longest = new string('a', 320 - "@x.io".Length) + "@x.io";

        Assert.That(tooLong, Has.Length.EqualTo(321));
        Assert.That(AuthEmailRateLimiter.PartitionKeyFor(tooLong), Is.Null);
        Assert.That(AuthEmailRateLimiter.PartitionKeyFor(new string('a', 1_000_000)), Is.Null);
        Assert.That(AuthEmailRateLimiter.PartitionKeyFor(longest), Has.Length.EqualTo(64));
    }

    [Test]
    public void Limiter_CountsPerHashedKey()
    {
        using var limiter = new AuthEmailRateLimiter(Options.Create(new AuthRateLimitingOptions
        {
            ForgotPasswordPerEmail = FixedWindowLimitOptions.Of(2, 300),
        }));
        var key = AuthEmailRateLimiter.PartitionKeyFor("a@x.com")!;
        var other = AuthEmailRateLimiter.PartitionKeyFor("b@x.com")!;

        using var first = limiter.AttemptAcquire(AuthRateLimitPolicies.ForgotPasswordEmail, key);
        using var second = limiter.AttemptAcquire(AuthRateLimitPolicies.ForgotPasswordEmail, AuthEmailRateLimiter.PartitionKeyFor(" A@X.COM ")!);
        using var third = limiter.AttemptAcquire(AuthRateLimitPolicies.ForgotPasswordEmail, key);
        using var otherFirst = limiter.AttemptAcquire(AuthRateLimitPolicies.ForgotPasswordEmail, other);

        Assert.That(first.IsAcquired, Is.True);
        Assert.That(second.IsAcquired, Is.True);
        Assert.That(third.IsAcquired, Is.False);
        Assert.That(otherFirst.IsAcquired, Is.True);
    }

    [Test]
    public void B13_PartitionKeyWithAddress_SeparatesAddresses_AndKeepsTheEmailHash()
    {
        var fromA = AuthEmailRateLimiter.PartitionKeyFor(" A@X.com ", "10.0.0.1");
        var fromB = AuthEmailRateLimiter.PartitionKeyFor("a@x.com", "10.0.0.2");

        Assert.That(fromA, Is.EqualTo(AuthEmailRateLimiter.PartitionKeyFor("a@x.com") + "|10.0.0.1"));
        Assert.That(fromA, Is.Not.EqualTo(fromB));
        Assert.That(AuthEmailRateLimiter.PartitionKeyFor("   ", "10.0.0.1"), Is.Null);
    }
}
