export type LeaveUnitValue = 1 | 2;

export type LeaveRequestStatusValue = 1 | 2 | 3 | 4 | 5;

export const LeaveRequestStatus = {
  Pending: 1,
  Approved: 2,
  Rejected: 3,
  Cancelled: 4,
  ModifiedPending: 5,
} as const;

const leaveRequestStatusLabels: Record<LeaveRequestStatusValue, string> = {
  1: "Pending",
  2: "Approved",
  3: "Rejected",
  4: "Cancelled",
  5: "Modified (pending)",
};

const leaveRequestStatusByName: Record<string, LeaveRequestStatusValue> = {
  Pending: 1,
  Approved: 2,
  Rejected: 3,
  Cancelled: 4,
  ModifiedPending: 5,
};

/** Normalises a status that may arrive as the numeric enum value or its name. */
export function toLeaveRequestStatusValue(status: number | string): LeaveRequestStatusValue | null {
  if (typeof status === "number") {
    return status >= 1 && status <= 5 ? (status as LeaveRequestStatusValue) : null;
  }
  return leaveRequestStatusByName[status] ?? null;
}

export function leaveRequestStatusLabel(status: number | string): string {
  const value = toLeaveRequestStatusValue(status);
  return value == null ? String(status) : leaveRequestStatusLabels[value];
}

export type LeaveType = {
  id: number;
  organizationId: number;
  name: string;
  description?: string | null;
  unit: LeaveUnitValue;
  requiresAttachment: boolean;
  isActive: boolean;
  createdAtUtc: string;
  updatedAtUtc: string;
};

export type LeaveBalance = {
  id: number;
  organizationId: number;
  employeeId: number;
  leaveTypeId: number;
  /** The leave type's name (B18). Show this, never the id. */
  leaveTypeName: string;
  /** "hours" or "days" (B18). */
  unitLabel: string;
  openingBalance: number;
  accruedAmount: number;
  usedAmount: number;
  adjustedAmount: number;
  carryForwardAmount: number;
  availableAmount: number;
  balanceAsOfUtc: string;
  createdAtUtc: string;
  updatedAtUtc: string;
};

export type LeaveRequest = {
  id: number;
  organizationId: number;
  employeeId: number;
  leaveTypeId: number;
  startDateUtc: string;
  endDateUtc: string;
  unit: LeaveUnitValue;
  requestedAmount: number;
  reason?: string | null;
  /** API sends the numeric enum value (see LeaveRequestStatus); older code compared names. */
  status: LeaveRequestStatusValue | string;
  submittedAtUtc: string;
  reviewedAtUtc?: string | null;
  reviewedByEmployeeId?: number | null;
  /** Reviewer comment: the rejection reason, or an optional approval comment. */
  decisionComment?: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
};

export type LeaveAdminSummary = {
  organizationId: number;
  asOfDateUtc: string;
  appliedCount: number;
  approvedCount: number;
  rejectedCount: number;
  cancelledCount: number;
  currentlyOnLeaveCount: number;
};

export type CreateLeaveRequestPayload = {
  employeeId: number;
  leaveTypeId: number;
  startDateUtc: string;
  endDateUtc: string;
  unit: LeaveUnitValue;
  requestedAmount: number;
  reason?: string;
};

export type UpdateLeaveRequestPayload = {
  startDateUtc: string;
  endDateUtc: string;
  unit: LeaveUnitValue;
  requestedAmount: number;
  reason?: string;
};

export type LeavePolicyRule = {
  id: number;
  organizationId: number;
  leaveTypeId: number;
  accrualRatePerPeriod: number;
  accrualFrequency: "Monthly" | "PayCycle" | "Yearly";
  maximumCarryForward?: number | null;
  enableProration: boolean;
  isActive: boolean;
  effectiveFromDateUtc: string;
  effectiveToDateUtc?: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
};

export type BulkLeaveImportItem = {
  employeeId: number;
  leaveTypeId: number;
  startDateUtc: string;
  endDateUtc: string;
  unit: LeaveUnitValue;
  requestedAmount: number;
  reason?: string;
};

export type BulkLeaveImportPayload = {
  organizationId: number;
  importKey?: string;
  items: BulkLeaveImportItem[];
};

export type BulkLeaveImportResult = {
  importKey?: string;
  totalRows: number;
  importedRows: number;
  failedRows: number;
  rowResults: Array<{ rowNumber: number; success: boolean; leaveRequestId?: number; error?: string }>;
};


export type CreateLeaveTypePayload = {
  organizationId: number;
  name: string;
  description?: string;
  unit: LeaveUnitValue;
  requiresAttachment: boolean;
  isActive: boolean;
};

export type UpdateLeaveTypePayload = {
  name: string;
  description?: string;
  unit: LeaveUnitValue;
  requiresAttachment: boolean;
  isActive: boolean;
};

export type ApproveLeaveRequestPayload = {
  comment?: string;
};

export type RejectLeaveRequestPayload = {
  reason: string;
};

/** A leave request attachment. Download it through `downloadUrl` with `downloadApiFile`; storage paths are never sent. */
export type LeaveAttachment = {
  id: number;
  leaveRequestId: number;
  fileName: string;
  contentType: string;
  fileSizeBytes: number;
  downloadUrl: string;
  createdAtUtc: string;
  updatedAtUtc: string;
};

/** B18: the status of a balance explanation (see the API's LeaveBalanceExplanationStatus). */
export type LeaveBalanceExplanationStatus = "Ready" | "NoBalance" | "HistoryNotStarted" | "DoesNotAddUp";

/** B18: a leave year the explanation can show. `value` goes back to the API as `leaveYear`. */
export type LeaveBalanceExplanationYear = {
  value: string;
  label: string;
  isCurrent: boolean;
};

/** B18: one line of a balance explanation. Every amount also comes as ready-made text; the UI does no rounding. */
export type LeaveBalanceExplanationLine = {
  date: string;
  dateText: string;
  entryType: string;
  entryLabel: string;
  description: string;
  amount: number;
  amountText: string;
  runningTotal: number;
  runningTotalText: string;
  note?: string | null;
  /** B19: the reason a leave administrator gave (manual openings, adjustments and reversals), otherwise null. */
  reason?: string | null;
};

/** B18: "Why is my balance this number?". Holds no ids. */
export type LeaveBalanceExplanation = {
  employeeName: string;
  leaveTypeName: string;
  unitLabel: string;
  status: LeaveBalanceExplanationStatus;
  message?: string | null;
  currentBalance: number;
  currentBalanceText: string;
  leaveYear: LeaveBalanceExplanationYear;
  leaveYears: LeaveBalanceExplanationYear[];
  broughtForward: number;
  broughtForwardText?: string | null;
  broughtForwardAmountText?: string | null;
  lines: LeaveBalanceExplanationLine[];
  closingTotal: number;
  closingTotalText: string;
  linesTruncated: boolean;
};

/** B18: whose explanation to load. `employeeId` null means the signed-in user's own (the "me" endpoint). */
export type LeaveBalanceExplanationTarget = {
  employeeId: number | null;
  leaveTypeId: number;
};

/** B19: a manual opening or an adjustment. `amount` is signed (+ adds, - removes); the unit is the leave type's. */
export type CreateLeaveBalanceAdjustmentPayload = {
  amount: number;
  /** yyyy-MM-dd */
  effectiveDate: string;
  reason: string;
  allowNegativeBalance: boolean;
};

/** B19: reverse a manual opening or adjustment. */
export type ReverseLeaveLedgerEntryPayload = {
  reason: string;
  allowNegativeBalance: boolean;
};

/** B19: void an accrual run or year reset. */
export type VoidLeaveRunPayload = {
  reason: string;
  allowNegativeBalance: boolean;
};

/** B19: one manual change in the "Changes made by leave administrators" list. `entryId` is for the reverse call only. */
export type LeaveBalanceAdjustmentItem = {
  entryId: number;
  kind: "ManualOpening" | "Adjustment" | "Reversal" | string;
  label: string;
  date: string;
  dateText: string;
  amount: number;
  amountText: string;
  reason?: string | null;
  recordedByName?: string | null;
  recordedAtText: string;
  isReversed: boolean;
  reversedOnText?: string | null;
  canReverse: boolean;
  cannotReverseReason?: string | null;
};

/** B19: what the Adjust dialog needs for one employee and leave type. */
export type LeaveBalanceAdjustments = {
  employeeName: string;
  leaveTypeName: string;
  unitLabel: string;
  hasBalance: boolean;
  currentBalance: number;
  currentBalanceText: string;
  leaveYearLabel: string;
  earliestDate: string;
  latestDate: string;
  maxAmount: number;
  canAddOpening: boolean;
  cannotAddOpeningReason?: string | null;
  canChange: boolean;
  cannotChangeReason?: string | null;
  items: LeaveBalanceAdjustmentItem[];
};

/** B19: the result of a manual opening, adjustment or reversal. */
export type LeaveBalanceChangeResult = {
  message: string;
  balanceBefore: number;
  balanceBeforeText: string;
  balanceAfter: number;
  balanceAfterText: string;
};

/** B19: one accrual run or year reset in the runs list. `runId` is for the preview and void calls only. */
export type LeaveRunListItem = {
  runId: number;
  kind: "Accrual" | "YearReset" | string;
  title: string;
  completedAtText: string;
  entriesCount: number;
  balancesAffected: number;
  status: "Live" | "Voided" | "BeforeLedger" | string;
  voidedAtText?: string | null;
  voidReason?: string | null;
  canVoid: boolean;
  cannotVoidReason?: string | null;
};

/** B19: a balance a void would take below zero, by name. */
export type LeaveRunVoidNegativeExample = {
  employeeName: string;
  employeeNumber: string;
  leaveTypeName: string;
  balanceAfterText: string;
};

/** B19: what voiding a run would do (reading it writes nothing). */
export type LeaveRunVoidPreview = {
  title: string;
  canVoid: boolean;
  blockedReason?: string | null;
  entriesToReverse: number;
  balancesAffected: number;
  employeesAffected: number;
  balancesGoingNegative: number;
  negativeExamples: LeaveRunVoidNegativeExample[];
  summaryText: string;
};

/** B19: the result of voiding a run. */
export type LeaveRunVoidResult = {
  message: string;
  entriesReversed: number;
  balancesUpdated: number;
};
