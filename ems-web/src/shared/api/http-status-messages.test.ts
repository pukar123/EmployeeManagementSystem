import axios from "axios";
import { afterEach, describe, expect, it, vi } from "vitest";

vi.mock("@/shared/auth/auth-storage", () => ({
  saveAuthResponse: vi.fn(),
  clearAuth: vi.fn(),
  getAccessToken: vi.fn(() => "access-token"),
  getRefreshToken: vi.fn(() => null),
  setAuthChangeHandler: vi.fn(),
}));

import { apiAlertTitle } from "@/shared/api/api-alert-title";
import {
  BAD_REQUEST_MESSAGE,
  CONFLICT_MESSAGE,
  FILE_TOO_LARGE_MESSAGE,
  FORBIDDEN_MESSAGE,
  GENERIC_ERROR_MESSAGE,
  messageForAvailabilityKind,
  messageForHttpStatus,
  NOT_FOUND_MESSAGE,
  SERVER_ERROR_MESSAGE,
} from "@/shared/api/api-errors";
import { getErrorMessage, postFormData } from "@/shared/api/http-client";

const EMS = "http://ems.test";
const SESSION_EXPIRED = "Your session has expired. Sign in again to continue.";
const STACK_TRACE =
  "System.InvalidOperationException: Sequence contains no elements\n   at EMS.Application.Services.EmployeeService.GetAsync() in /src/EMS.Application/Services/EmployeeService.cs:line 42";
const HTML_PAGE = "<!DOCTYPE html><html><body><h1>Forbidden</h1></body></html>";
const RAW_PREFIX = /^(Request failed with status code|Request failed \(|Download failed \()/;

/** An axios error for an EMS.API request answered with `status` and `data`, as the existing tests build them. */
function httpError(status: number, data: unknown, baseURL = EMS) {
  const config = { baseURL, url: "/api/Employees" };
  return new axios.AxiosError(`Request failed with status code ${status}`, "ERR_BAD_REQUEST", config as never, null, {
    status,
    data,
    headers: {},
    statusText: "Error",
    config: config as never,
  });
}

describe("getErrorMessage for a 403 (B31)", () => {
  it("T-1: a 403 with an empty body shows the general sentence", () => {
    expect(getErrorMessage(httpError(403, ""))).toBe(FORBIDDEN_MESSAGE);
    expect(getErrorMessage(httpError(403, undefined))).toBe(FORBIDDEN_MESSAGE);
    expect(FORBIDDEN_MESSAGE).toBe("You don't have permission to do this. Ask an administrator.");
  });

  it("T-2: a 403 with a user-facing message shows that message (B28 and leave approval)", () => {
    const b28 = "Only an administrator can give or remove an admin-level role.";
    expect(getErrorMessage(httpError(403, { message: b28 }))).toBe(b28);
    const ownLeave = "You cannot approve or reject your own leave request.";
    expect(getErrorMessage(httpError(403, { message: ownLeave }))).toBe(ownLeave);
  });

  it("T-3: a 403 ProblemDetails never shows its title", () => {
    expect(getErrorMessage(httpError(403, { title: "Forbidden", status: 403 }))).toBe(FORBIDDEN_MESSAGE);
    expect(getErrorMessage(httpError(403, { title: "Forbidden", detail: "Policy failed", status: 403 }))).toBe(
      FORBIDDEN_MESSAGE,
    );
  });

  it("T-4: a 403 with a text or HTML body shows the general sentence", () => {
    expect(getErrorMessage(httpError(403, "Forbidden"))).toBe(FORBIDDEN_MESSAGE);
    expect(getErrorMessage(httpError(403, HTML_PAGE))).toBe(FORBIDDEN_MESSAGE);
  });

  it("T-5: a 403 with a blank message shows the general sentence", () => {
    expect(getErrorMessage(httpError(403, { message: "   " }))).toBe(FORBIDDEN_MESSAGE);
    expect(getErrorMessage(httpError(403, { message: "" }))).toBe(FORBIDDEN_MESSAGE);
  });

  it("AC-5: the banner title for a 403 is Not allowed, and other titles are unchanged", () => {
    expect(apiAlertTitle(httpError(403, ""))).toBe("Not allowed");
    expect(apiAlertTitle(httpError(403, { message: "You cannot approve or reject your own leave request." }))).toBe(
      "Not allowed",
    );
    expect(apiAlertTitle(httpError(404, ""))).toBe("Request failed");
    expect(apiAlertTitle(httpError(401, ""))).toBe("Authentication expired");
    expect(apiAlertTitle(httpError(502, ""))).toBe("EMS unavailable");
    expect(apiAlertTitle(httpError(429, ""))).toBe("Too many attempts");
    expect(apiAlertTitle(new Error("x"))).toBe("Request failed");
  });
});

describe("getErrorMessage for other statuses (B31)", () => {
  it("T-6: a 401 shows the session expired text, whatever the body", () => {
    expect(getErrorMessage(httpError(401, ""))).toBe(SESSION_EXPIRED);
    expect(getErrorMessage(httpError(401, { message: "Unauthorized" }))).toBe(SESSION_EXPIRED);
  });

  it("T-7: a 404 shows the server message, else the not found text", () => {
    expect(getErrorMessage(httpError(404, { title: "Not Found", status: 404 }))).toBe(NOT_FOUND_MESSAGE);
    expect(getErrorMessage(httpError(404, ""))).toBe(NOT_FOUND_MESSAGE);
    expect(getErrorMessage(httpError(404, { message: "Employee not found." }))).toBe("Employee not found.");
    expect(NOT_FOUND_MESSAGE).toBe("We couldn't find that. It may have been moved or deleted.");
  });

  it("T-8: a 409 shows the server message or text body, else the conflict text", () => {
    expect(getErrorMessage(httpError(409, ""))).toBe(CONFLICT_MESSAGE);
    expect(getErrorMessage(httpError(409, "Only one organization is allowed per instance."))).toBe(
      "Only one organization is allowed per instance.",
    );
    expect(getErrorMessage(httpError(409, { message: "This leave balance was changed by someone else." }))).toBe(
      "This leave balance was changed by someone else.",
    );
    expect(CONFLICT_MESSAGE).toBe("This was changed by someone else. Refresh the page and try again.");
  });

  it("T-9: a 400 shows the server message or text body, else the check your details text", () => {
    const validation = { title: "One or more validation errors occurred.", status: 400, errors: { Name: ["Required"] } };
    expect(getErrorMessage(httpError(400, validation))).toBe(BAD_REQUEST_MESSAGE);
    expect(getErrorMessage(httpError(400, { message: "Invalid email or password." }))).toBe("Invalid email or password.");
    expect(getErrorMessage(httpError(400, "Name is required."))).toBe("Name is required.");
    expect(BAD_REQUEST_MESSAGE).toBe("Some details aren't right. Check them and try again.");
  });

  it("T-9: the HTML-instead-of-JSON hint stays for a 4xx that is not a 403", () => {
    expect(getErrorMessage(httpError(404, HTML_PAGE))).toMatch(/returned an HTML page instead of JSON/);
  });

  it("T-10: a 500 never shows a text or HTML body, but shows a JSON message", () => {
    expect(getErrorMessage(httpError(500, STACK_TRACE))).toBe(SERVER_ERROR_MESSAGE);
    expect(getErrorMessage(httpError(500, HTML_PAGE))).toBe(SERVER_ERROR_MESSAGE);
    expect(getErrorMessage(httpError(500, ""))).toBe(SERVER_ERROR_MESSAGE);
    expect(getErrorMessage(httpError(500, { message: "x" }))).toBe("x");
    expect(getErrorMessage(httpError(500, STACK_TRACE))).not.toContain("Exception");
    expect(SERVER_ERROR_MESSAGE).toBe("Something went wrong on our side. Try again in a moment.");
  });

  it("T-11: 502, 503, 504 and network failures keep the existing unavailable and pending texts", () => {
    expect(getErrorMessage(httpError(502, ""))).toBe(messageForAvailabilityKind("ems_unavailable"));
    expect(getErrorMessage(httpError(504, STACK_TRACE))).toBe(messageForAvailabilityKind("ems_unavailable"));
    expect(getErrorMessage(httpError(503, ""))).toBe(messageForAvailabilityKind("identity_operation_pending"));
    const config = { baseURL: EMS, url: "/api/Employees" };
    const network = new axios.AxiosError("Network Error", "ERR_NETWORK", config as never);
    expect(getErrorMessage(network)).toBe(messageForAvailabilityKind("ems_unavailable"));
  });

  it("T-12: a 413 and a 429 are unchanged", () => {
    expect(getErrorMessage(httpError(413, ""))).toBe(FILE_TOO_LARGE_MESSAGE);
    expect(getErrorMessage(httpError(413, { message: "The file is too large. The maximum size is 15 MB." }))).toBe(
      "The file is too large. The maximum size is 15 MB.",
    );
    expect(getErrorMessage(httpError(429, {}))).toBe("Too many attempts. Please wait a moment and try again.");
  });

  it("T-13: a timeout or a cancelled request shows the general text, not axios's wording", () => {
    const config = { baseURL: EMS, url: "/api/Employees" };
    const timeout = new axios.AxiosError("timeout of 1000ms exceeded", "ECONNABORTED", config as never);
    expect(getErrorMessage(timeout)).toBe(GENERIC_ERROR_MESSAGE);
    const cancelled = new axios.CanceledError(undefined, undefined, config as never);
    expect(getErrorMessage(cancelled)).toBe(GENERIC_ERROR_MESSAGE);
    expect(GENERIC_ERROR_MESSAGE).toBe("Something went wrong. Try again.");
  });

  it("T-14: no status from 400 to 599 ever shows raw transport text", () => {
    for (let status = 400; status <= 599; status++) {
      for (const body of ["", undefined, {}, { title: "Error" }]) {
        for (const base of [EMS, "http://elsewhere.test"]) {
          const message = getErrorMessage(httpError(status, body, base));
          expect(message, `status ${status}`).not.toMatch(RAW_PREFIX);
          expect(message.trim().length, `status ${status}`).toBeGreaterThan(0);
        }
      }
    }
  });
});

describe("messageForHttpStatus (B31)", () => {
  it("T-15: holds the status table", () => {
    expect(messageForHttpStatus(403, null)).toBe(FORBIDDEN_MESSAGE);
    expect(messageForHttpStatus(403, "  ")).toBe(FORBIDDEN_MESSAGE);
    expect(messageForHttpStatus(403, "You cannot approve or reject your own leave request.")).toBe(
      "You cannot approve or reject your own leave request.",
    );
    expect(messageForHttpStatus(404, null)).toBe(NOT_FOUND_MESSAGE);
    expect(messageForHttpStatus(404, "Employee not found.")).toBe("Employee not found.");
    expect(messageForHttpStatus(409, null)).toBe(CONFLICT_MESSAGE);
    expect(messageForHttpStatus(409, "Only one organization is allowed per instance.")).toBe(
      "Only one organization is allowed per instance.",
    );
    expect(messageForHttpStatus(400, null)).toBe(BAD_REQUEST_MESSAGE);
    expect(messageForHttpStatus(413, null)).toBe(FILE_TOO_LARGE_MESSAGE);
    expect(messageForHttpStatus(500, null)).toBe(SERVER_ERROR_MESSAGE);
    expect(messageForHttpStatus(507, null)).toBe(SERVER_ERROR_MESSAGE);
    expect(messageForHttpStatus(500, "x")).toBe("x");
    expect(messageForHttpStatus(502, null)).toBe(messageForAvailabilityKind("ems_unavailable"));
    expect(messageForHttpStatus(401, "anything")).toBe(SESSION_EXPIRED);
    expect(messageForHttpStatus(429, null)).toBe("Too many attempts. Please wait a moment and try again.");
    expect(messageForHttpStatus(418, null)).toBe(GENERIC_ERROR_MESSAGE);
  });
});

describe("postFormData errors (B31)", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  async function thrownBy(status: number, body: string): Promise<string> {
    vi.stubGlobal(
      "fetch",
      vi.fn(async () => new Response(body, { status })),
    );
    try {
      await postFormData("/api/Documents", new FormData());
    } catch (error) {
      return getErrorMessage(error);
    }
    throw new Error("postFormData should have failed");
  }

  it("T-16: a 403 with no body shows the general sentence, never the status", async () => {
    const message = await thrownBy(403, "");
    expect(message).toBe(FORBIDDEN_MESSAGE);
    expect(message).not.toMatch(RAW_PREFIX);
  });

  it("T-16: a 403 with a message shows that message", async () => {
    const body = JSON.stringify({ message: "Only an administrator can give or remove an admin-level role." });
    expect(await thrownBy(403, body)).toBe("Only an administrator can give or remove an admin-level role.");
  });

  it("T-16: a 403 with a text body shows the general sentence", async () => {
    expect(await thrownBy(403, "Forbidden")).toBe(FORBIDDEN_MESSAGE);
  });

  it("T-16: a 500 with a stack trace shows the server error text", async () => {
    expect(await thrownBy(500, STACK_TRACE)).toBe(SERVER_ERROR_MESSAGE);
  });

  it("T-16: a 413 is unchanged", async () => {
    expect(await thrownBy(413, "")).toBe(FILE_TOO_LARGE_MESSAGE);
    expect(await thrownBy(413, "<html><body>413 Request Entity Too Large</body></html>")).toBe(FILE_TOO_LARGE_MESSAGE);
  });

  it("T-16: a 400 text body is still shown", async () => {
    expect(await thrownBy(400, "The file is empty.")).toBe("The file is empty.");
  });

  it("T-14: no status from 400 to 599 with an empty body shows raw transport text", async () => {
    for (let status = 400; status <= 599; status++) {
      expect(await thrownBy(status, "")).not.toMatch(RAW_PREFIX);
    }
  });
});
