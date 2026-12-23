using EMS.Application.Services.Compliance.Checks;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using static EMS.Application.UnitTests.Compliance.ComplianceTestData;

namespace EMS.Application.UnitTests.Compliance;

/// <summary>B20 C2 (AC-14, AC-15): documents expiring within 30 days (4) and documents that have expired (2).</summary>
public sealed class DocumentsExpiryCheckTests
{
    public const int D1 = 101, D2 = 102, D3 = 103, D4 = 104, D5 = 105, D6 = 106, D7 = 107, D8 = 108, D9 = 109, D10 = 110, D11 = 111, D12 = 112, E1 = 121, E2 = 122;

    /// <summary>The §12.1 C2 seed. Every document is linked to a current employee unless the line says otherwise.</summary>
    public static List<Document> C2Seed()
    {
        var current = Emp(1, "Current");
        var second = Emp(2, "Second");
        var archived = Emp(3, "Archived", archived: true);
        var terminated = Emp(4, "Terminated", EmploymentStatus.Terminated);
        var otherOrg = Emp(5, "Other", organizationId: OtherOrg);
        var type = new DocumentType { Id = 1, Name = "Visa", IsActive = false };

        Document Doc(int id, DateTime? expiry, params (Employee Owner, bool Active, bool Deleted)[] links)
        {
            var document = new Document
            {
                Id = id,
                DocumentTypeId = type.Id,
                DocumentType = type,
                Name = $"Document {id}",
                ExpiryDate = expiry,
                FileKind = DocumentFileKind.Pdf,
                OriginalFileName = $"{id}.pdf",
                ContentType = "application/pdf",
                StoredRelativePath = $"Employee/x/Documents/{id}.pdf",
                UpdatedAtUtc = Utc(2026, 1, 1).AddMinutes(id),
            };
            foreach (var (owner, active, deleted) in links)
            {
                document.EmployeeDocuments.Add(new EmployeeDocument
                {
                    Id = id * 10 + document.EmployeeDocuments.Count,
                    DocumentId = id,
                    Document = document,
                    EmployeeId = owner.Id,
                    Employee = owner,
                    IsActive = active,
                    IsDeleted = deleted,
                });
            }

            return document;
        }

        var jan1 = Utc(2027, 1, 1);
        return
        [
            Doc(D1, Utc(2026, 12, 23), (current, true, false)),
            Doc(D2, Utc(2027, 1, 22), (current, true, false)),
            Doc(D3, Utc(2027, 1, 23), (current, true, false)),
            Doc(D4, Utc(2026, 12, 22), (current, true, false)),
            Doc(D5, null, (current, true, false)),
            Doc(D6, jan1, (archived, true, false)),
            Doc(D7, jan1, (current, true, true)),
            Doc(D8, jan1, (current, false, false)),
            Doc(D9, jan1, (current, true, false), (second, true, false)),
            Doc(D10, jan1, (terminated, true, false)),
            Doc(D11, Utc(2027, 1, 5), (otherOrg, true, false)),
            Doc(D12, Utc(2027, 1, 22, 23, 30), (current, true, false)),
            Doc(E1, Utc(2025, 6, 1), (current, true, false)),
            Doc(E2, Utc(2025, 6, 1), (archived, true, false)),
            Doc(130, Utc(2027, 1, 1)),
        ];
    }

    [Test]
    public async Task ExpiringSoon_C2Seed_CountsFour()
    {
        var seed = C2Seed();
        var check = new DocumentsExpiringSoonCheck(Repository(seed).Object);

        var outcome = await check.RunAsync(Context(), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Count, Is.EqualTo(4), "d1, d2, d9 (once) and d12");
            Assert.That(outcome.CountText, Is.EqualTo("4 documents"));
            Assert.That(outcome.Text.Title, Is.EqualTo("Documents expiring within 30 days"));
            Assert.That(outcome.Text.FixRoute, Is.EqualTo("/documents?expiry=soon"));
        });
        AssertOneSentence(outcome.Text.WhyItMatters);
        AssertFixRouteHasNoIds(outcome.Text.FixRoute, seed.Select(d => d.Id));
    }

    [Test]
    public async Task Expired_C2Seed_CountsTwo()
    {
        var seed = C2Seed();
        var check = new DocumentsExpiredCheck(Repository(seed).Object);

        var outcome = await check.RunAsync(Context(), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Count, Is.EqualTo(2), "d4 and e1; e2 is held only by an archived employee");
            Assert.That(outcome.CountText, Is.EqualTo("2 documents"));
            Assert.That(outcome.Text.FixRoute, Is.EqualTo("/documents?expiry=expired"));
        });
        AssertOneSentence(outcome.Text.WhyItMatters);
        AssertFixRouteHasNoIds(outcome.Text.FixRoute, seed.Select(d => d.Id));
    }

    [Test]
    public async Task ExpiringSoon_UsesTheConfiguredDays_InTheCountAndTitle()
    {
        var check = new DocumentsExpiringSoonCheck(Repository(C2Seed()).Object);

        var outcome = await check.RunAsync(Context(new() { DocumentExpiryDays = 10 }), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Count, Is.EqualTo(2), "d1 and d9 (1 January) are within 10 days");
            Assert.That(outcome.Text.Title, Is.EqualTo("Documents expiring within 10 days"));
        });
    }
}
