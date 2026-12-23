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

describe("accessibility (round 2, review C5)", () => {
  it("every audit filter has a label tied to its control, and the table a caption", () => {
    const source = readFileSync(path.resolve(__dirname, "components/LeaveChangesAuditSection.tsx"), "utf8");
    const fields = [...source.matchAll(/<Field label="([^"]+)" htmlFor=\{fieldId\("([^"]+)"\)\}/g)];
    expect(fields.map((m) => m[1])).toEqual(["From", "To", "Type", "Leave type", "Recorded by", "Employee"]);
    for (const [, , name] of fields) expect(source).toContain(`id={fieldId("${name}")}`);
    expect(source).toContain("<label htmlFor={htmlFor}");
    expect(source).toContain("<caption");
  });

  it("each Fix link has its own accessible name and points at its card title", () => {
    const source = readFileSync(path.resolve(__dirname, "components/ComplianceHealthSection.tsx"), "utf8");
    expect(source).toContain("aria-label={fixLinkAccessibleName(check.fixLabel, check.title)}");
    expect(source).toContain("aria-describedby={titleId}");
  });
});
