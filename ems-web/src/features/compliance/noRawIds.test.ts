import { readdirSync, readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";

/** B20 §13.4: the compliance components never render a database id (the ems-ui-no-id-display rule). */
describe("compliance components render no raw ids", () => {
  const folder = path.resolve(__dirname, "components");
  const files = readdirSync(folder).filter((name) => name.endsWith(".tsx"));

  it("finds the components", () => {
    expect(files).toEqual(expect.arrayContaining(["ComplianceHealthSection.tsx", "LeaveChangesAuditSection.tsx"]));
  });

  it.each(files)("%s shows no id, userId or employeeId as text", (file) => {
    const source = readFileSync(path.join(folder, file), "utf8");
    // An id may be wired into values and keys, but never rendered between JSX tags.
    expect(source).not.toMatch(/>[^<>{}]*\{\s*[a-zA-Z.?]*(\.id|userId|employeeId|UserId|EmployeeId|\.value)\s*\}/);
    expect(source).not.toMatch(/\bId \{/);
    expect(source).not.toMatch(/#\{/);
    expect(source).not.toMatch(/User #/);
  });

  it("the types of the audit rows carry no id fields", () => {
    const types = readFileSync(path.resolve(__dirname, "types/compliance.types.ts"), "utf8");
    const item = types.slice(types.indexOf("export type LeaveChangeAuditItem"), types.indexOf("export type LeaveChangeAuditPage"));
    expect(item).not.toMatch(/\b\w*[iI]d\??:/);
  });
});
