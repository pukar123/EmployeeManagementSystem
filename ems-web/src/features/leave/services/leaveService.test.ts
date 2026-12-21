import type { AxiosAdapter, InternalAxiosRequestConfig } from "axios";
import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("@/shared/auth/auth-storage", () => ({
  getAccessToken: vi.fn(() => "access-token"),
}));

import { emsHttpClient } from "@/shared/api/http-client";
import { leaveService } from "./leaveService";

const EMS_ORIGIN = "http://ems.test";

type Captured = { method: string; url: string; params?: unknown };

function installCapture(bucket: Captured[]): void {
  const adapter: AxiosAdapter = async (config: InternalAxiosRequestConfig) => {
    const baseURL = config.baseURL ?? "";
    const path = config.url ?? "";
    bucket.push({
      method: (config.method ?? "get").toUpperCase(),
      url: `${baseURL.replace(/\/$/, "")}${path.startsWith("/") ? path : `/${path}`}`,
      params: config.params,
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
