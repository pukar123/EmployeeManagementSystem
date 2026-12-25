using System.Net;
using System.Text.Json;
using EMS.API.IntegrationTests.Harness;

namespace EMS.API.IntegrationTests.Startup;

/// <summary>
/// B21 AC-25: on ASP.NET Core 10 the Development-only OpenAPI document is still served at /openapi/v1.json, and it is
/// now an OpenAPI 3.1 document.
/// </summary>
[TestFixture]
public sealed class OpenApiDocumentTests
{
    [Test]
    public async Task Development_ServesAnOpenApi31Document()
    {
        using var factory = new EmsApiFactory(new Dictionary<string, string?>
        {
            ["environment"] = "Development",
            // Development turns these on in appsettings.Development.json; the InMemory databases cannot migrate.
            ["Database:ApplyMigrationsOnStartup"] = "false",
            ["SeedAdmin:Enabled"] = "false",
        });
        using var client = factory.CreateAnonymousClient();

        using var response = await client.GetAsync("/openapi/v1.json");
        var body = await response.Content.ReadAsStringAsync();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), body);
        using var document = JsonDocument.Parse(body);
        Assert.Multiple(() =>
        {
            Assert.That(document.RootElement.GetProperty("openapi").GetString(), Does.StartWith("3.1."));
            Assert.That(document.RootElement.GetProperty("paths").EnumerateObject().Any(), Is.True, "The document lists no paths.");
        });
    }
}
