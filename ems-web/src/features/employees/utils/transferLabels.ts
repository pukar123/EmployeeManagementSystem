import type { Department } from "@/features/departments/types/department.types";
import type { JobPosition } from "@/features/job-positions/types/job-position.types";

/** Option label for a department: "Name (CODE)" or "Name". */
export function formatDepartmentLabel(d: Pick<Department, "name" | "code">): string {
  return d.code ? `${d.name} (${d.code})` : d.name;
}

/** Option label for a job position: "Title (CODE)" or "Title". */
export function formatPositionLabel(j: Pick<JobPosition, "title" | "code">): string {
  return j.code ? `${j.title} (${j.code})` : j.title;
}

/**
 * Text after "Current department:" on the transfer form. Looks the ID up in the full loaded list (any organisation,
 * inactive rows included) and never returns the numeric ID (rule ems-ui-no-id-display).
 */
export function describeCurrentDepartment(
  departmentId: number | null | undefined,
  departments: readonly Department[],
  loading: boolean,
): string {
  if (departmentId == null) return "Not assigned";
  if (loading) return "Loading…";
  const found = departments.find((d) => d.id === departmentId);
  return found ? formatDepartmentLabel(found) : "Unknown department";
}

/** Text after "Current position:" on the transfer form; same rules as {@link describeCurrentDepartment}. */
export function describeCurrentPosition(
  jobPositionId: number | null | undefined,
  positions: readonly JobPosition[],
  loading: boolean,
): string {
  if (jobPositionId == null) return "Not assigned";
  if (loading) return "Loading…";
  const found = positions.find((j) => j.id === jobPositionId);
  return found ? formatPositionLabel(found) : "Unknown position";
}
