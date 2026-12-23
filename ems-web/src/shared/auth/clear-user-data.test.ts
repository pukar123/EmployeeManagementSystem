import { readFileSync } from "node:fs";
import path from "node:path";
import { QueryClient } from "@tanstack/react-query";
import { describe, expect, it } from "vitest";
import { clearCachedUserData, isUserChange } from "./clear-user-data";

describe("clearCachedUserData (B20 round 2, review C4)", () => {
  it("forgets every cached answer, including the audit view's rows", () => {
    const client = new QueryClient();
    client.setQueryData(["compliance", "leave-changes", { organizationId: 1 }], { items: [{ reason: "Medical certificate received late" }] });
    client.setQueryData(["employees", "directory"], { items: [] });

    clearCachedUserData(client);

    expect(client.getQueryData(["compliance", "leave-changes", { organizationId: 1 }])).toBeUndefined();
    expect(client.getQueryCache().getAll()).toHaveLength(0);
  });
});

describe("isUserChange", () => {
  it.each([
    [undefined, 5, false],
    [undefined, null, false],
    [5, 5, false],
    [5, null, true],
    [5, 6, true],
    [null, 6, true],
  ])("from %s to %s is %s", (previous, current, expected) => {
    expect(isUserChange(previous, current)).toBe(expected);
  });
});

describe("AuthProvider", () => {
  it("clears the cache on sign-out and when the user changes", () => {
    const source = readFileSync(path.resolve(__dirname, "../../providers/AuthProvider.tsx"), "utf8");
    const logout = source.slice(source.indexOf("const logout = useCallback"), source.indexOf("const completePasswordChange"));
    expect(logout).toContain("await authService.logout();");
    expect(logout).toContain("clearCachedUserData(queryClient);");
    expect(source).toMatch(/isUserChange\(previousUserId\.current, userId\)\) clearCachedUserData\(queryClient\)/);
  });
});
