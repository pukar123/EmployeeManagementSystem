import { describe, expect, it } from "vitest";
import { startsInAdminMode } from "./adminMode";

const allFour = { view: true, manage: true, access: true, export: true };

describe("startsInAdminMode (B30)", () => {
  it("is true only when the server says the caller is an admin", () => {
    expect(startsInAdminMode({ ...allFour, isAdmin: true })).toBe(true);
    expect(startsInAdminMode({ view: false, manage: false, access: false, export: false, isAdmin: true })).toBe(true);
  });

  it("is false for an HR user who holds all four employee capabilities", () => {
    expect(startsInAdminMode({ ...allFour, isAdmin: false })).toBe(false);
  });

  it("is false while nothing is known", () => {
    expect(startsInAdminMode(undefined)).toBe(false);
    expect(startsInAdminMode(null)).toBe(false);
  });
});
