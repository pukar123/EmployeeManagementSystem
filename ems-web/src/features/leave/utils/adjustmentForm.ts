import type { LeaveRunListItem, LeaveRunVoidPreview } from "../types/leave.types";

/**
 * B19: pure helpers for the Adjust and Void dialogs (requirements §10.3). They mirror the server's rules so Save is
 * only enabled when the server would accept the form; the server still decides and its message is always shown.
 */

export const REASON_MIN = 10;
export const REASON_MAX = 500;
export const MAX_DAYS = 365;
export const MAX_HOURS = 3000;

export const REASON_REQUIRED = "A reason is required.";
export const REASON_TOO_SHORT = "Please give a reason of at least 10 characters.";
export const REASON_TOO_LONG = "The reason can be at most 500 characters.";
export const AMOUNT_REQUIRED = "Enter an amount.";
export const AMOUNT_NOT_A_NUMBER = "Enter a number, for example 7.60.";
export const AMOUNT_ZERO = "The amount can't be zero.";
export const AMOUNT_DECIMALS = "Use at most 2 decimal places.";
export const DATE_REQUIRED = "Choose a date.";
export const DATE_IN_FUTURE = "The date can't be in the future.";

/** Shown for a 409: someone else changed the balance (or the run) while this change was saving. */
export const CONFLICT_MESSAGE = "Someone changed this balance at the same time. Nothing was saved. Please try again.";

export type AdjustmentDirection = "add" | "remove";

const MONTHS = [
  "January",
  "February",
  "March",
  "April",
  "May",
  "June",
  "July",
  "August",
  "September",
  "October",
  "November",
  "December",
];

/** True when the API refused the call (403). */
export function isForbiddenError(error: unknown): boolean {
  return (error as { response?: { status?: number } } | null)?.response?.status === 403;
}

/** True when the API reported a clash (409). */
export function isConflictError(error: unknown): boolean {
  return (error as { response?: { status?: number } } | null)?.response?.status === 409;
}

/** The reason as the server stores it: leading and trailing white space (line breaks too) removed. */
export function normaliseReason(text: string | null | undefined): string {
  return (text ?? "").trim();
}

/** Null when the reason is fine, otherwise the server's message (§4.1). */
export function reasonError(text: string | null | undefined): string | null {
  const reason = normaliseReason(text);
  if (reason.length === 0) return REASON_REQUIRED;
  if (reason.length < REASON_MIN) return REASON_TOO_SHORT;
  if (reason.length > REASON_MAX) return REASON_TOO_LONG;
  return null;
}

/** "12 / 500": the live counter under the reason box (trimmed length). */
export function reasonCounter(text: string | null | undefined): string {
  return `${normaliseReason(text).length} / ${REASON_MAX}`;
}

/** The largest single entry for the leave type's unit ("days" or "hours"). */
export function maxAmountFor(unitLabel: string): number {
  return unitLabel === "hours" ? MAX_HOURS : MAX_DAYS;
}

/** "An adjustment can be at most 3,000.00 hours." */
export function amountTooLargeMessage(unitLabel: string): string {
  const max = maxAmountFor(unitLabel);
  const text = max.toLocaleString("en-AU", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
  return `An adjustment can be at most ${text} ${unitLabel === "hours" ? "hours" : "days"}.`;
}

/**
 * The positive size typed in the amount box (the sign comes from the Add/Remove toggle or the "owed" box, so "-1" is
 * refused). At most 2 decimal places (refused, never rounded), not zero, at most the unit's maximum.
 */
export function parseAmount(text: string, unitLabel: string): { value: number } | { error: string } {
  const trimmed = text.trim();
  if (trimmed.length === 0) return { error: AMOUNT_REQUIRED };
  if (!/^\d+(\.\d+)?$/.test(trimmed)) return { error: AMOUNT_NOT_A_NUMBER };
  const decimals = trimmed.includes(".") ? trimmed.split(".")[1]!.replace(/0+$/, "").length : 0;
  if (decimals > 2) return { error: AMOUNT_DECIMALS };
  const value = Number(trimmed);
  if (value === 0) return { error: AMOUNT_ZERO };
  if (value > maxAmountFor(unitLabel)) return { error: amountTooLargeMessage(unitLabel) };
  return { value };
}

function toCents(value: number): number {
  return Math.round(value * 100);
}

/** The signed amount sent to the API: + for "add", - for "remove". */
export function signedAmount(direction: AdjustmentDirection, value: number): number {
  return direction === "remove" ? -value : value;
}

/** The balance after the change, to 2 decimals without floating-point drift (0.1 + 0.2 is 0.3). */
export function resultingBalance(current: number, signed: number): number {
  return (toCents(current) + toCents(signed)) / 100;
}

/** A result below zero needs the "Allow a negative balance" box; exactly zero does not. */
export function needsNegativeConfirm(result: number): boolean {
  return toCents(result) < 0;
}

/** "2026-01-01" as "1 January 2026" (no time zone involved). */
export function formatIsoDate(iso: string): string {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso);
  if (!match) return iso;
  const month = MONTHS[Number(match[2]) - 1];
  return month ? `${Number(match[3])} ${month} ${match[1]}` : iso;
}

/** Null when the date is between the earliest and latest allowed dates (both included), otherwise why not. */
export function dateError(date: string, earliest: string, latest: string): string | null {
  if (!date) return DATE_REQUIRED;
  if (date > latest) return DATE_IN_FUTURE;
  if (date < earliest) return `The date can't be before ${formatIsoDate(earliest)}.`;
  return null;
}

export type AdjustmentFormState = {
  reason: string;
  amountText: string;
  unitLabel: string;
  /** "add" or "remove" for an adjustment; for an opening, "remove" means leave owed (negative). */
  direction: AdjustmentDirection;
  date: string;
  earliest: string;
  latest: string;
  currentBalance: number;
  allowNegative: boolean;
};

/** The first problem with the form, or null when Save can be pressed. */
export function formError(form: AdjustmentFormState): string | null {
  const reason = reasonError(form.reason);
  if (reason) return reason;
  const amount = parseAmount(form.amountText, form.unitLabel);
  if ("error" in amount) return amount.error;
  const date = dateError(form.date, form.earliest, form.latest);
  if (date) return date;
  const result = resultingBalance(form.currentBalance, signedAmount(form.direction, amount.value));
  if (needsNegativeConfirm(result) && !form.allowNegative) return "Tick the box to allow a negative balance.";
  return null;
}

/** True when every helper says the form is valid. */
export function canSave(form: AdjustmentFormState): boolean {
  return formError(form) === null;
}

/** Leave admins see Adjust and Add opening balance, but never on their own profile (nobody changes their own leave). */
export function canAdjustEmployeeLeave({
  isLeaveAdmin,
  viewerEmployeeId,
  profileEmployeeId,
}: {
  isLeaveAdmin: boolean;
  viewerEmployeeId: number | null | undefined;
  profileEmployeeId: number;
}): boolean {
  return isLeaveAdmin && viewerEmployeeId !== profileEmployeeId;
}

/** The runs table's status text: "Live", "Voided on 22 December 2026" or "Before detailed history". */
export function runStatusText(item: Pick<LeaveRunListItem, "status" | "voidedAtText">): string {
  if (item.status === "Voided") return item.voidedAtText ? `Voided on ${item.voidedAtText}` : "Voided";
  if (item.status === "BeforeLedger") return "Before detailed history";
  return "Live";
}

/** Whether the Void button can be pressed, and the message to show when it can't. */
export function voidButtonState(
  preview: Pick<LeaveRunVoidPreview, "canVoid" | "blockedReason" | "balancesGoingNegative"> | null | undefined,
  form: { reason: string; understood: boolean; allowNegative: boolean },
): { disabled: boolean; message: string | null } {
  if (!preview) return { disabled: true, message: null };
  if (!preview.canVoid) return { disabled: true, message: preview.blockedReason ?? "This run can't be voided." };
  const reason = reasonError(form.reason);
  if (reason) return { disabled: true, message: reason };
  if (!form.understood) return { disabled: true, message: "Tick the box to confirm you understand the void." };
  if (preview.balancesGoingNegative > 0 && !form.allowNegative) {
    return { disabled: true, message: "Tick the box to allow balances below zero." };
  }
  return { disabled: false, message: null };
}
