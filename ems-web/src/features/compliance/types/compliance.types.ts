/** B20: the compliance health check and the "Manual leave changes" view (camelCase, as the API sends them). */

export type ComplianceSeverity = "Warning" | "Notice";

export type ComplianceStatus = "Attention" | "AllClear" | "CouldNotRun";

export type ComplianceCheckResult = {
  key: string;
  sortOrder: number;
  area: string;
  title: string;
  /** Null when the check could not run. */
  count: number | null;
  countText: string | null;
  whyItMatters: string;
  /** An ems-web route with named filter values only. */
  fixRoute: string;
  fixLabel: string;
  /** Null when the count is 0 or the check could not run. */
  severity: ComplianceSeverity | null;
  status: ComplianceStatus;
  message: string | null;
};

export type ComplianceHealth = {
  organizationId: number;
  checkedAtUtc: string;
  checkedAtText: string;
  checks: ComplianceCheckResult[];
};

export type LeaveChangeKind = "all" | "manual" | "opening" | "adjustment" | "reversal" | "void";

/** One row of the audit view. It holds no ids at all. */
export type LeaveChangeAuditItem = {
  kindLabel: string;
  whenText: string;
  recordedByName: string;
  employeeName: string;
  employeeNumber: string | null;
  leaveTypeName: string;
  amountText: string | null;
  effectiveDateText: string;
  reason: string | null;
  note: string | null;
};

export type LeaveChangeAuditPage = {
  items: LeaveChangeAuditItem[];
  totalCount: number;
  page: number;
  pageSize: number;
  isCapped: boolean;
  capMessage: string | null;
};

/** A filter choice. `value` is for wiring only and is never shown. */
export type ComplianceOption = { value: number; label: string };

export type LeaveChangeAuditOptions = {
  people: ComplianceOption[];
  leaveTypes: ComplianceOption[];
};

/** The query string the audit endpoint takes (dates are UTC dates, yyyy-MM-dd). */
export type LeaveChangesQuery = {
  organizationId: number;
  from: string;
  to: string;
  kind?: LeaveChangeKind;
  leaveTypeId?: number;
  recordedByUserId?: number;
  employeeSearch?: string;
  page: number;
  pageSize: number;
};
