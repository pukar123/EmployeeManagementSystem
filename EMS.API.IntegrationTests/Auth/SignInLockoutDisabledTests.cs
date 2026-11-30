using System.Net;
using EMS.API.IntegrationTests.Harness;
using Pukar.Usermanagement.Contracts.Auth;

namespace EMS.API.IntegrationTests.Auth;

/// <summary>
/// B13_15: <c>SignInLockout:Enabled = false</c> turns the account lockout (and the shadow state) off. Tier 1 stays on,
/// so the failures are spread over addresses; the account is never locked and the row's lockout fields stay empty.
/// </summary>
[TestFixture]
public sealed class SignInLockoutDisabledTests : AuthEndpointTestFixture
{
    private const string Password = "B13-Correct-Horse-42!";

    protected override IReadOnlyDictionary<string, string?> HostSettings => new Dictionary<string, string?>
    {
        ["AuthRateLimiting:SignInPerIp:PermitLimit"] = "100",
        ["SignInLockout:Enabled"] = "false",
        ["SignInLockout:AccountThreshold"] = "2",
    };

    [Test]
    public async Task B13_15a_LockoutOff_TwentyFailuresNeverLock()
    {
        const string email = "b13-15a@ems-tests.invalid";
        await SeedUserAsync(email, Password);

        for (var attempt = 1; attempt <= 20; attempt++)
        {
            var result = await PostAsync($"wrong password #{attempt}", SignInPath,
                new LoginRequestModel { Email = email, Password = "Wrong-password-1" }, $"10.135.1.{attempt}");
            AssertStatus(result, HttpStatusCode.BadRequest);
        }

        var unknown = await PostAsync("unknown email after many failures", SignInPath,
            new LoginRequestModel { Email = "b13-15a-nobody@ems-tests.invalid", Password = "Wrong-password-1" }, "10.135.2.1");
        var signIn = await PostAsync("right password", SignInPath,
            new LoginRequestModel { Email = email, Password = Password }, "10.135.1.99");

        AssertStatus(unknown, HttpStatusCode.BadRequest);
        AssertStatus(signIn, HttpStatusCode.OK);
        var user = await FindUserAsync(email);
        Assert.That(user!.LockoutCount, Is.EqualTo(0));
        Assert.That(user.LockoutEndUtc, Is.Null);
    }
}
