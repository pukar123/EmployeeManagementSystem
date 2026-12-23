using EMS.Domain.DbModels;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;

namespace EMS.Application.Services.Compliance.Checks;

/// <summary>
/// B20 §5.3 (extra check, N4): documents still held by a current employee whose expiry date has passed. One query.
/// </summary>
public sealed class DocumentsExpiredCheck : IComplianceCheck
{
    private readonly IBaseRepository<Document> _documents;

    public DocumentsExpiredCheck(IBaseRepository<Document> documents)
    {
        _documents = documents;
    }

    public string Key => "documents-expired";

    public int SortOrder => 25;

    public ComplianceSeverity Severity => ComplianceSeverity.Warning;

    public string Area => "Documents";

    public ComplianceCheckText Describe(ComplianceCheckContext context) => new(
        "Documents that have expired",
        "An expired visa, licence or certificate on file may mean someone is working without it.",
        "/documents?expiry=expired",
        "Open documents");

    public async Task<ComplianceCheckOutcome> RunAsync(ComplianceCheckContext context, CancellationToken cancellationToken)
    {
        var count = await _documents.GetQueryable()
            .AsNoTracking()
            .CountAsync(ComplianceRules.IsExpired(context.OrganizationId, context.TodayUtc), cancellationToken);
        return new ComplianceCheckOutcome(count, ComplianceText.Count(count, "document", "documents"), Describe(context));
    }
}
