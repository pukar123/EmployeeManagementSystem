import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import type { Department } from "@/features/departments/types/department.types";
import type { JobPosition } from "@/features/job-positions/types/job-position.types";
import {
  describeCurrentDepartment,
  describeCurrentPosition,
  formatDepartmentLabel,
  formatPositionLabel,
} from "./transferLabels";

function department(id: number, name: string, code: string | null, organizationId = 1): Department {
  return { id, organizationId, name, code, parentDepartmentId: null, isActive: true };
}

function position(id: number, title: string, code: string | null, organizationId = 1): JobPosition {
  return { id, organizationId, title, code, description: null, isActive: true };
}

const departments = [department(10, "Finance", "FIN"), department(11, "Finance", null), department(12, "Sales", "SAL", 2)];
const positions = [position(20, "Accountant", "ACC"), position(21, "Accountant", null), position(22, "Driver", "DRV", 2)];

describe("describeCurrentDepartment", () => {
  it("says Not assigned when the employee has no department", () => {
    expect(describeCurrentDepartment(null, departments, false)).toBe("Not assigned");
    expect(describeCurrentDepartment(undefined, departments, true)).toBe("Not assigned");
  });

  it("shows the name with the code, or the name alone", () => {
    expect(describeCurrentDepartment(10, departments, false)).toBe("Finance (FIN)");
    expect(describeCurrentDepartment(11, departments, false)).toBe("Finance");
  });

  it("says Loading… while the list loads", () => {
    expect(describeCurrentDepartment(10, [], true)).toBe("Loading…");
  });

  it("says Unknown department when the ID is not in the list", () => {
    expect(describeCurrentDepartment(99, departments, false)).toBe("Unknown department");
  });

  it("finds a department of another organisation (the lookup is not filtered)", () => {
    expect(describeCurrentDepartment(12, departments, false)).toBe("Sales (SAL)");
  });

  it("never returns the numeric ID", () => {
    expect(describeCurrentDepartment(987654, departments, false)).not.toContain("987654");
    expect(describeCurrentDepartment(987654, [], true)).not.toContain("987654");
  });
});

describe("describeCurrentPosition", () => {
  it("says Not assigned when the employee has no position", () => {
    expect(describeCurrentPosition(null, positions, false)).toBe("Not assigned");
  });

  it("shows the title with the code, or the title alone", () => {
    expect(describeCurrentPosition(20, positions, false)).toBe("Accountant (ACC)");
    expect(describeCurrentPosition(21, positions, false)).toBe("Accountant");
  });

  it("says Loading… while the list loads", () => {
    expect(describeCurrentPosition(20, [], true)).toBe("Loading…");
  });

  it("says Unknown position when the ID is not in the list", () => {
    expect(describeCurrentPosition(99, positions, false)).toBe("Unknown position");
  });

  it("finds a position of another organisation (the lookup is not filtered)", () => {
    expect(describeCurrentPosition(22, positions, false)).toBe("Driver (DRV)");
  });

  it("never returns the numeric ID", () => {
    expect(describeCurrentPosition(987654, positions, false)).not.toContain("987654");
  });
});

describe("option labels", () => {
  it("match the current-value labels", () => {
    expect(formatDepartmentLabel({ name: "Finance", code: "FIN" })).toBe("Finance (FIN)");
    expect(formatPositionLabel({ title: "Accountant", code: null })).toBe("Accountant");
  });
});

describe("transfer form source", () => {
  const forms = [
    { file: "DepartmentTransferForm.tsx", field: "departmentId", allowed: ["newDepartmentId: employee.departmentId ??", "describeCurrentDepartment(employee.departmentId,"] },
    { file: "PositionTransferForm.tsx", field: "jobPositionId", allowed: ["newJobPositionId: employee.jobPositionId ??", "describeCurrentPosition(employee.jobPositionId,"] },
  ];

  it.each(forms)("$file shows no department or position ID label", ({ file }) => {
    const source = readFileSync(path.resolve(__dirname, "../components", file), "utf8");
    expect(source).not.toMatch(/department ID/i);
    expect(source).not.toMatch(/position ID/i);
  });

  it.each(forms)("$file uses the raw ID only as the form default and in the label helper", ({ file, field, allowed }) => {
    let source = readFileSync(path.resolve(__dirname, "../components", file), "utf8");
    for (const use of allowed) {
      expect(source).toContain(use);
      source = source.split(use).join("");
    }
    // Any other use (for example `{employee.departmentId}` rendered under another label) fails here.
    expect(source).not.toMatch(new RegExp(`\\.${field}\\b`));
  });
});
