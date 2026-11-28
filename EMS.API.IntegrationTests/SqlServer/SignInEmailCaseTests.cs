using System.Net;
using System.Text;
using System.Text.Json;
using EMS.API.IntegrationTests.Harness;
using Microsoft.EntityFrameworkCore;
using Pukar.Usermanagement.Contracts.Auth;
using Pukar.Usermanagement.Domain.DbModels;

namespace EMS.API.IntegrationTests.SqlServer;

/// <summary>
/// B27-07 and B27-08: email matching for sign-in on a real SQL Server (the base for B13's lockout per email).
/// The API upper-cases emails with <c>EmailNormalizer</c>; underneath, SQL Server's default case-insensitive collation
/// also treats letter case as equal in the unique <c>NormalizedEmail</c> index and in <c>==</c> queries. InMemory compares
/// ordinally (case-sensitive), so it cannot show the second part. Each case seeds its own user.
/// </summary>
public sealed class SignInEmailCaseTests : SqlServerTestFixture
{
    private const string SignInPath = "/api/auth/login";
    private const string Password = "B27-Correct-Horse-42!";
    private const string SignInEmail = "Mixed.Case@ems-tests.invalid";
    private const string DuplicateEmail = "Case.Only@ems-tests.invalid";

    private int _signInUserId;
    private int _duplicateUserId;

    [OneTimeSetUp]
    public async Task SeedAsync()
    {
        _signInUserId = await Seed.AddUserAsync(SignInEmail, Password);
        _duplicateUserId = await Seed.AddUserAsync(DuplicateEmail, Password);
    }

    [Test]
    public async Task B27_07_SignInWithDifferentlyCasedEmail_Returns200ForTheSeededUser()
    {
        var caller = TestUsers.Anonymous;
        var body = await ExpectStatusAsync(caller, HttpMethod.Post, SignInPath, HttpStatusCode.OK,
            new LoginRequestModel { Email = "mixed.case@EMS-TESTS.INVALID", Password = Password });
        var json = ParseJson(body, caller, HttpMethod.Post, SignInPath);

        var accessToken = json.GetProperty("accessToken").GetString();
        Assert.That(accessToken, Is.Not.Null.And.Not.Empty, BodyMessage(caller, HttpMethod.Post, SignInPath, "accessToken", "a token", body));
        Assert.That(SubjectOf(accessToken!), Is.EqualTo(_signInUserId.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            "The token's sub must be the seeded user's id.");
    }

    [Test]
    public async Task B27_08_CaseOnlyDuplicate_IsRefusedByTheUniqueIndex_AndADifferentCaseQueryFindsTheRow()
    {
        // Deliberately not normalised: only letter case differs from the stored "CASE.ONLY@EMS-TESTS.INVALID".
        var differentCase = DuplicateEmail.ToLowerInvariant();

        var refused = Assert.ThrowsAsync<DbUpdateException>(() => Factory.ChangeUserManagementDatabaseAsync((db, _) =>
        {
            db.Users.Add(new User
            {
                Email = differentCase,
                NormalizedEmail = differentCase,
                PasswordHash = "not-a-real-hash",
                UserName = "B27 duplicate",
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow,
            });
            return Task.CompletedTask;
        }), "A NormalizedEmail that differs only in case must be refused by the unique index.");

        var found = await Factory.QueryUserManagementDatabaseAsync(db => db.Users.AsNoTracking()
            .Where(u => u.NormalizedEmail == differentCase)
            .Select(u => u.Id)
            .ToListAsync());

        Assert.Multiple(() =>
        {
            Assert.That(refused?.InnerException?.Message, Does.Contain("IX_Users_NormalizedEmail"),
                "The refusal must come from the NormalizedEmail unique index.");
            Assert.That(found, Is.EqualTo(new[] { _duplicateUserId }),
                "A NormalizedEmail == query with different case must find the existing row (case-insensitive collation).");
        });
    }

    private static string SubjectOf(string jwt)
    {
        // Reads the payload only; the API has already validated the token it issued.
        var payload = jwt.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=');
        using var document = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
        return document.RootElement.GetProperty("sub").GetString() ?? string.Empty;
    }
}
