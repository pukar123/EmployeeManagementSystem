using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace EMS.API.IntegrationTests.Harness;

/// <summary>
/// Base class for access-test fixtures: one in-memory API and one seeded database per fixture.
/// Tests in a fixture share the database, so a test that changes data must create its own rows.
/// </summary>
public abstract class AccessTestFixture
{
    private const int BodyPreviewLength = 400;

    // The API uses the ASP.NET Core defaults: camelCase names, case-insensitive reading, enums as numbers.
    private static readonly JsonSerializerOptions ApiJson = new(JsonSerializerDefaults.Web);

    private EmsApiFactory? _factory;

    protected EmsApiFactory Factory
        => _factory ?? throw new InvalidOperationException("The API has not been started for this fixture.");

    /// <summary>
    /// Extra host settings for this fixture's API, applied after the harness defaults.
    /// Override in a fixture that needs different settings (for example low rate limits).
    /// </summary>
    protected virtual IReadOnlyDictionary<string, string?>? HostSettings => null;

    /// <summary>
    /// Extra test-only service changes for this fixture's API, applied after the harness's own (for example a fake
    /// clock or a counting password hasher, B13). The default changes nothing.
    /// </summary>
    protected virtual void ConfigureTestServices(IServiceCollection services)
    {
    }

    [OneTimeSetUp]
    public async Task StartApiAsync()
    {
        _factory = await StartFactoryAsync();
    }

    [OneTimeTearDown]
    public async Task StopApiAsync()
    {
        if (_factory is not null)
            await _factory.DisposeAsync();

        await AfterApiStoppedAsync();
    }

    /// <summary>
    /// Creates and seeds this fixture's API. The default is an InMemory host seeded with <see cref="TestSeed"/>.
    /// <see cref="SqlServerTestFixture"/> overrides it to use real SQL Server databases instead.
    /// </summary>
    protected virtual async Task<EmsApiFactory> StartFactoryAsync()
    {
        var factory = new EmsApiFactory(HostSettings, configureTestServices: ConfigureTestServices);
        await factory.InitialiseAsync();
        return factory;
    }

    /// <summary>Runs after the API has been disposed (also when start-up failed), e.g. to drop test databases.</summary>
    protected virtual Task AfterApiStoppedAsync() => Task.CompletedTask;

    /// <summary>
    /// Sends the request as <paramref name="user"/> and asserts the status code.
    /// <paramref name="body"/>, when given, is sent in the same shape the web client sends: an <see cref="UploadBody"/>
    /// as <c>multipart/form-data</c> (B26), anything else as JSON. Raw <see cref="HttpContent"/> is refused before
    /// sending (see <see cref="SendCaseAsync"/>).
    /// Returns the response body so the test can check fields in it.
    /// </summary>
    protected async Task<string> ExpectStatusAsync(
        TestUser user,
        HttpMethod method,
        string path,
        HttpStatusCode expected,
        object? body = null)
    {
        var (status, responseBody) = await SendCaseAsync(user, method, path, body);

        Assert.That(status, Is.EqualTo(expected), StatusMessage(user, method, path, body, expected, status, responseBody));

        return responseBody;
    }

    /// <summary>
    /// Sends one case's request without checking the status (B26). <see cref="ExpectStatusAsync"/> uses it; call it
    /// directly only to test the harness itself. Throws <see cref="ArgumentException"/> before sending when
    /// <paramref name="body"/> is raw <see cref="HttpContent"/>, which would otherwise be serialised as JSON.
    /// </summary>
    protected async Task<(HttpStatusCode Status, string Body)> SendCaseAsync(
        TestUser user,
        HttpMethod method,
        string path,
        object? body = null)
    {
        if (body is HttpContent)
        {
            throw new ArgumentException(
                $"{user.Description} -> {method} {path}: the body is a {body.GetType().Name}, which would be sent as JSON. " +
                $"Pass an {nameof(UploadBody)} for a file upload (or the API's request model for JSON).",
                nameof(body));
        }

        using var client = Factory.CreateClientAs(user);
        using var request = new HttpRequestMessage(method, path);
        request.Content = body switch
        {
            null => null,
            UploadBody upload => upload.ToContent(),
            _ => JsonContent.Create(body, body.GetType(), options: ApiJson),
        };

        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    /// <summary>
    /// The message a failed status check reports: who, method and path, the kind of body (and file names for an
    /// upload), expected and actual status, and the start of the response body.
    /// </summary>
    protected static string StatusMessage(
        TestUser user,
        HttpMethod method,
        string path,
        object? body,
        HttpStatusCode expected,
        HttpStatusCode actual,
        string responseBody)
        => $"{user.Description} -> {method} {path}{BodyNote(body)}: " +
           $"expected {(int)expected} {expected}, got {(int)actual} {actual}. " +
           $"Body starts: {Preview(responseBody)}";

    /// <summary>
    /// One row for a <c>[TestCaseSource]</c> status test: user, method and path, expected status, and an
    /// optional body (a JSON request model, or an <see cref="UploadBody"/> for a file upload).
    /// The test method receives (user, method, path, expected, body).
    /// </summary>
    protected static TestCaseData Case(
        string id,
        TestUser user,
        HttpMethod method,
        string path,
        HttpStatusCode expected,
        object? body = null)
        => new TestCaseData(user, method, path, expected, body)
            .SetName($"{id} {TestName(user.Description)} {method} {TestName(path)}{UploadName(body)} returns {(int)expected}");

    /// <summary>Parses a JSON response body, failing with a readable message if it is not JSON.</summary>
    protected static JsonElement ParseJson(string body, TestUser user, HttpMethod method, string path)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            Assert.Fail($"{user.Description} -> {method} {path}: response is not JSON ({ex.Message}). Body starts: {Preview(body)}");
            throw;
        }
    }

    /// <summary>Failure message for a body check: who, what, expected, actual and the body start.</summary>
    protected static string BodyMessage(
        TestUser user, HttpMethod method, string path, string field, string expected, string body)
        => $"{user.Description} -> {method} {path}: expected {field} {expected}. Body starts: {Preview(body)}";

    // Test names avoid brackets and dots, which test runners read as parameters and namespaces.
    private static string TestName(string text)
        => text.Replace("(", string.Empty).Replace(")", string.Empty).Replace(".", "_");

    // B26: upload rows name their files, without the brackets, dots and commas a file name may hold.
    private static string UploadName(object? body)
    {
        if (body is not UploadBody upload)
            return string.Empty;

        var files = TestName(upload.FileNames).Replace("[", string.Empty).Replace("]", string.Empty).Replace(",", string.Empty);
        return $" with upload {files}";
    }

    private static string BodyNote(object? body) => body switch
    {
        null => string.Empty,
        UploadBody upload => $" (with file upload: {upload.FileNames})",
        _ => " (with JSON body)",
    };

    private static string Preview(string body)
    {
        if (string.IsNullOrEmpty(body))
            return "(empty)";

        return body.Length <= BodyPreviewLength ? body : body[..BodyPreviewLength] + "...";
    }
}
