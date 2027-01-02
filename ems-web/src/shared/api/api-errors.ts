import axios, { type AxiosError } from "axios";

export type ApiAvailabilityKind =
  | "ems_unavailable"
  | "user_management_unavailable"
  | "authentication_expired"
  | "identity_operation_pending"
  | "rate_limited"
  | "unknown";

export type ApiErrorSource = "ems" | "userManagement" | "unknown";

type ErrorBody = { message?: string; code?: string; title?: string; retryAfterSeconds?: unknown };

/** Which page's wording to use for a rate-limit message. */
export type RateLimitAction = "sign-in" | "reset";

function readErrorCode(error: AxiosError<unknown>): string | undefined {
  const data = error.response?.data;
  if (data && typeof data === "object" && data !== null && "code" in data) {
    const code = (data as ErrorBody).code;
    if (typeof code === "string") return code;
  }
  return undefined;
}

function isNetworkFailure(error: AxiosError<unknown>): boolean {
  if (error.response !== undefined) return false;
  const msg = error.message || "";
  return (
    msg === "Network Error" ||
    (error.code !== undefined && ["ERR_NETWORK", "ECONNREFUSED", "ETIMEDOUT"].includes(error.code))
  );
}

/**
 * Maps transport/API failures to independent availability states for EMS vs User Management.
 */
export function classifyApiError(error: unknown, source: ApiErrorSource): ApiAvailabilityKind {
  if (!axios.isAxiosError(error)) return "unknown";

  const ax = error as AxiosError<unknown>;
  const status = ax.response?.status;
  const code = readErrorCode(ax);

  // Checked first: a 429 is never an availability problem, whatever else the body says.
  if (status === 429) {
    return "rate_limited";
  }

  if (code === "user_management_unavailable" || code === "identity_operation_pending") {
    return "identity_operation_pending";
  }

  if (status === 401) {
    return "authentication_expired";
  }

  if (status === 503 && source === "ems") {
    return "identity_operation_pending";
  }

  if (isNetworkFailure(ax) || status === 502 || status === 503 || status === 504) {
    if (source === "userManagement") return "user_management_unavailable";
    if (source === "ems") return "ems_unavailable";
  }

  return "unknown";
}

export function messageForAvailabilityKind(kind: ApiAvailabilityKind): string {
  switch (kind) {
    case "ems_unavailable":
      return "EMS is unavailable right now. Employee and organization data cannot be loaded. Try again shortly.";
    case "user_management_unavailable":
      return "User Management is unavailable right now. Sign-in, users, and roles cannot be reached. Try again shortly.";
    case "authentication_expired":
      return "Your session has expired. Sign in again to continue.";
    case "identity_operation_pending":
      return "This identity operation is pending because User Management is unavailable. EMS will retry when the service recovers.";
    case "rate_limited":
      return messageForRateLimit(null);
    default:
      return "Something went wrong";
  }
}

function readRetryAfterHeader(error: AxiosError<unknown>): string | undefined {
  const headers = error.response?.headers as unknown;
  if (!headers || typeof headers !== "object") return undefined;

  const withGet = headers as { get?: (name: string) => unknown };
  if (typeof withGet.get === "function") {
    const value = withGet.get("retry-after");
    if (typeof value === "string") return value;
    if (typeof value === "number") return String(value);
  }

  for (const [name, value] of Object.entries(headers as Record<string, unknown>)) {
    if (name.toLowerCase() !== "retry-after") continue;
    if (typeof value === "string") return value;
    if (typeof value === "number") return String(value);
  }
  return undefined;
}

/**
 * How many seconds a rate-limited caller should wait, or null when the response does not say.
 * The body's `retryAfterSeconds` wins (a proxy may drop the header); then the `Retry-After` header,
 * as whole seconds or as an HTTP date.
 */
export function getRetryAfterSeconds(error: unknown, now: number = Date.now()): number | null {
  if (!axios.isAxiosError(error)) return null;
  const ax = error as AxiosError<unknown>;

  const data = ax.response?.data;
  if (data && typeof data === "object" && "retryAfterSeconds" in data) {
    const fromBody = (data as ErrorBody).retryAfterSeconds;
    if (typeof fromBody === "number" && Number.isFinite(fromBody) && fromBody > 0) {
      return Math.ceil(fromBody);
    }
  }

  const header = readRetryAfterHeader(ax)?.trim();
  if (!header) return null;

  if (/^\d+$/.test(header)) {
    const seconds = Number.parseInt(header, 10);
    return seconds > 0 ? seconds : null;
  }

  const date = Date.parse(header);
  if (Number.isNaN(date)) return null;
  const seconds = Math.ceil((date - now) / 1000);
  return seconds > 0 ? seconds : null;
}

/**
 * Friendly text for a 429. Under 90 seconds is shown in seconds, otherwise rounded up to minutes.
 * Never shows the raw status text.
 */
export function messageForRateLimit(seconds: number | null, action?: RateLimitAction): string {
  const lead =
    action === "sign-in"
      ? "Too many sign-in attempts."
      : action === "reset"
        ? "Too many password reset attempts."
        : "Too many attempts.";

  if (seconds === null || !Number.isFinite(seconds) || seconds <= 0) {
    return `${lead} Please wait a moment and try again.`;
  }

  const whole = Math.ceil(seconds);
  if (whole < 90) {
    return `${lead} Please wait about ${whole} ${whole === 1 ? "second" : "seconds"} and try again.`;
  }

  const minutes = Math.ceil(whole / 60);
  return `${lead} Please wait about ${minutes} minutes and try again.`;
}

/** The wording to use for a rate-limited request, from its URL. */
export function rateLimitActionForUrl(url: string | undefined): RateLimitAction | undefined {
  if (!url) return undefined;
  const u = url.toLowerCase();
  if (u.includes("/api/auth/login")) return "sign-in";
  if (u.includes("/api/auth/forgot-password") || u.includes("/api/auth/reset-password")) return "reset";
  return undefined;
}

/** Shown for a 403 that carries no user-facing `{ message }` (B31). */
export const FORBIDDEN_MESSAGE = "You don't have permission to do this. Ask an administrator.";

/** Shown for a 400 with no server message (for example a `ValidationProblem`). */
export const BAD_REQUEST_MESSAGE = "Some details aren't right. Check them and try again.";

/** Shown for a 404 with no server message. */
export const NOT_FOUND_MESSAGE = "We couldn't find that. It may have been moved or deleted.";

/** Shown for a 409 with no server message or text body. */
export const CONFLICT_MESSAGE = "This was changed by someone else. Refresh the page and try again.";

/** Shown for a 413 without a message (for example cut off by Kestrel or a proxy before EMS could answer). */
export const FILE_TOO_LARGE_MESSAGE = "The file is too large to upload.";

/** Shown for a 500 (or another 5xx) with no JSON message. A plain-text or HTML 5xx body is never shown. */
export const SERVER_ERROR_MESSAGE = "Something went wrong on our side. Try again in a moment.";

/** Shown for any other failure with no usable message (another 4xx, a timeout, a cancelled request). */
export const GENERIC_ERROR_MESSAGE = "Something went wrong. Try again.";

/** Developer hint for an HTML page where the API should have answered JSON. */
export const HTML_INSTEAD_OF_JSON_MESSAGE =
  "The API request returned an HTML page instead of JSON. Check that the frontend is pointing at EMS.API, not the Next.js web server.";

function isHtml(text: string): boolean {
  const t = text.trim().toLowerCase();
  return t.startsWith("<!doctype html") || t.startsWith("<html");
}

/**
 * The user-facing text in an error body, or null when there is none to show.
 * - A JSON object with a non-blank string `message` gives that message, for any status.
 * - A text body is shown only for statuses that send plain text on purpose (400, 409 and other 4xx):
 *   never for a 403, a 413 or a 5xx (a 5xx text body can be a stack trace). An HTML page gives the developer hint.
 * ProblemDetails `title` and `detail` are never shown.
 */
export function serverMessageFromBody(status: number, body: unknown): string | null {
  if (body && typeof body === "object" && "message" in body) {
    const m = (body as ErrorBody).message;
    return typeof m === "string" && m.trim().length > 0 ? m : null;
  }
  if (typeof body === "string" && body.trim().length > 0) {
    if (status === 403 || status === 413 || status >= 500) return null;
    return isHtml(body) ? HTML_INSTEAD_OF_JSON_MESSAGE : body;
  }
  return null;
}

/**
 * One place for the text shown for a failed HTTP status (B31). `serverMessage` is the user-facing text from
 * the body (see `serverMessageFromBody`), or null. Used by `getErrorMessage`, `postFormData` and `downloadApiFile`.
 * Never returns raw transport text such as "Request failed with status code 403".
 */
export function messageForHttpStatus(status: number, serverMessage: string | null): string {
  if (status === 401) return messageForAvailabilityKind("authentication_expired");
  if (status === 429) return messageForRateLimit(null);

  const message = serverMessage && serverMessage.trim().length > 0 ? serverMessage : null;
  if (message) return message;

  if (status === 400) return BAD_REQUEST_MESSAGE;
  if (status === 403) return FORBIDDEN_MESSAGE;
  if (status === 404) return NOT_FOUND_MESSAGE;
  if (status === 409) return CONFLICT_MESSAGE;
  if (status === 413) return FILE_TOO_LARGE_MESSAGE;
  // Every request goes to the single EMS.API host, so a gateway failure is "EMS unavailable" as in classifyApiError.
  if (status === 502 || status === 504) return messageForAvailabilityKind("ems_unavailable");
  if (status === 503) return messageForAvailabilityKind("identity_operation_pending");
  if (status >= 500) return SERVER_ERROR_MESSAGE;
  return GENERIC_ERROR_MESSAGE;
}

/** The self-service hint shown under a refused sign-in (B13). The same for every email: it never says "locked". */
export const passwordResetHint = {
  lead: "Forgotten your password?",
  linkText: "Reset it",
  trail: "to sign in straight away.",
  href: "/forgot-password",
} as const;

/**
 * True when a failed sign-in should offer the password reset hint: a 429 from `/api/auth/login` (too many failed
 * sign-ins from this address, or the account is briefly locked). A password reset clears both straight away (B13).
 */
export function shouldOfferPasswordReset(error: unknown): boolean {
  if (!axios.isAxiosError(error)) return false;
  if (error.response?.status !== 429) return false;
  return rateLimitActionForUrl(error.config?.url) === "sign-in";
}
