using System.Linq.Expressions;
using EMS.Domain.DbModels;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore.Storage;

namespace EMS.API.IntegrationTests.Harness;

/// <summary>
/// Test-only audit repository whose every call fails (B28 AC-27). Only the role grant guard writes audit rows through
/// <c>IBaseRepository&lt;AuditTrailEntry&gt;</c> (the save interceptor writes its rows through the DbContext), so a
/// fixture that registers this sees what happens when the refused-attempt audit row cannot be written.
/// </summary>
public sealed class FailingAuditTrailRepository : IBaseRepository<AuditTrailEntry>
{
    public Task<AuditTrailEntry?> GetByIdAsync(int id, CancellationToken cancellationToken = default) => throw Failure();

    public Task<IEnumerable<AuditTrailEntry>> GetAllAsync(CancellationToken cancellationToken = default) => throw Failure();

    public Task<IEnumerable<AuditTrailEntry>> FindAsync(
        Expression<Func<AuditTrailEntry, bool>> predicate,
        CancellationToken cancellationToken = default) => throw Failure();

    public Task AddAsync(AuditTrailEntry entity, CancellationToken cancellationToken = default) => throw Failure();

    public Task AddRangeAsync(IEnumerable<AuditTrailEntry> entities, CancellationToken cancellationToken = default) => throw Failure();

    public void Update(AuditTrailEntry entity) => throw Failure();

    public void Remove(AuditTrailEntry entity) => throw Failure();

    public void RemoveRange(IEnumerable<AuditTrailEntry> entities) => throw Failure();

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) => throw Failure();

    public IQueryable<AuditTrailEntry> GetQueryable() => throw Failure();

    public Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default) => throw Failure();

    private static InvalidOperationException Failure() => new("Test-only: the audit trail cannot be written.");
}
