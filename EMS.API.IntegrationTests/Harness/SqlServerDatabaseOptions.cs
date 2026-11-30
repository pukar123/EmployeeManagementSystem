using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EMS.API.IntegrationTests.Harness;

/// <summary>
/// Tells <see cref="EmsApiFactory"/> to use real SQL Server databases instead of EF Core InMemory (B27).
/// Built by <see cref="SqlServerTestFixture"/>; every other fixture passes nothing and keeps InMemory.
/// The connection strings hold a password, so <see cref="ToString"/> never prints them.
/// </summary>
/// <param name="AppConnectionString">The fixture's own EMS database (<c>ems_t_{guid}</c>).</param>
/// <param name="UserManagementConnectionString">The fixture's own User Management database (<c>um_t_{guid}</c>).</param>
/// <param name="AppInterceptors">
/// Extra test-only interceptors for <c>AppDbContext</c>, added after the production <c>AuditSaveChangesInterceptor</c>
/// (for example the one-shot clash in <c>SqlServer/OneShotClashInterceptor.cs</c>).
/// </param>
/// <param name="UserManagementInterceptors">
/// Extra test-only interceptors for <c>UserManagementDbContext</c> (B13), for example the save gate in
/// <c>SqlServer/SignInSaveGateInterceptor.cs</c>. Null or empty for none.
/// </param>
public sealed record SqlServerDatabaseOptions(
    string AppConnectionString,
    string UserManagementConnectionString,
    IReadOnlyList<IInterceptor> AppInterceptors,
    IReadOnlyList<IInterceptor>? UserManagementInterceptors = null)
{
    public override string ToString() => "SQL Server test databases (connection strings hidden)";
}
