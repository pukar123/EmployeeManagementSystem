using EMS.Domain.DbModels;

namespace EMS.Domain.Repositories.Interface;

/// <summary>
/// The only way the application writes leave ledger entries (B17). It deliberately does not extend
/// <see cref="IBaseRepository{T}"/>: there is no Update or Remove, so an entry can only be added. Corrections are new
/// entries (B19). Entries are saved by the shared <c>AppDbContext</c>'s next <c>SaveChangesAsync</c>, which is always
/// the same save as the balance change they explain.
/// </summary>
public interface ILeaveLedgerRepository
{
    /// <summary>Tracks a new entry; it is inserted by the request's next save.</summary>
    Task AddAsync(LeaveLedgerEntry entry, CancellationToken cancellationToken = default);

    /// <summary>Entries for reading (use <c>AsNoTracking</c>).</summary>
    IQueryable<LeaveLedgerEntry> GetQueryable();
}
