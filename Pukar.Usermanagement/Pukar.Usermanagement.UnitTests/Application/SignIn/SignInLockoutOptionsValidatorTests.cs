using Microsoft.Extensions.Options;
using Pukar.Usermanagement.Application.Options;

namespace Pukar.Usermanagement.UnitTests.Application.SignIn;

/// <summary>B13 U5: every lockout setting is checked at start-up, and so is the single-address rule (S10).</summary>
[TestFixture]
public sealed class SignInLockoutOptionsValidatorTests
{
    [Test]
    public void B13_U5_DefaultsAreValid_AndMatchTheDocumentedValues()
    {
        var options = new SignInLockoutOptions();

        var result = Validate(options);

        Assert.That(result.Succeeded, Is.True, result.FailureMessage);
        Assert.Multiple(() =>
        {
            Assert.That(options.Enabled, Is.True);
            Assert.That(options.AccountThreshold, Is.EqualTo(15));
            Assert.That(options.CountingWindowSeconds, Is.EqualTo(900));
            Assert.That(options.BaseLockoutSeconds, Is.EqualTo(60));
            Assert.That(options.GrowthFactor, Is.EqualTo(2));
            Assert.That(options.MaxLockoutSeconds, Is.EqualTo(900));
            Assert.That(options.ShadowMaxEntries, Is.EqualTo(10_000));
            Assert.That(new PasswordResetOptions().QueueCapacity, Is.EqualTo(100));
            Assert.That(new PasswordResetOptions().MaxEmailsPerHour, Is.EqualTo(3));
        });
    }

    private static IEnumerable<TestCaseData> OutOfRange()
    {
        yield return new TestCaseData(new SignInLockoutOptions { AccountThreshold = 1 }, "SignInLockout:AccountThreshold").SetName("B13_U5 AccountThreshold below 2");
        yield return new TestCaseData(new SignInLockoutOptions { CountingWindowSeconds = 0 }, "SignInLockout:CountingWindowSeconds").SetName("B13_U5 CountingWindowSeconds below 1");
        yield return new TestCaseData(new SignInLockoutOptions { BaseLockoutSeconds = 0 }, "SignInLockout:BaseLockoutSeconds").SetName("B13_U5 BaseLockoutSeconds below 1");
        yield return new TestCaseData(new SignInLockoutOptions { GrowthFactor = 0 }, "SignInLockout:GrowthFactor").SetName("B13_U5 GrowthFactor below 1");
        yield return new TestCaseData(new SignInLockoutOptions { GrowthFactor = 11 }, "SignInLockout:GrowthFactor").SetName("B13_U5 GrowthFactor above 10");
        yield return new TestCaseData(new SignInLockoutOptions { MaxLockoutSeconds = 59 }, "SignInLockout:MaxLockoutSeconds").SetName("B13_U5 MaxLockoutSeconds below base");
        yield return new TestCaseData(new SignInLockoutOptions { MaxLockoutSeconds = 86_401 }, "SignInLockout:MaxLockoutSeconds").SetName("B13_U5 MaxLockoutSeconds above one day");
        yield return new TestCaseData(new SignInLockoutOptions { ShadowMaxEntries = 99 }, "SignInLockout:ShadowMaxEntries").SetName("B13_U5 ShadowMaxEntries below 100");
    }

    [TestCaseSource(nameof(OutOfRange))]
    public void B13_U5_OutOfRangeValue_FailsNamingTheSetting(SignInLockoutOptions options, string settingName)
    {
        var result = Validate(options);

        Assert.That(result.Failed, Is.True);
        Assert.That(result.FailureMessage, Does.Contain(settingName));
    }

    [Test]
    public void B13_U5_SingleAddressRule_FailsAtTheBoundary_AndPassesAboveIt()
    {
        // Defaults: 5 failures per 900 s per (email, address), counting window 900 s -> 5 × (1 + 1) = 10.
        var atBoundary = Validate(new SignInLockoutOptions { AccountThreshold = 10 });
        var aboveBoundary = Validate(new SignInLockoutOptions { AccountThreshold = 11 });

        Assert.That(atBoundary.Failed, Is.True);
        Assert.That(atBoundary.FailureMessage, Does.Contain("SignInLockout:AccountThreshold"));
        Assert.That(atBoundary.FailureMessage, Does.Contain("AuthRateLimiting:SignInPerEmail:PermitLimit"));
        Assert.That(aboveBoundary.Succeeded, Is.True, aboveBoundary.FailureMessage);
    }

    [Test]
    public void B13_U5_SingleAddressRule_UsesTheNumberOfOverlappingWindows()
    {
        // B05's old 300 s window: 5 × (ceil(900 / 300) + 1) = 20, so the default threshold of 15 is refused.
        var rateLimiting = new AuthRateLimitingOptions { SignInPerEmail = FixedWindowLimitOptions.Of(5, 300) };

        var result = Validate(new SignInLockoutOptions(), rateLimiting);

        Assert.That(result.Failed, Is.True);
        Assert.That(result.FailureMessage, Does.Contain("= 20"));
    }

    [Test]
    public void B13_U5_SingleAddressRule_IsSkippedWhenEitherTierIsOff()
    {
        var tightRateLimit = new AuthRateLimitingOptions { SignInPerEmail = FixedWindowLimitOptions.Of(100, 60) };

        Assert.That(Validate(new SignInLockoutOptions { Enabled = false }, tightRateLimit).Succeeded, Is.True);
        tightRateLimit.Enabled = false;
        Assert.That(Validate(new SignInLockoutOptions(), tightRateLimit).Succeeded, Is.True);
    }

    [Test]
    public void B13_U5_QueueCapacityBelowOne_FailsNamingTheSetting()
    {
        var result = new PasswordResetOptionsValidator().Validate(null, new PasswordResetOptions { QueueCapacity = 0 });

        Assert.That(result.Failed, Is.True);
        Assert.That(result.FailureMessage, Does.Contain("PasswordReset:QueueCapacity"));
        var cap = new PasswordResetOptionsValidator().Validate(null, new PasswordResetOptions { MaxEmailsPerHour = 0 });
        Assert.That(cap.FailureMessage, Does.Contain("PasswordReset:MaxEmailsPerHour"));
    }

    private static ValidateOptionsResult Validate(SignInLockoutOptions options, AuthRateLimitingOptions? rateLimiting = null)
        => new SignInLockoutOptionsValidator(Options.Create(rateLimiting ?? new AuthRateLimitingOptions())).Validate(null, options);
}
