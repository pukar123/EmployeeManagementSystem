using EMS.Application.DTOs.Leave;
using EMS.Application.Mapping;
using EMS.Application.Services.Authorization;
using EMS.Application.Services.Notifications;
using EMS.Domain.Database.Configurations;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;
using Pukar.Shared;

namespace EMS.Application.Services.Leave;

public sealed class LeaveRequestService : ILeaveRequestService
{
    private readonly ILeaveRequestRepository _leaveRequestRepository;
    private readonly ILeaveBalanceRepository _leaveBalanceRepository;
    private readonly ILeaveTypeRepository _leaveTypeRepository;
    private readonly IBaseRepository<Employee> _employeeRepository;
    private readonly ILeaveEmployeeAccessService _leaveEmployeeAccess;
    private readonly IEmsNotificationProducer _notificationProducer;
    private readonly ILeaveLedgerRepository _ledgerRepository;
    private readonly IIdentityContext _identityContext;

    public LeaveRequestService(
        ILeaveRequestRepository leaveRequestRepository,
        ILeaveBalanceRepository leaveBalanceRepository,
        ILeaveTypeRepository leaveTypeRepository,
        IBaseRepository<Employee> employeeRepository,
        ILeaveEmployeeAccessService leaveEmployeeAccess,
        IEmsNotificationProducer notificationProducer,
        ILeaveLedgerRepository ledgerRepository,
        IIdentityContext identityContext)
    {
        _leaveRequestRepository = leaveRequestRepository;
        _leaveBalanceRepository = leaveBalanceRepository;
        _leaveTypeRepository = leaveTypeRepository;
        _employeeRepository = employeeRepository;
        _leaveEmployeeAccess = leaveEmployeeAccess;
        _notificationProducer = notificationProducer;
        _ledgerRepository = ledgerRepository;
        _identityContext = identityContext;
    }

    public async Task<IReadOnlyList<LeaveRequestResponseModel>> GetByEmployeeAsync(
        int employeeId,
        CancellationToken cancellationToken = default)
    {
        await _leaveEmployeeAccess.EnsureCanViewEmployeeLeaveAsync(employeeId, cancellationToken);

        var rows = await _leaveRequestRepository.GetByEmployeeAsync(employeeId, cancellationToken);

        return rows.Select(LeaveMapper.ToResponse).ToList();
    }

    public async Task<LeaveRequestResponseModel> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        var entity = await _leaveRequestRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new BusinessRuleException("Leave request was not found.");

        await _leaveEmployeeAccess.EnsureCanViewEmployeeLeaveAsync(entity.EmployeeId, cancellationToken);

        return LeaveMapper.ToResponse(entity);
    }

    public async Task<LeaveAdminSummaryResponseModel> GetAdminSummaryAsync(
        int organizationId,
        DateTime asOfDateUtc,
        CancellationToken cancellationToken = default)
    {
        if (organizationId <= 0)
            throw new BusinessRuleException("Organization id must be greater than zero.");

        var asOfDate = asOfDateUtc.Date;
        var query = _leaveRequestRepository.GetQueryable()
            .AsNoTracking()
            .Where(x => x.OrganizationId == organizationId);

        var appliedCount = await query.CountAsync(
            x => x.Status == LeaveRequestStatus.Pending || x.Status == LeaveRequestStatus.ModifiedPending,
            cancellationToken);
        var approvedCount = await query.CountAsync(x => x.Status == LeaveRequestStatus.Approved, cancellationToken);
        var rejectedCount = await query.CountAsync(x => x.Status == LeaveRequestStatus.Rejected, cancellationToken);
        var cancelledCount = await query.CountAsync(x => x.Status == LeaveRequestStatus.Cancelled, cancellationToken);

        var currentlyOnLeaveCount = await query.CountAsync(
            x =>
                (x.Status == LeaveRequestStatus.Pending
                 || x.Status == LeaveRequestStatus.ModifiedPending
                 || x.Status == LeaveRequestStatus.Approved)
                && x.StartDateUtc <= asOfDate
                && x.EndDateUtc >= asOfDate,
            cancellationToken);

        return new LeaveAdminSummaryResponseModel
        {
            OrganizationId = organizationId,
            AsOfDateUtc = asOfDate,
            AppliedCount = appliedCount,
            ApprovedCount = approvedCount,
            RejectedCount = rejectedCount,
            CancelledCount = cancelledCount,
            CurrentlyOnLeaveCount = currentlyOnLeaveCount,
        };
    }

    public async Task<LeaveRequestResponseModel> CreateAsync(
        CreateLeaveRequestRequestModel request,
        CancellationToken cancellationToken = default)
    {
        await _leaveEmployeeAccess.EnsureCanManageEmployeeLeaveAsync(request.EmployeeId, cancellationToken);

        await ValidateLeaveRequestRangeAsync(
            request.EmployeeId,
            request.LeaveTypeId,
            request.StartDateUtc,
            request.EndDateUtc,
            null,
            request.RequestedAmount,
            cancellationToken);

        var employee = await _employeeRepository.GetByIdAsync(request.EmployeeId, cancellationToken)
            ?? throw new BusinessRuleException("Employee was not found.");

        var entity = LeaveMapper.CreateRequestEntity(request, employee.OrganizationId);

        await _leaveRequestRepository.AddAsync(entity, cancellationToken);
        await _leaveRequestRepository.SaveChangesAsync(cancellationToken);

        await _notificationProducer.NotifyLeaveSubmittedAsync(entity, cancellationToken);

        return LeaveMapper.ToResponse(entity);
    }

    public async Task<LeaveRequestResponseModel> UpdateAsync(
        int id,
        UpdateLeaveRequestRequestModel request,
        CancellationToken cancellationToken = default)
    {
        var entity = await _leaveRequestRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new BusinessRuleException("Leave request was not found.");

        await _leaveEmployeeAccess.EnsureCanManageEmployeeLeaveAsync(entity.EmployeeId, cancellationToken);

        if (entity.Status is not LeaveRequestStatus.Pending and not LeaveRequestStatus.ModifiedPending)
            throw new BusinessRuleException("Only pending leave requests can be modified.");

        await ValidateLeaveRequestRangeAsync(
            entity.EmployeeId,
            entity.LeaveTypeId,
            request.StartDateUtc,
            request.EndDateUtc,
            entity.Id,
            request.RequestedAmount,
            cancellationToken);

        entity.StartDateUtc = request.StartDateUtc.Date;
        entity.EndDateUtc = request.EndDateUtc.Date;
        entity.Unit = request.Unit;
        entity.RequestedAmount = request.RequestedAmount;
        entity.Reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        entity.Status = LeaveRequestStatus.ModifiedPending;
        entity.UpdatedAtUtc = DateTime.UtcNow;

        _leaveRequestRepository.Update(entity);
        await SaveWithConcurrencyCheckAsync(cancellationToken);
        return LeaveMapper.ToResponse(entity);
    }

    public async Task<LeaveRequestResponseModel> CancelAsync(int id, CancellationToken cancellationToken = default)
    {
        var entity = await _leaveRequestRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new BusinessRuleException("Leave request was not found.");

        await _leaveEmployeeAccess.EnsureCanManageEmployeeLeaveAsync(entity.EmployeeId, cancellationToken);

        if (entity.Status is LeaveRequestStatus.Cancelled or LeaveRequestStatus.Rejected)
            throw new BusinessRuleException("Leave request cannot be cancelled in its current state.");

        var wasApproved = entity.Status == LeaveRequestStatus.Approved;
        var now = DateTime.UtcNow;

        entity.Status = LeaveRequestStatus.Cancelled;
        entity.UpdatedAtUtc = now;
        _leaveRequestRepository.Update(entity);

        // Approval consumed the leave (UsedAmount), so cancelling approved leave gives it back
        // in the same save. Pending requests never consumed balance, so nothing to restore.
        if (wasApproved)
        {
            var balance = await _leaveBalanceRepository.GetByEmployeeAndTypeAsync(
                entity.EmployeeId,
                entity.LeaveTypeId,
                cancellationToken);
            if (balance is not null)
            {
                var usedBefore = balance.UsedAmount;
                balance.UsedAmount = Math.Max(0m, balance.UsedAmount - entity.RequestedAmount);
                balance.UpdatedAtUtc = now;
                _leaveBalanceRepository.Update(balance);

                // B17: the Refund records what was actually restored (the clamp is kept, D15); nothing restored, no entry.
                var refund = LeaveLedgerWriter.Refund(
                    balance, entity, usedBefore, balance.UsedAmount, now, _identityContext.GetCurrent()?.UserId);
                if (refund is not null)
                    await _ledgerRepository.AddAsync(refund, cancellationToken);
            }
        }

        await SaveWithConcurrencyCheckAsync(cancellationToken);
        return LeaveMapper.ToResponse(entity);
    }

    private async Task SaveWithConcurrencyCheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _leaveRequestRepository.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            // The request or (when cancelling approved leave) its balance was changed by someone else first (B12).
            throw new BusinessRuleException(
                LeaveApprovalMessages.ForConcurrencyConflict(ex.Entries.Select(entry => entry.Entity)));
        }
        catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains(LeaveLedgerEntryConfiguration.RequestIndexName, StringComparison.Ordinal) == true)
        {
            // B17 backstop: the request already has its Refund entry (normally the request's RowVersion clashes first).
            throw new BusinessRuleException(LeaveApprovalMessages.ConcurrencyConflict);
        }
    }

    private async Task ValidateLeaveRequestRangeAsync(
        int employeeId,
        int leaveTypeId,
        DateTime startDateUtc,
        DateTime endDateUtc,
        int? currentRequestId,
        decimal requestedAmount,
        CancellationToken cancellationToken)
    {
        if (endDateUtc.Date < startDateUtc.Date)
            throw new BusinessRuleException("End date cannot be earlier than start date.");

        if (requestedAmount <= 0)
            throw new BusinessRuleException("Requested amount must be greater than zero.");

        var leaveType = await _leaveTypeRepository.GetByIdAsync(leaveTypeId, cancellationToken)
            ?? throw new BusinessRuleException("Leave type was not found.");
        if (!leaveType.IsActive)
            throw new BusinessRuleException("Selected leave type is not active.");

        var employee = await _employeeRepository.GetByIdAsync(employeeId, cancellationToken)
            ?? throw new BusinessRuleException("Employee was not found.");
        if (employee.OrganizationId != leaveType.OrganizationId)
            throw new BusinessRuleException("Employee and leave type must belong to the same organization.");

        var balance = await _leaveBalanceRepository.GetByEmployeeAndTypeAsync(
            employeeId,
            leaveTypeId,
            cancellationToken);
        if (balance is null)
            throw new BusinessRuleException("Leave balance was not found for the selected leave type.");

        var normalizedStart = startDateUtc.Date;
        var normalizedEnd = endDateUtc.Date;
        var overlappingExists = await _leaveRequestRepository.GetQueryable().AnyAsync(
            x =>
                x.EmployeeId == employeeId &&
                x.LeaveTypeId == leaveTypeId &&
                x.Status != LeaveRequestStatus.Cancelled &&
                x.Status != LeaveRequestStatus.Rejected &&
                (!currentRequestId.HasValue || x.Id != currentRequestId.Value) &&
                x.StartDateUtc <= normalizedEnd &&
                x.EndDateUtc >= normalizedStart,
            cancellationToken);
        if (overlappingExists)
            throw new BusinessRuleException("Requested date range overlaps an existing leave request.");

        var available = LeaveBalanceMath.Available(balance);

        if (requestedAmount > available)
            throw new BusinessRuleException("Insufficient leave balance for this request.");
    }
}
