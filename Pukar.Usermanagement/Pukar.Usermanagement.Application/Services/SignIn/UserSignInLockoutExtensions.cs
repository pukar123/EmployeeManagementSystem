using Pukar.Usermanagement.Domain.DbModels;

namespace Pukar.Usermanagement.Application.Services.SignIn;

/// <summary>Moves the lockout fields between a <see cref="User"/> row and a <see cref="SignInLockoutState"/>.</summary>
public static class UserSignInLockoutExtensions
{
    public static SignInLockoutState ToSignInLockoutState(this User user)
        => new(user.FailedSignInCount, user.FailedSignInWindowStartUtc, user.LockoutCount, user.LockoutEndUtc);

    public static void ApplySignInLockoutState(this User user, SignInLockoutState state)
    {
        user.FailedSignInCount = state.FailedSignInCount;
        user.FailedSignInWindowStartUtc = state.FailedSignInWindowStartUtc;
        user.LockoutCount = state.LockoutCount;
        user.LockoutEndUtc = state.LockoutEndUtc;
    }

    /// <summary>
    /// Clears the four lockout fields (after a successful sign-in or a password reset). Keeps
    /// <see cref="User.LastFailedSignInAtUtc"/>, which is history. The caller saves.
    /// </summary>
    public static void ResetSignInLockout(this User user)
        => user.ApplySignInLockoutState(SignInLockoutState.Empty);
}
