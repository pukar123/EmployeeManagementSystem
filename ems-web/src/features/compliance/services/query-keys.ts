import type { LeaveChangesQuery } from "../types/compliance.types";

export const complianceKeys = {
  all: ["compliance"] as const,
  checks: (organizationId: number) => [...complianceKeys.all, "checks", organizationId] as const,
  leaveChanges: (query: LeaveChangesQuery) => [...complianceKeys.all, "leave-changes", query] as const,
  leaveChangeOptions: (organizationId: number, from: string, to: string) =>
    [...complianceKeys.all, "leave-change-options", organizationId, from, to] as const,
};
