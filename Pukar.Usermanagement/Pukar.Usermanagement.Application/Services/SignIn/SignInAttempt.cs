using Pukar.Usermanagement.Application.Options;

namespace Pukar.Usermanagement.Application.Services.SignIn;

/// <summary>
/// One running sign-in attempt and the tier-1 slot it holds (if any). The slot is settled exactly once: as a
/// failure, or given back. Disposing an unsettled attempt gives the slot back, so an exception never leaks a slot.
/// </summary>
public sealed class SignInAttempt : IDisposable
{
    private readonly ISignInAttemptStore? _store;
    private readonly FixedWindowLimitOptions? _limit;
    private bool _settled;

    internal SignInAttempt(ISignInAttemptStore? store, string? emailKey, string address, FixedWindowLimitOptions? limit)
    {
        _store = store;
        EmailKey = emailKey;
        Address = address;
        _limit = limit;
        _settled = store is null;
    }

    /// <summary>The <see cref="Helpers.AuthEmailKey"/> of the email, or null for a blank or over-long email.</summary>
    public string? EmailKey { get; }

    /// <summary>The client address the attempt came from.</summary>
    public string Address { get; }

    internal void RecordFailure(DateTime nowUtc)
    {
        if (_settled)
            return;

        _settled = true;
        _store!.RecordFailure(EmailKey!, Address, _limit!, nowUtc);
    }

    internal void Release()
    {
        if (_settled)
            return;

        _settled = true;
        _store!.Release(EmailKey!, Address);
    }

    public void Dispose() => Release();
}
