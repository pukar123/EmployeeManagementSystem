using EMS.Domain.DbModels;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EMS.API.IntegrationTests.SqlServer;

/// <summary>
/// Test-only, one-shot "someone else changed it first" for B27-03. When armed for a leave request id, the next
/// <c>AppDbContext</c> save that modifies that request first updates the same row from a separate connection, so the
/// save's <c>RowVersion</c> check fails. It runs in <see cref="SavingChangesAsync"/>, before EF Core opens its
/// transaction, so there is no lock wait and no timing: the clash is certain. Then it disarms itself.
/// </summary>
public sealed class LeaveRequestClashInterceptor : SaveChangesInterceptor
{
    private const string ClashSql =
        "UPDATE [org].[LeaveRequests] SET [UpdatedAtUtc] = @updatedAtUtc WHERE [Id] = @id";

    private readonly string _connectionString;
    private int _armedRequestId;
    private int _firedRequestId;

    public LeaveRequestClashInterceptor(string connectionString)
    {
        _connectionString = connectionString;
    }

    /// <summary>The request id the clash last fired for, or 0.</summary>
    public int FiredForRequestId => Volatile.Read(ref _firedRequestId);

    /// <summary>Arms the clash for the next save that modifies <paramref name="leaveRequestId"/>.</summary>
    public void Arm(int leaveRequestId)
    {
        Volatile.Write(ref _firedRequestId, 0);
        Volatile.Write(ref _armedRequestId, leaveRequestId);
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        var armed = Volatile.Read(ref _armedRequestId);
        if (armed != 0 && eventData.Context is { } context && ModifiesRequest(context, armed)
            && Interlocked.CompareExchange(ref _armedRequestId, 0, armed) == armed)
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = new SqlCommand(ClashSql, connection);
            command.Parameters.Add(new SqlParameter("@updatedAtUtc", System.Data.SqlDbType.DateTime2) { Value = DateTime.UtcNow });
            command.Parameters.Add(new SqlParameter("@id", System.Data.SqlDbType.Int) { Value = armed });
            var rows = await command.ExecuteNonQueryAsync(cancellationToken);
            if (rows != 1)
                throw new InvalidOperationException($"The test clash updated {rows} rows for leave request {armed}; expected 1.");

            Volatile.Write(ref _firedRequestId, armed);
        }

        return await base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private static bool ModifiesRequest(DbContext context, int leaveRequestId)
        => context.ChangeTracker.Entries<LeaveRequest>()
            .Any(entry => entry.State == EntityState.Modified && entry.Entity.Id == leaveRequestId);
}
