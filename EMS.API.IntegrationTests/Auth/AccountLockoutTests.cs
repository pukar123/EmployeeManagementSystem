using System.Net;
using System.Security.Cryptography;
using System.Text;
using EMS.API.IntegrationTests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Pukar.Usermanagement.Application.Options;
using Pukar.Usermanagement.Application.Services.Auth;
using Pukar.Usermanagement.Application.Services.Email;
using Pukar.Usermanagement.Application.Services.Password;
using Pukar.Usermanagement.Contracts.Auth;
using Pukar.Usermanagement.Contracts.Invitations;
using Pukar.Usermanagement.Contracts.Users;
using Pukar.Usermanagement.Domain.DbModels;
using Pukar.Usermanagement.Infrastructure.Services;

namespace EMS.API.IntegrationTests.Auth;

/// <summary>
/// B13: account lockout after repeated failed sign-ins, end to end on the in-memory host.
/// <list type="bullet">
/// <item>Tier 1: 3 failed sign-ins per (email, address) per 900 s.</item>
/// <item>Tier 2: 7 failures for one account in a 900 s window lock it for 60, 120, then 240 s (cap). One address can make
/// at most 3 × 2 = 6 failures in a window, so it never locks an account on its own.</item>
/// </list>
/// The host uses a fake clock (no sleeping), counts password checks, gates the email sender and counts the
/// forgot-password queue. Per-IP limits are high. Each test uses its own emails and addresses.
/// </summary>
[TestFixture]
public sealed class AccountLockoutTests : AuthEndpointTestFixture
{
    private const string Password = "B13-Correct-Horse-42!";
    private const string Wrong = "Wrong-password-1";
    private const string InvalidCredentials = "Invalid email or password.";

    private readonly FakeClock _clock = new();
    private readonly CountingPasswordHasher _hasher = new(new BcryptPasswordHasher());
    private readonly GatedEmailSender _email = new();
    private readonly CountingPasswordResetQueue _queue = new(
        new PasswordResetRequestQueue(Microsoft.Extensions.Options.Options.Create(new PasswordResetOptions())));

    protected override IReadOnlyDictionary<string, string?> HostSettings => new Dictionary<string, string?>
    {
        ["AuthRateLimiting:SignInPerIp:PermitLimit"] = "100",
        ["AuthRateLimiting:SignInPerIp:WindowSeconds"] = "60",
        ["AuthRateLimiting:SignInPerEmail:PermitLimit"] = "3",
        ["AuthRateLimiting:SignInPerEmail:WindowSeconds"] = "900",
        ["AuthRateLimiting:ForgotPasswordPerIp:PermitLimit"] = "100",
        ["AuthRateLimiting:ForgotPasswordPerEmail:PermitLimit"] = "2",
        ["AuthRateLimiting:ForgotPasswordPerEmail:WindowSeconds"] = "3600",
        ["AuthRateLimiting:ResetPasswordPerIp:PermitLimit"] = "100",
        ["SignInLockout:AccountThreshold"] = "7",
        ["SignInLockout:CountingWindowSeconds"] = "900",
        ["SignInLockout:BaseLockoutSeconds"] = "60",
        ["SignInLockout:GrowthFactor"] = "2",
        ["SignInLockout:MaxLockoutSeconds"] = "240",
        ["PasswordReset:RequestCooldownSeconds"] = "0",
    };

    protected override void ConfigureTestServices(IServiceCollection services)
    {
        services.RemoveAll<TimeProvider>();
        services.AddSingleton<TimeProvider>(_clock);

        services.RemoveAll<IPasswordHasher>();
        services.AddSingleton<IPasswordHasher>(_hasher);

        services.RemoveAll<IEmailSender>();
        services.AddSingleton<IEmailSender>(_email);

        services.RemoveAll<IPasswordResetRequestQueue>();
        services.AddSingleton<IPasswordResetRequestQueue>(_queue);
    }

    [Test]
    public async Task B13_01_TierOne_FourthAttemptFromOneAddress_Is429_ButAnotherAddressSignsIn()
    {
        const string email = "b13-01@ems-tests.invalid";
        await SeedUserAsync(email, Password);

        var results = await FailAsync(email, 3, "10.131.1.1");
        var fourth = await SignInAsync("sign-in #4 from A with the right password", email, Password, "10.131.1.1");
        var fromB = await SignInAsync("sign-in from B with the right password", email, Password, "10.131.1.2");

        results.ForEach(r => AssertInvalidCredentials(r));
        var json = AssertRateLimited(fourth);
        Assert.That(json.GetProperty("retryAfterSeconds").GetInt32(), Is.EqualTo(900), "time left in the tier-1 window");
        AssertStatus(fromB, HttpStatusCode.OK);
    }

    [Test]
    public async Task B13_02_SuccessfulSignInsNeverUseUpTierOne()
    {
        const string email = "b13-02@ems-tests.invalid";
        await SeedUserAsync(email, Password);

        for (var attempt = 1; attempt <= 6; attempt++)
            AssertStatus(await SignInAsync($"successful sign-in #{attempt}", email, Password, "10.131.2.1"), HttpStatusCode.OK);
    }

    [Test]
    public async Task B13_03_SevenFailuresOverThreeAddresses_LockTheAccount()
    {
        const string email = "b13-03@ems-tests.invalid";
        await SeedUserAsync(email, Password);

        var failures = await LockAsync(email, "10.131.3");
        var fresh = await SignInAsync("right password from a fresh address", email, Password, "10.131.3.9");

        failures.ForEach(r => AssertInvalidCredentials(r));
        var json = AssertRateLimited(fresh);
        Assert.That(json.GetProperty("retryAfterSeconds").GetInt32(), Is.EqualTo(60));
        var user = await FindUserAsync(email);
        Assert.Multiple(() =>
        {
            Assert.That(user!.LockoutCount, Is.EqualTo(1));
            Assert.That(user.LockoutEndUtc, Is.EqualTo(_clock.UtcNow.AddSeconds(60)));
            Assert.That(user.FailedSignInCount, Is.EqualTo(0));
            Assert.That(user.FailedSignInWindowStartUtc, Is.Null);
            Assert.That(user.LastFailedSignInAtUtc, Is.Not.Null);
        });
    }

    [Test]
    public async Task B13_04_UnknownEmail_GetsTheSameStatusesBodiesAndRetryAfter()
    {
        const string known = "b13-04-known@ems-tests.invalid";
        const string unknown = "b13-04-nobody@ems-tests.invalid";
        await SeedUserAsync(known, Password);

        var knownSequence = await RunB01AndB03SequenceAsync(known, "10.131.41");
        var unknownSequence = await RunB01AndB03SequenceAsync(unknown, "10.131.42");

        Assert.That(knownSequence.Count, Is.EqualTo(unknownSequence.Count));
        for (var i = 0; i < knownSequence.Count; i++)
        {
            Assert.That(unknownSequence[i].StatusCode, Is.EqualTo(knownSequence[i].StatusCode), $"step {i + 1} status");
            Assert.That(unknownSequence[i].Body, Is.EqualTo(knownSequence[i].Body), $"step {i + 1} body");
            Assert.That(unknownSequence[i].Header("Retry-After"), Is.EqualTo(knownSequence[i].Header("Retry-After")), $"step {i + 1} Retry-After");
        }

        Assert.That(knownSequence[3].StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests), "tier 1 refused the 4th attempt");
        Assert.That(knownSequence[^1].StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests), "the account (or shadow) was locked");
        Assert.That(await FindUserAsync(unknown), Is.Null, "an unknown email never creates a row");
    }

    [Test]
    public async Task B13_05_AttemptsWhileLocked_DoNotCountOrMakeTheLockoutLonger()
    {
        const string email = "b13-05@ems-tests.invalid";
        await SeedUserAsync(email, Password);
        await LockAsync(email, "10.131.5");
        var locked = await FindUserAsync(email);
        _clock.Advance(TimeSpan.FromSeconds(10));

        for (var attempt = 1; attempt <= 5; attempt++)
        {
            var password = attempt % 2 == 0 ? Password : Wrong;
            AssertRateLimited(await SignInAsync($"attempt #{attempt} while locked", email, password, $"10.131.5.{20 + attempt}"));
        }

        var after = await FindUserAsync(email);
        Assert.That(after!.LockoutEndUtc, Is.EqualTo(locked!.LockoutEndUtc));
        Assert.That(after.LockoutCount, Is.EqualTo(1));
        Assert.That(after.FailedSignInCount, Is.EqualTo(0));
    }

    [Test]
    public async Task B13_06_AfterTheLockoutEnds_TheRightPasswordSignsIn_AndResetsTheFields()
    {
        const string email = "b13-06@ems-tests.invalid";
        await SeedUserAsync(email, Password);
        await LockAsync(email, "10.131.6");

        _clock.Advance(TimeSpan.FromSeconds(61));
        var signIn = await SignInAsync("right password after the lockout", email, Password, "10.131.6.9");

        AssertStatus(signIn, HttpStatusCode.OK);
        var user = await FindUserAsync(email);
        Assert.Multiple(() =>
        {
            Assert.That(user!.LockoutCount, Is.EqualTo(0));
            Assert.That(user.LockoutEndUtc, Is.Null);
            Assert.That(user.FailedSignInCount, Is.EqualTo(0));
            Assert.That(user.FailedSignInWindowStartUtc, Is.Null);
            Assert.That(user.LastFailedSignInAtUtc, Is.Not.Null, "history is kept");
            Assert.That(user.LastLoginAtUtc, Is.EqualTo(_clock.UtcNow));
        });
    }

    [Test]
    public async Task B13_07_LockoutsGrow_AndASuccessStartsAgainFromTheBase()
    {
        const string email = "b13-07@ems-tests.invalid";
        await SeedUserAsync(email, Password);

        await LockAsync(email, "10.131.71");
        Assert.That(await RetryAfterForLockedAsync(email, "10.131.71.9"), Is.EqualTo(60));

        _clock.Advance(TimeSpan.FromSeconds(61));
        await LockAsync(email, "10.131.72");
        Assert.That(await RetryAfterForLockedAsync(email, "10.131.72.9"), Is.EqualTo(120), "the second lockout is twice as long");

        _clock.Advance(TimeSpan.FromSeconds(121));
        AssertStatus(await SignInAsync("success after the second lockout", email, Password, "10.131.73.9"), HttpStatusCode.OK);

        await LockAsync(email, "10.131.74");
        Assert.That(await RetryAfterForLockedAsync(email, "10.131.74.9"), Is.EqualTo(60), "a success resets the growth");
    }

    [Test]
    public async Task B13_08_PasswordReset_ClearsBothTiers_SoTheNewPasswordWorksAtOnce()
    {
        const string email = "b13-08@ems-tests.invalid";
        const string newPassword = "B13-Brand-New-Password-8!";
        await SeedUserAsync(email, Password);
        await LockAsync(email, "10.131.8");
        AssertRateLimited(await SignInAsync("address A is full at tier 1 and the account is locked", email, Password, "10.131.8.1"));
        var rawToken = await SeedResetTokenAsync(email);

        var reset = await PostAsync("reset password", ResetPasswordPath,
            new ResetPasswordRequestModel { Token = rawToken, NewPassword = newPassword }, "10.131.8.50");
        var signIn = await SignInAsync("new password from address A", email, newPassword, "10.131.8.1");

        AssertStatus(reset, HttpStatusCode.NoContent);
        AssertStatus(signIn, HttpStatusCode.OK);
    }

    [Test]
    public async Task B13_09_AdminSetPassword_ClearsTheLockout()
    {
        const string email = "b13-09@ems-tests.invalid";
        const string newPassword = "B13-Admin-Set-Password-9!";
        await SeedUserAsync(email, Password);
        await LockAsync(email, "10.131.9");
        var userId = (await FindUserAsync(email))!.Id;

        var set = await PostAsAsync("admin sets a new password", TestUsers.Admin, $"/api/users/{userId}/password",
            new AdminSetPasswordRequestModel { NewPassword = newPassword }, "10.131.9.50");
        var signIn = await SignInAsync("new password from address A", email, newPassword, "10.131.9.1");

        AssertStatus(set, HttpStatusCode.NoContent);
        AssertStatus(signIn, HttpStatusCode.OK);
    }

    [Test]
    public async Task B13_09_InvitationAcceptance_OnALockedInactiveAccount_ThenSignsIn()
    {
        // While inactive the email has no active account, so its failures lock the shadow state; accepting the
        // invitation sets a password, which clears the shadow and every tier-1 counter for the email.
        const string email = "b13-09-invitee@ems-tests.invalid";
        var rawToken = await SeedInvitationAsync(email);
        await LockAsync(email, "10.131.10");
        AssertRateLimited(await SignInAsync("the shadow state is locked", email, Password, "10.131.10.9"));

        var accept = await PostAsync("accept invitation", AcceptInvitationPath,
            new AcceptInvitationRequestModel { Token = rawToken, NewPassword = Password }, "10.131.10.50");
        var signIn = await SignInAsync("sign in after accepting, from address A", email, Password, "10.131.10.1");

        AssertStatus(accept, HttpStatusCode.NoContent);
        AssertStatus(signIn, HttpStatusCode.OK);
    }

    [Test]
    public async Task B13_10_ExistingSession_KeepsWorking_WhileTheAccountIsLocked()
    {
        const string email = "b13-10@ems-tests.invalid";
        await SeedUserAsync(email, Password);
        var signIn = await SignInAsync("sign in before the attack", email, Password, "10.131.11.50");
        AssertStatus(signIn, HttpStatusCode.OK);
        var tokens = Parse(signIn);

        await LockAsync(email, "10.131.11");
        AssertRateLimited(await SignInAsync("new sign-in while locked", email, Password, "10.131.11.50"));

        var call = await GetWithTokenAsync("authenticated call with the existing access token",
            tokens.GetProperty("accessToken").GetString()!, "/api/employee-access/me", "10.131.11.50");
        var refresh = await PostAsync("refresh with the existing refresh token", RefreshPath,
            new RefreshTokenRequestModel { RefreshToken = tokens.GetProperty("refreshToken").GetString()! }, "10.131.11.50");

        Assert.That(call.StatusCode, Is.Not.EqualTo(HttpStatusCode.Unauthorized), $"{call.Description}: the access token must still be accepted.");
        Assert.That(call.StatusCode, Is.Not.EqualTo(HttpStatusCode.TooManyRequests), call.Description);
        AssertStatus(refresh, HttpStatusCode.OK);
    }

    [Test]
    public async Task B13_11_PasswordChecks_OneForUnknownOrWrong_NoneWhileLocked()
    {
        const string known = "b13-11-known@ems-tests.invalid";
        const string unknown = "b13-11-nobody@ems-tests.invalid";
        const string lockedKnown = "b13-11-locked@ems-tests.invalid";
        const string lockedUnknown = "b13-11-locked-nobody@ems-tests.invalid";
        await SeedUserAsync(known, Password);
        await SeedUserAsync(lockedKnown, Password);

        Assert.That(await ChecksForAsync(() => SignInAsync("unknown email", unknown, Wrong, "10.131.12.1")), Is.EqualTo(1));
        Assert.That(await ChecksForAsync(() => SignInAsync("known email, wrong password", known, Wrong, "10.131.12.1")), Is.EqualTo(1));
        Assert.That(await ChecksForAsync(() => SignInAsync("known email, right password", known, Password, "10.131.12.1")), Is.EqualTo(1));

        await LockAsync(lockedKnown, "10.131.13");
        await LockAsync(lockedUnknown, "10.131.14");
        Assert.That(await ChecksForAsync(() => SignInAsync("locked real account", lockedKnown, Password, "10.131.12.9")), Is.EqualTo(0));
        Assert.That(await ChecksForAsync(() => SignInAsync("locked shadow state", lockedUnknown, Password, "10.131.12.9")), Is.EqualTo(0));
    }

    [Test]
    public async Task B13_12_ForgotPassword_AnswersAtOnce_AndTheWorkerSendsTheEmail()
    {
        const string email = "b13-12@ems-tests.invalid";
        await SeedUserAsync(email, Password);
        var userId = (await FindUserAsync(email))!.Id;
        var sentBefore = _email.SendCount;
        var queuedBefore = _queue.EnqueuedCount;

        _email.Close();
        AuthCallResult known;
        try
        {
            known = await PostAsync("forgot-password while email sending hangs", ForgotPasswordPath,
                new ForgotPasswordRequestModel { Email = email }, "10.131.15.1");
        }
        finally
        {
            _email.Open();
        }

        await Factory.WaitForPasswordResetQueueAsync();
        AssertStatus(known, HttpStatusCode.NoContent);
        Assert.That(await CountResetTokensAsync(userId), Is.EqualTo(1));
        Assert.That(_email.SendCount, Is.EqualTo(sentBefore + 1));

        var tokensBefore = await CountAllResetTokensAsync();
        var unknown = await PostAsync("forgot-password for an unknown email", ForgotPasswordPath,
            new ForgotPasswordRequestModel { Email = "b13-12-nobody@ems-tests.invalid" }, "10.131.15.2");
        await Factory.WaitForPasswordResetQueueAsync();

        AssertStatus(unknown, HttpStatusCode.NoContent);
        Assert.That(_queue.EnqueuedCount, Is.EqualTo(queuedBefore + 2), "both requests were queued");
        Assert.That(await CountAllResetTokensAsync(), Is.EqualTo(tokensBefore), "no token for an unknown email");
        Assert.That(_email.SendCount, Is.EqualTo(sentBefore + 1), "no email for an unknown email");
    }

    [Test]
    public async Task B13_13_ForgotPassword_IsLimitedPerEmailAndAddress_TheSameForUnknownEmails()
    {
        foreach (var (email, prefix) in new[] { ("b13-13@ems-tests.invalid", "10.131.16"), ("b13-13-nobody@ems-tests.invalid", "10.131.17") })
        {
            if (prefix == "10.131.16")
                await SeedUserAsync(email, Password);
            var body = new ForgotPasswordRequestModel { Email = email };

            AssertStatus(await PostAsync($"forgot-password #1 for {email} from A", ForgotPasswordPath, body, $"{prefix}.1"), HttpStatusCode.NoContent);
            AssertStatus(await PostAsync($"forgot-password #2 for {email} from A", ForgotPasswordPath, body, $"{prefix}.1"), HttpStatusCode.NoContent);
            AssertRateLimited(await PostAsync($"forgot-password #3 for {email} from A", ForgotPasswordPath, body, $"{prefix}.1"));
            AssertStatus(await PostAsync($"forgot-password for {email} from B", ForgotPasswordPath, body, $"{prefix}.2"), HttpStatusCode.NoContent);
        }

        await Factory.WaitForPasswordResetQueueAsync();
    }

    [Test]
    public async Task B13_14_Lockout429_IsTheB05Shape_AndCarriesCorsHeaders()
    {
        const string email = "b13-14@ems-tests.invalid";
        await SeedUserAsync(email, Password);
        await LockAsync(email, "10.131.18");

        var rejected = await PostAsync("cross-origin sign-in while locked", SignInPath,
            new LoginRequestModel { Email = email, Password = Password }, "10.131.18.9", AllowedOrigin);

        var json = AssertRateLimited(rejected);
        Assert.That(json.EnumerateObject().Select(p => p.Name), Is.EqualTo(new[] { "code", "message", "retryAfterSeconds" }));
        Assert.That(rejected.Header("Access-Control-Allow-Origin"), Is.EqualTo(AllowedOrigin),
            $"{rejected.Description}: the browser can only read a 429 that carries CORS headers.");
        Assert.That(rejected.Header("Access-Control-Expose-Headers"), Does.Contain("Retry-After"),
            $"{rejected.Description}: Retry-After must be exposed to the browser.");
    }

    [Test]
    public async Task B13_17_SpellingVariants_FromOneAddress_ShareOneCounter_AndCannotLockTheAccount()
    {
        // B13 round 2 (test report F1, review C1): dotless ı, long ſ, full-width and case variants reach the same
        // account, so they must also share the one tier-1 counter. One address then gets 3 failures, not 3 per spelling.
        const string email = "b13-17-is@ems-tests.invalid";
        await SeedUserAsync(email, Password);
        var variants = Variants(email);

        var results = new List<AuthCallResult>();
        foreach (var variant in variants)
            results.Add(await SignInAsync($"wrong password as variant {results.Count + 1}", variant, Wrong, "10.131.19.1"));

        results.Take(3).ToList().ForEach(r => AssertInvalidCredentials(r));
        results.Skip(3).ToList().ForEach(r => AssertRateLimited(r));
        var user = await FindUserAsync(email);
        Assert.That(user!.FailedSignInCount, Is.EqualTo(3), "every variant reached the one account");
        Assert.That(user.LockoutCount, Is.EqualTo(0), "one address can never lock the account");
        AssertStatus(await SignInAsync("right password, full-width variant, other address", variants[4], Password, "10.131.19.2"), HttpStatusCode.OK);
    }

    [Test]
    public async Task B13_18_SpellingVariants_GiveTheSameAnswersForRealAndUnknownEmails()
    {
        const string known = "b13-18-is@ems-tests.invalid";
        const string unknown = "b13-18-is-nobody@ems-tests.invalid";
        await SeedUserAsync(known, Password);

        var knownResults = await VariantSequenceAsync(known, "10.131.20");
        var unknownResults = await VariantSequenceAsync(unknown, "10.131.21");

        Assert.That(unknownResults.Select(r => (r.StatusCode, r.Body, r.Header("Retry-After"))),
            Is.EqualTo(knownResults.Select(r => (r.StatusCode, r.Body, r.Header("Retry-After")))));
        Assert.That(knownResults[^1].StatusCode, Is.EqualTo(HttpStatusCode.TooManyRequests), "the variants added up to a lockout");
    }

    [Test]
    public async Task B13_19_LockoutHistory_IsForgottenAfterADay_TheSameForRealAndUnknownEmails()
    {
        // B13 round 2 (review C4): a real account's lockout count lapses one day after the lockout ended, as a shadow's does.
        const string known = "b13-19@ems-tests.invalid";
        const string unknown = "b13-19-nobody@ems-tests.invalid";
        await SeedUserAsync(known, Password);

        await LockAsync(known, "10.131.22");
        await LockAsync(unknown, "10.131.23");
        _clock.Advance(TimeSpan.FromSeconds(61));
        await LockAsync(known, "10.131.24");
        await LockAsync(unknown, "10.131.25");
        var secondKnown = await RetryAfterForLockedAsync(known, "10.131.24.9");
        var secondUnknown = await RetryAfterForLockedAsync(unknown, "10.131.25.9");

        _clock.Advance(TimeSpan.FromSeconds(120) + TimeSpan.FromDays(1));
        await LockAsync(known, "10.131.26");
        await LockAsync(unknown, "10.131.27");
        var lapsedKnown = await RetryAfterForLockedAsync(known, "10.131.26.9");
        var lapsedUnknown = await RetryAfterForLockedAsync(unknown, "10.131.27.9");

        Assert.That((secondKnown, secondUnknown), Is.EqualTo((120, 120)), "within a day the lockout grows for both");
        Assert.That((lapsedKnown, lapsedUnknown), Is.EqualTo((60, 60)), "after a day both start again from the base");
        Assert.That((await FindUserAsync(known))!.LockoutCount, Is.EqualTo(1));
    }

    /// <summary>Spellings that the account lookup treats as the same email: case, dotless ı, long ſ, full-width.</summary>
    private static List<string> Variants(string email)
    {
        var local = email[..email.IndexOf('@')];
        var domain = email[email.IndexOf('@')..];
        var fullWidthFirst = (char)(local[0] - 'a' + '\uFF41');
        return
        [
            email,
            email.ToUpperInvariant(),
            local.Replace('i', '\u0131') + domain,
            local + domain.Replace('s', '\u017F'),
            fullWidthFirst + local[1..] + domain,
            local.Replace('i', '\u0131').Replace('s', '\u017F') + domain.ToUpperInvariant(),
        ];
    }

    /// <summary>Lock using a different spelling for each failure: 3 + 3 + 1 failures over three addresses, then one more try.</summary>
    private async Task<List<AuthCallResult>> VariantSequenceAsync(string email, string prefix)
    {
        var variants = Variants(email);
        var results = new List<AuthCallResult>();
        for (var i = 0; i < 7; i++)
        {
            var address = i < 3 ? $"{prefix}.1" : i < 6 ? $"{prefix}.2" : $"{prefix}.3";
            results.Add(await SignInAsync($"wrong password, variant {i % variants.Count}", variants[i % variants.Count], Wrong, address));
        }

        results.Add(await SignInAsync("4th attempt from address 1, another variant", variants[5], Wrong, $"{prefix}.1"));
        results.Add(await SignInAsync("right password from a fresh address", variants[2], Password, $"{prefix}.9"));
        return results;
    }

    /// <summary>The B13_01 failure steps (3 failures and a refused 4th from A) then the B13_03 lock and a refused attempt.</summary>
    private async Task<List<AuthCallResult>> RunB01AndB03SequenceAsync(string email, string prefix)
    {
        var results = await FailAsync(email, 3, $"{prefix}.1");
        results.Add(await SignInAsync("4th attempt from A with the right password", email, Password, $"{prefix}.1"));
        results.AddRange(await FailAsync(email, 3, $"{prefix}.2"));
        results.AddRange(await FailAsync(email, 1, $"{prefix}.3"));
        results.Add(await SignInAsync("right password from a fresh address", email, Password, $"{prefix}.9"));
        return results;
    }

    /// <summary>7 failed sign-ins over three addresses (3 + 3 + 1): the threshold, never more than tier 1 allows per address.</summary>
    private async Task<List<AuthCallResult>> LockAsync(string email, string prefix)
    {
        var results = await FailAsync(email, 3, $"{prefix}.1");
        results.AddRange(await FailAsync(email, 3, $"{prefix}.2"));
        results.AddRange(await FailAsync(email, 1, $"{prefix}.3"));
        foreach (var result in results)
            AssertInvalidCredentials(result);
        return results;
    }

    private async Task<List<AuthCallResult>> FailAsync(string email, int count, string ip)
    {
        var results = new List<AuthCallResult>();
        for (var attempt = 1; attempt <= count; attempt++)
            results.Add(await SignInAsync($"wrong password #{attempt} for {email}", email, Wrong, ip));
        return results;
    }

    private Task<AuthCallResult> SignInAsync(string description, string email, string password, string ip)
        => PostAsync(description, SignInPath, new LoginRequestModel { Email = email, Password = password }, ip);

    private async Task<int> RetryAfterForLockedAsync(string email, string ip)
        => AssertRateLimited(await SignInAsync("right password while locked", email, Password, ip))
            .GetProperty("retryAfterSeconds").GetInt32();

    private async Task<int> ChecksForAsync(Func<Task<AuthCallResult>> call)
    {
        var before = _hasher.VerifyCount;
        await call();
        return _hasher.VerifyCount - before;
    }

    private static void AssertInvalidCredentials(AuthCallResult result)
    {
        AssertStatus(result, HttpStatusCode.BadRequest);
        Assert.That(Parse(result).GetProperty("message").GetString(), Is.EqualTo(InvalidCredentials), result.Description);
    }

    private async Task<string> SeedResetTokenAsync(string email)
    {
        var rawToken = $"b13-reset-{Guid.NewGuid():N}";
        var userId = (await FindUserAsync(email))!.Id;
        await Factory.ChangeUserManagementDatabaseAsync((db, _) =>
        {
            db.PasswordResetTokens.Add(new PasswordResetToken
            {
                UserId = userId,
                TokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken))),
                ExpiresAtUtc = DateTime.UtcNow.AddMinutes(30),
                CreatedAtUtc = DateTime.UtcNow,
            });
            return Task.CompletedTask;
        });
        return rawToken;
    }

    private Task<int> CountResetTokensAsync(int userId)
        => Factory.QueryUserManagementDatabaseAsync(db => db.PasswordResetTokens.CountAsync(t => t.UserId == userId));

    private Task<int> CountAllResetTokensAsync()
        => Factory.QueryUserManagementDatabaseAsync(db => db.PasswordResetTokens.CountAsync());
}
