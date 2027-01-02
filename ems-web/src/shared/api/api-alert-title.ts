import axios from "axios";
import type { ApiAvailabilityKind } from "@/shared/api/api-errors";
import { getApiAvailabilityKind } from "@/shared/api/http-client";

const TITLES: Record<Exclude<ApiAvailabilityKind, "unknown">, string> = {
  ems_unavailable: "EMS unavailable",
  user_management_unavailable: "User Management unavailable",
  authentication_expired: "Authentication expired",
  identity_operation_pending: "Identity operation pending",
  rate_limited: "Too many attempts",
};

/** The error banner title: a known availability kind, "Not allowed" for a 403 (B31), otherwise "Request failed". */
export function apiAlertTitle(error: unknown): string {
  const kind = getApiAvailabilityKind(error);
  if (kind !== "unknown") return TITLES[kind];
  if (axios.isAxiosError(error) && error.response?.status === 403) return "Not allowed";
  return "Request failed";
}
