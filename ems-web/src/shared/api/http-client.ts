import axios, { type AxiosError, type AxiosInstance, type InternalAxiosRequestConfig } from "axios";
import type { AuthResponse } from "@/shared/auth/auth-types";
import { clearAuth, getAccessToken, getRefreshToken, saveAuthResponse } from "@/shared/auth/auth-storage";
import {
  type ApiAvailabilityKind,
  classifyApiError,
  getRetryAfterSeconds,
  messageForAvailabilityKind,
  messageForRateLimit,
  rateLimitActionForUrl,
} from "@/shared/api/api-errors";

/** Prefer IPv4 loopback so Windows does not resolve `localhost` to `::1` while Kestrel listens on IPv4 only. */
export function normalizeApiOrigin(raw: string): string {
  const t = raw.trim().replace(/\/$/, "");
  if (!t) return "";
  try {
    const u = new URL(t);
    if (u.hostname === "localhost") {
      u.hostname = "127.0.0.1";
    }
    return u.origin;
  } catch {
    return t;
  }
}

const defaultDevEmsApiBaseUrl = "http://127.0.0.1:5246";

function readPublicOrigin(keys: string[], developmentFallback = ""): string {
  for (const key of keys) {
    const value = process.env[key];
    if (value && value.trim()) return normalizeApiOrigin(value);
  }
  if (process.env.NODE_ENV === "development" && developmentFallback) {
    return normalizeApiOrigin(developmentFallback);
  }
  return "";
}

/** EMS.API origin (employees, org, attendance, menus, employee↔user orchestration). */
// Legacy alias can be removed after all environments migrate from NEXT_PUBLIC_API_BASE_URL.
export const emsApiBaseUrl = readPublicOrigin(
  [
    "NEXT_PUBLIC_EMS_API_BASE_URL",
    "NEXT_PUBLIC_API_BASE_URL",
  ],
  defaultDevEmsApiBaseUrl,
);

/**
 * Auth, users, roles, and invitation acceptance now live in the single EMS.API host.
 * This export is retained so existing imports keep working; it resolves to the EMS origin
 * unless a legacy NEXT_PUBLIC_USER_MANAGEMENT_API_BASE_URL is explicitly provided as a
 * temporary backward-compatible fallback.
 * @deprecated Point everything at NEXT_PUBLIC_EMS_API_BASE_URL; this alias will be removed.
 */
export const userManagementApiBaseUrl =
  readPublicOrigin([
    "NEXT_PUBLIC_USER_MANAGEMENT_API_BASE_URL",
    "NEXT_PUBLIC_UM_API_BASE_URL",
  ]) || emsApiBaseUrl;

export const emsHttpClient: AxiosInstance = axios.create({
  baseURL: emsApiBaseUrl,
  headers: { "Content-Type": "application/json" },
});

export const userManagementHttpClient: AxiosInstance = axios.create({
  baseURL: userManagementApiBaseUrl,
  headers: { "Content-Type": "application/json" },
});

type ConfigWithRetry = InternalAxiosRequestConfig & { _retry?: boolean };

/** Result of one refresh attempt. `rateLimitError` is set when the refresh itself got a 429. */
type RefreshOutcome = { accessToken: string | null; rateLimitError?: unknown };

let refreshInFlight: Promise<RefreshOutcome> | null = null;

function isAuthRequestUrl(url: string | undefined): boolean {
  if (!url) return false;
  const u = url.toLowerCase();
  return (
    u.includes("/api/auth/login") ||
    u.includes("/api/auth/register") ||
    u.includes("/api/auth/refresh") ||
    u.includes("/api/auth/revoke") ||
    u.includes("/api/auth/forgot-password") ||
    u.includes("/api/auth/reset-password") ||
    u.includes("/api/invitations/accept")
  );
}

function runRefresh(): Promise<RefreshOutcome> {
  if (refreshInFlight) return refreshInFlight;
  const rt = getRefreshToken();
  if (!rt) return Promise.resolve({ accessToken: null });
  // An empty base means the same origin (Docker: Next.js forwards /api/* to EMS.API), so the path stays relative.
  const base = emsApiBaseUrl.replace(/\/$/, "");

  refreshInFlight = (async (): Promise<RefreshOutcome> => {
    try {
      const { data } = await axios.post<AuthResponse>(
        `${base}/api/auth/refresh`,
        { refreshToken: rt },
        { headers: { "Content-Type": "application/json" } },
      );
      saveAuthResponse(data);
      return { accessToken: data.accessToken };
    } catch (error) {
      // Too many refreshes is temporary: keep the session so the next action can retry,
      // instead of signing the user out.
      if (axios.isAxiosError(error) && error.response?.status === 429) {
        return { accessToken: null, rateLimitError: error };
      }
      clearAuth();
      if (typeof window !== "undefined" && !window.location.pathname.startsWith("/login")) {
        window.location.assign("/login?reason=expired");
      }
      return { accessToken: null };
    } finally {
      refreshInFlight = null;
    }
  })();
  return refreshInFlight;
}

/**
 * Renews the access token against the single EMS.API host.
 * Uses bare axios so refresh is not intercepted by either client.
 * Returns null when the refresh fails. A rate-limited (429) refresh keeps the stored session;
 * any other failure clears it and sends the user to sign in again.
 */
export async function refreshAccessToken(): Promise<string | null> {
  return (await runRefresh()).accessToken;
}

/**
 * Attach Bearer tokens and 401→refresh→retry on the given client.
 * Refresh always hits User Management; the failed request is retried on `client`
 * (EMS or User Management), preserving the original API boundary.
 */
function attachAuthInterceptors(client: AxiosInstance) {
  client.interceptors.request.use((config) => {
    if (isAuthRequestUrl(config.url)) return config;
    const token = getAccessToken();
    if (token) {
      config.headers.Authorization = `Bearer ${token}`;
    }
    return config;
  });

  client.interceptors.response.use(
    (response) => response,
    async (error: unknown) => {
      if (!axios.isAxiosError(error) || !error.config) return Promise.reject(error);
      const status = error.response?.status;
      const config = error.config as ConfigWithRetry;
      if (status !== 401 || config._retry || isAuthRequestUrl(config.url)) {
        return Promise.reject(error);
      }
      config._retry = true;
      const outcome = await runRefresh();
      // A rate-limited refresh fails the request with the 429, so the page shows "Too many attempts".
      if (!outcome.accessToken) return Promise.reject(outcome.rateLimitError ?? error);
      config.headers.Authorization = `Bearer ${outcome.accessToken}`;
      return client(config);
    },
  );
}

attachAuthInterceptors(emsHttpClient);
attachAuthInterceptors(userManagementHttpClient);

export type ApiErrorBody = { message?: string; title?: string; code?: string };

/** Shown for a 413 without a message (for example cut off by Kestrel or a proxy before EMS could answer). */
export const FILE_TOO_LARGE_MESSAGE = "The file is too large to upload.";

/** POST multipart to EMS.API (e.g. file upload). Avoids axios default JSON Content-Type on FormData. */
export async function postFormData<T>(urlPath: string, formData: FormData): Promise<T> {
  const base = emsApiBaseUrl.replace(/\/$/, "");
  const path = urlPath.startsWith("/") ? urlPath : `/${urlPath}`;
  const headers: HeadersInit = {};
  const token = getAccessToken();
  if (token) {
    headers.Authorization = `Bearer ${token}`;
  }
  const res = await fetch(`${base}${path}`, { method: "POST", body: formData, headers });
  if (!res.ok) {
    const text = await res.text();
    let message = `Request failed (${res.status})`;
    let hasServerMessage = false;
    try {
      const body = JSON.parse(text) as unknown;
      if (body && typeof body === "object" && body !== null && "message" in body) {
        const m = (body as ApiErrorBody).message;
        if (typeof m === "string" && m.length > 0) {
          message = m;
          hasServerMessage = true;
        }
      }
    } catch {
      if (text.length > 0 && text.length < 500 && res.status !== 413) {
        message = text;
        hasServerMessage = true;
      }
    }
    if (res.status === 413 && !hasServerMessage) message = FILE_TOO_LARGE_MESSAGE;
    throw new Error(message);
  }
  return res.json() as Promise<T>;
}

export type ApiErrorSource = "ems" | "userManagement" | "unknown";

export function resolveErrorSource(error: unknown): ApiErrorSource {
  if (!axios.isAxiosError(error)) return "unknown";
  const base = error.config?.baseURL ?? "";
  if (base && emsApiBaseUrl && base.replace(/\/$/, "") === emsApiBaseUrl.replace(/\/$/, "")) {
    return "ems";
  }
  if (
    base &&
    userManagementApiBaseUrl &&
    base.replace(/\/$/, "") === userManagementApiBaseUrl.replace(/\/$/, "")
  ) {
    return "userManagement";
  }
  const url = `${base}${error.config?.url ?? ""}`;
  if (userManagementApiBaseUrl && url.startsWith(userManagementApiBaseUrl)) return "userManagement";
  if (emsApiBaseUrl && url.startsWith(emsApiBaseUrl)) return "ems";
  return "unknown";
}

export function getApiAvailabilityKind(error: unknown): ApiAvailabilityKind {
  return classifyApiError(error, resolveErrorSource(error));
}

export function getErrorMessage(error: unknown): string {
  const kind = getApiAvailabilityKind(error);
  if (kind === "rate_limited") {
    const url = axios.isAxiosError(error) ? error.config?.url : undefined;
    return messageForRateLimit(getRetryAfterSeconds(error), rateLimitActionForUrl(url));
  }
  if (kind !== "unknown") {
    return messageForAvailabilityKind(kind);
  }

  if (axios.isAxiosError(error)) {
    const ax = error as AxiosError<unknown>;
    const data = ax.response?.data;
    // A 413 without a JSON message (empty, or a plain text/HTML page from a proxy) gets the friendly text.
    if (ax.response?.status === 413 && typeof data === "string") return FILE_TOO_LARGE_MESSAGE;
    if (typeof data === "string" && data.length > 0) {
      const trimmed = data.trim().toLowerCase();
      if (trimmed.startsWith("<!doctype html") || trimmed.startsWith("<html")) {
        return "The API request returned an HTML page instead of JSON. Check that the frontend is pointing at EMS.API, not the Next.js web server.";
      }
      return data;
    }
    if (data && typeof data === "object" && data !== null && "message" in data) {
      const m = (data as ApiErrorBody).message;
      if (typeof m === "string" && (m.length > 0 || ax.response?.status !== 413)) return m;
    }
    if (ax.response?.status === 413) return FILE_TOO_LARGE_MESSAGE;
    return ax.message || "Request failed";
  }
  if (error instanceof Error) return error.message;
  return "Something went wrong";
}
