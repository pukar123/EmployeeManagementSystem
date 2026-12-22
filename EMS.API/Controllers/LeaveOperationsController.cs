using EMS.API.Auth;
using EMS.Application.DTOs.Leave;
using EMS.Application.Services.Leave;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Pukar.Shared;

namespace EMS.API.Controllers;

/// <summary>
/// Accrual runs and leave-year resets (leave admins), and since B19 the runs list, void preview and void. The three
/// run endpoints also need <see cref="AuthorizationPolicyNames.AdminAccess"/> (both policies apply): voiding is for full
/// admins only until B33 scopes leave admins to an organisation (Delivery manager decision).
/// </summary>
[ApiController]
[Authorize(Policy = AuthorizationPolicyNames.LeaveAdmin)]
[Route("api/[controller]")]
public class LeaveOperationsController : ControllerBase
{
    private readonly ILeaveAccrualService _leaveAccrualService;
    private readonly ILeaveRunVoidService _runVoidService;

    public LeaveOperationsController(ILeaveAccrualService leaveAccrualService, ILeaveRunVoidService runVoidService)
    {
        _leaveAccrualService = leaveAccrualService;
        _runVoidService = runVoidService;
    }

    [HttpPost("accrual/run")]
    public async Task<ActionResult<LeaveAccrualRunResultResponseModel>> RunAccrual(
        [FromBody] RunLeaveAccrualRequestModel request,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await _leaveAccrualService.RunAccrualAsync(request, cancellationToken);
            return Ok(result);
        }
        catch (BusinessRuleException ex)
        {
            return HandleBusinessRule(ex);
        }
    }

    [HttpPost("year-reset/run")]
    public async Task<ActionResult<LeaveYearResetResultResponseModel>> RunLeaveYearReset(
        [FromBody] RunLeaveYearResetRequestModel request,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await _leaveAccrualService.RunLeaveYearResetAsync(request, cancellationToken);
            return Ok(result);
        }
        catch (BusinessRuleException ex)
        {
            return HandleBusinessRule(ex);
        }
    }

    /// <summary>B19: the organisation's accrual runs and year resets, newest first, with whether each can be voided.</summary>
    [HttpGet("runs")]
    [Authorize(Policy = AuthorizationPolicyNames.AdminAccess)]
    public async Task<ActionResult<IReadOnlyList<LeaveRunListItemResponseModel>>> ListRuns(
        [FromQuery] int organizationId,
        [FromQuery] bool includeVoided,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _runVoidService.ListRunsAsync(organizationId, includeVoided, cancellationToken));
        }
        catch (BusinessRuleException ex)
        {
            return HandleRunVoidRule(ex);
        }
    }

    /// <summary>B19: what voiding the run would do. Writes nothing.</summary>
    [HttpGet("runs/{runId:int}/void-preview")]
    [Authorize(Policy = AuthorizationPolicyNames.AdminAccess)]
    public async Task<ActionResult<LeaveRunVoidPreviewResponseModel>> PreviewVoid(int runId, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _runVoidService.PreviewVoidAsync(runId, cancellationToken));
        }
        catch (BusinessRuleException ex)
        {
            return HandleRunVoidRule(ex);
        }
    }

    /// <summary>B19: reverses every entry of the run and marks it voided, so its period or leave year can be run again.</summary>
    [HttpPost("runs/{runId:int}/void")]
    [Authorize(Policy = AuthorizationPolicyNames.AdminAccess)]
    public async Task<ActionResult<LeaveRunVoidResultResponseModel>> Void(
        int runId,
        [FromBody] VoidLeaveRunRequestModel request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _runVoidService.VoidAsync(runId, request, cancellationToken));
        }
        catch (BusinessRuleException ex)
        {
            return HandleRunVoidRule(ex);
        }
    }

    // B19 (requirements §9.3): denied 403 with no body, not found 404, a clash 409, other rules 400.
    private ActionResult HandleRunVoidRule(BusinessRuleException ex)
    {
        if (string.Equals(ex.Message, LeaveAccessMessages.Denied, StringComparison.Ordinal))
            return Forbid();

        if (LeaveAdjustmentMessages.IsConflict(ex.Message))
            return Conflict(new { message = ex.Message });

        if (ex.Message.Contains("not found", StringComparison.OrdinalIgnoreCase))
            return NotFound(new { message = ex.Message });

        return BadRequest(new { message = ex.Message });
    }

    // B12: a clash while saving a run (a balance changed meanwhile, or another run for the same period finished first)
    // is a 409 so the caller knows to run it again; every other business rule stays a 400.
    private ActionResult HandleBusinessRule(BusinessRuleException ex)
    {
        if (LeaveAccrualMessages.IsConflict(ex.Message))
            return Conflict(new { message = ex.Message });

        return BadRequest(new { message = ex.Message });
    }
}
