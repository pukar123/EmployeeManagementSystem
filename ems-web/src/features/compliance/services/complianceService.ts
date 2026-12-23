import { emsHttpClient } from "@/shared/api/http-client";
import type {
  ComplianceHealth,
  LeaveChangeAuditOptions,
  LeaveChangeAuditPage,
  LeaveChangesQuery,
} from "../types/compliance.types";

const PATH = "/api/Compliance";

/** B20: the compliance health check and the "Manual leave changes" view (full admins only; anyone else gets 403). */
export const complianceService = {
  fetchComplianceChecks: async (organizationId: number): Promise<ComplianceHealth> => {
    const { data } = await emsHttpClient.get<ComplianceHealth>(`${PATH}/checks`, { params: { organizationId } });
    return data;
  },

  fetchLeaveChanges: async (query: LeaveChangesQuery): Promise<LeaveChangeAuditPage> => {
    const { data } = await emsHttpClient.get<LeaveChangeAuditPage>(`${PATH}/leave-changes`, { params: query });
    return data;
  },

  fetchLeaveChangeOptions: async (organizationId: number, from: string, to: string): Promise<LeaveChangeAuditOptions> => {
    const { data } = await emsHttpClient.get<LeaveChangeAuditOptions>(`${PATH}/leave-changes/options`, {
      params: { organizationId, from, to },
    });
    return data;
  },
};
