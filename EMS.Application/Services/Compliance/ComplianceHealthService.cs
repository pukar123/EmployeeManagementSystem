using EMS.Application.DTOs.Compliance;
using EMS.Application.Services.Leave;
using EMS.Domain.DbModels;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pukar.Shared;

namespace EMS.Application.Services.Compliance;

/// <summary>
/// B20 §3: the compliance health check. Checks the caller is a full admin (before any query), then that the
/// organisation exists, reads the clock once, and runs the checks one after another (they share one scoped DbContext)
/// in <see cref="IComplianceCheck.SortOrder"/>. A check that throws is shown as "could not run" and the others still run.
/// </summary>
public sealed class ComplianceHealthService : IComplianceHealthService
{
    private readonly IEnumerable<IComplianceCheck> _checks;
    private readonly ILeaveAdminAccessService _adminAccess;
    private readonly IBaseRepository<Organization> _organizations;
    private readonly IOptions<ComplianceCheckOptions> _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ComplianceHealthService> _logger;

    public ComplianceHealthService(
        IEnumerable<IComplianceCheck> checks,
        ILeaveAdminAccessService adminAccess,
        IBaseRepository<Organization> organizations,
        IOptions<ComplianceCheckOptions> options,
        TimeProvider timeProvider,
        ILogger<ComplianceHealthService> logger)
    {
        _checks = checks;
        _adminAccess = adminAccess;
        _organizations = organizations;
        _options = options;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<ComplianceHealthResponseModel> RunAsync(int organizationId, CancellationToken cancellationToken = default)
    {
        // Defence in depth: the controller's AdminAccess policy has already refused anyone else. B30 will replace this
        // with the single shared admin rule.
        if (!await _adminAccess.IsAdminAsync(cancellationToken))
            throw new BusinessRuleException(ComplianceMessages.Denied);

        if (!await _organizations.GetQueryable().AsNoTracking().AnyAsync(o => o.Id == organizationId, cancellationToken))
            throw new BusinessRuleException(ComplianceMessages.OrganizationNotFound);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var context = new ComplianceCheckContext(organizationId, now, now.Date, _options.Value);

        var results = new List<ComplianceCheckResultResponseModel>();
        foreach (var check in _checks.OrderBy(x => x.SortOrder))
            results.Add(await RunOneAsync(check, context, cancellationToken));

        return new ComplianceHealthResponseModel
        {
            OrganizationId = organizationId,
            CheckedAtUtc = now,
            CheckedAtText = ComplianceText.When(now),
            Checks = results,
        };
    }

    private async Task<ComplianceCheckResultResponseModel> RunOneAsync(
        IComplianceCheck check,
        ComplianceCheckContext context,
        CancellationToken cancellationToken)
    {
        try
        {
            var outcome = await check.RunAsync(context, cancellationToken);
            return ToResult(check, outcome.Text, outcome.Count, outcome.CountText);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The check key and the exception's type and message only (round 2, Tester O2): never the exception object, whose
            // data or inner exceptions could hold personal details.
            _logger.LogWarning(
                "Compliance check {CheckKey} could not run: {ExceptionType}: {ExceptionMessage}",
                check.Key,
                ex.GetType().Name,
                ex.Message);
            return ToResult(check, check.Describe(context), count: null, countText: null);
        }
    }

    /// <summary>The severity and status rules (AC-9): no severity for 0 or "could not run".</summary>
    public static ComplianceCheckResultResponseModel ToResult(
        IComplianceCheck check,
        ComplianceCheckText text,
        int? count,
        string? countText)
    {
        var status = count switch
        {
            null => ComplianceCheckResultResponseModel.StatusCouldNotRun,
            0 => ComplianceCheckResultResponseModel.StatusAllClear,
            _ => ComplianceCheckResultResponseModel.StatusAttention,
        };

        return new ComplianceCheckResultResponseModel
        {
            Key = check.Key,
            SortOrder = check.SortOrder,
            Area = check.Area,
            Title = text.Title,
            Count = count,
            CountText = countText,
            WhyItMatters = text.WhyItMatters,
            FixRoute = text.FixRoute,
            FixLabel = text.FixLabel,
            Severity = count > 0 ? check.Severity.ToString() : null,
            Status = status,
            Message = count is null ? ComplianceMessages.CouldNotRun : null,
        };
    }
}
