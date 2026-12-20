using EMS.Application.Services.Leave;
using EMS.Domain.Database;
using Microsoft.EntityFrameworkCore;

namespace EMS.API.IntegrationTests.Harness;

/// <summary>
/// B17 (AC 32): the test-side consistency check. For every balance of the given organisations, the stored available
/// amount (rounded to 2 places) must equal the sum of its ledger entries. Ledger tests call it at the end of each case
/// (InMemory and SQL Server); it reads the database directly, so it does not depend on the API's own check.
/// </summary>
public static class LedgerAssert
{
    /// <summary>Asserts sum = stored for every balance of <paramref name="organizationIds"/>.</summary>
    public static Task MatchesBalancesAsync(EmsApiFactory factory, params int[] organizationIds)
        => factory.QueryDatabaseAsync(async db =>
        {
            await MatchesBalancesAsync(db, organizationIds);
            return true;
        });

    /// <summary>Asserts sum = stored for every balance of <paramref name="organizationIds"/> in <paramref name="db"/>.</summary>
    public static async Task MatchesBalancesAsync(AppDbContext db, IReadOnlyCollection<int> organizationIds)
    {
        var balances = await db.LeaveBalances.AsNoTracking()
            .Where(x => organizationIds.Contains(x.OrganizationId))
            .ToListAsync();
        var balanceIds = balances.Select(x => x.Id).ToList();
        var entries = await db.LeaveLedgerEntries.AsNoTracking()
            .Where(x => balanceIds.Contains(x.LeaveBalanceId))
            .Select(x => new { x.LeaveBalanceId, x.Amount })
            .ToListAsync();
        var totals = entries
            .GroupBy(x => x.LeaveBalanceId)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

        Assert.That(balances, Is.Not.Empty, $"No balances found for organisation(s) {string.Join(", ", organizationIds)}.");
        Assert.Multiple(() =>
        {
            foreach (var balance in balances)
            {
                var stored = decimal.Round(LeaveBalanceMath.Available(balance), 2);
                var ledger = totals.GetValueOrDefault(balance.Id);
                Assert.That(
                    ledger,
                    Is.EqualTo(stored),
                    $"Leave balance {balance.Id} (employee {balance.EmployeeId}, leave type {balance.LeaveTypeId}): " +
                    $"stored available {stored} but its ledger entries sum to {ledger}.");
            }
        });
    }
}
