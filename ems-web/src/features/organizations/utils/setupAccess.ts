/**
 * Who may see the organisation setup and settings forms (B31). Both forms call admin-only endpoints, so a
 * non-admin would fill them in only to be refused. `isAdmin` comes from `/api/employee-access/me` (B30).
 * Pure functions, so the rules are tested without rendering.
 */

export type OrganizationPageState = "loading" | "form" | "not-available" | "leave";

export type CapabilityState = {
  capabilitiesLoading: boolean;
  capabilitiesError: boolean;
  isAdmin: boolean | undefined;
};

export type SetupPageInput = CapabilityState & {
  needsSetup: boolean;
  organizationsLoading: boolean;
};

export type OrganizationSettingsPageInput = CapabilityState & {
  organizationExists: boolean;
  organizationsLoading: boolean;
};

/** Fails closed: only a loaded `isAdmin === true` with no error counts as an admin. */
export function isConfirmedAdmin({ capabilitiesLoading, capabilitiesError, isAdmin }: CapabilityState): boolean {
  return !capabilitiesLoading && !capabilitiesError && isAdmin === true;
}

function pageState(loading: boolean, pageApplies: boolean, access: CapabilityState): OrganizationPageState {
  if (loading || access.capabilitiesLoading) return "loading";
  if (!pageApplies) return "leave";
  return isConfirmedAdmin(access) ? "form" : "not-available";
}

/** `/setup`: the first-run form, only while no organisation exists and only for an admin. */
export function setupPageState(input: SetupPageInput): OrganizationPageState {
  return pageState(input.organizationsLoading, input.needsSetup, input);
}

/** `/organization/setup`: the settings form, only once the organisation exists and only for an admin. */
export function organizationSettingsPageState(input: OrganizationSettingsPageInput): OrganizationPageState {
  return pageState(input.organizationsLoading, input.organizationExists, input);
}

export const SETUP_NOT_AVAILABLE = {
  heading: "Organisation setup isn't available",
  text: "Your organisation hasn't been set up yet. Ask an administrator to set it up, then sign in again.",
} as const;

export const SETTINGS_NOT_AVAILABLE = {
  heading: "Organisation settings aren't available",
  text: "Only an administrator can change the organisation's details.",
} as const;

/** Shown on home to a non-admin while no organisation exists, in place of the "Create organization" link. */
export const SETUP_PENDING_FOR_NON_ADMIN = "Your organisation hasn't been set up yet. Ask an administrator.";
