import type { ComplianceCheckResult, ComplianceSeverity } from "../types/compliance.types";

/** The order groups take on the page: things to look at first, then checks that could not run, then all clear. */
function group(check: ComplianceCheckResult): number {
  if (check.status === "Attention") return check.severity === "Warning" ? 0 : 1;
  if (check.status === "CouldNotRun") return 2;
  return 3;
}

/** Attention first (Warning, then Notice), then "could not run", then "all clear"; within each group by sort order. */
export function sortChecks(checks: readonly ComplianceCheckResult[]): ComplianceCheckResult[] {
  return [...checks].sort((a, b) => group(a) - group(b) || a.sortOrder - b.sortOrder);
}

export type SeverityTone = { variant: "danger" | "warning" | "muted"; label: string };

/** The badge for a severity. No severity (count 0) is a muted "All clear". */
export function severityTone(severity: ComplianceSeverity | null): SeverityTone {
  if (severity === "Warning") return { variant: "danger", label: "Warning" };
  if (severity === "Notice") return { variant: "warning", label: "Notice" };
  return { variant: "muted", label: "All clear" };
}

/** The checks grouped by area, areas in the order they first appear. Grouping only: nothing is totalled. */
export function groupByArea(checks: readonly ComplianceCheckResult[]): { area: string; checks: ComplianceCheckResult[] }[] {
  const groups = new Map<string, ComplianceCheckResult[]>();
  for (const check of checks) {
    const list = groups.get(check.area) ?? [];
    list.push(check);
    groups.set(check.area, list);
  }
  return [...groups.entries()].map(([area, list]) => ({ area, checks: list }));
}
