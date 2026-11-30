namespace Pukar.Usermanagement.Application.Services.SignIn;

/// <summary>What recording one failed sign-in did.</summary>
/// <param name="State">The new state to store.</param>
/// <param name="LockoutStarted">True when this failure started a lockout.</param>
/// <param name="LockoutLength">The length of the lockout that started (zero when none did).</param>
public sealed record SignInLockoutResult(SignInLockoutState State, bool LockoutStarted, TimeSpan LockoutLength);
