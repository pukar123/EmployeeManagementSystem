using EMS.Domain.DbModels;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EMS.API.IntegrationTests.SqlServer;

/// <summary>
/// Test-only <c>AppDbContext</c> interceptor (B17 L-S9, in the style of <see cref="SignInSaveGateInterceptor"/>). While
/// armed for one balance it holds every save that modifies that balance until <c>parties</c> such saves have arrived,
/// then lets them all go at once. Each request has therefore read the balance (and its row version) before any of
/// them saves, which is the real race two approvals on the same balance can have. It disarms itself once released.
/// </summary>
public sealed class LeaveBalanceSaveBarrierInterceptor : SaveChangesInterceptor
{
    private static readonly TimeSpan HoldLimit = TimeSpan.FromSeconds(60);

    private readonly object _gate = new();
    private int? _balanceId;
    private int? _runId;
    private int _parties;
    private int _arrived;
    private TaskCompletionSource _released = NewSource();

    /// <summary>Holds the next <paramref name="parties"/> saves that modify balance <paramref name="balanceId"/>.</summary>
    public void Arm(int balanceId, int parties)
    {
        lock (_gate)
        {
            _balanceId = balanceId;
            _runId = null;
            _parties = parties;
            _arrived = 0;
            _released = NewSource();
        }
    }

    /// <summary>
    /// B19 round 2: holds the next <paramref name="parties"/> saves that modify accrual run <paramref name="runId"/> (a void,
    /// or a catch-up written into the run), so each has read the run before any of them saves.
    /// </summary>
    public void ArmRun(int runId, int parties)
    {
        lock (_gate)
        {
            _balanceId = null;
            _runId = runId;
            _parties = parties;
            _arrived = 0;
            _released = NewSource();
        }
    }

    /// <summary>How many held saves have arrived since <see cref="Arm"/>.</summary>
    public int Arrived
    {
        get
        {
            lock (_gate)
                return _arrived;
        }
    }

    /// <summary>Releases anything still held and stops holding saves.</summary>
    public void Disarm()
    {
        lock (_gate)
        {
            _balanceId = null;
            _runId = null;
            _released.TrySetResult();
        }
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Task? waitFor = null;
        lock (_gate)
        {
            var balanceId = _balanceId;
            var runId = _runId;
            if (eventData.Context is { } context &&
                ((balanceId is not null && context.ChangeTracker.Entries<LeaveBalance>()
                     .Any(entry => entry.State == EntityState.Modified && entry.Entity.Id == balanceId.Value)) ||
                 (runId is not null && context.ChangeTracker.Entries<LeaveAccrualRun>()
                     .Any(entry => entry.State == EntityState.Modified && entry.Entity.Id == runId.Value))))
            {
                _arrived++;
                waitFor = _released.Task;
                if (_arrived >= _parties)
                {
                    _balanceId = null;
                    _runId = null;
                    _released.TrySetResult();
                }
            }
        }

        if (waitFor is not null)
            await waitFor.WaitAsync(HoldLimit, cancellationToken);

        return result;
    }

    private static TaskCompletionSource NewSource() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
