import { useQuery } from "@tanstack/react-query";
import { complianceService } from "../services/complianceService";
import { complianceKeys } from "../services/query-keys";
import { isHttpStatus } from "../utils/httpStatus";

/** B20: every check for the organisation, worked out fresh on each load ("Check again" refetches). */
export function useComplianceChecks(organizationId: number | null | undefined) {
  return useQuery({
    queryKey: complianceKeys.checks(organizationId ?? 0),
    queryFn: () => complianceService.fetchComplianceChecks(organizationId!),
    enabled: organizationId != null && organizationId > 0,
    staleTime: 0,
    refetchOnWindowFocus: false,
    retry: (failureCount, error) => !isHttpStatus(error, 403) && !isHttpStatus(error, 404) && failureCount < 2,
  });
}
