namespace Pukar.Usermanagement.Application.Services.Auth;

/// <summary>
/// Bounded in-memory queue of forgot-password requests (B13). The request only normalises the email and queues it,
/// so it takes the same time whether or not the email has an account; a background worker does the lookup, token and
/// email. Requests still waiting are lost if the process restarts (the person simply asks again). Singleton.
/// </summary>
public interface IPasswordResetRequestQueue
{
    /// <summary>Queues a normalised email. Returns false (and drops it) when the queue is full.</summary>
    bool TryEnqueue(string normalizedEmail);

    /// <summary>Waits for the next queued email.</summary>
    ValueTask<string> DequeueAsync(CancellationToken cancellationToken);

    /// <summary>Called by the worker when it has finished with an item it dequeued.</summary>
    void MarkProcessed();

    /// <summary>Items queued or being processed.</summary>
    int PendingCount { get; }
}
