using EMS.Application.DTOs.Leave;
using EMS.Application.Services.Leave;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Pukar.Shared;

namespace EMS.API.Controllers;

[ApiController]
[Authorize]
[Route("api/[controller]")]
public class LeaveBalancesController : ControllerBase
{
    private readonly ILeaveBalanceService _leaveBalanceService;
    private readonly ILeaveBalanceExplanationService _explanationService;

    public LeaveBalancesController(
        ILeaveBalanceService leaveBalanceService,
        ILeaveBalanceExplanationService explanationService)
    {
        _leaveBalanceService = leaveBalanceService;
        _explanationService = explanationService;
    }

    [HttpGet("employee/{employeeId:int}")]
    public async Task<ActionResult<IReadOnlyList<LeaveBalanceResponseModel>>> GetByEmployee(
        int employeeId,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await _leaveBalanceService.GetByEmployeeAsync(employeeId, cancellationToken);
            return Ok(result);
        }
        catch (BusinessRuleException ex)
        {
            return HandleBusinessRule(ex);
        }
    }

    [HttpGet("employee/{employeeId:int}/type/{leaveTypeId:int}")]
    public async Task<ActionResult<LeaveBalanceResponseModel>> GetByEmployeeAndType(
        int employeeId,
        int leaveTypeId,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await _leaveBalanceService.GetByEmployeeAndTypeAsync(
                employeeId,
                leaveTypeId,
                cancellationToken);
            return Ok(result);
        }
        catch (BusinessRuleException ex)
        {
            return HandleBusinessRule(ex);
        }
    }

    /// <summary>B18: "Why is my balance this number?" for the signed-in user's own balance. Unlinked users get 403.</summary>
    [HttpGet("me/type/{leaveTypeId:int}/explanation")]
    public async Task<ActionResult<LeaveBalanceExplanationResponseModel>> GetMyExplanation(
        int leaveTypeId,
        [FromQuery] string? leaveYear,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _explanationService.GetMineAsync(leaveTypeId, leaveYear, cancellationToken));
        }
        catch (BusinessRuleException ex)
        {
            return HandleBusinessRule(ex);
        }
    }

    /// <summary>B18: the same explanation for an employee the caller may view (self, direct manager, leave admin).</summary>
    [HttpGet("employee/{employeeId:int}/type/{leaveTypeId:int}/explanation")]
    public async Task<ActionResult<LeaveBalanceExplanationResponseModel>> GetExplanation(
        int employeeId,
        int leaveTypeId,
        [FromQuery] string? leaveYear,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await _explanationService.GetForEmployeeAsync(employeeId, leaveTypeId, leaveYear, cancellationToken));
        }
        catch (BusinessRuleException ex)
        {
            return HandleBusinessRule(ex);
        }
    }

    private ActionResult HandleBusinessRule(BusinessRuleException ex)
    {
        if (string.Equals(ex.Message, LeaveAccessMessages.Denied, StringComparison.Ordinal))
            return Forbid();

        if (ex.Message.Contains("not found", StringComparison.OrdinalIgnoreCase))
            return NotFound(new { message = ex.Message });
        return BadRequest(new { message = ex.Message });
    }
}
