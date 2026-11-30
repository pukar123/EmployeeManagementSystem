using Pukar.Usermanagement.Infrastructure.Services;

namespace Pukar.Usermanagement.UnitTests.Infrastructure;

[TestFixture]
public sealed class BcryptPasswordHasherTests
{
    [Test]
    public void VerifyPassword_WithMalformedHash_ReturnsFalse()
    {
        var hasher = new BcryptPasswordHasher();

        var result = hasher.VerifyPassword("Password123!", "legacy-password-hash");

        Assert.That(result, Is.False);
    }

    [Test]
    public void B13_U14_DummyHash_IsAValidBcryptHashWithTheSameWorkFactor_MadeOnce()
    {
        var hasher = new BcryptPasswordHasher();

        var dummy = hasher.DummyHash;
        var real = hasher.HashPassword("Password123!");

        Assert.That(hasher.DummyHash, Is.SameAs(dummy), "made once per hasher (one hasher per process)");
        Assert.That(dummy, Does.StartWith("$2"));
        Assert.That(dummy.Split('$')[2], Is.EqualTo(real.Split('$')[2]), "same work factor as real hashes");
        Assert.That(hasher.VerifyPassword("Password123!", dummy), Is.False);
        Assert.That(hasher.VerifyPassword("anything", dummy), Is.False);
    }
}
