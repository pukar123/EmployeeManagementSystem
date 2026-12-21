import { useQuery } from "@tanstack/react-query";
import { leaveService } from "../services/leaveService";
import { leaveKeys } from "../services/query-keys";
import type { LeaveBalanceExplanationTarget } from "../types/leave.types";
import { isExplanationForbidden } from "../utils/balanceDisplay";

/** B18: loads one balance explanation. `target` null (dialog closed) loads nothing. */
export function useLeaveBalanceExplanation(target: LeaveBalanceExplanationTarget | null, leaveYear: string | null) {
  return useQuery({
    queryKey: leaveKeys.explanation(target?.employeeId ?? null, target?.leaveTypeId ?? 0, leaveYear ?? "current"),
    queryFn: () => leaveService.getBalanceExplanation(target!, leaveYear),
    enabled: target != null,
    // A 403 will not change on a retry.
    retry: (failureCount, error) => !isExplanationForbidden(error) && failureCount < 2,
  });
}
