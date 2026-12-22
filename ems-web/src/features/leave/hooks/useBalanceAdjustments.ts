import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { leaveService } from "../services/leaveService";
import { leaveKeys } from "../services/query-keys";
import type { CreateLeaveBalanceAdjustmentPayload, ReverseLeaveLedgerEntryPayload } from "../types/leave.types";
import { isForbiddenError } from "../utils/adjustmentForm";

/** B19: the Adjust dialog's data. `leaveTypeId` null (no leave type picked yet) loads nothing. */
export function useBalanceAdjustments(employeeId: number, leaveTypeId: number | null) {
  return useQuery({
    queryKey: leaveKeys.adjustments(employeeId, leaveTypeId ?? 0),
    queryFn: () => leaveService.getBalanceAdjustments(employeeId, leaveTypeId!),
    enabled: leaveTypeId != null,
    retry: (failureCount, error) => !isForbiddenError(error) && failureCount < 2,
  });
}

/** B19: opening, adjustment and reversal. Each refreshes the balances, every explanation and the adjustments list. */
export function useBalanceAdjustmentMutations(employeeId: number) {
  const queryClient = useQueryClient();
  const refresh = (leaveTypeId: number) => {
    void queryClient.invalidateQueries({ queryKey: leaveKeys.balances(employeeId) });
    void queryClient.invalidateQueries({ queryKey: leaveKeys.explanations() });
    void queryClient.invalidateQueries({ queryKey: leaveKeys.adjustments(employeeId, leaveTypeId) });
  };

  const addOpening = useMutation({
    mutationFn: ({ leaveTypeId, payload }: { leaveTypeId: number; payload: CreateLeaveBalanceAdjustmentPayload }) =>
      leaveService.addOpeningBalance(employeeId, leaveTypeId, payload),
    onSettled: (_data, _error, variables) => refresh(variables.leaveTypeId),
  });

  const addAdjustment = useMutation({
    mutationFn: ({ leaveTypeId, payload }: { leaveTypeId: number; payload: CreateLeaveBalanceAdjustmentPayload }) =>
      leaveService.addBalanceAdjustment(employeeId, leaveTypeId, payload),
    onSettled: (_data, _error, variables) => refresh(variables.leaveTypeId),
  });

  const reverse = useMutation({
    mutationFn: ({ entryId, payload }: { entryId: number; leaveTypeId: number; payload: ReverseLeaveLedgerEntryPayload }) =>
      leaveService.reverseLedgerEntry(entryId, payload),
    onSettled: (_data, _error, variables) => refresh(variables.leaveTypeId),
  });

  return { addOpening, addAdjustment, reverse };
}
