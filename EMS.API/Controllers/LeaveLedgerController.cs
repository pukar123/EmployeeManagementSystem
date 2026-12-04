using EMS.API.Auth;
using EMS.Application.DTOs.Leave;
using EMS.Application.Services.Leave;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Pukar.Shared;

namespace EMS.API.Controllers;

/// <summary>
/// B17 leave ledger admin tools: the consistency check and the opening-entry backfill. Full admins only
/// (<see cref="AuthorizationPolicyNames.AdminAccess"/>, not LeaveAdmin): until B33 a leave admin is not limited to an
/// organisation, and these list employees and amounts across organisations.
/// </summary>
[ApiController]
[Authorize(Policy = AuthorizationPolicyNames.AdminAccess)]
[Route("api/[controller]")]
public class LeaveLedgerController : ControllerBase
{
    private readonly ILeaveLedgerService _leaveLedgerService;

    public LeaveLedgerController(ILeaveLedgerService leaveLedgerService)
    {
        _leaveLedgerService = leaveLedgerService;
    }

    /// <summary>Lists every balance whose stored available amount differs from the sum of its ledger entries.</summary>
    [HttpGet("consistency")]
    public async Task<ActionResult<LeaveLedgerConsistencyReportResponseModel>> GetConsistency(
        [FromQuery] int? organizationId,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _leaveLedgerService.CheckConsistencyAsync(organizationId, cancellationToken));
        }
        catch (BusinessRuleException ex)
        {
            return HandleBusinessRule(ex);
        }
    }

    /// <summary>Writes opening entries (or, with <c>dryRun</c> true, the default, only reports what it would write).</summary>
    [HttpPost("backfill")]
    public async Task<ActionResult<LeaveLedgerBackfillResultResponseModel>> Backfill(
        [FromBody] LeaveLedgerBackfillRequestModel request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _leaveLedgerService.BackfillAsync(request, cancellationToken));
        }
        catch (BusinessRuleException ex)
        {
            return HandleBusinessRule(ex);
        }
    }

    // A clash while the backfill saves is a 409 ("run it again"); every other business rule is a 400.
    private ActionResult HandleBusinessRule(BusinessRuleException ex)
    {
        if (LeaveLedgerMessages.IsConflict(ex.Message))
            return Conflict(new { message = ex.Message });

        return BadRequest(new { message = ex.Message });
    }
}
