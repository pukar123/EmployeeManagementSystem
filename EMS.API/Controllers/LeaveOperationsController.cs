using EMS.API.Auth;
using EMS.Application.DTOs.Leave;
using EMS.Application.Services.Leave;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Pukar.Shared;

namespace EMS.API.Controllers;

[ApiController]
[Authorize(Policy = AuthorizationPolicyNames.LeaveAdmin)]
[Route("api/[controller]")]
public class LeaveOperationsController : ControllerBase
{
    private readonly ILeaveAccrualService _leaveAccrualService;

    public LeaveOperationsController(ILeaveAccrualService leaveAccrualService)
    {
        _leaveAccrualService = leaveAccrualService;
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

    // B12: a clash while saving a run (a balance changed meanwhile, or another run for the same period finished first)
    // is a 409 so the caller knows to run it again; every other business rule stays a 400.
    private ActionResult HandleBusinessRule(BusinessRuleException ex)
    {
        if (LeaveAccrualMessages.IsConflict(ex.Message))
            return Conflict(new { message = ex.Message });

        return BadRequest(new { message = ex.Message });
    }
}
