import type { SearchParamsLike } from "./searchParams";

/**
 * B20 §7: the named filters the compliance checks' Fix links carry. Each parser returns only values it knows, so an
 * unknown value (`/employees?manager=abc`) gives the screen's normal, unfiltered list. No URL ever carries an id.
 */

export type EmployeeUrlFilters = {
  managerStatus: "none" | null;
  loginLinkStatus: "linked" | "not_linked" | "disabled" | null;
  scope: "current" | null;
};

export function parseEmployeeUrlFilters(params: SearchParamsLike): EmployeeUrlFilters {
  const manager = params.get("manager");
  const login = params.get("login");
  const scope = params.get("scope");
  return {
    managerStatus: manager === "none" ? "none" : null,
    loginLinkStatus: login === "linked" || login === "not_linked" || login === "disabled" ? login : null,
    scope: scope === "current" ? "current" : null,
  };
}

export type DocumentUrlFilters = { expiryStatus: "soon" | "expired" | null };

export function parseDocumentUrlFilters(params: SearchParamsLike): DocumentUrlFilters {
  const expiry = params.get("expiry");
  return { expiryStatus: expiry === "soon" || expiry === "expired" ? expiry : null };
}

export type TaskUrlFilters = { overdueOnboardingOnly: boolean };

export function parseTaskUrlFilters(params: SearchParamsLike): TaskUrlFilters {
  return { overdueOnboardingOnly: params.get("filter") === "overdue-onboarding" };
}
