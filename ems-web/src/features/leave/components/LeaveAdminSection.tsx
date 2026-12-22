"use client";

import { useMemo, useState } from "react";
import { toast } from "sonner";
import { useEmployees } from "@/features/employees/hooks";
import { useOrganizationContext } from "@/providers/OrganizationProvider";
import { getErrorMessage } from "@/shared/api/http-client";
import { Button } from "@/shared/components/Button";
import { useLeaveAdminSummary, useLeaveMutations, useLeaveTypes } from "../hooks";
import { LeaveRunsPanel } from "./LeaveRunsPanel";

function todayIso(): string {
  return new Date().toISOString().slice(0, 10);
}

function leaveUnitLabel(unit: 1 | 2): string {
  return unit === 2 ? "Hours" : "Days";
}

export function LeaveAdminSection() {
  const { organizationId } = useOrganizationContext();
  const employeesQuery = useEmployees();
  const [selectedEmployeeId, setSelectedEmployeeId] = useState<number | null>(null);
  const [leaveTypeId, setLeaveTypeId] = useState<number | null>(null);
  const [startDate, setStartDate] = useState(todayIso());
  const [endDate, setEndDate] = useState(todayIso());
  const [requestedAmount, setRequestedAmount] = useState("1");
  const [reason, setReason] = useState("");
  const leaveTypesQuery = useLeaveTypes(organizationId);
  const adminSummaryQuery = useLeaveAdminSummary(organizationId);
  const employeeId = selectedEmployeeId ?? employeesQuery.data?.[0]?.id ?? null;
  const selectedLeaveTypeId = leaveTypeId ?? leaveTypesQuery.data?.[0]?.id ?? null;
  const selectedLeaveType = useMemo(() => {
    if (selectedLeaveTypeId == null) return null;
    return (leaveTypesQuery.data ?? []).find((x) => x.id === selectedLeaveTypeId) ?? null;
  }, [leaveTypesQuery.data, selectedLeaveTypeId]);
  const leaveTypeUnitById = useMemo(() => new Map((leaveTypesQuery.data ?? []).map((x) => [x.id, x.unit])), [leaveTypesQuery.data]);
  const { createRequest, bulkImport } = useLeaveMutations(employeeId);
  const [importText, setImportText] = useState("");

  const sampleRows = useMemo(() => {
    return importText
      .split("\n")
      .map((x) => x.trim())
      .filter(Boolean)
      .map((line) => {
        const [employeeId, leaveTypeId, startDateUtc, endDateUtc, requestedAmount] = line.split(",");
        const parsedLeaveTypeId = Number(leaveTypeId);
        return {
          employeeId: Number(employeeId),
          leaveTypeId: parsedLeaveTypeId,
          startDateUtc,
          endDateUtc,
          unit: leaveTypeUnitById.get(parsedLeaveTypeId) ?? 1,
          requestedAmount: Number(requestedAmount),
          reason: "Bulk import",
        };
      });
  }, [importText, leaveTypeUnitById]);

  // The summary endpoint is protected by the LeaveAdmin policy. If it fails (for example 403 for
  // someone who is not a leave admin), show the error instead of rebuilding the counts from
  // per-employee calls, which would only fail one by one as well.
  const summary = adminSummaryQuery.data ?? null;
  const summaryError = adminSummaryQuery.isError ? getErrorMessage(adminSummaryQuery.error) : null;

  const runImport = async () => {
    if (!organizationId) return;
    try {
      const result = await bulkImport.mutateAsync({
        organizationId,
        importKey: `manual-${Date.now()}`,
        items: sampleRows,
      });
      toast.success(`Import complete: ${result.importedRows}/${result.totalRows} rows.`);
    } catch (e) {
      toast.error(getErrorMessage(e));
    }
  };

  const submitManualEntry = async () => {
    if (!employeeId || !selectedLeaveTypeId || !selectedLeaveType) return;
    try {
      await createRequest.mutateAsync({
        employeeId,
        leaveTypeId: selectedLeaveTypeId,
        startDateUtc: startDate,
        endDateUtc: endDate,
        unit: selectedLeaveType.unit,
        requestedAmount: Number(requestedAmount),
        reason: reason.trim() || undefined,
      });
      toast.success("Leave request submitted.");
      setReason("");
    } catch (e) {
      toast.error(getErrorMessage(e));
    }
  };

  return (
    <div className="space-y-6">
      <div>
        <h1 className="text-2xl font-semibold text-foreground">Leave Admin</h1>
        <p className="mt-1 text-sm text-muted-foreground">Leave summary, policy and import operations.</p>
      </div>

      <div className="grid gap-4 md:grid-cols-3">
        <div className="rounded-xl border border-border bg-card p-4 dark:bg-card">
          <p className="text-xs text-muted-foreground">Applied</p>
          <p className="text-2xl font-semibold">{summary?.appliedCount ?? 0}</p>
          <p className="mt-1 text-xs text-muted-foreground">Pending + modified pending requests</p>
        </div>
        <div className="rounded-xl border border-border bg-card p-4 dark:bg-card">
          <p className="text-xs text-muted-foreground">Approved</p>
          <p className="text-2xl font-semibold">{summary?.approvedCount ?? 0}</p>
          <p className="mt-1 text-xs text-muted-foreground">Requests approved by a manager or leave admin</p>
        </div>
        <div className="rounded-xl border border-border bg-card p-4 dark:bg-card">
          <p className="text-xs text-muted-foreground">On leave today</p>
          <p className="text-2xl font-semibold">{summary?.currentlyOnLeaveCount ?? 0}</p>
          <p className="mt-1 text-xs text-muted-foreground">Date-overlap based active leave count</p>
        </div>
      </div>

      {summaryError ? (
        <div
          role="alert"
          className="rounded-lg border border-amber-200 bg-amber-50 px-4 py-3 text-xs text-amber-900 dark:border-amber-900/40 dark:bg-amber-950/40 dark:text-amber-200"
        >
          Leave summary could not be loaded: {summaryError}
        </div>
      ) : null}

      <LeaveRunsPanel organizationId={organizationId} />

      <div className="rounded-xl border border-border bg-card p-4 dark:bg-card">
        <h2 className="text-lg font-medium">Configured leave types</h2>
        <ul className="mt-3 list-disc space-y-1 pl-5 text-sm">
          {(leaveTypesQuery.data ?? []).map((t) => (
            <li key={t.id}>{t.name} ({leaveUnitLabel(t.unit)})</li>
          ))}
        </ul>
      </div>

      <div className="rounded-xl border border-border bg-card p-4 dark:bg-card">
        <h2 className="text-lg font-medium">Manual leave entry</h2>
        <p className="mt-1 text-xs text-muted-foreground">Create leave for any employee.</p>
        <div className="mt-3 grid gap-4 md:grid-cols-3">
          <label className="block">
            <span className="text-xs font-medium text-muted-foreground">Employee</span>
            <select
              className="mt-1 w-full rounded-lg border border-input bg-background px-3 py-2 text-sm dark:bg-card"
              value={employeeId ?? ""}
              onChange={(e) => setSelectedEmployeeId(Number(e.target.value))}
            >
              {(employeesQuery.data ?? []).map((employee) => (
                <option key={employee.id} value={employee.id}>
                  {employee.firstName} {employee.lastName}
                </option>
              ))}
            </select>
          </label>
          <label className="block">
            <span className="text-xs font-medium text-muted-foreground">Leave type</span>
            <select
              className="mt-1 w-full rounded-lg border border-input bg-background px-3 py-2 text-sm dark:bg-card"
              value={selectedLeaveTypeId ?? ""}
              onChange={(e) => setLeaveTypeId(Number(e.target.value))}
            >
              {(leaveTypesQuery.data ?? []).map((leaveType) => (
                <option key={leaveType.id} value={leaveType.id}>
                  {leaveType.name}
                </option>
              ))}
            </select>
          </label>
          <div className="rounded-xl border border-border bg-card px-4 py-3 dark:bg-card">
            <p className="text-xs text-muted-foreground">Unit</p>
            <p className="text-xl font-semibold">
              {leaveUnitLabel(selectedLeaveType?.unit ?? 1)}
            </p>
          </div>
        </div>

        <div className="mt-4 grid gap-4 md:grid-cols-4">
          <label className="block">
            <span className="text-xs font-medium text-muted-foreground">Start date</span>
            <input
              type="date"
              value={startDate}
              onChange={(e) => setStartDate(e.target.value)}
              className="mt-1 w-full rounded-lg border border-input px-3 py-2 text-sm dark:bg-card"
            />
          </label>
          <label className="block">
            <span className="text-xs font-medium text-muted-foreground">End date</span>
            <input
              type="date"
              value={endDate}
              onChange={(e) => setEndDate(e.target.value)}
              className="mt-1 w-full rounded-lg border border-input px-3 py-2 text-sm dark:bg-card"
            />
          </label>
          <label className="block">
            <span className="text-xs font-medium text-muted-foreground">Requested amount</span>
            <input
              type="number"
              min="0.5"
              step="0.5"
              value={requestedAmount}
              onChange={(e) => setRequestedAmount(e.target.value)}
              className="mt-1 w-full rounded-lg border border-input px-3 py-2 text-sm dark:bg-card"
            />
          </label>
          <label className="block">
            <span className="text-xs font-medium text-muted-foreground">Reason</span>
            <input
              value={reason}
              onChange={(e) => setReason(e.target.value)}
              className="mt-1 w-full rounded-lg border border-input px-3 py-2 text-sm dark:bg-card"
            />
          </label>
        </div>

        <div className="mt-4">
          <Button
            type="button"
            onClick={() => void submitManualEntry()}
            disabled={createRequest.isPending || !employeeId || !selectedLeaveTypeId || !selectedLeaveType}
          >
            Add leave
          </Button>
        </div>
      </div>

      <div className="rounded-xl border border-border bg-card p-4 dark:bg-card">
        <h2 className="text-lg font-medium">Bulk import (CSV lines)</h2>
        <p className="mt-1 text-xs text-muted-foreground">Format per line: employeeId,leaveTypeId,startDate,endDate,requestedAmount</p>
        <textarea
          value={importText}
          onChange={(e) => setImportText(e.target.value)}
          className="mt-3 min-h-40 w-full rounded-lg border border-input px-3 py-2 font-mono text-xs dark:bg-card"
          placeholder="1,2,2026-05-01,2026-05-03,3"
        />
        <div className="mt-3">
          <Button type="button" onClick={() => void runImport()} disabled={bulkImport.isPending || sampleRows.length === 0}>
            Run import
          </Button>
        </div>
      </div>
    </div>
  );
}
