using Pukar.Usermanagement.Application.Services.Auth;

namespace EMS.API.IntegrationTests.Harness;

/// <summary>Wraps the API's real forgot-password queue and counts what was queued (B13).</summary>
internal sealed class CountingPasswordResetQueue : IPasswordResetRequestQueue
{
    private readonly IPasswordResetRequestQueue _inner;
    private int _enqueued;

    public CountingPasswordResetQueue(IPasswordResetRequestQueue inner)
    {
        _inner = inner;
    }

    /// <summary>Items accepted by the queue so far.</summary>
    public int EnqueuedCount => Volatile.Read(ref _enqueued);

    public int PendingCount => _inner.PendingCount;

    public bool TryEnqueue(string normalizedEmail)
    {
        var accepted = _inner.TryEnqueue(normalizedEmail);
        if (accepted)
            Interlocked.Increment(ref _enqueued);
        return accepted;
    }

    public ValueTask<string> DequeueAsync(CancellationToken cancellationToken) => _inner.DequeueAsync(cancellationToken);

    public void MarkProcessed() => _inner.MarkProcessed();
}
