"use client";

import { useState } from "react";
import { Spinner } from "@/shared/components/Spinner";
import { Button } from "@/shared/components/Button";
import { useLeaveBalances } from "../hooks/useLeaveBalances";
import { useLeaveTypes } from "../hooks/useLeaveTypes";
import type { LeaveBalanceExplanationTarget } from "../types/leave.types";
import { balanceCardTitle, explanationErrorMessage, formatBalanceAmount } from "../utils/balanceDisplay";
import { AdjustBalanceDialog, type AdjustBalanceTarget } from "./AdjustBalanceDialog";
import { BalanceExplanationDialog } from "./BalanceExplanationDialog";

export type EmployeeLeaveBalancesPanelProps = {
  employeeId: number;
  enabled?: boolean;
  /**
   * B19: show "Adjust" and "Add opening balance" (leave admins, never on their own profile; see
   * `canAdjustEmployeeLeave`). The server still decides.
   */
  canAdjust?: boolean;
  /** B19: the employee's organisation, for the opening balance's leave type picker. */
  organizationId?: number | null;
};

/**
 * B18: the employee profile's Leave tab. Lists the employee's balances with "Why this balance?" per row, for the
 * employee, their current manager or a leave admin. The server decides (B06 View rule); a 403 shows the access message.
 */
export function EmployeeLeaveBalancesPanel({
  employeeId,
  enabled = true,
  canAdjust = false,
  organizationId = null,
}: EmployeeLeaveBalancesPanelProps) {
  const balancesQuery = useLeaveBalances(enabled ? employeeId : null);
  const leaveTypesQuery = useLeaveTypes(canAdjust ? organizationId : null);
  const [explainTarget, setExplainTarget] = useState<LeaveBalanceExplanationTarget | null>(null);
  const [adjustTarget, setAdjustTarget] = useState<AdjustBalanceTarget | null>(null);

  if (balancesQuery.isLoading) {
    return (
      <div className="flex justify-center py-10">
        <Spinner />
      </div>
    );
  }

  if (balancesQuery.isError) {
    return (
      <p className="rounded-xl border border-border bg-muted/30 px-4 py-3 text-sm text-foreground" role="alert">
        {explanationErrorMessage(balancesQuery.error)}
      </p>
    );
  }

  const balances = balancesQuery.data ?? [];

  return (
    <section className="space-y-3 rounded-xl border border-border p-6" aria-labelledby="employee-leave-heading">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 id="employee-leave-heading" className="text-base font-semibold text-foreground">
          Leave balances
        </h2>
        {canAdjust ? (
          <Button
            type="button"
            size="sm"
            variant="secondary"
            onClick={() => setAdjustTarget({ employeeId, leaveTypeId: null, kind: "ManualOpening" })}
          >
            Add opening balance
          </Button>
        ) : null}
      </div>
      {balances.length === 0 ? (
        <p className="text-sm text-muted-foreground">No leave balances on file.</p>
      ) : (
        <div className="overflow-x-auto rounded-xl border border-border">
          <table className="w-full min-w-[420px] text-left text-sm">
            <thead className="border-b border-border bg-muted/50">
              <tr>
                <th className="px-4 py-2 font-medium">Leave type</th>
                <th className="px-4 py-2 text-right font-medium">Available</th>
                <th className="px-4 py-2" />
              </tr>
            </thead>
            <tbody>
              {balances.map((b) => (
                <tr key={b.id} className="border-b border-border/60">
                  <td className="px-4 py-2">{balanceCardTitle(b)}</td>
                  <td className="px-4 py-2 text-right tabular-nums">{formatBalanceAmount(b.availableAmount, b.unitLabel)}</td>
                  <td className="space-x-3 whitespace-nowrap px-4 py-2 text-right">
                    {canAdjust ? (
                      <button
                        type="button"
                        className="text-xs font-medium text-primary hover:underline"
                        onClick={() => setAdjustTarget({ employeeId, leaveTypeId: b.leaveTypeId, kind: "Adjustment" })}
                      >
                        Adjust
                      </button>
                    ) : null}
                    <button
                      type="button"
                      className="text-xs font-medium text-primary hover:underline"
                      onClick={() => setExplainTarget({ employeeId, leaveTypeId: b.leaveTypeId })}
                    >
                      Why this balance?
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      <BalanceExplanationDialog target={explainTarget} onClose={() => setExplainTarget(null)} />
      <AdjustBalanceDialog target={adjustTarget} leaveTypes={leaveTypesQuery.data ?? []} onClose={() => setAdjustTarget(null)} />
    </section>
  );
}
