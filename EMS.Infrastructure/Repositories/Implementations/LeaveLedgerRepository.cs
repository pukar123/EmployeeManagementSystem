using EMS.Domain.Database;
using EMS.Domain.DbModels;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;

namespace EMS.Infrastructure.Repositories.Implementations;

/// <summary>
/// Add-only access to <c>org.LeaveLedgerEntries</c> (B17). It does not derive from <see cref="BaseRepository{T}"/>, so
/// it has no update or delete members at all.
/// </summary>
public sealed class LeaveLedgerRepository : ILeaveLedgerRepository
{
    private readonly AppDbContext _context;

    public LeaveLedgerRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task AddAsync(LeaveLedgerEntry entry, CancellationToken cancellationToken = default)
    {
        await _context.LeaveLedgerEntries.AddAsync(entry, cancellationToken);
    }

    /// <summary>Read only (review C8): entries are never tracked, so an edit cannot even be attempted through EF.</summary>
    public IQueryable<LeaveLedgerEntry> GetQueryable() => _context.LeaveLedgerEntries.AsNoTracking();
}
