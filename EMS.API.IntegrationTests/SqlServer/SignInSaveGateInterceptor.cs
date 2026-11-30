using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Pukar.Usermanagement.Domain.DbModels;

namespace EMS.API.IntegrationTests.SqlServer;

/// <summary>
/// Test-only <c>UserManagementDbContext</c> interceptor (B13_S4). While armed it records, in order, the start and end
/// of every save that changes a user row, and holds the <b>first</b> such save on a gate until <see cref="Release"/>,
/// so a second sign-in failure for the same user can be started while the first one's save is in flight. If the
/// lockout update were not serialised, the second save would start (and read the old count) before the first ended.
/// </summary>
public sealed class SignInSaveGateInterceptor : SaveChangesInterceptor
{
    private readonly object _gate = new();
    private readonly List<string> _events = [];
    private readonly ConcurrentDictionary<DbContext, int> _saveNumbers = new();
    private TaskCompletionSource _holding = NewSource();
    private TaskCompletionSource _released = NewSource();
    private bool _armed;
    private int _saveCount;

    /// <summary>What happened while armed, oldest first, e.g. "save 1 start", "save 1 end".</summary>
    public IReadOnlyList<string> Events
    {
        get
        {
            lock (_gate)
                return _events.ToList();
        }
    }

    /// <summary>Starts recording and holds the next user save.</summary>
    public void Arm()
    {
        lock (_gate)
        {
            _events.Clear();
            _saveNumbers.Clear();
            _saveCount = 0;
            _holding = NewSource();
            _released = NewSource();
            _armed = true;
        }
    }

    /// <summary>Lets the held save continue and stops recording new saves after the ones already counted.</summary>
    public void Release()
    {
        lock (_gate)
            _released.TrySetResult();
    }

    /// <summary>Stops recording.</summary>
    public void Disarm()
    {
        lock (_gate)
        {
            _armed = false;
            _released.TrySetResult();
        }
    }

    /// <summary>Waits until the first save is being held.</summary>
    public Task WaitUntilHoldingAsync(TimeSpan timeout)
    {
        Task holding;
        lock (_gate)
            holding = _holding.Task;
        return holding.WaitAsync(timeout);
    }

    /// <summary>Waits up to <paramref name="timeout"/> for <paramref name="count"/> saves to have started.</summary>
    public async Task<bool> WaitForSaveStartsAsync(int count, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (Volatile.Read(ref _saveCount) >= count)
                return true;
            await Task.Delay(TimeSpan.FromMilliseconds(20));
        }

        return Volatile.Read(ref _saveCount) >= count;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        var context = eventData.Context;
        if (context is null || !context.ChangeTracker.Entries<User>().Any(e => e.State == EntityState.Modified))
            return result;

        Task? waitFor = null;
        lock (_gate)
        {
            if (!_armed)
                return result;

            var number = ++_saveCount;
            _saveNumbers[context] = number;
            _events.Add($"save {number} start");
            if (number == 1)
            {
                _holding.TrySetResult();
                waitFor = _released.Task;
            }
        }

        if (waitFor is not null)
            await waitFor.WaitAsync(TimeSpan.FromSeconds(60), cancellationToken);

        return result;
    }

    public override ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context is { } context && _saveNumbers.TryRemove(context, out var number))
        {
            lock (_gate)
                _events.Add($"save {number} end");
        }

        return ValueTask.FromResult(result);
    }

    private static TaskCompletionSource NewSource() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
