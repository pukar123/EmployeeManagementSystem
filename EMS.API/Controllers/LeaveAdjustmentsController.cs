using EMS.API.Auth;
using EMS.Application.DTOs.Leave;
using EMS.Application.Services.Leave;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Pukar.Shared;

namespace EMS.API.Controllers;

/// <summary>
/// B19: manual openings, balance adjustments and their reversals, each with a written reason. Leave admins only
/// (<see cref="AuthorizationPolicyNames.LeaveAdmin"/>; the service checks again), never on the caller's own balance.
/// </summary>
[ApiController]
[Authorize(Policy = AuthorizationPolicyNames.LeaveAdmin)]
[Route("api/[controller]")]
public class LeaveAdjustmentsController : ControllerBase
{
    private readonly ILeaveAdjustmentService _adjustmentService;

    public LeaveAdjustmentsController(ILeaveAdjustmentService adjustmentService)
    {
        _adjustmentService = adjustmentService;
    }

    /// <summary>The balance, the form's limits and the manual changes made so far (newest first).</summary>
    [HttpGet("employee/{employeeId:int}/type/{leaveTypeId:int}")]
    public async Task<ActionResult<LeaveBalanceAdjustmentsResponseModel>> Get(
        int employeeId,
        int leaveTypeId,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _adjustmentService.GetAdjustmentsAsync(employeeId, leaveTypeId, cancellationToken));
        }
        catch (BusinessRuleException ex)
        {
            return HandleBusinessRule(ex);
        }
    }

    /// <summary>Adds an opening balance (leave brought in from outside EMS); creates the balance when there is none.</summary>
    [HttpPost("employee/{employeeId:int}/type/{leaveTypeId:int}/opening")]
    public async Task<ActionResult<LeaveBalanceChangeResultResponseModel>> AddOpening(
        int employeeId,
        int leaveTypeId,
        [FromBody] CreateLeaveBalanceAdjustmentRequestModel request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _adjustmentService.AddOpeningAsync(employeeId, leaveTypeId, request, cancellationToken));
        }
        catch (BusinessRuleException ex)
        {
            return HandleBusinessRule(ex);
        }
    }

    /// <summary>Adjusts an existing balance up or down.</summary>
    [HttpPost("employee/{employeeId:int}/type/{leaveTypeId:int}/adjustment")]
    public async Task<ActionResult<LeaveBalanceChangeResultResponseModel>> AddAdjustment(
        int employeeId,
        int leaveTypeId,
        [FromBody] CreateLeaveBalanceAdjustmentRequestModel request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _adjustmentService.AddAdjustmentAsync(employeeId, leaveTypeId, request, cancellationToken));
        }
        catch (BusinessRuleException ex)
        {
            return HandleBusinessRule(ex);
        }
    }

    /// <summary>Reverses a manual opening or adjustment (entries are never edited or deleted).</summary>
    [HttpPost("entries/{entryId:long}/reverse")]
    public async Task<ActionResult<LeaveBalanceChangeResultResponseModel>> Reverse(
        long entryId,
        [FromBody] ReverseLeaveLedgerEntryRequestModel request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _adjustmentService.ReverseAsync(entryId, request, cancellationToken));
        }
        catch (BusinessRuleException ex)
        {
            return HandleBusinessRule(ex);
        }
    }

    // Requirements §9.3: denied (including one's own balance) 403 with no body, not found 404, a clash 409, other rules 400.
    private ActionResult HandleBusinessRule(BusinessRuleException ex)
    {
        if (string.Equals(ex.Message, LeaveAccessMessages.Denied, StringComparison.Ordinal))
            return Forbid();

        if (LeaveAdjustmentMessages.IsConflict(ex.Message))
            return Conflict(new { message = ex.Message });

        if (ex.Message.Contains("not found", StringComparison.OrdinalIgnoreCase))
            return NotFound(new { message = ex.Message });

        return BadRequest(new { message = ex.Message });
    }
}
