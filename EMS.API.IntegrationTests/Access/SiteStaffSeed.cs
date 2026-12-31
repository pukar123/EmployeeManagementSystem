using System.Globalization;
using EMS.API.IntegrationTests.Harness;
using EMS.Domain.Database;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;

namespace EMS.API.IntegrationTests.Access;

/// <summary>
/// Extra rows for <see cref="SiteStaffAccessTests"/> (B29), added on top of <see cref="TestSeed"/> and never changing
/// O1, M1, E1 or E2. Ids are fixed in the 29xx range, which no other seed uses, so cases can name them.
/// <list type="bullet">
/// <item>Role capabilities: <c>B29VIEWER</c> gets only <c>employees.view</c>; <c>B29MANAGER</c>, <c>B29ACCESS</c> and
/// <c>B29EXPORT</c> get only <c>employees.manage</c>, <c>employees.access</c> or <c>employees.export</c> (each implies
/// view). None gets a menu.</item>
/// <item>S-O1 (<see cref="SiteO1Id"/>), with E1 (M1's direct report) and A1 (archived, with an archive reason) linked.</item>
/// <item>O2, a second organisation, seeded straight into the database (the API allows one per instance), with Z1.</item>
/// <item>S-O2 (<see cref="SiteO2Id"/>), whose only linked employee is Z1.</item>
/// <item>S-Deleted (<see cref="SiteDeletedId"/>), a soft-deleted site with E1 linked.</item>
/// </list>
/// </summary>
public static class SiteStaffSeed
{
    public const string ViewerRole = "B29Viewer";
    public const string ManageOnlyRole = "B29Manager";
    public const string AccessOnlyRole = "B29Access";
    public const string ExportOnlyRole = "B29Export";

    public const int SiteO1Id = 2901;
    public const int SiteO2Id = 2902;
    public const int SiteDeletedId = 2903;

    /// <summary>No site has this id.</summary>
    public const int MissingSiteId = 999999;

    public const int OrganizationO2 = 2901;

    public const string ArchiveReason = "B29 archived for the site staff test";

    public static readonly SeededEmployee A1 = new("A1", EmployeeId: 2911, UserId: 2921, FirstName: "Ada", LastName: "Archived");
    public static readonly SeededEmployee Z1 = new("Z1", EmployeeId: 2912, UserId: 2922, FirstName: "Zac", LastName: "Elsewhere");

    internal static Task AddRowsAsync(AppDbContext db)
    {
        var now = DateTime.UtcNow;
        var o1 = TestSeed.O1.Id;

        GrantCapability(db, ViewerRole, "employees.view");
        GrantCapability(db, ManageOnlyRole, "employees.manage");
        GrantCapability(db, AccessOnlyRole, "employees.access");
        GrantCapability(db, ExportOnlyRole, "employees.export");

        db.Organizations.Add(new Organization { Id = OrganizationO2, Name = "B29 Other Org", IsActive = true });

        var archived = NewEmployee(A1, o1, now);
        archived.IsArchived = true;
        archived.IsActive = false;
        archived.ArchivedAtUtc = new DateTime(2026, 6, 30, 0, 0, 0, DateTimeKind.Utc);
        archived.ArchiveReason = ArchiveReason;
        db.Employees.Add(archived);
        db.Employees.Add(NewEmployee(Z1, OrganizationO2, now));

        db.Sites.Add(new Site { SiteId = SiteO1Id, SiteName = "B29 O1 Site", SiteLocation = "West Wyalong", IsActive = true });
        db.Sites.Add(new Site { SiteId = SiteO2Id, SiteName = "B29 O2 Site", SiteLocation = "Adelaide", IsActive = true });
        db.Sites.Add(new Site
        {
            SiteId = SiteDeletedId,
            SiteName = "B29 Deleted Site",
            SiteLocation = "Wagga Wagga",
            IsActive = false,
            IsDeleted = true,
        });

        db.EmployeeSites.Add(new EmployeeSite { EmployeeId = TestSeed.E1.EmployeeId, SiteId = SiteO1Id });
        db.EmployeeSites.Add(new EmployeeSite { EmployeeId = A1.EmployeeId, SiteId = SiteO1Id });
        db.EmployeeSites.Add(new EmployeeSite { EmployeeId = Z1.EmployeeId, SiteId = SiteO2Id });
        db.EmployeeSites.Add(new EmployeeSite { EmployeeId = TestSeed.E1.EmployeeId, SiteId = SiteDeletedId });

        return Task.CompletedTask;
    }

    private static Employee NewEmployee(SeededEmployee seeded, int organizationId, DateTime now) => new()
    {
        Id = seeded.EmployeeId,
        OrganizationId = organizationId,
        ManagerId = null,
        EmployeeNumber = $"T-B29-{seeded.Label}",
        FirstName = seeded.FirstName,
        LastName = seeded.LastName,
        Email = $"b29-{seeded.Label.ToLowerInvariant()}@ems-tests.invalid",
        PhoneNumber = "0400 000 029",
        DateOfBirth = new DateTime(1990, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        DateJoined = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        EmploymentStatus = EmploymentStatus.Active,
        IsActive = true,
        IsArchived = false,
        ExternalIdentityKey = seeded.UserId.ToString(CultureInfo.InvariantCulture),
        CreatedAtUtc = now,
        UpdatedAtUtc = now,
    };

    private static void GrantCapability(AppDbContext db, string roleName, string capabilityKey)
        => db.RoleKeyCapabilities.Add(new RoleKeyCapability
        {
            RoleKey = roleName.ToUpperInvariant(),
            CapabilityKey = capabilityKey,
            Allowed = true,
        });
}
