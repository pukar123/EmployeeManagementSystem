using EMS.Domain.DbModels;
using EMS.Domain.Repositories.Interface;
using MockQueryable;

namespace EMS.Application.UnitTests.Leave;

/// <summary>
/// B17: an in-memory <see cref="ILeaveLedgerRepository"/>. Entries the service adds are visible to its next query (as
/// they would be after the save), which is what a repeat call needs.
/// </summary>
internal sealed class FakeLeaveLedgerRepository : ILeaveLedgerRepository
{
    public List<LeaveLedgerEntry> Entries { get; } = [];

    public Task AddAsync(LeaveLedgerEntry entry, CancellationToken cancellationToken = default)
    {
        Entries.Add(entry);
        return Task.CompletedTask;
    }

    public IQueryable<LeaveLedgerEntry> GetQueryable() => Entries.BuildMock();
}
