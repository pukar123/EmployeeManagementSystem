"use client";

import { useState } from "react";
import { toast } from "sonner";
import { getErrorMessage } from "@/shared/api/http-client";
import { Button } from "@/shared/components/Button";
import { Modal } from "@/shared/components/Modal";
import { Spinner } from "@/shared/components/Spinner";
import { useRunVoidPreview, useVoidRun } from "../hooks/useLeaveRuns";
import { isConflictError, normaliseReason, reasonCounter, voidButtonState } from "../utils/adjustmentForm";

export type VoidRunDialogProps = {
  /** The run to void (wiring only, never shown); null keeps the dialog closed. */
  runId: number | null;
  organizationId: number | null | undefined;
  onClose: () => void;
};

/**
 * B19: void a wrong accrual run or year reset. Shows what the void would do (the preview writes nothing), needs a
 * reason and a confirmation, and a second confirmation when balances would go below zero. Names, never ids.
 */
export function VoidRunDialog({ runId, organizationId, onClose }: VoidRunDialogProps) {
  if (runId == null) return null;
  return <VoidModal key={runId} runId={runId} organizationId={organizationId} onClose={onClose} />;
}

function VoidModal({ runId, organizationId, onClose }: { runId: number; organizationId: number | null | undefined; onClose: () => void }) {
  const preview = useRunVoidPreview(runId);
  const voidRun = useVoidRun(organizationId);
  const [reason, setReason] = useState("");
  const [understood, setUnderstood] = useState(false);
  const [allowNegative, setAllowNegative] = useState(false);
  const [serverError, setServerError] = useState<string | null>(null);
  const data = preview.data;
  const state = voidButtonState(data, { reason, understood, allowNegative });

  const submit = async () => {
    setServerError(null);
    try {
      const result = await voidRun.mutateAsync({ runId, payload: { reason: normaliseReason(reason), allowNegativeBalance: allowNegative } });
      toast.success(result.message);
      onClose();
    } catch (e) {
      setServerError(
        isConflictError(e) ? "Some balances changed at the same time. Nothing was saved. Please try again." : getErrorMessage(e),
      );
      void preview.refetch();
    }
  };

  return (
    <Modal open title={data ? `Void ${data.title}` : "Void run"} onClose={onClose} className="max-w-2xl">
      {preview.isLoading ? (
        <div className="flex justify-center py-10">
          <Spinner />
        </div>
      ) : preview.isError ? (
        <p className="rounded-lg border border-border bg-muted/30 px-4 py-3 text-sm text-foreground" role="alert">
          {getErrorMessage(preview.error)}
        </p>
      ) : data ? (
        <div className="space-y-4 text-sm">
          <p className="text-foreground">{data.summaryText}</p>
          <ul className="grid gap-2 sm:grid-cols-3">
            <li className="rounded-lg border border-border p-3">
              <span className="block text-xs text-muted-foreground">Entries to reverse</span>
              <span className="text-lg font-semibold tabular-nums">{data.entriesToReverse}</span>
            </li>
            <li className="rounded-lg border border-border p-3">
              <span className="block text-xs text-muted-foreground">Employees</span>
              <span className="text-lg font-semibold tabular-nums">{data.employeesAffected}</span>
            </li>
            <li className="rounded-lg border border-border p-3">
              <span className="block text-xs text-muted-foreground">Balances below zero</span>
              <span className="text-lg font-semibold tabular-nums">{data.balancesGoingNegative}</span>
            </li>
          </ul>

          {data.negativeExamples.length > 0 ? (
            <div>
              <p className="text-xs font-medium text-muted-foreground">Balances that would go below zero</p>
              <ul className="mt-1 space-y-1">
                {data.negativeExamples.map((example, index) => (
                  <li key={`${example.employeeNumber}-${index}`}>
                    {example.employeeName} ({example.employeeNumber}), {example.leaveTypeName}: {example.balanceAfterText}
                  </li>
                ))}
              </ul>
            </div>
          ) : null}

          {!data.canVoid ? (
            <p className="rounded-lg border border-border bg-muted/30 px-4 py-3 text-foreground" role="status">
              {data.blockedReason}
            </p>
          ) : (
            <>
              <label className="block">
                <span className="text-xs font-medium text-muted-foreground">Reason</span>
                <textarea
                  value={reason}
                  onChange={(e) => setReason(e.target.value)}
                  maxLength={600}
                  className="mt-1 min-h-20 w-full rounded-lg border border-input px-3 py-2 text-sm dark:bg-card"
                />
                <span className="mt-1 flex justify-between text-xs text-muted-foreground">
                  <span>Employees see this reason on the reversed lines.</span>
                  <span>{reasonCounter(reason)}</span>
                </span>
              </label>
              <label className="flex items-start gap-2">
                <input type="checkbox" checked={understood} onChange={(e) => setUnderstood(e.target.checked)} />
                <span>
                  I understand this reverses {data.entriesToReverse} entries for {data.employeesAffected} employees and can&apos;t be
                  undone
                </span>
              </label>
              {data.balancesGoingNegative > 0 ? (
                <label className="flex items-start gap-2">
                  <input type="checkbox" checked={allowNegative} onChange={(e) => setAllowNegative(e.target.checked)} />
                  <span>Allow {data.balancesGoingNegative} balance(s) to go below zero</span>
                </label>
              ) : null}
            </>
          )}

          {state.message && data.canVoid && (reason || understood) ? (
            <p className="text-xs text-muted-foreground">{state.message}</p>
          ) : null}
          {serverError ? (
            <p className="text-error-600" role="alert">
              {serverError}
            </p>
          ) : null}

          <div className="flex justify-end gap-2">
            <Button type="button" variant="ghost" onClick={onClose}>
              Cancel
            </Button>
            <Button type="button" variant="danger" disabled={state.disabled} loading={voidRun.isPending} onClick={() => void submit()}>
              Void run
            </Button>
          </div>
        </div>
      ) : null}
    </Modal>
  );
}
