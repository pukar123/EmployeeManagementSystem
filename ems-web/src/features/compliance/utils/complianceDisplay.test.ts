import { describe, expect, it } from "vitest";
import type { ComplianceCheckResult } from "../types/compliance.types";
import { groupByArea, severityTone, sortChecks } from "./complianceDisplay";

function check(key: string, sortOrder: number, status: ComplianceCheckResult["status"], severity: ComplianceCheckResult["severity"], area = "People"): ComplianceCheckResult {
  return {
    key,
    sortOrder,
    area,
    title: key,
    count: status === "CouldNotRun" ? null : status === "AllClear" ? 0 : 2,
    countText: null,
    whyItMatters: "Why.",
    fixRoute: "/somewhere",
    fixLabel: "Open it",
    severity,
    status,
    message: null,
  };
}

describe("sortChecks (B20 §8.1)", () => {
  it("puts Warning, then Notice, then could not run, then all clear, each by sort order", () => {
    const sorted = sortChecks([
      check("clear-10", 10, "AllClear", null),
      check("notice-40", 40, "Attention", "Notice"),
      check("broken-55", 55, "CouldNotRun", null),
      check("warning-80", 80, "Attention", "Warning"),
      check("notice-20", 20, "Attention", "Notice"),
      check("warning-25", 25, "Attention", "Warning"),
      check("clear-5", 5, "AllClear", null),
    ]);

    expect(sorted.map((c) => c.key)).toEqual(["warning-25", "warning-80", "notice-20", "notice-40", "broken-55", "clear-5", "clear-10"]);
  });

  it("does not change the list it was given", () => {
    const list = [check("b", 2, "AllClear", null), check("a", 1, "AllClear", null)];
    sortChecks(list);
    expect(list.map((c) => c.key)).toEqual(["b", "a"]);
  });
});

describe("severityTone", () => {
  it("maps each severity to a badge, and none to a muted All clear", () => {
    expect(severityTone("Warning")).toEqual({ variant: "danger", label: "Warning" });
    expect(severityTone("Notice")).toEqual({ variant: "warning", label: "Notice" });
    expect(severityTone(null)).toEqual({ variant: "muted", label: "All clear" });
  });
});

describe("groupByArea", () => {
  it("groups by area in the order areas first appear, keeping the checks' order", () => {
    const groups = groupByArea([
      check("a", 1, "AllClear", null, "People"),
      check("b", 2, "AllClear", null, "Leave"),
      check("c", 3, "AllClear", null, "People"),
    ]);

    expect(groups.map((g) => [g.area, g.checks.map((c) => c.key)])).toEqual([
      ["People", ["a", "c"]],
      ["Leave", ["b"]],
    ]);
  });

  it("gives no groups for no checks", () => {
    expect(groupByArea([])).toEqual([]);
  });
});
