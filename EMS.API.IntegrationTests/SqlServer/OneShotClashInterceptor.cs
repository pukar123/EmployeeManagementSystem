using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EMS.API.IntegrationTests.SqlServer;

/// <summary>
/// Test-only, one-shot "someone else saved first" (B27, generalised in B12). Armed for one target, the next
/// <c>AppDbContext</c> save that touches that target first changes the database from a separate connection:
/// <list type="bullet">
/// <item><see cref="Arm{TEntity}"/> for a <see cref="LeaveRequest"/> or <see cref="LeaveBalance"/> id: fires on the next
/// save that modifies that row, and updates the same row (a balance gets <c>AccruedAmount + 1</c>, so "no lost update"
/// can be checked by value). The save's <c>RowVersion</c> check then fails.</item>
/// <item><see cref="ArmAccrualRunInsert"/>: fires on the next save that adds an accrual run record for that organisation,
/// and inserts a run record for the same leave type and period first, so the save hits the unique index.</item>
/// </list>
/// It runs in <see cref="SavingChangesAsync"/>, before EF Core opens its transaction, so there is no lock wait and no
/// timing: the clash is certain. It asserts it changed exactly one row, records what it fired for, then disarms itself.
/// All SQL text is fixed here; only typed parameters vary.
/// </summary>
public sealed class OneShotClashInterceptor : SaveChangesInterceptor
{
    private const string LeaveRequestClashSql =
        "UPDATE [org].[LeaveRequests] SET [UpdatedAtUtc] = @now WHERE [Id] = @id";

    private const string LeaveBalanceClashSql =
        "UPDATE [org].[LeaveBalances] SET [AccruedAmount] = [AccruedAmount] + 1, [UpdatedAtUtc] = @now WHERE [Id] = @id";

    private const string AccrualRunInsertSql =
        "INSERT INTO [org].[LeaveAccrualRuns] ([OrganizationId], [LeaveTypeId], [RunKind], [AccrualFrequency], " +
        "[LeavePolicyRuleId], [PeriodStartDate], [PeriodEndDate], [AsOfDate], [EmployeesProcessed], [BalancesCreated], " +
        "[BalancesUpdated], [CompletedAtUtc], [CompletedByUserId]) " +
        "VALUES (@organizationId, @leaveTypeId, 1, 1, NULL, @start, @end, @start, 0, 0, 0, @now, NULL)";

    private readonly string _connectionString;
    private ArmedClash? _armed;
    private string? _firedFor;

    public OneShotClashInterceptor(string connectionString)
    {
        _connectionString = connectionString;
    }

    /// <summary>What the clash last fired for (see <see cref="Target{TEntity}"/> and <see cref="AccrualRunTarget"/>), or null.</summary>
    public string? FiredFor => Volatile.Read(ref _firedFor);

    /// <summary>The <see cref="FiredFor"/> text for an entity clash.</summary>
    public static string Target<TEntity>(int id) where TEntity : class => $"{typeof(TEntity).Name} {id}";

    /// <summary>The <see cref="FiredFor"/> text for an accrual run insert.</summary>
    public static string AccrualRunTarget(int organizationId, int leaveTypeId)
        => $"{nameof(LeaveAccrualRun)} org {organizationId} leave type {leaveTypeId}";

    /// <summary>Arms the clash for the next save that modifies the <typeparamref name="TEntity"/> row <paramref name="id"/>.</summary>
    public void Arm<TEntity>(int id) where TEntity : class
    {
        var sql = typeof(TEntity) == typeof(LeaveRequest) ? LeaveRequestClashSql
            : typeof(TEntity) == typeof(LeaveBalance) ? LeaveBalanceClashSql
            : throw new NotSupportedException($"No clash is defined for {typeof(TEntity).Name}.");

        Arm(new ArmedClash(
            Target<TEntity>(id),
            context => context.ChangeTracker.Entries<TEntity>()
                .Any(entry => entry.State == EntityState.Modified && (int)entry.Property("Id").CurrentValue! == id),
            sql,
            command => command.Parameters.Add(new SqlParameter("@id", System.Data.SqlDbType.Int) { Value = id })));
    }

    /// <summary>
    /// Arms the clash for the next save that adds an accrual run record for <paramref name="organizationId"/>: a record
    /// for the same leave type and period is inserted first.
    /// </summary>
    public void ArmAccrualRunInsert(int organizationId, int leaveTypeId, DateTime periodStart, DateTime periodEnd)
        => Arm(new ArmedClash(
            AccrualRunTarget(organizationId, leaveTypeId),
            context => context.ChangeTracker.Entries<LeaveAccrualRun>()
                .Any(entry => entry.State == EntityState.Added
                              && entry.Entity.OrganizationId == organizationId
                              && entry.Entity.RunKind == LeaveAccrualRunKind.Accrual),
            AccrualRunInsertSql,
            command =>
            {
                command.Parameters.Add(new SqlParameter("@organizationId", System.Data.SqlDbType.Int) { Value = organizationId });
                command.Parameters.Add(new SqlParameter("@leaveTypeId", System.Data.SqlDbType.Int) { Value = leaveTypeId });
                command.Parameters.Add(new SqlParameter("@start", System.Data.SqlDbType.Date) { Value = periodStart.Date });
                command.Parameters.Add(new SqlParameter("@end", System.Data.SqlDbType.Date) { Value = periodEnd.Date });
            }));

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        var armed = Volatile.Read(ref _armed);
        if (armed is not null && eventData.Context is { } context && armed.Matches(context)
            && ReferenceEquals(Interlocked.CompareExchange(ref _armed, null, armed), armed))
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = new SqlCommand(armed.Sql, connection);
            command.Parameters.Add(new SqlParameter("@now", System.Data.SqlDbType.DateTime2) { Value = DateTime.UtcNow });
            armed.AddParameters(command);
            var rows = await command.ExecuteNonQueryAsync(cancellationToken);
            if (rows != 1)
                throw new InvalidOperationException($"The test clash changed {rows} rows for {armed.Target}; expected 1.");

            Volatile.Write(ref _firedFor, armed.Target);
        }

        return await base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Arm(ArmedClash clash)
    {
        Volatile.Write(ref _firedFor, null);
        Volatile.Write(ref _armed, clash);
    }

    private sealed record ArmedClash(
        string Target,
        Func<DbContext, bool> Matches,
        string Sql,
        Action<SqlCommand> AddParameters);
}
