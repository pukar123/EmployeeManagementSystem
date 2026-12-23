import { useQuery } from "@tanstack/react-query";
import { complianceService } from "../services/complianceService";
import { complianceKeys } from "../services/query-keys";
import type { LeaveChangesQuery } from "../types/compliance.types";
import { isHttpStatus } from "../utils/httpStatus";

const noRetryOnRefusal = (failureCount: number, error: unknown) =>
  !isHttpStatus(error, 400) && !isHttpStatus(error, 403) && !isHttpStatus(error, 404) && failureCount < 2;

/** B20: one page of the "Manual leave changes" view. `query` null (invalid dates) loads nothing. */
export function useLeaveChanges(query: LeaveChangesQuery | null) {
  return useQuery({
    queryKey: complianceKeys.leaveChanges(query ?? { organizationId: 0, from: "", to: "", page: 1, pageSize: 50 }),
    queryFn: () => complianceService.fetchLeaveChanges(query!),
    enabled: query != null && query.organizationId > 0,
    staleTime: 0,
    // Round 2 (review C4): the rows hold names and reasons, so nothing is kept once the page is closed.
    gcTime: 0,
    refetchOnWindowFocus: false,
    retry: noRetryOnRefusal,
  });
}

/** B20: the "Recorded by" and "Leave type" choices for the dates. */
export function useLeaveChangeOptions(organizationId: number | null | undefined, from: string, to: string, enabled: boolean) {
  return useQuery({
    queryKey: complianceKeys.leaveChangeOptions(organizationId ?? 0, from, to),
    queryFn: () => complianceService.fetchLeaveChangeOptions(organizationId!, from, to),
    enabled: enabled && organizationId != null && organizationId > 0,
    staleTime: 0,
    gcTime: 0,
    refetchOnWindowFocus: false,
    retry: noRetryOnRefusal,
  });
}
