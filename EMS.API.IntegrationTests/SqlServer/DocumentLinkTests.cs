using System.Net;
using EMS.API.IntegrationTests.Harness;
using EMS.Application.DTOs.Document;
using Microsoft.EntityFrameworkCore;

namespace EMS.API.IntegrationTests.SqlServer;

/// <summary>
/// B27-05 and B27-06: the B09 document edit keeps the unique <c>EmployeeDocuments (EmployeeId, DocumentId)</c> index on a
/// real SQL Server, where a second insert for the same pair would fail. Seeds its own organisation, employees A and B,
/// a document type and one document per case, each linked to A. Calls as <see cref="TestUsers.Admin"/> (a document admin).
/// </summary>
public sealed class DocumentLinkTests : SqlServerTestFixture
{
    private const string DocumentsPath = "/api/Documents";

    private SeededEmployee _ownerA = null!;
    private SeededEmployee _ownerB = null!;
    private int _documentTypeId;
    private int _sameOwnerDocumentId;
    private int _ownerChangeDocumentId;

    [OneTimeSetUp]
    public async Task SeedAsync()
    {
        var organization = await Seed.AddOrganizationAsync("B27 Document Org");
        _ownerA = await Seed.AddEmployeeAsync(organization, "A");
        _ownerB = await Seed.AddEmployeeAsync(organization, "B");
        _documentTypeId = await Seed.AddDocumentTypeAsync("B27 Contract");
        _sameOwnerDocumentId = await Seed.AddDocumentAsync(_documentTypeId, "B27-05 document", _ownerA);
        _ownerChangeDocumentId = await Seed.AddDocumentAsync(_documentTypeId, "B27-06 document", _ownerA);
    }

    [Test]
    public async Task B27_05_EditNameWithTheSameOwner_KeepsOneActiveLink()
    {
        var path = One(_sameOwnerDocumentId);
        var admin = TestUsers.Admin;
        var body = await ExpectStatusAsync(admin, HttpMethod.Put, path, HttpStatusCode.OK, Update("B27-05 renamed", _ownerA));
        var json = ParseJson(body, admin, HttpMethod.Put, path);

        var storedName = await Factory.QueryDatabaseAsync(db => db.Documents.AsNoTracking()
            .Where(d => d.Id == _sameOwnerDocumentId)
            .Select(d => d.Name)
            .SingleAsync());
        var links = await LinksAsync(_sameOwnerDocumentId);

        Assert.Multiple(() =>
        {
            Assert.That(json.GetProperty("name").GetString(), Is.EqualTo("B27-05 renamed"), "Response name");
            Assert.That(storedName, Is.EqualTo("B27-05 renamed"), "Stored name");
            Assert.That(links, Has.Count.EqualTo(1), "Editing with the same owner must not add a second link.");
            Assert.That(links[0].EmployeeId, Is.EqualTo(_ownerA.EmployeeId), "Link owner");
            Assert.That(links[0].IsActive && !links[0].IsDeleted, Is.True, "The link must stay active and not deleted.");
        });
    }

    [Test]
    public async Task B27_06_OwnerAToBThenBackToA_KeepsOneLinkPerEmployee()
    {
        var path = One(_ownerChangeDocumentId);
        var admin = TestUsers.Admin;
        await ExpectStatusAsync(admin, HttpMethod.Put, path, HttpStatusCode.OK, Update("B27-06 to B", _ownerB));
        await ExpectStatusAsync(admin, HttpMethod.Put, path, HttpStatusCode.OK, Update("B27-06 back to A", _ownerA));

        var links = await LinksAsync(_ownerChangeDocumentId);
        var linkA = links.Where(l => l.EmployeeId == _ownerA.EmployeeId).ToList();
        var linkB = links.Where(l => l.EmployeeId == _ownerB.EmployeeId).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(links, Has.Count.EqualTo(2), "One row for A and one for B, nothing else.");
            Assert.That(linkA, Has.Count.EqualTo(1), "Exactly one row for A");
            Assert.That(linkB, Has.Count.EqualTo(1), "Exactly one row for B");
        });
        Assert.Multiple(() =>
        {
            Assert.That(linkA[0].IsActive && !linkA[0].IsDeleted, Is.True, "A's link must be active again.");
            Assert.That(!linkB[0].IsActive && linkB[0].IsDeleted, Is.True, "B's link must be retired.");
        });
    }

    private Task<List<LinkRow>> LinksAsync(int documentId)
        => Factory.QueryDatabaseAsync(db => db.EmployeeDocuments.AsNoTracking()
            .Where(ed => ed.DocumentId == documentId)
            .Select(ed => new LinkRow(ed.EmployeeId, ed.IsActive, ed.IsDeleted))
            .ToListAsync());

    private UpdateDocumentRequestModel Update(string name, SeededEmployee owner) => new()
    {
        Name = name,
        DocumentTypeId = _documentTypeId,
        EmployeeId = owner.EmployeeId,
    };

    private static string One(int id) => $"{DocumentsPath}/{id}";

    private sealed record LinkRow(int EmployeeId, bool IsActive, bool IsDeleted);
}
