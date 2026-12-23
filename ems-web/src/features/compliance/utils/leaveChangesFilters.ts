import type { LeaveChangeKind, LeaveChangesQuery } from "../types/compliance.types";
import type { SearchParamsLike } from "./searchParams";

export const DEFAULT_DAYS = 30;
export const MAX_RANGE_DAYS = 366;
export const MAX_ROWS = 1000;
export const PAGE_SIZES = [25, 50, 100] as const;
export const DEFAULT_PAGE_SIZE = 50;

export const LEAVE_CHANGE_KINDS: { value: LeaveChangeKind; label: string }[] = [
  { value: "all", label: "All" },
  { value: "manual", label: "Manual changes" },
  { value: "opening", label: "Opening balance" },
  { value: "adjustment", label: "Adjustment" },
  { value: "reversal", label: "Reversal" },
  { value: "void", label: "Run voided" },
];

export type LeaveChangesFilters = {
  from: string;
  to: string;
  kind: LeaveChangeKind;
  leaveTypeId: number | null;
  recordedByUserId: number | null;
  employeeSearch: string;
  page: number;
  pageSize: number;
};

const DAY_MS = 24 * 60 * 60 * 1000;
const ISO_DATE = /^\d{4}-\d{2}-\d{2}$/;

/** Today's UTC date as yyyy-MM-dd (B36 will bring the organisation's time zone). */
export function todayUtc(now: Date = new Date()): string {
  return now.toISOString().slice(0, 10);
}

/** yyyy-MM-dd plus (or minus) whole days, in UTC. */
export function addDays(isoDate: string, days: number): string {
  return new Date(Date.parse(`${isoDate}T00:00:00Z`) + days * DAY_MS).toISOString().slice(0, 10);
}

function daysBetween(from: string, to: string): number {
  return Math.round((Date.parse(`${to}T00:00:00Z`) - Date.parse(`${from}T00:00:00Z`)) / DAY_MS);
}

function isKind(value: string | null): value is LeaveChangeKind {
  return LEAVE_CHANGE_KINDS.some((kind) => kind.value === value);
}

/**
 * The filters a Fix link opens with: `days` (1 to 366; anything else is ignored) sets From to today − days and To to
 * today, and `kind` picks the type. Unknown or invalid values are ignored, never an error.
 */
export function parseLeaveChangesSearch(params: SearchParamsLike, today: string): LeaveChangesFilters {
  const daysText = params.get("days");
  const days = daysText !== null && /^\d+$/.test(daysText) ? Number(daysText) : NaN;
  const range = Number.isInteger(days) && days >= 1 && days <= MAX_RANGE_DAYS ? days : DEFAULT_DAYS;
  const kind = params.get("kind");
  return {
    from: addDays(today, -range),
    to: today,
    kind: isKind(kind) ? kind : "all",
    leaveTypeId: null,
    recordedByUserId: null,
    employeeSearch: "",
    page: 1,
    pageSize: DEFAULT_PAGE_SIZE,
  };
}

/** What is wrong with the dates, in the server's words, or null when they are fine. */
export function validateDateRange(from: string, to: string, today: string): string | null {
  if (!ISO_DATE.test(from) || !ISO_DATE.test(to)) return "Enter both dates.";
  if (from > to) return "The From date must be on or before the To date.";
  if (to > today) return "The To date cannot be later than today.";
  if (daysBetween(from, to) > MAX_RANGE_DAYS) return `The dates can be at most ${MAX_RANGE_DAYS} days apart.`;
  return null;
}

/** True when the page is within the newest 1,000 changes (page × page size ≤ 1,000). */
export function pageWithinCap(page: number, pageSize: number): boolean {
  return page >= 1 && pageSize >= 1 && page * pageSize <= MAX_ROWS;
}

/** The API query for the filters. The employee search is sent only from 2 characters. */
export function toLeaveChangesQuery(filters: LeaveChangesFilters, organizationId: number): LeaveChangesQuery {
  const query: LeaveChangesQuery = {
    organizationId,
    from: filters.from,
    to: filters.to,
    page: filters.page,
    pageSize: filters.pageSize,
  };
  if (filters.kind !== "all") query.kind = filters.kind;
  if (filters.leaveTypeId != null) query.leaveTypeId = filters.leaveTypeId;
  if (filters.recordedByUserId != null) query.recordedByUserId = filters.recordedByUserId;
  const search = filters.employeeSearch.trim();
  if (search.length >= 2) query.employeeSearch = search.slice(0, 100);
  return query;
}

/** A new employee search always goes back to page 1, so a later page can never show empty for it. */
export function withEmployeeSearch(filters: LeaveChangesFilters, employeeSearch: string): LeaveChangesFilters {
  return { ...filters, employeeSearch, page: 1 };
}

/** The Fix link's accessible name: its label and the check's title, so every link on the page can be told apart. */
export function fixLinkAccessibleName(fixLabel: string, title: string): string {
  return `${fixLabel}: ${title}`;
}
