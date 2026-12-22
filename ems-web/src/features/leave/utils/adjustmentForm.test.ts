import { describe, expect, it } from "vitest";
import {
  AMOUNT_DECIMALS,
  AMOUNT_NOT_A_NUMBER,
  AMOUNT_REQUIRED,
  AMOUNT_ZERO,
  DATE_IN_FUTURE,
  REASON_REQUIRED,
  REASON_TOO_LONG,
  REASON_TOO_SHORT,
  canAdjustEmployeeLeave,
  canSave,
  dateError,
  formError,
  formatIsoDate,
  needsNegativeConfirm,
  normaliseReason,
  parseAmount,
  reasonCounter,
  reasonError,
  resultingBalance,
  runStatusText,
  signedAmount,
  voidButtonState,
  type AdjustmentFormState,
} from "./adjustmentForm";

describe("normaliseReason and reasonError (B19 F1)", () => {
  it("trims white space and line breaks", () => {
    expect(normaliseReason("  Time in lieu \n")).toBe("Time in lieu");
    expect(normaliseReason(null)).toBe("");
  });

  it("needs 10 to 500 characters after trimming", () => {
    expect(reasonError("")).toBe(REASON_REQUIRED);
    expect(reasonError("   \n ")).toBe(REASON_REQUIRED);
    expect(reasonError(undefined)).toBe(REASON_REQUIRED);
    expect(reasonError("  123456789  ")).toBe(REASON_TOO_SHORT);
    expect(reasonError("  1234567890  ")).toBeNull();
    expect(reasonError("r".repeat(500))).toBeNull();
    expect(reasonError("r".repeat(501))).toBe(REASON_TOO_LONG);
  });

  it("counts trimmed characters", () => {
    expect(reasonCounter("  twelve chars  ")).toBe("12 / 500");
  });
});

describe("parseAmount (B19 F2)", () => {
  it("refuses empty, non-numbers, signs, zero and more than 2 decimals", () => {
    expect(parseAmount("", "hours")).toEqual({ error: AMOUNT_REQUIRED });
    expect(parseAmount("abc", "hours")).toEqual({ error: AMOUNT_NOT_A_NUMBER });
    expect(parseAmount("-1", "hours")).toEqual({ error: AMOUNT_NOT_A_NUMBER });
    expect(parseAmount("0", "hours")).toEqual({ error: AMOUNT_ZERO });
    expect(parseAmount("0.001", "hours")).toEqual({ error: AMOUNT_DECIMALS });
    expect(parseAmount("1.234", "hours")).toEqual({ error: AMOUNT_DECIMALS });
  });

  it("accepts up to 2 decimals", () => {
    expect(parseAmount("7.6", "hours")).toEqual({ value: 7.6 });
    expect(parseAmount("7.60", "hours")).toEqual({ value: 7.6 });
    expect(parseAmount(" 12.5 ", "days")).toEqual({ value: 12.5 });
  });

  it("applies the unit maximums", () => {
    expect(parseAmount("3000", "hours")).toEqual({ value: 3000 });
    expect(parseAmount("3000.01", "hours")).toEqual({ error: "An adjustment can be at most 3,000.00 hours." });
    expect(parseAmount("365", "days")).toEqual({ value: 365 });
    expect(parseAmount("365.01", "days")).toEqual({ error: "An adjustment can be at most 365.00 days." });
  });
});

describe("signedAmount and resultingBalance (B19 F3)", () => {
  it("signs by direction", () => {
    expect(signedAmount("add", 7.6)).toBe(7.6);
    expect(signedAmount("remove", 4)).toBe(-4);
  });

  it("adds without floating-point drift", () => {
    expect(resultingBalance(0.1, 0.2)).toBe(0.3);
    expect(resultingBalance(76, 7.6)).toBe(83.6);
    expect(resultingBalance(1, -1)).toBe(0);
    expect(resultingBalance(1, -3)).toBe(-2);
  });
});

describe("needsNegativeConfirm and canSave (B19 F4)", () => {
  const form: AdjustmentFormState = {
    reason: "Time in lieu for the stocktake.",
    amountText: "7.60",
    unitLabel: "hours",
    direction: "add",
    date: "2026-12-03",
    earliest: "2026-01-01",
    latest: "2026-12-22",
    currentBalance: 76,
    allowNegative: false,
  };

  it("needs the confirmation only below zero", () => {
    expect(needsNegativeConfirm(-0.01)).toBe(true);
    expect(needsNegativeConfirm(0)).toBe(false);
    expect(needsNegativeConfirm(0.01)).toBe(false);
  });

  it("allows Save only for a valid form", () => {
    expect(canSave(form)).toBe(true);
    expect(canSave({ ...form, reason: "short" })).toBe(false);
    expect(canSave({ ...form, amountText: "1.234" })).toBe(false);
    expect(canSave({ ...form, date: "2026-12-23" })).toBe(false);
    expect(formError({ ...form, amountText: "0" })).toBe(AMOUNT_ZERO);
  });

  it("needs the box ticked for a negative result, but not for exactly zero", () => {
    const negative = { ...form, unitLabel: "days", currentBalance: 1, amountText: "3", direction: "remove" as const };
    expect(canSave(negative)).toBe(false);
    expect(canSave({ ...negative, allowNegative: true })).toBe(true);
    expect(canSave({ ...negative, amountText: "1" })).toBe(true);
  });
});

describe("dateError (B19 F5)", () => {
  it("accepts the earliest and latest dates and refuses outside them", () => {
    expect(dateError("2026-01-01", "2026-01-01", "2026-12-22")).toBeNull();
    expect(dateError("2026-12-22", "2026-01-01", "2026-12-22")).toBeNull();
    expect(dateError("2026-12-23", "2026-01-01", "2026-12-22")).toBe(DATE_IN_FUTURE);
    expect(dateError("2025-12-31", "2026-01-01", "2026-12-22")).toBe("The date can't be before 1 January 2026.");
    expect(dateError("", "2026-01-01", "2026-12-22")).toBe("Choose a date.");
  });

  it("formats dates in words", () => {
    expect(formatIsoDate("2026-12-03")).toBe("3 December 2026");
  });
});

describe("runStatusText and voidButtonState (B19 F6)", () => {
  it("describes each status", () => {
    expect(runStatusText({ status: "Live" })).toBe("Live");
    expect(runStatusText({ status: "Voided", voidedAtText: "22 December 2026" })).toBe("Voided on 22 December 2026");
    expect(runStatusText({ status: "BeforeLedger" })).toBe("Before detailed history");
  });

  const preview = { canVoid: true, blockedReason: null, balancesGoingNegative: 0 };
  const ready = { reason: "October run used the wrong rate.", understood: true, allowNegative: false };

  it("is disabled while loading, when blocked, without a reason or the confirmation", () => {
    expect(voidButtonState(null, ready).disabled).toBe(true);
    expect(voidButtonState({ ...preview, canVoid: false, blockedReason: "Void that year reset first." }, ready)).toEqual({
      disabled: true,
      message: "Void that year reset first.",
    });
    expect(voidButtonState(preview, { ...ready, reason: "short" }).message).toBe(REASON_TOO_SHORT);
    expect(voidButtonState(preview, { ...ready, understood: false }).disabled).toBe(true);
  });

  it("needs the negative box when balances would go below zero", () => {
    expect(voidButtonState({ ...preview, balancesGoingNegative: 1 }, ready).disabled).toBe(true);
    expect(voidButtonState({ ...preview, balancesGoingNegative: 1 }, { ...ready, allowNegative: true })).toEqual({
      disabled: false,
      message: null,
    });
    expect(voidButtonState(preview, ready)).toEqual({ disabled: false, message: null });
  });
});

describe("canAdjustEmployeeLeave (B19 AC 68)", () => {
  it("is for leave admins on other people's profiles only", () => {
    expect(canAdjustEmployeeLeave({ isLeaveAdmin: true, viewerEmployeeId: 10, profileEmployeeId: 20 })).toBe(true);
    expect(canAdjustEmployeeLeave({ isLeaveAdmin: true, viewerEmployeeId: null, profileEmployeeId: 20 })).toBe(true);
    expect(canAdjustEmployeeLeave({ isLeaveAdmin: true, viewerEmployeeId: 20, profileEmployeeId: 20 })).toBe(false);
    expect(canAdjustEmployeeLeave({ isLeaveAdmin: false, viewerEmployeeId: 10, profileEmployeeId: 20 })).toBe(false);
  });
});
