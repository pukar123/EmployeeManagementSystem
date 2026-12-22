import { readdirSync, readFileSync, statSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { LeaveBalanceExplanationLine } from "../types/leave.types";
import {
  EXPLANATION_ERROR_MESSAGE,
  EXPLANATION_FORBIDDEN_MESSAGE,
  balanceCardTitle,
  canSeeEmployeeLeaveTab,
  explanationTotalLabels,
  explanationErrorMessage,
  formatBalanceAmount,
  visibleLines,
} from "./balanceDisplay";

describe("balanceCardTitle (B18 F2)", () => {
  it("shows the leave type name", () => {
    expect(balanceCardTitle({ leaveTypeName: "Annual leave" })).toBe("Annual leave");
  });

  it('falls back to "Leave" and never shows a #', () => {
    expect(balanceCardTitle({ leaveTypeName: "" })).toBe("Leave");
    expect(balanceCardTitle({ leaveTypeName: "   " })).toBe("Leave");
    expect(balanceCardTitle({ leaveTypeName: undefined as unknown as string })).toBe("Leave");
    expect(balanceCardTitle({ leaveTypeName: "" })).not.toContain("#");
  });
});

describe("formatBalanceAmount (B18 F3)", () => {
  it("shows 2 decimals and the unit", () => {
    expect(formatBalanceAmount(76, "hours")).toBe("76.00 hours");
    expect(formatBalanceAmount(34.92, "hours")).toBe("34.92 hours");
    expect(formatBalanceAmount(-2, "days")).toBe("-2.00 days");
  });

  it("uses the singular for exactly 1.00", () => {
    expect(formatBalanceAmount(1, "days")).toBe("1.00 day");
    expect(formatBalanceAmount(1, "hours")).toBe("1.00 hour");
  });

  it("shows only the number when the unit is unknown", () => {
    expect(formatBalanceAmount(5, "")).toBe("5.00");
  });
});

describe("canSeeEmployeeLeaveTab (B18 F4)", () => {
  const base = { viewerEmployeeId: 10, isLeaveAdmin: false, profileEmployeeId: 20, profileManagerId: 30 };

  it("is true for the employee, a leave admin and the current manager", () => {
    expect(canSeeEmployeeLeaveTab({ ...base, viewerEmployeeId: 20 })).toBe(true);
    expect(canSeeEmployeeLeaveTab({ ...base, isLeaveAdmin: true })).toBe(true);
    expect(canSeeEmployeeLeaveTab({ ...base, isLeaveAdmin: true, viewerEmployeeId: null })).toBe(true);
    expect(canSeeEmployeeLeaveTab({ ...base, viewerEmployeeId: 30 })).toBe(true);
  });

  it("is false for anyone else", () => {
    expect(canSeeEmployeeLeaveTab(base)).toBe(false);
    expect(canSeeEmployeeLeaveTab({ ...base, viewerEmployeeId: null })).toBe(false);
    expect(canSeeEmployeeLeaveTab({ ...base, viewerEmployeeId: undefined, profileManagerId: undefined })).toBe(false);
    expect(canSeeEmployeeLeaveTab({ ...base, profileManagerId: null })).toBe(false);
  });
});

describe("explanationErrorMessage (B18 F5)", () => {
  const error = (status: number, message?: string) => ({ response: { status, data: message ? { message } : undefined } });

  it("gives the access message for a 403", () => {
    expect(explanationErrorMessage(error(403))).toBe("You don't have access to this employee's leave.");
    expect(EXPLANATION_FORBIDDEN_MESSAGE).toBe("You don't have access to this employee's leave.");
  });

  it("shows the API's message when it has no numbers, otherwise a general message", () => {
    expect(explanationErrorMessage(error(404, "Leave type was not found."))).toBe("Leave type was not found.");
    expect(explanationErrorMessage(error(404, "Employee 9411 was not found."))).toBe(EXPLANATION_ERROR_MESSAGE);
    expect(explanationErrorMessage(error(500))).toBe(EXPLANATION_ERROR_MESSAGE);
    expect(explanationErrorMessage(new Error("Request failed with status code 404"))).toBe(EXPLANATION_ERROR_MESSAGE);
    expect(explanationErrorMessage(null)).toBe(EXPLANATION_ERROR_MESSAGE);
  });

  it("never includes an id", () => {
    for (const e of [error(403), error(404, "Leave type 9401 was not found."), error(400, "Bad 102")]) {
      expect(explanationErrorMessage(e)).not.toMatch(/\d/);
    }
  });
});

describe("visibleLines (B18 F6)", () => {
  const lines: LeaveBalanceExplanationLine[] = Array.from({ length: 120 }, (_, i) => ({
    date: `2026-01-01`,
    dateText: "1 January 2026",
    entryType: "Accrual",
    entryLabel: "Accrued",
    description: `Line ${i}`,
    amount: 1,
    amountText: "+1.00 day",
    runningTotal: i + 1,
    runningTotalText: `${i + 1}.00 days`,
  }));

  it("shows the 50 newest by default, still oldest first", () => {
    const shown = visibleLines(lines, false);
    expect(shown).toHaveLength(50);
    expect(shown[0]?.description).toBe("Line 70");
    expect(shown[49]?.description).toBe("Line 119");
  });

  it("shows all when asked, and short lists in full", () => {
    expect(visibleLines(lines, true)).toHaveLength(120);
    expect(visibleLines(lines.slice(0, 10), false)).toHaveLength(10);
  });
});

describe("source check (B18 F7)", () => {
  function sourceFiles(dir: string): string[] {
    return readdirSync(dir).flatMap((name) => {
      const full = path.join(dir, name);
      if (statSync(full).isDirectory()) return sourceFiles(full);
      return /\.(ts|tsx)$/.test(name) && !name.endsWith(".test.ts") ? [full] : [];
    });
  }

  it('no file under src/ shows "Leave type #"', () => {
    const src = path.resolve(__dirname, "../../..");
    const files = sourceFiles(src);
    expect(files.length).toBeGreaterThan(10);
    const offenders = files.filter((file) => readFileSync(file, "utf8").includes("Leave type #"));
    expect(offenders).toEqual([]);
  });

  it("the explanation dialog and Leave tab render no raw ids", () => {
    for (const file of ["BalanceExplanationDialog.tsx", "EmployeeLeaveBalancesPanel.tsx"]) {
      const source = readFileSync(path.resolve(__dirname, "../components", file), "utf8");
      // Ids are used only for wiring (React keys and the dialog target), never rendered as JSX text.
      expect(source).not.toMatch(/(?<!key=)(?<!\$)\{\s*[a-zA-Z.?]*(leaveTypeId|employeeId|\.id)\s*\}/);
      expect(source).not.toMatch(/#\{/);
    }
  });

  it("the B19 Adjust and Void dialogs, the adjustments list and the runs panel render no raw ids", () => {
    for (const file of ["AdjustBalanceDialog.tsx", "VoidRunDialog.tsx", "LeaveRunsPanel.tsx", "EmployeeLeaveBalancesPanel.tsx"]) {
      const source = readFileSync(path.resolve(__dirname, "../components", file), "utf8");
      // An id may be wired into props, keys and calls, but never rendered as text between JSX tags.
      expect(source).not.toMatch(/>[^<>{}]*\{\s*[a-zA-Z.?]*(entryId|runId|leaveTypeId|employeeId|\.id)\s*\}/);
      expect(source).not.toMatch(/#\{/);
      expect(source).not.toMatch(/\bId \{/);
    }
  });
});

describe("explanationTotalLabels (B18 round 2, Tester minor)", () => {
  const year = (value: string, isCurrent: boolean) => ({ value, label: value, isCurrent });

  it("labels the stored balance and the entries' total separately when they do not add up", () => {
    expect(explanationTotalLabels({ status: "DoesNotAddUp", leaveYear: year("current", true) })).toEqual({
      balanceLabel: "Stored balance",
      closingLabel: "Total of the listed entries",
    });
  });

  it("uses Current balance for the current year and all entries", () => {
    expect(explanationTotalLabels({ status: "Ready", leaveYear: year("current", true) }).closingLabel).toBe("Current balance");
    expect(explanationTotalLabels({ status: "HistoryNotStarted", leaveYear: year("all", false) }).closingLabel).toBe(
      "Current balance",
    );
  });

  it("uses the end of the leave year for an earlier year", () => {
    expect(explanationTotalLabels({ status: "Ready", leaveYear: year("2025-01-01", false) })).toEqual({
      balanceLabel: "Current balance",
      closingLabel: "Balance at the end of this leave year",
    });
  });
});
