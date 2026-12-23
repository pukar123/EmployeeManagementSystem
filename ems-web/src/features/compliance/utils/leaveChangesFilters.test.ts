import { describe, expect, it } from "vitest";
import {
  addDays,
  pageWithinCap,
  parseLeaveChangesSearch,
  toLeaveChangesQuery,
  validateDateRange,
} from "./leaveChangesFilters";

const today = "2026-12-23";
const params = (query: string) => new URLSearchParams(query);

describe("parseLeaveChangesSearch (B20 §7, AC-51)", () => {
  it("defaults to the last 30 days, every type, page 1 of 50", () => {
    expect(parseLeaveChangesSearch(params(""), today)).toEqual({
      from: "2026-11-23",
      to: today,
      kind: "all",
      leaveTypeId: null,
      recordedByUserId: null,
      employeeSearch: "",
      page: 1,
      pageSize: 50,
    });
  });

  it("reads the Fix link's days and kind", () => {
    const filters = parseLeaveChangesSearch(params("days=7&kind=manual"), today);
    expect(filters.from).toBe("2026-12-16");
    expect(filters.to).toBe(today);
    expect(filters.kind).toBe("manual");
  });

  it.each(["abc", "400", "0", "-3", "7.5", ""])("ignores days=%s", (days) => {
    expect(parseLeaveChangesSearch(params(`days=${days}`), today).from).toBe("2026-11-23");
  });

  it("accepts the longest range, 366 days", () => {
    expect(parseLeaveChangesSearch(params("days=366"), today).from).toBe("2025-12-22");
  });

  it("ignores an unknown kind", () => {
    expect(parseLeaveChangesSearch(params("kind=everything"), today).kind).toBe("all");
  });
});

describe("validateDateRange", () => {
  it("allows equal dates and exactly 366 days", () => {
    expect(validateDateRange(today, today, today)).toBeNull();
    expect(validateDateRange(addDays(today, -366), today, today)).toBeNull();
  });

  it("refuses 367 days, a From after To, a future To and a missing date", () => {
    expect(validateDateRange(addDays(today, -367), today, today)).toBe("The dates can be at most 366 days apart.");
    expect(validateDateRange("2026-12-20", "2026-12-19", today)).toBe("The From date must be on or before the To date.");
    expect(validateDateRange("2026-12-20", "2026-12-24", today)).toBe("The To date cannot be later than today.");
    expect(validateDateRange("", today, today)).toBe("Enter both dates.");
  });
});

describe("pageWithinCap", () => {
  it.each([
    [20, 50, true],
    [21, 50, false],
    [10, 100, true],
    [11, 100, false],
    [0, 50, false],
  ])("page %i of %i rows is %s", (page, pageSize, expected) => {
    expect(pageWithinCap(page, pageSize)).toBe(expected);
  });
});

describe("toLeaveChangesQuery", () => {
  it("sends only the filters that are set, and the employee search from 2 characters", () => {
    const base = parseLeaveChangesSearch(params(""), today);
    expect(toLeaveChangesQuery({ ...base, employeeSearch: "s" }, 1)).toEqual({
      organizationId: 1,
      from: "2026-11-23",
      to: today,
      page: 1,
      pageSize: 50,
    });
    expect(
      toLeaveChangesQuery({ ...base, kind: "void", leaveTypeId: 3, recordedByUserId: 12, employeeSearch: "  Sam ", page: 2, pageSize: 25 }, 1),
    ).toEqual({
      organizationId: 1,
      from: "2026-11-23",
      to: today,
      kind: "void",
      leaveTypeId: 3,
      recordedByUserId: 12,
      employeeSearch: "Sam",
      page: 2,
      pageSize: 25,
    });
  });
});

describe("withEmployeeSearch (round 2, Tester O3)", () => {
  it("sets the search and goes back to page 1", async () => {
    const { withEmployeeSearch } = await import("./leaveChangesFilters");
    const filters = { ...parseLeaveChangesSearch(params(""), today), page: 7 };
    expect(withEmployeeSearch(filters, "Sam")).toEqual({ ...filters, employeeSearch: "Sam", page: 1 });
  });
});

describe("fixLinkAccessibleName (round 2, review C5)", () => {
  it("makes links with the same label different", async () => {
    const { fixLinkAccessibleName } = await import("./leaveChangesFilters");
    const names = [
      fixLinkAccessibleName("Open the employee list", "Employees with no manager"),
      fixLinkAccessibleName("Open the employee list", "Employees with no login"),
    ];
    expect(new Set(names).size).toBe(2);
    expect(names[0]).toBe("Open the employee list: Employees with no manager");
  });
});
