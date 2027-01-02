import { describe, expect, it } from "vitest";
import { emsNavItemsSetup, getEmsNavItems, setupNavItems } from "@/shared/components/layout/ems-nav-items";
import {
  isConfirmedAdmin,
  organizationSettingsPageState,
  setupPageState,
  SETUP_NOT_AVAILABLE,
  SETTINGS_NOT_AVAILABLE,
  SETUP_PENDING_FOR_NON_ADMIN,
} from "./setupAccess";

const admin = { capabilitiesLoading: false, capabilitiesError: false, isAdmin: true };
const nonAdmin = { capabilitiesLoading: false, capabilitiesError: false, isAdmin: false };

describe("setupPageState (B31)", () => {
  it("S-1: shows the spinner while organisations load", () => {
    expect(setupPageState({ ...admin, needsSetup: false, organizationsLoading: true })).toBe("loading");
    expect(setupPageState({ ...nonAdmin, needsSetup: false, organizationsLoading: true })).toBe("loading");
  });

  it("S-2: shows the spinner while capabilities load, never the form", () => {
    expect(
      setupPageState({ capabilitiesLoading: true, capabilitiesError: false, isAdmin: undefined, needsSetup: true, organizationsLoading: false }),
    ).toBe("loading");
  });

  it("S-3: shows the form to an admin while no organisation exists", () => {
    expect(setupPageState({ ...admin, needsSetup: true, organizationsLoading: false })).toBe("form");
  });

  it("S-4: shows the not available panel to a non-admin", () => {
    expect(setupPageState({ ...nonAdmin, needsSetup: true, organizationsLoading: false })).toBe("not-available");
  });

  it("S-5: fails closed when the capabilities call fails", () => {
    expect(
      setupPageState({ capabilitiesLoading: false, capabilitiesError: true, isAdmin: false, needsSetup: true, organizationsLoading: false }),
    ).toBe("not-available");
    expect(
      setupPageState({ capabilitiesLoading: false, capabilitiesError: true, isAdmin: undefined, needsSetup: true, organizationsLoading: false }),
    ).toBe("not-available");
    // A stale `isAdmin: true` alongside an error still does not show the form.
    expect(
      setupPageState({ capabilitiesLoading: false, capabilitiesError: true, isAdmin: true, needsSetup: true, organizationsLoading: false }),
    ).toBe("not-available");
  });

  it("S-6: leaves the page once an organisation exists, for anyone", () => {
    expect(setupPageState({ ...admin, needsSetup: false, organizationsLoading: false })).toBe("leave");
    expect(setupPageState({ ...nonAdmin, needsSetup: false, organizationsLoading: false })).toBe("leave");
  });

  it("uses plain Australian English in the panel text", () => {
    expect(SETUP_NOT_AVAILABLE.heading).toBe("Organisation setup isn't available");
    expect(SETUP_NOT_AVAILABLE.text).toBe(
      "Your organisation hasn't been set up yet. Ask an administrator to set it up, then sign in again.",
    );
    expect(SETUP_PENDING_FOR_NON_ADMIN).toBe("Your organisation hasn't been set up yet. Ask an administrator.");
  });
});

describe("setup navigation items (B31)", () => {
  it("S-7: only an admin gets Create organization; Home stays for everyone", () => {
    expect(setupNavItems(true).map((i) => i.href)).toEqual(["/", "/setup"]);
    expect(setupNavItems(false).map((i) => i.href)).toEqual(["/"]);
    expect(getEmsNavItems(true, false).some((i) => i.href === "/setup")).toBe(false);
    expect(getEmsNavItems(true, true)).toEqual(emsNavItemsSetup);
  });

  it("isConfirmedAdmin is false while loading or on error", () => {
    expect(isConfirmedAdmin(admin)).toBe(true);
    expect(isConfirmedAdmin(nonAdmin)).toBe(false);
    expect(isConfirmedAdmin({ ...admin, capabilitiesLoading: true })).toBe(false);
    expect(isConfirmedAdmin({ ...admin, capabilitiesError: true })).toBe(false);
  });
});

describe("organizationSettingsPageState (B31)", () => {
  it("S-8: the settings form is for an admin once the organisation exists", () => {
    expect(organizationSettingsPageState({ ...admin, organizationExists: true, organizationsLoading: false })).toBe("form");
    expect(organizationSettingsPageState({ ...nonAdmin, organizationExists: true, organizationsLoading: false })).toBe(
      "not-available",
    );
    expect(
      organizationSettingsPageState({
        capabilitiesLoading: false,
        capabilitiesError: true,
        isAdmin: undefined,
        organizationExists: true,
        organizationsLoading: false,
      }),
    ).toBe("not-available");
    expect(
      organizationSettingsPageState({
        capabilitiesLoading: true,
        capabilitiesError: false,
        isAdmin: undefined,
        organizationExists: true,
        organizationsLoading: false,
      }),
    ).toBe("loading");
    expect(organizationSettingsPageState({ ...admin, organizationExists: false, organizationsLoading: false })).toBe("leave");
    expect(SETTINGS_NOT_AVAILABLE.text).toBe("Only an administrator can change the organisation's details.");
  });
});
