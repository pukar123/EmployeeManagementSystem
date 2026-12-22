"use client";

import { useState } from "react";
import { getErrorMessage } from "@/shared/api/http-client";
import { Button } from "@/shared/components/Button";
import { Spinner } from "@/shared/components/Spinner";
import { useLeaveRuns } from "../hooks/useLeaveRuns";
import { isForbiddenError, runStatusText } from "../utils/adjustmentForm";
import { VoidRunDialog } from "./VoidRunDialog";

export type LeaveRunsPanelProps = {
  organizationId: number | null | undefined;
};

/**
 * B19: the Leave Admin page's "Accrual and year-reset runs" card. Voiding is for full admins only until B33, so the
 * server answers 403 to anyone else and the card is then not shown at all. Rows are numbered (#), never by id.
 */
export function LeaveRunsPanel({ organizationId }: LeaveRunsPanelProps) {
  const runsQuery = useLeaveRuns(organizationId);
  const [voidRunId, setVoidRunId] = useState<number | null>(null);

  if (organizationId == null || (runsQuery.isError && isForbiddenError(runsQuery.error))) return null;

  const runs = runsQuery.data ?? [];

  return (
    <div className="rounded-xl border border-border bg-card p-4 dark:bg-card">
      <h2 className="text-lg font-medium">Accrual and year-reset runs</h2>
      <p className="mt-1 text-xs text-muted-foreground">
        Void a wrong run to reverse everything it wrote, then run the period or leave year again.
      </p>
      {runsQuery.isLoading ? (
        <div className="flex justify-center py-6">
          <Spinner />
        </div>
      ) : runsQuery.isError ? (
        <p className="mt-3 text-sm text-foreground" role="alert">
          {getErrorMessage(runsQuery.error)}
        </p>
      ) : runs.length === 0 ? (
        <p className="mt-3 text-sm text-muted-foreground">No runs recorded yet.</p>
      ) : (
        <div className="mt-3 overflow-x-auto rounded-xl border border-border">
          <table className="w-full min-w-[640px] text-left text-sm">
            <thead className="border-b border-border bg-muted/50">
              <tr>
                <th className="px-3 py-2 font-medium">#</th>
                <th className="px-3 py-2 font-medium">Run</th>
                <th className="px-3 py-2 font-medium">Completed</th>
                <th className="px-3 py-2 text-right font-medium">Entries</th>
                <th className="px-3 py-2 font-medium">Status</th>
                <th className="px-3 py-2" />
              </tr>
            </thead>
            <tbody>
              {runs.map((run, index) => (
                <tr key={`${run.title}-${run.completedAtText}-${index}`} className="border-b border-border/60 align-top">
                  <td className="px-3 py-2 tabular-nums">{index + 1}</td>
                  <td className="px-3 py-2">{run.title}</td>
                  <td className="whitespace-nowrap px-3 py-2">{run.completedAtText}</td>
                  <td className="px-3 py-2 text-right tabular-nums">{run.entriesCount}</td>
                  <td className="px-3 py-2">
                    <span className="block">{runStatusText(run)}</span>
                    {run.voidReason ? <span className="block text-xs text-muted-foreground">Reason: {run.voidReason}</span> : null}
                  </td>
                  <td className="px-3 py-2 text-right">
                    {run.canVoid ? (
                      <Button type="button" size="sm" variant="secondary" onClick={() => setVoidRunId(run.runId)}>
                        Void
                      </Button>
                    ) : run.status === "Voided" ? null : (
                      <span className="text-xs text-muted-foreground">{run.cannotVoidReason}</span>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <VoidRunDialog runId={voidRunId} organizationId={organizationId} onClose={() => setVoidRunId(null)} />
    </div>
  );
}
