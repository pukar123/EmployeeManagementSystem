using EMS.Application.DTOs.Leave;
using EMS.Application.Mapping;
using EMS.Domain.DbModels;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;
using Pukar.Shared;

namespace EMS.Application.Services.Leave;

public sealed class LeaveTypeService : ILeaveTypeService
{
    private readonly ILeaveTypeRepository _leaveTypeRepository;
    private readonly ILeavePolicyRuleRepository _leavePolicyRuleRepository;
    private readonly ILeaveBalanceRepository _leaveBalanceRepository;
    private readonly ILeaveRequestRepository _leaveRequestRepository;
    private readonly IBaseRepository<LeaveAccrualRun> _accrualRunRepository;

    public LeaveTypeService(
        ILeaveTypeRepository leaveTypeRepository,
        ILeavePolicyRuleRepository leavePolicyRuleRepository,
        ILeaveBalanceRepository leaveBalanceRepository,
        ILeaveRequestRepository leaveRequestRepository,
        IBaseRepository<LeaveAccrualRun> accrualRunRepository)
    {
        _leaveTypeRepository = leaveTypeRepository;
        _leavePolicyRuleRepository = leavePolicyRuleRepository;
        _leaveBalanceRepository = leaveBalanceRepository;
        _leaveRequestRepository = leaveRequestRepository;
        _accrualRunRepository = accrualRunRepository;
    }

    public async Task<IReadOnlyList<LeaveTypeResponseModel>> GetByOrganizationAsync(
        int organizationId,
        CancellationToken cancellationToken = default)
    {
        var rows = await _leaveTypeRepository.GetQueryable()
            .AsNoTracking()
            .Where(x => x.OrganizationId == organizationId)
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken);

        return rows.Select(LeaveMapper.ToResponse).ToList();
    }

    public async Task<LeaveTypeResponseModel> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        var entity = await _leaveTypeRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new BusinessRuleException("Leave type was not found.");

        return LeaveMapper.ToResponse(entity);
    }

    public async Task<LeaveTypeResponseModel> CreateAsync(
        CreateLeaveTypeRequestModel request,
        CancellationToken cancellationToken = default)
    {
        var name = request.Name.Trim();
        if (string.IsNullOrWhiteSpace(name))
            throw new BusinessRuleException("Leave type name is required.");

        var exists = await _leaveTypeRepository.GetQueryable()
            .AnyAsync(
                x => x.OrganizationId == request.OrganizationId && x.Name == name,
                cancellationToken);
        if (exists)
            throw new BusinessRuleException("A leave type with the same name already exists.");

        var entity = new LeaveType
        {
            OrganizationId = request.OrganizationId,
            Name = name,
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            Unit = request.Unit,
            RequiresAttachment = request.RequiresAttachment,
            IsActive = request.IsActive,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow,
        };

        await _leaveTypeRepository.AddAsync(entity, cancellationToken);
        await _leaveTypeRepository.SaveChangesAsync(cancellationToken);
        return LeaveMapper.ToResponse(entity);
    }

    public async Task<LeaveTypeResponseModel> UpdateAsync(
        int id,
        UpdateLeaveTypeRequestModel request,
        CancellationToken cancellationToken = default)
    {
        var entity = await _leaveTypeRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new BusinessRuleException("Leave type was not found.");

        var name = request.Name.Trim();
        if (string.IsNullOrWhiteSpace(name))
            throw new BusinessRuleException("Leave type name is required.");

        var duplicate = await _leaveTypeRepository.GetQueryable()
            .AnyAsync(
                x => x.Id != id && x.OrganizationId == entity.OrganizationId && x.Name == name,
                cancellationToken);
        if (duplicate)
            throw new BusinessRuleException("A leave type with the same name already exists.");

        entity.Name = name;
        entity.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        entity.Unit = request.Unit;
        entity.RequiresAttachment = request.RequiresAttachment;
        entity.IsActive = request.IsActive;
        entity.UpdatedAtUtc = DateTime.UtcNow;

        _leaveTypeRepository.Update(entity);
        await _leaveTypeRepository.SaveChangesAsync(cancellationToken);
        return LeaveMapper.ToResponse(entity);
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var entity = await _leaveTypeRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new BusinessRuleException("Leave type was not found.");

        var hasPolicyRules = await _leavePolicyRuleRepository.GetQueryable()
            .AnyAsync(x => x.LeaveTypeId == id, cancellationToken);
        if (hasPolicyRules)
            throw new BusinessRuleException("Leave type cannot be deleted because policy rules reference it.");

        var hasBalances = await _leaveBalanceRepository.GetQueryable()
            .AnyAsync(x => x.LeaveTypeId == id, cancellationToken);
        if (hasBalances)
            throw new BusinessRuleException("Leave type cannot be deleted because leave balances reference it.");

        var hasRequests = await _leaveRequestRepository.GetQueryable()
            .AnyAsync(x => x.LeaveTypeId == id, cancellationToken);
        if (hasRequests)
            throw new BusinessRuleException("Leave type cannot be deleted because leave requests reference it.");

        // B12: run records keep a restricted foreign key to the leave type, so say so instead of failing the delete.
        var hasAccrualRuns = await _accrualRunRepository.GetQueryable()
            .AnyAsync(x => x.LeaveTypeId == id, cancellationToken);
        if (hasAccrualRuns)
            throw new BusinessRuleException("Leave type cannot be deleted because accrual runs reference it.");

        _leaveTypeRepository.Remove(entity);
        await _leaveTypeRepository.SaveChangesAsync(cancellationToken);
        return true;
    }
}
