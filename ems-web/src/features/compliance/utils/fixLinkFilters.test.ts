import { describe, expect, it } from "vitest";
import { parseDocumentUrlFilters, parseEmployeeUrlFilters, parseTaskUrlFilters } from "./fixLinkFilters";

const params = (query: string) => new URLSearchParams(query);

describe("parseEmployeeUrlFilters (B20 §7, AC-31)", () => {
  it("reads the named filters the Fix links send", () => {
    expect(parseEmployeeUrlFilters(params("manager=none"))).toEqual({ managerStatus: "none", loginLinkStatus: null, scope: null });
    expect(parseEmployeeUrlFilters(params("login=not_linked&scope=current"))).toEqual({
      managerStatus: null,
      loginLinkStatus: "not_linked",
      scope: "current",
    });
    expect(parseEmployeeUrlFilters(params("login=disabled")).loginLinkStatus).toBe("disabled");
    expect(parseEmployeeUrlFilters(params("login=linked")).loginLinkStatus).toBe("linked");
  });

  it("ignores unknown and missing values, so the list is the normal one", () => {
    const none = { managerStatus: null, loginLinkStatus: null, scope: null };
    expect(parseEmployeeUrlFilters(params("manager=abc&login=everyone&scope=all"))).toEqual(none);
    expect(parseEmployeeUrlFilters(params("manager=12"))).toEqual(none);
    expect(parseEmployeeUrlFilters(params(""))).toEqual(none);
  });
});

describe("parseDocumentUrlFilters", () => {
  it("reads soon and expired, and ignores anything else", () => {
    expect(parseDocumentUrlFilters(params("expiry=soon"))).toEqual({ expiryStatus: "soon" });
    expect(parseDocumentUrlFilters(params("expiry=expired"))).toEqual({ expiryStatus: "expired" });
    expect(parseDocumentUrlFilters(params("expiry=later"))).toEqual({ expiryStatus: null });
    expect(parseDocumentUrlFilters(params(""))).toEqual({ expiryStatus: null });
  });
});

describe("parseTaskUrlFilters", () => {
  it("reads overdue-onboarding, and ignores anything else", () => {
    expect(parseTaskUrlFilters(params("filter=overdue-onboarding"))).toEqual({ overdueOnboardingOnly: true });
    expect(parseTaskUrlFilters(params("filter=mine"))).toEqual({ overdueOnboardingOnly: false });
    expect(parseTaskUrlFilters(params(""))).toEqual({ overdueOnboardingOnly: false });
  });
});
