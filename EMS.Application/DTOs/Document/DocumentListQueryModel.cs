namespace EMS.Application.DTOs.Document;

/// <summary>Query for <c>GET /api/Documents</c> (B09). Always paged.</summary>
public sealed class DocumentListQueryModel
{
    /// <summary>Omitted: every document (document admins only). Given: that employee's documents.</summary>
    public int? EmployeeId { get; set; }

    /// <summary>Optional filter, applied inside the allowed scope.</summary>
    public int? DocumentTypeId { get; set; }

    /// <summary>
    /// B20: "soon" (expiring within <c>ComplianceChecks:DocumentExpiryDays</c>) or "expired", held by a current employee
    /// of <see cref="OrganizationId"/>, as the compliance checks count them. Needs <see cref="OrganizationId"/>.
    /// </summary>
    public string? ExpiryStatus { get; set; }

    /// <summary>B20: the organisation for <see cref="ExpiryStatus"/> (a document has no organisation of its own).</summary>
    public int? OrganizationId { get; set; }

    public int Page { get; set; } = 1;

    public int PageSize { get; set; } = 25;
}
