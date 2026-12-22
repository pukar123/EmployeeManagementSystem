"use client";

import { useState } from "react";
import { Button } from "@/shared/components/Button";
import { Modal } from "@/shared/components/Modal";
import { Spinner } from "@/shared/components/Spinner";
import { useLeaveBalanceExplanation } from "../hooks/useLeaveBalanceExplanation";
import type { LeaveBalanceExplanation, LeaveBalanceExplanationTarget } from "../types/leave.types";
import {
  EXPLANATION_VISIBLE_LINES,
  explanationErrorMessage,
  explanationTotalLabels,
  visibleLines,
} from "../utils/balanceDisplay";

export type BalanceExplanationDialogProps = {
  /** Whose balance to explain; null keeps the dialog closed. `employeeId` null uses the signed-in user's own endpoint. */
  target: LeaveBalanceExplanationTarget | null;
  onClose: () => void;
};

/**
 * B18 "Why is my balance this number?": the ledger lines behind one leave balance, oldest first, with a running total
 * that ends at the balance. Every number and sentence comes from the API as text; nothing here rounds or shows an id.
 */
export function BalanceExplanationDialog({ target, onClose }: BalanceExplanationDialogProps) {
  if (!target) return null;
  // Keyed so the leave year and "Show all" start again for each balance.
  return (
    <ExplanationModal key={`${target.employeeId ?? "me"}-${target.leaveTypeId}`} target={target} onClose={onClose} />
  );
}

function ExplanationModal({ target, onClose }: { target: LeaveBalanceExplanationTarget; onClose: () => void }) {
  const [leaveYear, setLeaveYear] = useState<string | null>(null);
  const [showAll, setShowAll] = useState(false);
  const query = useLeaveBalanceExplanation(target, leaveYear);
  const data = query.data;
  const isSelf = target.employeeId == null;

  return (
    <Modal open title={dialogTitle(data, isSelf)} onClose={onClose} className="max-w-3xl">
      {query.isLoading ? (
        <div className="flex justify-center py-10">
          <Spinner />
        </div>
      ) : query.isError ? (
        <p className="rounded-lg border border-border bg-muted/30 px-4 py-3 text-sm text-foreground" role="alert">
          {explanationErrorMessage(query.error)}
        </p>
      ) : data ? (
        <ExplanationBody
          data={data}
          showAll={showAll}
          onShowAll={() => setShowAll(true)}
          onLeaveYearChange={(value) => {
            setLeaveYear(value === "current" ? null : value);
            setShowAll(false);
          }}
          loadingYear={query.isFetching}
        />
      ) : null}
    </Modal>
  );
}

function dialogTitle(data: LeaveBalanceExplanation | undefined, isSelf: boolean): string {
  if (!data) return "Why this balance?";
  return isSelf ? `Your ${data.leaveTypeName} balance` : `${data.leaveTypeName} balance for ${data.employeeName}`;
}

function ExplanationBody({
  data,
  showAll,
  onShowAll,
  onLeaveYearChange,
  loadingYear,
}: {
  data: LeaveBalanceExplanation;
  showAll: boolean;
  onShowAll: () => void;
  onLeaveYearChange: (value: string) => void;
  loadingYear: boolean;
}) {
  const lines = visibleLines(data.lines, showAll);
  const hiddenCount = data.lines.length - lines.length;
  const { balanceLabel, closingLabel } = explanationTotalLabels(data);
  const showBroughtForward = !!data.broughtForwardText && hiddenCount === 0;

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <p className="text-xs text-muted-foreground">{balanceLabel}</p>
          <p className="text-2xl font-semibold tabular-nums text-foreground">{data.currentBalanceText}</p>
        </div>
        <label className="block min-w-[16rem]">
          <span className="text-xs font-medium text-muted-foreground">Leave year</span>
          <select
            className="mt-1 w-full rounded-lg border border-input bg-background px-3 py-2 text-sm dark:bg-card"
            value={data.leaveYear.isCurrent ? "current" : data.leaveYear.value}
            onChange={(e) => onLeaveYearChange(e.target.value)}
            disabled={loadingYear}
          >
            {data.leaveYears.map((year) => (
              <option key={year.value} value={year.value}>
                {year.label}
              </option>
            ))}
          </select>
        </label>
      </div>

      {data.message ? (
        <p className="rounded-lg border border-border bg-muted/30 px-4 py-3 text-sm text-foreground" role="status">
          {data.message}
        </p>
      ) : null}

      {data.lines.length === 0 && !data.broughtForwardText ? (
        data.status === "Ready" ? (
          <p className="text-sm text-muted-foreground">No changes recorded yet.</p>
        ) : null
      ) : (
        <div className="overflow-x-auto rounded-xl border border-border">
          <table className="w-full min-w-[560px] text-left text-sm">
            <caption className="sr-only">Changes to this balance, oldest first, with the running balance</caption>
            <thead className="border-b border-border bg-muted/50">
              <tr>
                <th className="px-3 py-2 font-medium">Date</th>
                <th className="px-3 py-2 font-medium">What happened</th>
                <th className="px-3 py-2 text-right font-medium">Amount</th>
                <th className="px-3 py-2 text-right font-medium">Balance</th>
              </tr>
            </thead>
            <tbody>
              {showBroughtForward ? (
                <tr className="border-b border-border/60 bg-muted/20">
                  <td className="px-3 py-2 text-muted-foreground">
                    <span className="sr-only">Earlier</span>
                  </td>
                  <td className="px-3 py-2 text-muted-foreground">{data.broughtForwardText}</td>
                  <td className="px-3 py-2">
                    <span className="sr-only">No change</span>
                  </td>
                  <td className="px-3 py-2 text-right tabular-nums">{data.broughtForwardAmountText}</td>
                </tr>
              ) : null}
              {lines.map((line, index) => (
                <tr key={`${line.date}-${index}`} className="border-b border-border/60 align-top">
                  <td className="whitespace-nowrap px-3 py-2">{line.dateText}</td>
                  <td className="px-3 py-2">
                    <span className="block text-xs font-medium uppercase tracking-wide text-muted-foreground">
                      {line.entryLabel}
                    </span>
                    <span className="block">{line.description}</span>
                    {line.note ? <span className="mt-1 block text-xs text-muted-foreground">{line.note}</span> : null}
                    {line.reason ? (
                      <span className="mt-1 block text-xs text-muted-foreground">Reason: {line.reason}</span>
                    ) : null}
                  </td>
                  <td className="whitespace-nowrap px-3 py-2 text-right tabular-nums">{line.amountText}</td>
                  <td className="whitespace-nowrap px-3 py-2 text-right tabular-nums">{line.runningTotalText}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {hiddenCount > 0 ? (
        <div className="flex flex-wrap items-center justify-between gap-2 text-sm text-muted-foreground">
          <span>
            Showing the newest {EXPLANATION_VISIBLE_LINES} of {data.lines.length} lines.
          </span>
          <Button type="button" variant="secondary" size="sm" onClick={onShowAll}>
            Show all
          </Button>
        </div>
      ) : null}

      <div className="flex items-center justify-between border-t border-border pt-3 text-sm">
        <span className="font-medium text-foreground">
          {closingLabel}
        </span>
        <span className="font-semibold tabular-nums text-foreground">{data.closingTotalText}</span>
      </div>
    </div>
  );
}
