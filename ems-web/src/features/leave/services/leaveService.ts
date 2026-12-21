import { postFormData, emsHttpClient } from "@/shared/api/http-client";
import type {
  LeaveAdminSummary,
  BulkLeaveImportPayload,
  BulkLeaveImportResult,
  CreateLeaveRequestPayload,
  LeaveBalance,
  LeavePolicyRule,
  LeaveRequest,
  LeaveType,
  UpdateLeaveRequestPayload,
  ApproveLeaveRequestPayload,
  RejectLeaveRequestPayload,
  CreateLeaveTypePayload,
  UpdateLeaveTypePayload,
  LeaveAttachment,
  LeaveBalanceExplanation,
  LeaveBalanceExplanationTarget,
} from "../types/leave.types";

export const leaveService = {
  getLeaveTypes: async (organizationId: number): Promise<LeaveType[]> => {
    const { data } = await emsHttpClient.get<LeaveType[]>("/api/LeaveTypes", { params: { organizationId } });
    return data;
  },


  createLeaveType: async (payload: CreateLeaveTypePayload): Promise<LeaveType> => {
    const { data } = await emsHttpClient.post<LeaveType>("/api/LeaveTypes", payload);
    return data;
  },

  updateLeaveType: async (id: number, payload: UpdateLeaveTypePayload): Promise<LeaveType> => {
    const { data } = await emsHttpClient.put<LeaveType>(`/api/LeaveTypes/${id}`, payload);
    return data;
  },

  deleteLeaveType: async (id: number): Promise<void> => {
    await emsHttpClient.delete(`/api/LeaveTypes/${id}`);
  },

  getLeaveBalances: async (employeeId: number): Promise<LeaveBalance[]> => {
    const { data } = await emsHttpClient.get<LeaveBalance[]>(`/api/LeaveBalances/employee/${employeeId}`);
    return data;
  },

  /**
   * B18: "Why is my balance this number?". With no employee it uses the signed-in user's own endpoint (portal);
   * otherwise the employee endpoint (the server checks self, direct manager or leave admin).
   */
  getBalanceExplanation: async (
    target: LeaveBalanceExplanationTarget,
    leaveYear?: string | null,
  ): Promise<LeaveBalanceExplanation> => {
    const url =
      target.employeeId == null
        ? `/api/LeaveBalances/me/type/${target.leaveTypeId}/explanation`
        : `/api/LeaveBalances/employee/${target.employeeId}/type/${target.leaveTypeId}/explanation`;
    const { data } = await emsHttpClient.get<LeaveBalanceExplanation>(url, {
      params: leaveYear ? { leaveYear } : undefined,
    });
    return data;
  },

  getLeaveRequests: async (employeeId: number): Promise<LeaveRequest[]> => {
    const { data } = await emsHttpClient.get<LeaveRequest[]>(`/api/LeaveRequests/employee/${employeeId}`);
    return data;
  },

  getAdminSummary: async (organizationId: number, asOfDateUtc?: string): Promise<LeaveAdminSummary> => {
    const { data } = await emsHttpClient.get<LeaveAdminSummary>("/api/LeaveRequests/admin/summary", {
      params: { organizationId, asOfDateUtc },
    });
    return data;
  },

  createLeaveRequest: async (payload: CreateLeaveRequestPayload): Promise<LeaveRequest> => {
    const { data } = await emsHttpClient.post<LeaveRequest>("/api/LeaveRequests", payload);
    return data;
  },

  updateLeaveRequest: async (id: number, payload: UpdateLeaveRequestPayload): Promise<LeaveRequest> => {
    const { data } = await emsHttpClient.put<LeaveRequest>(`/api/LeaveRequests/${id}`, payload);
    return data;
  },

  cancelLeaveRequest: async (id: number): Promise<LeaveRequest> => {
    const { data } = await emsHttpClient.post<LeaveRequest>(`/api/LeaveRequests/${id}/cancel`);
    return data;
  },

  approveLeaveRequest: async (id: number, payload: ApproveLeaveRequestPayload): Promise<LeaveRequest> => {
    const { data } = await emsHttpClient.post<LeaveRequest>(`/api/LeaveRequests/${id}/approve`, payload);
    return data;
  },

  rejectLeaveRequest: async (id: number, payload: RejectLeaveRequestPayload): Promise<LeaveRequest> => {
    const { data } = await emsHttpClient.post<LeaveRequest>(`/api/LeaveRequests/${id}/reject`, payload);
    return data;
  },

  getPolicyRules: async (leaveTypeId: number): Promise<LeavePolicyRule[]> => {
    const { data } = await emsHttpClient.get<LeavePolicyRule[]>(`/api/LeavePolicyRules/leave-type/${leaveTypeId}`);
    return data;
  },

  bulkImport: async (payload: BulkLeaveImportPayload): Promise<BulkLeaveImportResult> => {
    const { data } = await emsHttpClient.post<BulkLeaveImportResult>("/api/LeaveImports/bulk", payload);
    return data;
  },

  uploadAttachment: async (leaveRequestId: number, file: File): Promise<LeaveAttachment> => {
    const formData = new FormData();
    formData.append("leaveRequestId", String(leaveRequestId));
    formData.append("file", file);
    return postFormData<LeaveAttachment>(
      "/api/LeaveAttachments",
      formData,
    );
  },
};
