using System.Globalization;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pukar.Shared;
using Pukar.Usermanagement.Application.Services.Password;
using Pukar.Usermanagement.Domain.DbModels;

namespace EMS.API.IntegrationTests.Harness;

/// <summary>
/// Adds rows for a <see cref="SqlServerTestFixture"/> and returns the ids SQL Server assigned (B27).
/// Nothing here sets an id: they are identity columns on SQL Server, which is why <see cref="TestSeed"/> cannot be used.
/// Names, employee numbers, emails and identity keys get a unique suffix, so the unique indexes never clash
/// between rows of the same fixture.
/// </summary>
public sealed class SqlServerSeed
{
    // Token "sub" values for seeded employees. Kept below the 900 000 range TestUsers uses for unlinked users.
    private static int _nextUserId = 700_000;

    private readonly EmsApiFactory _factory;

    public SqlServerSeed(EmsApiFactory factory)
    {
        _factory = factory;
    }

    /// <summary>An active organisation.</summary>
    public async Task<SeededOrganization> AddOrganizationAsync(string label)
    {
        var organization = new Organization { Name = $"{label} {Suffix()}", IsActive = true };
        await AddAsync(organization);
        return new SeededOrganization(label, organization.Id, organization.Name);
    }

    /// <summary>
    /// An active employee in <paramref name="organization"/>, linked to a fresh user id (stored in
    /// <c>ExternalIdentityKey</c>), so <c>TestUsers.LinkedTo(employee, ...)</c> signs in as this employee.
    /// </summary>
    public async Task<SeededEmployee> AddEmployeeAsync(
        SeededOrganization organization,
        string label,
        SeededEmployee? manager = null)
    {
        var userId = Interlocked.Increment(ref _nextUserId);
        var suffix = Suffix();
        var now = DateTime.UtcNow;
        var employee = new Employee
        {
            OrganizationId = organization.Id,
            ManagerId = manager?.EmployeeId,
            EmployeeNumber = $"SQL-{label}-{suffix}",
            FirstName = label,
            LastName = "SqlServer",
            Email = $"{label.ToLowerInvariant()}-{suffix}@ems-tests.invalid",
            DateOfBirth = new DateTime(1990, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            DateJoined = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            EmploymentStatus = EmploymentStatus.Active,
            IsActive = true,
            IsArchived = false,
            ExternalIdentityKey = userId.ToString(CultureInfo.InvariantCulture),
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        await AddAsync(employee);
        return new SeededEmployee(label, employee.Id, userId, employee.FirstName, employee.LastName);
    }

    /// <summary>Gives a role key a menu (for example <c>MANAGER</c> and <c>manager.team</c>), unless it already has it.</summary>
    public Task GrantMenuAsync(string roleKey, string menuKey)
        => _factory.ChangeDatabaseAsync(async db =>
        {
            var menuId = await db.Menus.AsNoTracking().Where(m => m.Key == menuKey).Select(m => m.Id).SingleAsync();
            var exists = await db.RoleKeyPermissions.AnyAsync(p => p.RoleKey == roleKey && p.MenuId == menuId);
            if (!exists)
                db.RoleKeyPermissions.Add(new RoleKeyPermission { RoleKey = roleKey, MenuId = menuId, Allowed = true });
        });

    /// <summary>An active leave type in days.</summary>
    public async Task<int> AddLeaveTypeAsync(SeededOrganization organization, string label)
    {
        var now = DateTime.UtcNow;
        var leaveType = new LeaveType
        {
            OrganizationId = organization.Id,
            Name = $"{label} {Suffix()}",
            Unit = LeaveUnit.Days,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        await AddAsync(leaveType);
        return leaveType.Id;
    }

    /// <summary>
    /// An active leave policy rule (B12): <paramref name="rate"/> per period, no proration, in effect from 1 January 2026,
    /// with an optional carry-forward cap (B17).
    /// </summary>
    public async Task<int> AddLeavePolicyRuleAsync(
        SeededOrganization organization,
        int leaveTypeId,
        decimal rate,
        AccrualFrequency frequency = AccrualFrequency.Monthly,
        decimal? maximumCarryForward = null)
    {
        var now = DateTime.UtcNow;
        var rule = new LeavePolicyRule
        {
            OrganizationId = organization.Id,
            LeaveTypeId = leaveTypeId,
            AccrualRatePerPeriod = rate,
            AccrualFrequency = frequency,
            EnableProration = false,
            MaximumCarryForward = maximumCarryForward,
            IsActive = true,
            EffectiveFromDateUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        await AddAsync(rule);
        return rule.Id;
    }

    /// <summary>A balance with <paramref name="openingBalance"/> available and nothing used.</summary>
    public async Task<int> AddLeaveBalanceAsync(SeededEmployee employee, SeededOrganization organization, int leaveTypeId, decimal openingBalance)
    {
        var now = DateTime.UtcNow;
        var balance = new LeaveBalance
        {
            OrganizationId = organization.Id,
            EmployeeId = employee.EmployeeId,
            LeaveTypeId = leaveTypeId,
            OpeningBalance = openingBalance,
            BalanceAsOfUtc = now,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        await AddAsync(balance);
        return balance.Id;
    }

    /// <summary>A pending one-day request for <paramref name="requestedAmount"/> days on <paramref name="day"/>.</summary>
    public async Task<int> AddPendingLeaveRequestAsync(
        SeededEmployee employee,
        SeededOrganization organization,
        int leaveTypeId,
        DateTime day,
        decimal requestedAmount = 1m)
    {
        var now = DateTime.UtcNow;
        var request = new LeaveRequest
        {
            OrganizationId = organization.Id,
            EmployeeId = employee.EmployeeId,
            LeaveTypeId = leaveTypeId,
            StartDateUtc = day,
            EndDateUtc = day,
            Unit = LeaveUnit.Days,
            RequestedAmount = requestedAmount,
            Reason = "B27 seed",
            Status = LeaveRequestStatus.Pending,
            SubmittedAtUtc = now,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        await AddAsync(request);
        return request.Id;
    }

    /// <summary>An active document type.</summary>
    public async Task<int> AddDocumentTypeAsync(string label)
    {
        var documentType = new DocumentType { Name = $"{label} {Suffix()}", IsActive = true };
        await AddAsync(documentType);
        return documentType.Id;
    }

    /// <summary>
    /// A document row (no file: the cases that use it never download it), linked to <paramref name="owner"/> when given.
    /// </summary>
    public async Task<int> AddDocumentAsync(int documentTypeId, string label, SeededEmployee? owner)
    {
        var now = DateTime.UtcNow;
        var suffix = Suffix();
        var document = new Document
        {
            DocumentTypeId = documentTypeId,
            Name = $"{label} {suffix}",
            FileKind = DocumentFileKind.Pdf,
            OriginalFileName = $"b27-{suffix}.pdf",
            ContentType = "application/pdf",
            StoredRelativePath = $"Employee/unassigned/Documents/b27-{suffix}.pdf",
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        if (owner is not null)
        {
            document.EmployeeDocuments.Add(new EmployeeDocument
            {
                EmployeeId = owner.EmployeeId,
                IsActive = true,
                IsDeleted = false,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            });
        }

        await AddAsync(document);
        return document.Id;
    }

    /// <summary>
    /// An active User Management user whose password is hashed by the API's own hasher, with
    /// <c>NormalizedEmail</c> from the production <see cref="EmailNormalizer"/>. Returns the user id.
    /// </summary>
    public async Task<int> AddUserAsync(string email, string password)
    {
        User? user = null;
        await _factory.ChangeUserManagementDatabaseAsync((db, services) =>
        {
            user = new User
            {
                Email = email,
                NormalizedEmail = EmailNormalizer.Normalize(email),
                PasswordHash = services.GetRequiredService<IPasswordHasher>().HashPassword(password),
                UserName = "B27 Test User",
                IsActive = true,
                MustChangePassword = false,
                CreatedAtUtc = DateTime.UtcNow,
            };
            db.Users.Add(user);
            return Task.CompletedTask;
        });
        return user!.Id;
    }

    private Task AddAsync<TEntity>(TEntity entity)
        where TEntity : class
        => _factory.ChangeDatabaseAsync(db =>
        {
            db.Set<TEntity>().Add(entity);
            return Task.CompletedTask;
        });

    private static string Suffix() => Guid.NewGuid().ToString("N")[..8];
}
