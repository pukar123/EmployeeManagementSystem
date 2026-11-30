using System.Threading.Channels;
using Microsoft.Extensions.Options;
using Pukar.Usermanagement.Application.Options;
using Pukar.Usermanagement.Application.Services.Auth;

namespace Pukar.Usermanagement.Infrastructure.Services;

/// <summary>
/// <see cref="IPasswordResetRequestQueue"/> on a bounded channel (<see cref="PasswordResetOptions.QueueCapacity"/>).
/// A full queue drops the new request instead of waiting, so the HTTP request never blocks.
/// </summary>
public sealed class PasswordResetRequestQueue : IPasswordResetRequestQueue
{
    private readonly Channel<string> _channel;
    private int _pending;

    public PasswordResetRequestQueue(IOptions<PasswordResetOptions> options)
    {
        _channel = Channel.CreateBounded<string>(new BoundedChannelOptions(Math.Max(1, options.Value.QueueCapacity))
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
        });
    }

    public int PendingCount => Volatile.Read(ref _pending);

    public bool TryEnqueue(string normalizedEmail)
    {
        // Counted before writing so a waiting helper never sees zero while an item is on its way to the worker.
        Interlocked.Increment(ref _pending);
        if (_channel.Writer.TryWrite(normalizedEmail))
            return true;

        Interlocked.Decrement(ref _pending);
        return false;
    }

    public ValueTask<string> DequeueAsync(CancellationToken cancellationToken)
        => _channel.Reader.ReadAsync(cancellationToken);

    public void MarkProcessed()
    {
        if (Interlocked.Decrement(ref _pending) < 0)
            Interlocked.Exchange(ref _pending, 0);
    }
}
