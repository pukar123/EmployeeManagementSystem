import type { LeaveBalance, LeaveBalanceExplanation, LeaveBalanceExplanationLine } from "../types/leave.types";

/** B18: the "Why this balance?" dialog shows this many of the newest lines until "Show all" is pressed. */
export const EXPLANATION_VISIBLE_LINES = 50;

export const EXPLANATION_FORBIDDEN_MESSAGE = "You don't have access to this employee's leave.";
export const EXPLANATION_ERROR_MESSAGE = "The balance explanation could not be loaded. Please try again.";

/** The balance card title: the leave type's name, or "Leave" when it is missing. Never an id. */
export function balanceCardTitle(balance: Pick<LeaveBalance, "leaveTypeName">): string {
  const name = balance.leaveTypeName?.trim();
  return name ? name : "Leave";
}

/** An available amount with its unit, at 2 decimals: "76.00 hours", "1.00 day". */
export function formatBalanceAmount(amount: number, unitLabel: string | null | undefined): string {
  const value = Number.isFinite(amount) ? amount : 0;
  const text = value.toFixed(2);
  const unit = unitLabel === "hours" ? "hour" : unitLabel === "days" ? "day" : "";
  if (!unit) return text;
  return Math.abs(value) === 1 ? `${text} ${unit}` : `${text} ${unit}s`;
}

export type EmployeeLeaveTabViewer = {
  /** The signed-in user's linked employee, if any. */
  viewerEmployeeId: number | null | undefined;
  /** Leave admin (`canManageOtherEmployeesLeave` from eligibility). */
  isLeaveAdmin: boolean;
  profileEmployeeId: number;
  profileManagerId: number | null | undefined;
};

/**
 * Whether the employee profile shows its Leave tab: to the employee, a leave admin or the employee's current manager.
 * The server still decides (B06 View rule); this only hides a tab that would always say "no access".
 */
export function canSeeEmployeeLeaveTab({
  viewerEmployeeId,
  isLeaveAdmin,
  profileEmployeeId,
  profileManagerId,
}: EmployeeLeaveTabViewer): boolean {
  if (isLeaveAdmin) return true;
  if (viewerEmployeeId == null) return false;
  return viewerEmployeeId === profileEmployeeId || (profileManagerId != null && profileManagerId === viewerEmployeeId);
}

/** True when the API refused the explanation (403). */
export function isExplanationForbidden(error: unknown): boolean {
  return (error as { response?: { status?: number } } | null)?.response?.status === 403;
}

/**
 * The text to show when an explanation fails. A 403 gets the access message; otherwise the API's own message when it
 * has one with no numbers in it (so no id can slip through), else a general message.
 */
export function explanationErrorMessage(error: unknown): string {
  if (isExplanationForbidden(error)) return EXPLANATION_FORBIDDEN_MESSAGE;
  const message = (error as { response?: { data?: { message?: unknown } } } | null)?.response?.data?.message;
  if (typeof message === "string" && message.trim().length > 0 && !/\d/.test(message)) return message.trim();
  return EXPLANATION_ERROR_MESSAGE;
}

/** The lines to show: the newest `EXPLANATION_VISIBLE_LINES` (still oldest first), or all of them. */
export function visibleLines(
  lines: LeaveBalanceExplanationLine[],
  showAll: boolean,
): LeaveBalanceExplanationLine[] {
  if (showAll || lines.length <= EXPLANATION_VISIBLE_LINES) return lines;
  return lines.slice(lines.length - EXPLANATION_VISIBLE_LINES);
}

/**
 * The labels for the two figures in the dialog: the stored balance (top) and the last running total (footer). They
 * are the same number unless the entries do not add up, so in that state each gets its own label.
 */
export function explanationTotalLabels(
  data: Pick<LeaveBalanceExplanation, "status" | "leaveYear">,
): { balanceLabel: string; closingLabel: string } {
  if (data.status === "DoesNotAddUp") {
    return { balanceLabel: "Stored balance", closingLabel: "Total of the listed entries" };
  }
  const endsToday = data.leaveYear.isCurrent || data.leaveYear.value === "all";
  return {
    balanceLabel: "Current balance",
    closingLabel: endsToday ? "Current balance" : "Balance at the end of this leave year",
  };
}
