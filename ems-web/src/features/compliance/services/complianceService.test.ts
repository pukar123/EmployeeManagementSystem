import type { AxiosAdapter, InternalAxiosRequestConfig } from "axios";
import { beforeEach, describe, expect, it, vi } from "vitest";

vi.mock("@/shared/auth/auth-storage", () => ({
  getAccessToken: vi.fn(() => "access-token"),
}));

import { emsHttpClient } from "@/shared/api/http-client";
import { complianceService } from "./complianceService";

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
    return { data: {}, status: 200, statusText: "OK", headers: {}, config };
  };
  emsHttpClient.defaults.adapter = adapter;
}

describe("complianceService (B20)", () => {
  const requests: Captured[] = [];

  beforeEach(() => {
    requests.length = 0;
    installCapture(requests);
  });

  it("uses the §4 and §6 paths with the right query strings", async () => {
    await complianceService.fetchComplianceChecks(1);
    await complianceService.fetchLeaveChanges({ organizationId: 1, from: "2026-12-16", to: "2026-12-23", kind: "manual", page: 2, pageSize: 25 });
    await complianceService.fetchLeaveChangeOptions(1, "2026-12-16", "2026-12-23");

    expect(requests.map((r) => ({ method: r.method, url: r.url }))).toEqual([
      { method: "GET", url: `${EMS_ORIGIN}/api/Compliance/checks` },
      { method: "GET", url: `${EMS_ORIGIN}/api/Compliance/leave-changes` },
      { method: "GET", url: `${EMS_ORIGIN}/api/Compliance/leave-changes/options` },
    ]);
    expect(requests[0]?.params).toEqual({ organizationId: 1 });
    expect(requests[1]?.params).toEqual({ organizationId: 1, from: "2026-12-16", to: "2026-12-23", kind: "manual", page: 2, pageSize: 25 });
    expect(requests[2]?.params).toEqual({ organizationId: 1, from: "2026-12-16", to: "2026-12-23" });
  });
});
