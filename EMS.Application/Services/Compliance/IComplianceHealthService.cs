using EMS.Application.DTOs.Compliance;

namespace EMS.Application.Services.Compliance;

/// <summary>B20: runs every registered <see cref="IComplianceCheck"/> for one organisation. Full admins only.</summary>
public interface IComplianceHealthService
{
    Task<ComplianceHealthResponseModel> RunAsync(int organizationId, CancellationToken cancellationToken = default);
}
