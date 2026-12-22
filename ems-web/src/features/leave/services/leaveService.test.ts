import type { AxiosAdapter, InternalAxiosRequestConfig } from "axios";
import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("@/shared/auth/auth-storage", () => ({
  getAccessToken: vi.fn(() => "access-token"),
}));

import { emsHttpClient } from "@/shared/api/http-client";
import { leaveService } from "./leaveService";

const EMS_ORIGIN = "http://ems.test";

type Captured = { method: string; url: string; params?: unknown; data?: unknown };

function installCapture(bucket: Captured[]): void {
  const adapter: AxiosAdapter = async (config: InternalAxiosRequestConfig) => {
    const baseURL = config.baseURL ?? "";
    const path = config.url ?? "";
    bucket.push({
      method: (config.method ?? "get").toUpperCase(),
      url: `${baseURL.replace(/\/$/, "")}${path.startsWith("/") ? path : `/${path}`}`,
      params: config.params,
      data: typeof config.data === "string" ? JSON.parse(config.data) : config.data,
    });
    return { data: { lines: [] }, status: 200, statusText: "OK", headers: {}, config };
  };
  emsHttpClient.defaults.adapter = adapter;
}

describe("leaveService.getBalanceExplanation (B18 F1)", () => {
  const requests: Captured[] = [];

  beforeEach(() => {
    requests.length = 0;
    installCapture(requests);
  });

  it("uses the me endpoint for the signed-in user and the employee endpoint for others", async () => {
    await leaveService.getBalanceExplanation({ employeeId: null, leaveTypeId: 3 });
    await leaveService.getBalanceExplanation({ employeeId: 102, leaveTypeId: 3 });

    expect(requests.map((r) => ({ method: r.method, url: r.url }))).toEqual([
      { method: "GET", url: `${EMS_ORIGIN}/api/LeaveBalances/me/type/3/explanation` },
      { method: "GET", url: `${EMS_ORIGIN}/api/LeaveBalances/employee/102/type/3/explanation` },
    ]);
  });

  it("sends leaveYear only when it is set", async () => {
    await leaveService.getBalanceExplanation({ employeeId: null, leaveTypeId: 3 });
    await leaveService.getBalanceExplanation({ employeeId: null, leaveTypeId: 3 }, null);
    await leaveService.getBalanceExplanation({ employeeId: 102, leaveTypeId: 3 }, "2025-01-01");
    await leaveService.getBalanceExplanation({ employeeId: 102, leaveTypeId: 3 }, "all");

    expect(requests.map((r) => r.params)).toEqual([
      undefined,
      undefined,
      { leaveYear: "2025-01-01" },
      { leaveYear: "all" },
    ]);
  });
});

describe("leaveService B19 calls", () => {
  const requests: Captured[] = [];
  const body = { amount: -4, effectiveDate: "2026-12-03", reason: "Time in lieu for the stocktake.", allowNegativeBalance: false };

  beforeEach(() => {
    requests.length = 0;
    installCapture(requests);
  });

  it("uses the §9 paths with the right bodies", async () => {
    await leaveService.getBalanceAdjustments(102, 3);
    await leaveService.addOpeningBalance(102, 3, body);
    await leaveService.addBalanceAdjustment(102, 3, body);
    await leaveService.reverseLedgerEntry(9012, { reason: "Typed the wrong amount.", allowNegativeBalance: true });
    await leaveService.getLeaveRuns(1);
    await leaveService.getRunVoidPreview(7);
    await leaveService.voidRun(7, { reason: "Wrong rate in October.", allowNegativeBalance: false });

    expect(requests.map((r) => ({ method: r.method, url: r.url }))).toEqual([
      { method: "GET", url: `${EMS_ORIGIN}/api/LeaveAdjustments/employee/102/type/3` },
      { method: "POST", url: `${EMS_ORIGIN}/api/LeaveAdjustments/employee/102/type/3/opening` },
      { method: "POST", url: `${EMS_ORIGIN}/api/LeaveAdjustments/employee/102/type/3/adjustment` },
      { method: "POST", url: `${EMS_ORIGIN}/api/LeaveAdjustments/entries/9012/reverse` },
      { method: "GET", url: `${EMS_ORIGIN}/api/LeaveOperations/runs` },
      { method: "GET", url: `${EMS_ORIGIN}/api/LeaveOperations/runs/7/void-preview` },
      { method: "POST", url: `${EMS_ORIGIN}/api/LeaveOperations/runs/7/void` },
    ]);
    expect(requests[1]?.data).toEqual(body);
    expect(requests[2]?.data).toEqual(body);
    expect(requests[3]?.data).toEqual({ reason: "Typed the wrong amount.", allowNegativeBalance: true });
    expect(requests[4]?.params).toEqual({ organizationId: 1, includeVoided: true });
    expect(requests[6]?.data).toEqual({ reason: "Wrong rate in October.", allowNegativeBalance: false });
  });
});
