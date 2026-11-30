using Pukar.Usermanagement.Application.Services.Email;

namespace EMS.API.IntegrationTests.Harness;

/// <summary>
/// Test email sender with a gate (B13): while the gate is closed, sending waits until it opens, like a slow SMTP
/// server. Records every message it was asked to send. Open by default.
/// </summary>
internal sealed class GatedEmailSender : IEmailSender
{
    private readonly object _gate = new();
    private TaskCompletionSource _open = NewOpenGate();
    private int _sendCount;

    /// <summary>Messages the API started to send (counted before the gate).</summary>
    public int SendCount => Volatile.Read(ref _sendCount);

    public void Close()
    {
        lock (_gate)
        {
            if (_open.Task.IsCompleted)
                _open = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }

    public void Open()
    {
        lock (_gate)
            _open.TrySetResult();
    }

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _sendCount);
        Task gate;
        lock (_gate)
            gate = _open.Task;
        await gate.WaitAsync(cancellationToken);
    }

    private static TaskCompletionSource NewOpenGate()
    {
        var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.SetResult();
        return source;
    }
}
