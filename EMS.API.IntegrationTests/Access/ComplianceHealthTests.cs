using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using EMS.API.IntegrationTests.Harness;
using EMS.Application.Services.Compliance;
using EMS.Domain.DbModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EMS.API.IntegrationTests.Access;

/// <summary>
/// B20 (AC-1, AC-6, AC-9, AC-10, AC-26 to AC-30, AC-38, AC-53): the compliance checks through the real API on the
/// <see cref="ComplianceSeed"/> rows, the Fix screens' named filters on the same rows, and a test-only check added in
/// the factory with one registration, which appears in its sort position with no other change.
/// </summary>
[TestFixture]
public sealed class ComplianceHealthTests : AccessTestFixture
{
    private const int EmptyOrganizationId = 9899;
    private const string TestOnlyKey = "test-only-check";
    private const string ThrowawayKey = "throwaway-check";

    private static readonly Regex Digit = new(@"\d", RegexOptions.CultureInvariant);
    private static readonly Regex DaysValue = new(@"days=\d+", RegexOptions.CultureInvariant);

    private static string Checks(int organizationId) => $"/api/Compliance/checks?organizationId={organizationId}";

    // Round 2 (Tester D1): two extra checks, each added with one registration and no other change. The throwaway one is
    // in no expected-count list, which proves a new check does not break these tests.
    protected override void ConfigureTestServices(IServiceCollection services)
    {
        services.AddScoped<IComplianceCheck, TestOnlyCheck>();
        services.AddScoped<IComplianceCheck, ThrowawayCheck>();
    }

    [OneTimeSetUp]
    public async Task AddRowsAsync()
    {
        await Factory.ChangeDatabaseAsync(ComplianceSeed.AddRowsAsync);
        await Factory.ChangeDatabaseAsync(db =>
        {
            db.Organizations.Add(new Organization { Id = EmptyOrganizationId, Name = "B20 Empty Org", IsActive = true });
            return Task.CompletedTask;
        });
        await Factory.ChangeUserManagementDatabaseAsync(ComplianceSeed.AddUsersAsync);
    }

    [Test]
    public async Task EveryRegisteredCheck_IsPresent_AndTheSeededOnesCountExactly()
    {
        var checks = await GetChecksAsync(TestSeed.O1.Id);

        var counts = checks.ToDictionary(c => c.GetProperty("key").GetString()!, c => c.GetProperty("count").GetInt32());
        var expected = ComplianceSeed.ExpectedCounts.ToDictionary(x => x.Key, x => x.Value);
        expected[TestOnlyKey] = 7;
        Assert.Multiple(() =>
        {
            Assert.That(counts.Keys, Is.EquivalentTo(RegisteredKeys()), "one result per registered check");
            Assert.That(counts.ContainsKey(ThrowawayKey), Is.True, "a check with no seed row still appears");
            foreach (var (key, count) in expected)
                Assert.That(counts.TryGetValue(key, out var actual) ? actual : -1, Is.EqualTo(count), key);
        });
    }

    [Test]
    public async Task EveryResult_HasTheFields_AndFollowsTheSeverityRule()
    {
        var checks = await GetChecksAsync(TestSeed.O1.Id);

        Assert.Multiple(() =>
        {
            foreach (var check in checks)
            {
                var key = check.GetProperty("key").GetString();
                var count = check.GetProperty("count").GetInt32();
                var why = check.GetProperty("whyItMatters").GetString()!;
                var fixRoute = check.GetProperty("fixRoute").GetString()!;
                Assert.That(check.GetProperty("title").GetString(), Is.Not.Empty, key);
                Assert.That(check.GetProperty("countText").GetString(), Does.StartWith($"{count} "), key);
                Assert.That(check.GetProperty("fixLabel").GetString(), Is.Not.Empty, key);
                Assert.That(check.GetProperty("area").GetString(), Is.Not.Empty, key);
                Assert.That(why, Does.EndWith("."), key);
                Assert.That(why.Count(c => c is '.' or '!' or '?'), Is.EqualTo(1), key);
                Assert.That(why.Length, Is.LessThanOrEqualTo(160), key);
                Assert.That(fixRoute, Does.StartWith("/"), key);
                Assert.That(Digit.IsMatch(DaysValue.Replace(fixRoute, "days=")), Is.False, $"{key}: {fixRoute} holds an id");
                if (count == 0)
                {
                    Assert.That(check.GetProperty("severity").ValueKind, Is.EqualTo(JsonValueKind.Null), key);
                    Assert.That(check.GetProperty("status").GetString(), Is.EqualTo("AllClear"), key);
                }
                else
                {
                    Assert.That(check.GetProperty("severity").GetString(), Is.AnyOf("Warning", "Notice"), key);
                    Assert.That(check.GetProperty("status").GetString(), Is.EqualTo("Attention"), key);
                }
            }
        });
    }

    [Test]
    public async Task Response_HasNoScoreOrTotal_AndIsNotStored()
    {
        using var client = Factory.CreateClientAs(TestUsers.Admin);
        using var response = await client.GetAsync(Checks(TestSeed.O1.Id));
        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);

        Assert.Multiple(() =>
        {
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(response.Headers.CacheControl?.NoStore, Is.True);
            Assert.That(
                json.RootElement.EnumerateObject().Select(p => p.Name),
                Is.EquivalentTo(new[] { "organizationId", "checkedAtUtc", "checkedAtText", "checks" }));
            Assert.That(json.RootElement.GetProperty("checkedAtText").GetString(), Does.EndWith("(UTC)"));
            Assert.That(body, Does.Not.Contain("Nina").And.Not.Contain("score").And.Not.Contain("percent"));
        });
    }

    [Test]
    public async Task ChecksComeInSortOrder_AndTheTestOnlyCheckIsInItsPlace()
    {
        var keys = (await GetChecksAsync(TestSeed.O1.Id)).Select(c => c.GetProperty("key").GetString()).ToList();
        var expected = RegisteredKeys();
        using var scope = Factory.Services.CreateScope();
        var before = scope.ServiceProvider.GetServices<IComplianceCheck>().Count(c => c.SortOrder < 15);

        Assert.Multiple(() =>
        {
            Assert.That(keys, Is.EqualTo(expected), "the registered checks by sort order");
            Assert.That(keys.IndexOf(TestOnlyKey), Is.EqualTo(before), "after every check sorted before 15");
            Assert.That(keys.Last(), Is.EqualTo(ThrowawayKey), "sort order 999 is last");
        });
    }

    [Test]
    public async Task OrganizationWithNoData_IsAllClear()
    {
        var checks = await GetChecksAsync(EmptyOrganizationId);

        Assert.Multiple(() =>
        {
            foreach (var check in checks)
            {
                Assert.That(check.GetProperty("count").GetInt32(), Is.EqualTo(0), check.GetProperty("key").GetString());
                Assert.That(check.GetProperty("status").GetString(), Is.EqualTo("AllClear"));
            }
        });
    }

    [Test]
    public async Task FixScreens_ListWhatTheChecksCounted()
    {
        var o1 = TestSeed.O1.Id;
        var noManager = await GetJsonAsync($"/api/Employees/directory?organizationId={o1}&managerStatus=none");
        var noLogin = await GetJsonAsync($"/api/Employees/directory?organizationId={o1}&loginLinkStatus=not_linked&scope=current");
        var disabled = await GetJsonAsync($"/api/Employees/directory?organizationId={o1}&loginLinkStatus=disabled&scope=current");
        var soon = await GetJsonAsync($"/api/Documents?organizationId={o1}&expiryStatus=soon");
        var expired = await GetJsonAsync($"/api/Documents?organizationId={o1}&expiryStatus=expired");
        var tasks = await GetJsonAsync($"/api/Tasks?organizationId={o1}&overdueOnboardingOnly=true");

        Assert.Multiple(() =>
        {
            Assert.That(noManager.GetProperty("totalCount").GetInt32(), Is.EqualTo(ComplianceSeed.ExpectedCounts["employees-without-manager"]));
            Assert.That(noLogin.GetProperty("totalCount").GetInt32(), Is.EqualTo(ComplianceSeed.ExpectedCounts["employees-without-login"]));
            Assert.That(disabled.GetProperty("totalCount").GetInt32(), Is.EqualTo(ComplianceSeed.ExpectedCounts["employees-login-disabled"]));
            Assert.That(soon.GetProperty("totalCount").GetInt32(), Is.EqualTo(ComplianceSeed.ExpectedCounts["documents-expiring-soon"]));
            Assert.That(expired.GetProperty("totalCount").GetInt32(), Is.EqualTo(ComplianceSeed.ExpectedCounts["documents-expired"]));
            Assert.That(tasks.GetArrayLength(), Is.EqualTo(ComplianceSeed.ExpectedCounts["onboarding-tasks-overdue"]));
        });
    }

    [Test]
    public async Task TasksFilter_WithoutOrganization_Is400()
        => await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Get, "/api/Tasks?overdueOnboardingOnly=true", HttpStatusCode.BadRequest);

    [Test]
    public void PendingLeaveDaysZero_TheApiDoesNotStart_AndNamesTheOption()
    {
        var factory = new EmsApiFactory(new Dictionary<string, string?> { ["ComplianceChecks:PendingLeaveDays"] = "0" });
        try
        {
            var error = Assert.Catch(() => _ = factory.Services);
            var messages = Flatten(error).Select(e => e.Message).ToList();
            Assert.That(messages.Any(m => m.Contains("ComplianceChecks:PendingLeaveDays", StringComparison.Ordinal)), Is.True, string.Join(" | ", messages));
            Assert.That(Flatten(error).OfType<OptionsValidationException>(), Is.Not.Empty);
        }
        finally
        {
            try
            {
                factory.Dispose();
            }
            catch (Exception)
            {
                // The host never started; disposing it may throw again.
            }
        }
    }

    private static IEnumerable<Exception> Flatten(Exception? error)
    {
        for (var current = error; current is not null; current = current.InnerException)
        {
            yield return current;
            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions.SelectMany(Flatten))
                    yield return inner;
            }
        }
    }

    /// <summary>The keys of every check registered in this host, by sort order.</summary>
    private List<string> RegisteredKeys()
    {
        using var scope = Factory.Services.CreateScope();
        return scope.ServiceProvider.GetServices<IComplianceCheck>().OrderBy(c => c.SortOrder).Select(c => c.Key).ToList();
    }

    private async Task<List<JsonElement>> GetChecksAsync(int organizationId)
    {
        var json = await GetJsonAsync(Checks(organizationId));
        return json.GetProperty("checks").EnumerateArray().ToList();
    }

    private async Task<JsonElement> GetJsonAsync(string path)
    {
        var body = await ExpectStatusAsync(TestUsers.Admin, HttpMethod.Get, path, HttpStatusCode.OK);
        return ParseJson(body, TestUsers.Admin, HttpMethod.Get, path);
    }

    /// <summary>Round 2 (D1): a throwaway check with no seed row and no expected count, added with one registration.</summary>
    private sealed class ThrowawayCheck : IComplianceCheck
    {
        public string Key => ThrowawayKey;

        public int SortOrder => 999;

        public ComplianceSeverity Severity => ComplianceSeverity.Notice;

        public string Area => "People";

        public ComplianceCheckText Describe(ComplianceCheckContext context)
            => new("Throwaway check", "This check proves a new check needs no test edits.", "/compliance", "Open the throwaway page");

        public Task<ComplianceCheckOutcome> RunAsync(ComplianceCheckContext context, CancellationToken cancellationToken)
            => Task.FromResult(new ComplianceCheckOutcome(0, ComplianceText.Count(0, "thing", "things"), Describe(context)));
    }

    /// <summary>AC-53: a check that exists only in this test host, added with one registration.</summary>
    private sealed class TestOnlyCheck : IComplianceCheck
    {
        public string Key => TestOnlyKey;

        public int SortOrder => 15;

        public ComplianceSeverity Severity => ComplianceSeverity.Notice;

        public string Area => "People";

        public ComplianceCheckText Describe(ComplianceCheckContext context)
            => new("Test-only check", "This check exists only in the integration tests.", "/compliance", "Open the page");

        public Task<ComplianceCheckOutcome> RunAsync(ComplianceCheckContext context, CancellationToken cancellationToken)
        {
            var count = context.OrganizationId == TestSeed.O1.Id ? 7 : 0;
            return Task.FromResult(new ComplianceCheckOutcome(count, ComplianceText.Count(count, "thing", "things"), Describe(context)));
        }
    }
}
