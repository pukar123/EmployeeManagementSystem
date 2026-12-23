using EMS.Domain.DbModels;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;

namespace EMS.Application.Services.Compliance.Checks;

/// <summary>
/// B20 §5.2: documents held by a current employee that expire from today to today + <c>DocumentExpiryDays</c> (both
/// inclusive). A document linked to two current employees counts once. One query.
/// </summary>
public sealed class DocumentsExpiringSoonCheck : IComplianceCheck
{
    private readonly IBaseRepository<Document> _documents;

    public DocumentsExpiringSoonCheck(IBaseRepository<Document> documents)
    {
        _documents = documents;
    }

    public string Key => "documents-expiring-soon";

    public int SortOrder => 20;

    public ComplianceSeverity Severity => ComplianceSeverity.Notice;

    public string Area => "Documents";

    public ComplianceCheckText Describe(ComplianceCheckContext context) => new(
        $"Documents expiring within {ComplianceText.Number(context.Options.DocumentExpiryDays)} days",
        "Expired visas, licences or certificates can mean someone is no longer allowed to do their job.",
        "/documents?expiry=soon",
        "Open documents");

    public async Task<ComplianceCheckOutcome> RunAsync(ComplianceCheckContext context, CancellationToken cancellationToken)
    {
        var count = await _documents.GetQueryable()
            .AsNoTracking()
            .CountAsync(
                ComplianceRules.IsExpiringSoon(context.OrganizationId, context.TodayUtc, context.Options.DocumentExpiryDays),
                cancellationToken);
        return new ComplianceCheckOutcome(count, ComplianceText.Count(count, "document", "documents"), Describe(context));
    }
}
