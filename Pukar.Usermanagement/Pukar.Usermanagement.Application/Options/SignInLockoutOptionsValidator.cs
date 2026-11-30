using Microsoft.Extensions.Options;

namespace Pukar.Usermanagement.Application.Options;

/// <summary>
/// Checks every <see cref="SignInLockoutOptions"/> value at start-up, and the rule that one address can never
/// lock an account on its own: when both the per-(email, address) limit and the account lockout are on,
/// <c>AccountThreshold</c> must be greater than
/// <c>SignInPerEmail.PermitLimit × (ceil(CountingWindowSeconds ÷ SignInPerEmail.WindowSeconds) + 1)</c>,
/// the most failures one address can make in one counting window.
/// </summary>
public sealed class SignInLockoutOptionsValidator : IValidateOptions<SignInLockoutOptions>
{
    private readonly IOptions<AuthRateLimitingOptions> _rateLimiting;

    public SignInLockoutOptionsValidator(IOptions<AuthRateLimitingOptions> rateLimiting)
    {
        _rateLimiting = rateLimiting;
    }

    public ValidateOptionsResult Validate(string? name, SignInLockoutOptions options)
    {
        const string prefix = SignInLockoutOptions.SectionName;
        var failures = new List<string>();

        if (options.AccountThreshold < 2)
            failures.Add($"{prefix}:AccountThreshold must be at least 2 (was {options.AccountThreshold}).");

        if (options.CountingWindowSeconds < 1)
            failures.Add($"{prefix}:CountingWindowSeconds must be at least 1 (was {options.CountingWindowSeconds}).");

        if (options.BaseLockoutSeconds < 1)
            failures.Add($"{prefix}:BaseLockoutSeconds must be at least 1 (was {options.BaseLockoutSeconds}).");

        if (options.GrowthFactor < 1 || options.GrowthFactor > SignInLockoutOptions.MaxGrowthFactor)
            failures.Add($"{prefix}:GrowthFactor must be from 1 to {SignInLockoutOptions.MaxGrowthFactor} (was {options.GrowthFactor}).");

        if (options.MaxLockoutSeconds < options.BaseLockoutSeconds || options.MaxLockoutSeconds > SignInLockoutOptions.MaxLockoutSecondsLimit)
            failures.Add(
                $"{prefix}:MaxLockoutSeconds must be at least {prefix}:BaseLockoutSeconds ({options.BaseLockoutSeconds}) " +
                $"and at most {SignInLockoutOptions.MaxLockoutSecondsLimit} (was {options.MaxLockoutSeconds}).");

        if (options.ShadowMaxEntries < SignInLockoutOptions.MinShadowMaxEntries)
            failures.Add($"{prefix}:ShadowMaxEntries must be at least {SignInLockoutOptions.MinShadowMaxEntries} (was {options.ShadowMaxEntries}).");

        if (failures.Count == 0)
            AddSingleAddressRuleFailure(options, _rateLimiting.Value, failures);

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    /// <summary>The most failed sign-ins one address can make for one email in one counting window.</summary>
    public static long MostFailuresFromOneAddress(SignInLockoutOptions lockout, FixedWindowLimitOptions perEmail)
    {
        // A counting window can overlap one more per-address window than fits in it.
        var windows = (long)Math.Ceiling(lockout.CountingWindowSeconds / (double)perEmail.WindowSeconds) + 1;
        return perEmail.PermitLimit * windows;
    }

    private static void AddSingleAddressRuleFailure(
        SignInLockoutOptions lockout,
        AuthRateLimitingOptions rateLimiting,
        List<string> failures)
    {
        var perEmail = rateLimiting.SignInPerEmail;
        if (!lockout.Enabled || !rateLimiting.Enabled || perEmail is null || perEmail.PermitLimit < 1 || perEmail.WindowSeconds < 1)
            return;

        var mostFromOneAddress = MostFailuresFromOneAddress(lockout, perEmail);
        if (lockout.AccountThreshold > mostFromOneAddress)
            return;

        failures.Add(
            $"{SignInLockoutOptions.SectionName}:AccountThreshold ({lockout.AccountThreshold}) must be greater than " +
            $"{AuthRateLimitingOptions.SectionName}:SignInPerEmail:PermitLimit × (ceil({SignInLockoutOptions.SectionName}:CountingWindowSeconds ÷ " +
            $"{AuthRateLimitingOptions.SectionName}:SignInPerEmail:WindowSeconds) + 1) = {mostFromOneAddress}, " +
            "so that one address can never lock an account on its own.");
    }
}
