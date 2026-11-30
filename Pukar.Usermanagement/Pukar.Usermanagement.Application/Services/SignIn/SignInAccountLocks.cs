namespace Pukar.Usermanagement.Application.Services.SignIn;

/// <summary>
/// Striped async locks that serialise the read-modify-write of one account's lockout fields (B13), so parallel
/// failed sign-ins can never lose an update. One process only (assumption A1: one EMS.API instance); more than
/// one instance would need an atomic SQL update instead. Singleton.
/// </summary>
public sealed class SignInAccountLocks : IDisposable
{
    /// <summary>Number of stripes. Two accounts may share a stripe; that only makes them wait for each other briefly.</summary>
    public const int StripeCount = 64;

    private readonly SemaphoreSlim[] _stripes = Enumerable.Range(0, StripeCount).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    /// <summary>Waits for the lock for <paramref name="accountKey"/>; dispose the result to release it.</summary>
    public async Task<IDisposable> AcquireAsync(string accountKey, CancellationToken cancellationToken)
    {
        var stripe = _stripes[(StringComparer.Ordinal.GetHashCode(accountKey) & int.MaxValue) % StripeCount];
        await stripe.WaitAsync(cancellationToken);
        return new Releaser(stripe);
    }

    public void Dispose()
    {
        foreach (var stripe in _stripes)
            stripe.Dispose();
    }

    private sealed class Releaser : IDisposable
    {
        private SemaphoreSlim? _stripe;

        public Releaser(SemaphoreSlim stripe)
        {
            _stripe = stripe;
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref _stripe, null)?.Release();
        }
    }
}
