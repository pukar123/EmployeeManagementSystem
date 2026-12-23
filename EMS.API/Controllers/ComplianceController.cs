using EMS.API.Auth;
using EMS.Application.DTOs.Compliance;
using EMS.Application.Services.Compliance;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Pukar.Shared;

namespace EMS.API.Controllers;

/// <summary>
/// B20: the compliance health check and the "Manual leave changes" audit view. Read-only and for full admins only
/// (<see cref="AuthorizationPolicyNames.AdminAccess"/>; the services check again before any query). A refused caller
/// gets 403 with no body, an unknown organisation 404, a bad filter 400. Every response is <c>Cache-Control: no-store</c>,
/// because the audit view shows names, amounts and written reasons.
/// </summary>
[ApiController]
[Authorize(Policy = AuthorizationPolicyNames.AdminAccess)]
[Route("api/[controller]")]
public class ComplianceController : ControllerBase
{
    private readonly IComplianceHealthService _healthService;
    private readonly ILeaveChangeAuditService _auditService;

    public ComplianceController(IComplianceHealthService healthService, ILeaveChangeAuditService auditService)
    {
        _healthService = healthService;
        _auditService = auditService;
    }

    /// <summary>Every check's count, "why it matters" sentence and Fix link. No score.</summary>
    [HttpGet("checks")]
    public async Task<ActionResult<ComplianceHealthResponseModel>> GetChecks(
        [FromQuery] int organizationId,
        CancellationToken cancellationToken)
    {
        NoStore();
        try
        {
            return Ok(await _healthService.RunAsync(organizationId, cancellationToken));
        }
        catch (BusinessRuleException ex)
        {
            return HandleBusinessRule(ex);
        }
    }

    /// <summary>Manual openings, adjustments and reversals, and one row per voided run, newest first.</summary>
    [HttpGet("leave-changes")]
    public async Task<ActionResult<LeaveChangeAuditPageResponseModel>> GetLeaveChanges(
        [FromQuery] LeaveChangeAuditQueryModel query,
        CancellationToken cancellationToken)
    {
        NoStore();
        try
        {
            return Ok(await _auditService.GetPageAsync(query, cancellationToken));
        }
        catch (BusinessRuleException ex)
        {
            return HandleBusinessRule(ex);
        }
    }

    /// <summary>The "Recorded by" and "Leave type" filter choices for the dates.</summary>
    [HttpGet("leave-changes/options")]
    public async Task<ActionResult<LeaveChangeAuditOptionsResponseModel>> GetLeaveChangeOptions(
        [FromQuery] int organizationId,
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        CancellationToken cancellationToken)
    {
        NoStore();
        try
        {
            return Ok(await _auditService.GetOptionsAsync(organizationId, from, to, cancellationToken));
        }
        catch (BusinessRuleException ex)
        {
            return HandleBusinessRule(ex);
        }
    }

    private void NoStore() => Response.Headers.CacheControl = "no-store";

    private ActionResult HandleBusinessRule(BusinessRuleException ex)
    {
        if (string.Equals(ex.Message, ComplianceMessages.Denied, StringComparison.Ordinal))
            return Forbid();

        if (ComplianceMessages.IsNotFound(ex.Message))
            return NotFound(new { message = ex.Message });

        return BadRequest(new { message = ex.Message });
    }
}
