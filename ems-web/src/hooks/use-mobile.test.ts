import { afterEach, describe, expect, it, vi } from "vitest";
import { getIsMobileServerSnapshot, getIsMobileSnapshot } from "./use-mobile";

// B15: useIsMobile reads a media-query subscription. The server render is never mobile; in the browser,
// below 768 px is mobile.
describe("useIsMobile snapshots", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("is not mobile on the server", () => {
    expect(getIsMobileServerSnapshot()).toBe(false);
  });

  it.each([
    [767, true],
    [768, false],
    [1280, false],
  ])("a %i px wide window is mobile: %s", (width, expected) => {
    vi.stubGlobal("window", { innerWidth: width });
    expect(getIsMobileSnapshot()).toBe(expected);
  });
});
