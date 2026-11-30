using System.Net;
using EMS.API.IntegrationTests.Harness;
using Pukar.Usermanagement.Contracts.Auth;

namespace EMS.API.IntegrationTests.Auth;

/// <summary>
/// B05, updated for B13: failed sign-ins and forgot-password requests are also limited per normalised email
/// <b>and client address</b> (no longer across all addresses, so one address cannot keep a known user out).
/// This host allows 2 per (email, address) (per-IP limits are high), and turns the reset cooldown off so the
/// number of reset tokens equals the number of reset emails the API sent.
/// </summary>
[TestFixture]
public sealed class PerEmailLimitTests : AuthEndpointTestFixture
{
    private const string Password = "B05-Correct-Horse-42!";

    protected override IReadOnlyDictionary<string, string?> HostSettings => new Dictionary<string, string?>
    {
        ["AuthRateLimiting:SignInPerIp:PermitLimit"] = "100",
        ["AuthRateLimiting:SignInPerEmail:PermitLimit"] = "2",
        ["AuthRateLimiting:SignInPerEmail:WindowSeconds"] = "300",
        ["AuthRateLimiting:ForgotPasswordPerIp:PermitLimit"] = "100",
        ["AuthRateLimiting:ForgotPasswordPerEmail:PermitLimit"] = "2",
        ["AuthRateLimiting:ForgotPasswordPerEmail:WindowSeconds"] = "3600",
        ["PasswordReset:RequestCooldownSeconds"] = "0",
        ["PasswordReset:MaxEmailsPerHour"] = "2",
    };

    [Test]
    public async Task B05_07_SignInPerEmail_CountsPerEmailAndAddress_AndOnlyForThatEmail()
    {
        // B13: the limit is per (email, address). A second address is not limited by the first one's failures.
        var target = new LoginRequestModel { Email = "b05-07-a@ems-tests.invalid", Password = "Wrong-password-1" };

        AssertStatus(await PostAsync("sign-in #1 for a from IP 1", SignInPath, target, "10.7.0.1"), HttpStatusCode.BadRequest);
        AssertStatus(await PostAsync("sign-in #2 for a from IP 1", SignInPath, target, "10.7.0.1"), HttpStatusCode.BadRequest);
        var thirdFromFirstIp = await PostAsync("sign-in #3 for a from IP 1", SignInPath, target, "10.7.0.1");
        var fromSecondIp = await PostAsync("sign-in for a from IP 2", SignInPath, target, "10.7.0.2");
        var otherEmail = await PostAsync("sign-in for b from IP 1", SignInPath,
            new LoginRequestModel { Email = "b05-07-b@ems-tests.invalid", Password = "Wrong-password-1" }, "10.7.0.1");

        AssertRateLimited(thirdFromFirstIp);
        AssertStatus(fromSecondIp, HttpStatusCode.BadRequest);
        AssertStatus(otherEmail, HttpStatusCode.BadRequest);
    }

    [Test]
    public async Task B05_08_SignInPerEmail_NormalisesCaseAndSpaces()
    {
        const string ip = "10.8.0.1";

        AssertNotRateLimited(await PostAsync("sign-in as upper case", SignInPath,
            new LoginRequestModel { Email = "B05-08@EMS-Tests.invalid", Password = "Wrong-password-1" }, ip));
        AssertNotRateLimited(await PostAsync("sign-in with spaces", SignInPath,
            new LoginRequestModel { Email = "  b05-08@ems-tests.invalid  ", Password = "Wrong-password-1" }, ip));
        var third = await PostAsync("sign-in as lower case", SignInPath,
            new LoginRequestModel { Email = "b05-08@ems-tests.invalid", Password = "Wrong-password-1" }, ip);

        AssertRateLimited(third);
    }

    [Test]
    public async Task B05_09_ForgotPasswordPerEmail_ThirdRequestIs429_AndSendsNoFurtherEmail()
    {
        // B13: per (email, address), so all three requests come from one address; the email is sent by the
        // background worker, so token counts are read after the queue has emptied.
        const string email = "b05-09@ems-tests.invalid";
        const string ip = "10.9.0.1";
        await SeedUserAsync(email, Password);
        var userId = (await FindUserAsync(email))!.Id;
        var body = new ForgotPasswordRequestModel { Email = email };

        AssertStatus(await PostAsync("forgot-password #1", ForgotPasswordPath, body, ip), HttpStatusCode.NoContent);
        AssertStatus(await PostAsync("forgot-password #2", ForgotPasswordPath, body, ip), HttpStatusCode.NoContent);
        await Factory.WaitForPasswordResetQueueAsync();
        var tokensBefore = await CountResetTokensAsync(userId);
        var third = await PostAsync("forgot-password #3", ForgotPasswordPath, body, ip);
        await Factory.WaitForPasswordResetQueueAsync();

        AssertRateLimited(third);
        Assert.That(tokensBefore, Is.EqualTo(2), "Each allowed request (cooldown off) creates one reset token and email.");
        Assert.That(await CountResetTokensAsync(userId), Is.EqualTo(tokensBefore),
            "A limited request must not create a reset token or send an email.");
    }

    [Test]
    public async Task B05_09b_ForgotPassword_AcrossAddresses_SendsNoMoreThanTheHourlyCapToOneInbox()
    {
        // B13 round 2 (review C3): the old B05_09 cross-address cap, now silent. Requests from three addresses (and a
        // variant spelling) all answer 204 straight away, but the worker sends at most PasswordReset:MaxEmailsPerHour (2).
        const string email = "b05-09b@ems-tests.invalid";
        await SeedUserAsync(email, Password);
        var userId = (await FindUserAsync(email))!.Id;

        AssertStatus(await PostAsync("forgot-password from IP 1", ForgotPasswordPath, new ForgotPasswordRequestModel { Email = email }, "10.9.1.1"), HttpStatusCode.NoContent);
        AssertStatus(await PostAsync("forgot-password from IP 2", ForgotPasswordPath, new ForgotPasswordRequestModel { Email = email.ToUpperInvariant() }, "10.9.1.2"), HttpStatusCode.NoContent);
        AssertStatus(await PostAsync("forgot-password from IP 3 (long s)", ForgotPasswordPath, new ForgotPasswordRequestModel { Email = "b05-09b@em\u017F-te\u017Ft\u017F.invalid" }, "10.9.1.3"), HttpStatusCode.NoContent);
        await Factory.WaitForPasswordResetQueueAsync();

        Assert.That(await CountResetTokensAsync(userId), Is.EqualTo(2), "at most two reset emails an hour reach one inbox");
    }

    [Test]
    public async Task B05_10_ForgotPasswordPerEmail_UnknownEmail_GetsTheSameSequence()
    {
        var body = new ForgotPasswordRequestModel { Email = "b05-10-nobody@ems-tests.invalid" };

        AssertStatus(await PostAsync("forgot-password #1 (unknown email)", ForgotPasswordPath, body, "10.10.0.1"), HttpStatusCode.NoContent);
        AssertStatus(await PostAsync("forgot-password #2 (unknown email)", ForgotPasswordPath, body, "10.10.0.1"), HttpStatusCode.NoContent);
        var third = await PostAsync("forgot-password #3 (unknown email)", ForgotPasswordPath, body, "10.10.0.1");

        AssertRateLimited(third);
    }

    [Test]
    public async Task B05_17_OverLongEmail_GetsNoPerEmailCounter_AndTheNormalAnswer()
    {
        // 321 characters: over the 320 cap, so it is never counted (or stored) per email. The per-IP
        // limit (high in this host) still applies, and every attempt gets the normal sign-in failure.
        var longEmail = new string('a', 321 - "@ems-tests.invalid".Length) + "@ems-tests.invalid";
        var body = new LoginRequestModel { Email = longEmail, Password = "Wrong-password-1" };
        var normal = await PostAsync("sign-in for an unknown normal email", SignInPath,
            new LoginRequestModel { Email = "b05-17-normal@ems-tests.invalid", Password = "Wrong-password-1" }, "10.17.0.2");

        for (var attempt = 1; attempt <= 3; attempt++)
        {
            var result = await PostAsync($"sign-in #{attempt} with a 321-character email", SignInPath, body, "10.17.0.1");
            AssertStatus(result, HttpStatusCode.BadRequest);
            Assert.That(result.Body, Is.EqualTo(normal.Body),
                $"{result.Description}: must get the same answer as any unknown email.");
        }

        var forgot = new ForgotPasswordRequestModel { Email = longEmail };
        for (var attempt = 1; attempt <= 3; attempt++)
            AssertStatus(await PostAsync($"forgot-password #{attempt} with a 321-character email", ForgotPasswordPath, forgot, "10.17.0.1"),
                HttpStatusCode.NoContent);
    }

    private Task<int> CountResetTokensAsync(int userId)
        => Factory.QueryUserManagementDatabaseAsync(db =>
            Task.FromResult(db.PasswordResetTokens.Count(t => t.UserId == userId)));
}
