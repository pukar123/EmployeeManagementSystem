export const leaveKeys = {
  all: ["leave"] as const,
  types: (organizationId: number) => [...leaveKeys.all, "types", organizationId] as const,
  balances: (employeeId: number) => [...leaveKeys.all, "balances", employeeId] as const,
  explanation: (employeeId: number | null, leaveTypeId: number, leaveYear: string) =>
    [...leaveKeys.all, "explanation", employeeId ?? "me", leaveTypeId, leaveYear] as const,
  /** B19: every explanation (prefix), to refresh them all after a change. */
  explanations: () => [...leaveKeys.all, "explanation"] as const,
  adjustments: (employeeId: number, leaveTypeId: number) => [...leaveKeys.all, "adjustments", employeeId, leaveTypeId] as const,
  runs: (organizationId: number) => [...leaveKeys.all, "runs", organizationId] as const,
  runVoidPreview: (runId: number) => [...leaveKeys.all, "runVoidPreview", runId] as const,
  requests: (employeeId: number) => [...leaveKeys.all, "requests", employeeId] as const,
  policyRules: (leaveTypeId: number) => [...leaveKeys.all, "policyRules", leaveTypeId] as const,
  adminSummary: (organizationId: number, asOfDateUtc: string) =>
    [...leaveKeys.all, "adminSummary", organizationId, asOfDateUtc] as const,
};
