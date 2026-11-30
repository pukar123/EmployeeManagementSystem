using System.Data;
using System.Data.Common;
using System.Net;
using System.Text;
using System.Text.Json;
using EMS.API.IntegrationTests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Pukar.Shared;
using Pukar.Usermanagement.Application.Helpers;
using Pukar.Usermanagement.Contracts.Auth;
using Pukar.Usermanagement.Domain.DbModels;

namespace EMS.API.IntegrationTests.SqlServer;

/// <summary>
/// B13_S1 to B13_S4: the sign-in lockout on a real SQL Server. Tier 1 allows 3 failures per (email, address); 7 failures
/// for one account lock it. Each case uses its own email and addresses.
/// </summary>
public sealed class AccountLockoutSqlServerTests : SqlServerTestFixture
{
    private const string SignInPath = "/api/auth/login";
    private const string Password = "B13-Correct-Horse-42!";
    private const string Wrong = "Wrong-password-1";

    private SignInSaveGateInterceptor? _saveGate;

    protected override IReadOnlyDictionary<string, string?> HostSettings => new Dictionary<string, string?>
    {
        ["AuthRateLimiting:SignInPerIp:PermitLimit"] = "100",
        ["AuthRateLimiting:SignInPerEmail:PermitLimit"] = "3",
        ["AuthRateLimiting:SignInPerEmail:WindowSeconds"] = "900",
        ["SignInLockout:AccountThreshold"] = "7",
    };

    private SignInSaveGateInterceptor SaveGate
        => _saveGate ?? throw new InvalidOperationException("The save gate interceptor was not created.");

    protected override IReadOnlyList<IInterceptor> CreateUserManagementInterceptors(string umConnectionString)
    {
        _saveGate = new SignInSaveGateInterceptor();
        return [_saveGate];
    }

    [Test]
    public async Task B13_S1_MigrationAddsTheFiveColumns_AndExistingRowsGetZeroAndNull()
    {
        var columns = await Factory.QueryUserManagementDatabaseAsync(async db =>
        {
            var rows = new List<string>();
            await using var command = await OpenCommandAsync(db,
                "SELECT COLUMN_NAME, DATA_TYPE, IS_NULLABLE FROM INFORMATION_SCHEMA.COLUMNS " +
                "WHERE TABLE_SCHEMA = 'um' AND TABLE_NAME = 'Users' AND COLUMN_NAME IN " +
                "('FailedSignInCount', 'FailedSignInWindowStartUtc', 'LastFailedSignInAtUtc', 'LockoutCount', 'LockoutEndUtc') " +
                "ORDER BY COLUMN_NAME");
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                rows.Add($"{reader.GetString(0)}|{reader.GetString(1)}|{reader.GetString(2)}");
            return rows;
        });

        Assert.That(columns, Is.EqualTo(new[]
        {
            "FailedSignInCount|int|NO",
            "FailedSignInWindowStartUtc|datetime2|YES",
            "LastFailedSignInAtUtc|datetime2|YES",
            "LockoutCount|int|NO",
            "LockoutEndUtc|datetime2|YES",
        }));

        // A row written without the new columns (as rows written before the migration were) gets 0 / NULL.
        const string email = "b13-s1-legacy@ems-tests.invalid";
        await Factory.QueryUserManagementDatabaseAsync(db => db.Database.ExecuteSqlAsync(
            $"INSERT INTO [um].[Users] ([Email], [NormalizedEmail], [PasswordHash], [UserName], [IsActive], [MustChangePassword], [CreatedAtUtc]) VALUES ({email}, {EmailNormalizer.Normalize(email)}, {"not-a-real-hash"}, {"B13 legacy"}, {true}, {false}, {DateTime.UtcNow})"));
        var legacy = await FindUserAsync(email);

        Assert.Multiple(() =>
        {
            Assert.That(legacy.FailedSignInCount, Is.EqualTo(0));
            Assert.That(legacy.FailedSignInWindowStartUtc, Is.Null);
            Assert.That(legacy.LastFailedSignInAtUtc, Is.Null);
            Assert.That(legacy.LockoutCount, Is.EqualTo(0));
            Assert.That(legacy.LockoutEndUtc, Is.Null, "nobody is locked by the migration");
        });
    }

    [Test]
    public async Task B13_S2_EveryCaseFormCountsAgainstTheOneUser_AndSharesTheTierOneKey()
    {
        const string stored = "Mixed.Case.B13@ems-tests.invalid";
        var forms = new[] { "Mixed.Case.B13@ems-tests.invalid", "mixed.case.b13@ems-tests.invalid", "MIXED.CASE.B13@EMS-TESTS.INVALID" };
        var userId = await Seed.AddUserAsync(stored, Password);

        Assert.That(forms.Select(AuthEmailKey.For).Distinct().Count(), Is.EqualTo(1), "one tier-1 key for every case form");

        foreach (var form in forms)
            Assert.That(await SignInAsync(form, Wrong, "10.132.1.1"), Is.EqualTo(HttpStatusCode.BadRequest), form);
        Assert.That(await SignInAsync(forms[1], Password, "10.132.1.1"), Is.EqualTo(HttpStatusCode.TooManyRequests),
            "the case forms share one tier-1 counter for this address");

        foreach (var form in forms)
            Assert.That(await SignInAsync(form, Wrong, "10.132.1.2"), Is.EqualTo(HttpStatusCode.BadRequest), form);
        Assert.That(await SignInAsync(forms[2], Wrong, "10.132.1.3"), Is.EqualTo(HttpStatusCode.BadRequest), "7th failure");

        var user = await FindUserAsync(stored);
        Assert.That(user.Id, Is.EqualTo(userId));
        Assert.That(user.LockoutCount, Is.EqualTo(1), "all case forms counted against the one user");
        Assert.That(await SignInAsync(forms[0], Password, "10.132.1.4"), Is.EqualTo(HttpStatusCode.TooManyRequests));
    }

    [Test]
    public async Task B13_S3_ParallelFailures_AreAllCounted_AndLockExactlyOnce()
    {
        const string email = "b13-s3@ems-tests.invalid";
        await Seed.AddUserAsync(email, Password);

        var first = await Task.WhenAll(Enumerable.Range(1, 6).Select(i => SignInAsync(email, Wrong, $"10.133.1.{i}")));
        var afterSix = await FindUserAsync(email);

        Assert.That(first, Is.All.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(afterSix.FailedSignInCount, Is.EqualTo(6), "no lost updates");
        Assert.That(afterSix.LockoutCount, Is.EqualTo(0));

        await Task.WhenAll(Enumerable.Range(1, 2).Select(i => SignInAsync(email, Wrong, $"10.133.2.{i}")));
        var afterEight = await FindUserAsync(email);

        Assert.That(afterEight.LockoutCount, Is.EqualTo(1), "exactly one lockout");
        Assert.That(afterEight.LockoutEndUtc, Is.Not.Null);
    }

    [Test]
    public async Task B13_S4_FailureSavesForOneUser_AreSerialised()
    {
        const string email = "b13-s4@ems-tests.invalid";
        await Seed.AddUserAsync(email, Password);

        SaveGate.Arm();
        try
        {
            var first = Task.Run(() => SignInAsync(email, Wrong, "10.134.1.1"));
            await SaveGate.WaitUntilHoldingAsync(TimeSpan.FromSeconds(60));
            var second = Task.Run(() => SignInAsync(email, Wrong, "10.134.1.2"));

            // Without the per-account lock the second failure would reach its save within this time (one BCrypt check
            // and one query); with the lock it waits for the first save to finish.
            var secondStartedEarly = await SaveGate.WaitForSaveStartsAsync(2, TimeSpan.FromSeconds(3));
            SaveGate.Release();
            var statuses = await Task.WhenAll(first, second);

            Assert.That(secondStartedEarly, Is.False, "the second save must wait for the first");
            Assert.That(statuses, Is.All.EqualTo(HttpStatusCode.BadRequest));
            Assert.That(SaveGate.Events, Is.EqualTo(new[] { "save 1 start", "save 1 end", "save 2 start", "save 2 end" }));
            Assert.That((await FindUserAsync(email)).FailedSignInCount, Is.EqualTo(2), "both failures were counted");
        }
        finally
        {
            SaveGate.Disarm();
        }
    }

    [Test]
    public async Task B13_S5_UnicodeSpellingVariants_ReachTheSameUser_AndTheSameCounter()
    {
        // B13 round 2 (test report F1, review C1), on the real collation: dotless ı, long ſ and full-width spellings
        // find the one stored user and share its one tier-1 counter for an address.
        const string stored = "issue.b13s5@ems-tests.invalid";
        var userId = await Seed.AddUserAsync(stored, Password);
        var variants = new[]
        {
            "\u0131ssue.b13s5@ems-tests.invalid",            // dotless ı
            "i\u017F\u017Fue.b13s5@em\u017F-te\u017Ft\u017F.invalid", // long ſ
            "\uFF49\uFF53\uFF53ue.B13S5@EMS-TESTS.INVALID", // full-width ｉｓｓ, upper case
        };

        foreach (var variant in variants)
            Assert.That(await SignInAsync(variant, Wrong, "10.135.1.1"), Is.EqualTo(HttpStatusCode.BadRequest), variant);
        Assert.That(await SignInAsync(stored, Password, "10.135.1.1"), Is.EqualTo(HttpStatusCode.TooManyRequests),
            "the three spellings used up the one tier-1 counter for this address");

        var user = await FindUserAsync(stored);
        Assert.That(user.Id, Is.EqualTo(userId));
        Assert.That(user.FailedSignInCount, Is.EqualTo(3), "every spelling counted against the one user");
        Assert.That(await SignInAsync(variants[1], Password, "10.135.1.2"), Is.EqualTo(HttpStatusCode.OK),
            "a variant spelling with the right password signs in as the stored user");
    }

    [Test]
    public async Task B13_S6_CollationOnlySpellings_TakeTheUnknownPath_AndNeverTouchTheRealAccount()
    {
        // B13 round 3 (test report R2-1): the default collation may treat ß/ss, æ/ae and ignorable characters such as
        // U+2060 as equal. Such spellings must not reach the real account: same answers as an unknown email, no change
        // to the real account's counter or lockout, and no reset email to the real inbox.
        const string stored = "aesse.b13s6@ems-tests.invalid";
        var userId = await Seed.AddUserAsync(stored, Password);
        var variants = new[]
        {
            "ae\u00DFe.b13s6@ems-tests.invalid",     // ß for ss
            "\u00E6sse.b13s6@ems-tests.invalid",     // æ for ae
            "ae\u2060sse.b13s6@ems-tests.invalid",   // word joiner
            "aes\u00ADse.b13s6@ems-tests.invalid",   // soft hyphen
        };

        var address = 0;
        foreach (var variant in variants)
        {
            // 3 failures per spelling, each from its own address: under the old behaviour these would add up on the
            // real row (12 > 7) and lock it.
            for (var attempt = 0; attempt < 3; attempt++)
                Assert.That(await SignInAsync(variant, Wrong, $"10.136.1.{++address}"), Is.EqualTo(HttpStatusCode.BadRequest), variant);
            Assert.That(await SignInAsync(variant, Password, $"10.136.2.{address}"), Is.EqualTo(HttpStatusCode.BadRequest),
                $"{variant}: even the right password is an unknown email");
        }

        var user = await FindUserAsync(stored);
        Assert.Multiple(() =>
        {
            Assert.That(user.Id, Is.EqualTo(userId));
            Assert.That(user.FailedSignInCount, Is.EqualTo(0), "the real account's counter is untouched");
            Assert.That(user.LockoutCount, Is.EqualTo(0));
            Assert.That(user.LockoutEndUtc, Is.Null);
            Assert.That(user.LastFailedSignInAtUtc, Is.Null);
        });
        Assert.That(await SignInAsync(stored, Password, "10.136.3.1"), Is.EqualTo(HttpStatusCode.OK), "the owner still signs in");

        foreach (var variant in variants)
            Assert.That(await PostJsonAsync("/api/auth/forgot-password", new ForgotPasswordRequestModel { Email = variant }, "10.136.4.1"),
                Is.EqualTo(HttpStatusCode.NoContent));
        await Factory.WaitForPasswordResetQueueAsync();
        var tokens = await Factory.QueryUserManagementDatabaseAsync(db => db.PasswordResetTokens.CountAsync(t => t.UserId == userId));
        Assert.That(tokens, Is.EqualTo(0), "no reset email to the real inbox");
    }

    private async Task<HttpStatusCode> PostJsonAsync(string path, object body, string clientIp)
    {
        using var client = Factory.CreateAnonymousClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(body, body.GetType(), new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                Encoding.UTF8,
                "application/json"),
        };
        request.Headers.Add(TestClientIpStartupFilter.HeaderName, clientIp);
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    private async Task<HttpStatusCode> SignInAsync(string email, string password, string clientIp)
    {
        using var client = Factory.CreateAnonymousClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, SignInPath)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new LoginRequestModel { Email = email, Password = password }, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                Encoding.UTF8,
                "application/json"),
        };
        request.Headers.Add(TestClientIpStartupFilter.HeaderName, clientIp);
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    private Task<User> FindUserAsync(string email)
    {
        var normalized = EmailNormalizer.Normalize(email);
        return Factory.QueryUserManagementDatabaseAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.NormalizedEmail == normalized));
    }

    private static async Task<DbCommand> OpenCommandAsync(DbContext db, string sql)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
            await connection.OpenAsync();
        var command = connection.CreateCommand();
        command.CommandText = sql;
        return command;
    }
}
