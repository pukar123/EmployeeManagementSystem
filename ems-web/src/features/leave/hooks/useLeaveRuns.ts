import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { leaveService } from "../services/leaveService";
import { leaveKeys } from "../services/query-keys";
import type { VoidLeaveRunPayload } from "../types/leave.types";
import { isForbiddenError } from "../utils/adjustmentForm";

/** B19: the organisation's runs (full admins only; a 403 hides the panel). */
export function useLeaveRuns(organizationId: number | null | undefined) {
  return useQuery({
    queryKey: leaveKeys.runs(organizationId ?? 0),
    queryFn: () => leaveService.getLeaveRuns(organizationId!, true),
    enabled: organizationId != null && organizationId > 0,
    retry: (failureCount, error) => !isForbiddenError(error) && failureCount < 2,
  });
}

/** B19: what voiding a run would do. `runId` null (dialog closed) loads nothing. */
export function useRunVoidPreview(runId: number | null) {
  return useQuery({
    queryKey: leaveKeys.runVoidPreview(runId ?? 0),
    queryFn: () => leaveService.getRunVoidPreview(runId!),
    enabled: runId != null,
    retry: (failureCount, error) => !isForbiddenError(error) && failureCount < 2,
  });
}

/** B19: voids a run, then refreshes the runs list, every explanation and every balance. */
export function useVoidRun(organizationId: number | null | undefined) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ runId, payload }: { runId: number; payload: VoidLeaveRunPayload }) => leaveService.voidRun(runId, payload),
    onSettled: (_data, _error, variables) => {
      void queryClient.invalidateQueries({ queryKey: leaveKeys.runs(organizationId ?? 0) });
      void queryClient.invalidateQueries({ queryKey: leaveKeys.runVoidPreview(variables.runId) });
      void queryClient.invalidateQueries({ queryKey: leaveKeys.explanations() });
      void queryClient.invalidateQueries({ queryKey: [...leaveKeys.all, "balances"] });
    },
  });
}
