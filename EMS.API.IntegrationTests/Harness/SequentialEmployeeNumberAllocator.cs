using System.Globalization;
using EMS.Application.Services.Employees;

namespace EMS.API.IntegrationTests.Harness;

/// <summary>
/// Test-only employee number allocator (B28). The real one runs a SQL Server MERGE, which EF Core InMemory cannot run,
/// so a fixture that creates employees through <c>POST /api/Employees</c> swaps it for this simple counter.
/// </summary>
public sealed class SequentialEmployeeNumberAllocator : IEmployeeNumberAllocator
{
    private int _last;

    public Task<string> AllocateAsync(int organizationId, CancellationToken cancellationToken = default)
        => Task.FromResult(
            "T-" + Interlocked.Increment(ref _last).ToString("D6", CultureInfo.InvariantCulture));
}
