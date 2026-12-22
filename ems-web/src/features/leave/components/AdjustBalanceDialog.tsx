"use client";

import { useState } from "react";
import { toast } from "sonner";
import { getErrorMessage } from "@/shared/api/http-client";
import { Button } from "@/shared/components/Button";
import { Modal } from "@/shared/components/Modal";
import { Spinner } from "@/shared/components/Spinner";
import { useBalanceAdjustmentMutations, useBalanceAdjustments } from "../hooks/useBalanceAdjustments";
import type { LeaveBalanceAdjustmentItem, LeaveBalanceAdjustments, LeaveType } from "../types/leave.types";
import {
  CONFLICT_MESSAGE,
  formError,
  isConflictError,
  needsNegativeConfirm,
  normaliseReason,
  parseAmount,
  reasonCounter,
  reasonError,
  resultingBalance,
  signedAmount,
  type AdjustmentDirection,
} from "../utils/adjustmentForm";
import { formatBalanceAmount } from "../utils/balanceDisplay";

export type AdjustBalanceTarget = {
  employeeId: number;
  /** The leave type to adjust; null lets the admin pick one (the "Add opening balance" button). */
  leaveTypeId: number | null;
  /** Which choice to start with. */
  kind: "Adjustment" | "ManualOpening";
};

export type AdjustBalanceDialogProps = {
  target: AdjustBalanceTarget | null;
  /** The organisation's active leave types, for the picker (by name only). */
  leaveTypes: LeaveType[];
  onClose: () => void;
};

/**
 * B19: add an opening balance or adjust a balance, with a written reason the employee can see, and reverse earlier
 * manual changes. The server decides every rule; the form only keeps Save disabled while it would always be refused.
 * No id is ever shown.
 */
export function AdjustBalanceDialog({ target, leaveTypes, onClose }: AdjustBalanceDialogProps) {
  if (!target) return null;
  return (
    <AdjustModal
      key={`${target.employeeId}-${target.leaveTypeId ?? "pick"}-${target.kind}`}
      target={target}
      leaveTypes={leaveTypes}
      onClose={onClose}
    />
  );
}

function AdjustModal({ target, leaveTypes, onClose }: { target: AdjustBalanceTarget; leaveTypes: LeaveType[]; onClose: () => void }) {
  const [leaveTypeId, setLeaveTypeId] = useState<number | null>(target.leaveTypeId);
  const query = useBalanceAdjustments(target.employeeId, leaveTypeId);
  const data = query.data;
  const title = data ? `${data.leaveTypeName} for ${data.employeeName}` : target.kind === "ManualOpening" ? "Add opening balance" : "Adjust balance";

  return (
    <Modal open title={title} onClose={onClose} className="max-w-3xl">
      <div className="space-y-4">
        {target.leaveTypeId == null ? (
          <label className="block">
            <span className="text-xs font-medium text-muted-foreground">Leave type</span>
            <select
              className="mt-1 w-full rounded-lg border border-input bg-background px-3 py-2 text-sm dark:bg-card"
              value={leaveTypeId == null ? "" : String(leaveTypeId)}
              onChange={(e) => setLeaveTypeId(e.target.value ? Number(e.target.value) : null)}
            >
              <option value="">Choose a leave type</option>
              {leaveTypes
                .filter((t) => t.isActive)
                .map((t) => (
                  <option key={t.id} value={String(t.id)}>
                    {t.name}
                  </option>
                ))}
            </select>
          </label>
        ) : null}

        {leaveTypeId == null ? null : query.isLoading ? (
          <div className="flex justify-center py-10">
            <Spinner />
          </div>
        ) : query.isError ? (
          <p className="rounded-lg border border-border bg-muted/30 px-4 py-3 text-sm text-foreground" role="alert">
            {getErrorMessage(query.error)}
          </p>
        ) : data ? (
          <AdjustBody
            key={leaveTypeId}
            data={data}
            employeeId={target.employeeId}
            leaveTypeId={leaveTypeId}
            initialKind={target.kind}
            onRefetch={() => void query.refetch()}
          />
        ) : null}
      </div>
    </Modal>
  );
}

function AdjustBody({
  data,
  employeeId,
  leaveTypeId,
  initialKind,
  onRefetch,
}: {
  data: LeaveBalanceAdjustments;
  employeeId: number;
  leaveTypeId: number;
  initialKind: "Adjustment" | "ManualOpening";
  onRefetch: () => void;
}) {
  const startKind = initialKind === "ManualOpening" && data.canAddOpening ? "ManualOpening" : data.canChange ? "Adjustment" : initialKind;
  const [kind, setKind] = useState<"Adjustment" | "ManualOpening">(startKind);
  const [direction, setDirection] = useState<AdjustmentDirection>("add");
  const [amountText, setAmountText] = useState("");
  const [date, setDate] = useState(data.latestDate);
  const [reason, setReason] = useState("");
  const [allowNegative, setAllowNegative] = useState(false);
  const [serverError, setServerError] = useState<string | null>(null);
  const [reverseItem, setReverseItem] = useState<LeaveBalanceAdjustmentItem | null>(null);
  const { addOpening, addAdjustment, reverse } = useBalanceAdjustmentMutations(employeeId);

  const allowed = kind === "ManualOpening" ? data.canAddOpening : data.canChange;
  const blockedReason = kind === "ManualOpening" ? data.cannotAddOpeningReason : data.cannotChangeReason;
  const parsed = parseAmount(amountText, data.unitLabel);
  const signed = "value" in parsed ? signedAmount(direction, parsed.value) : 0;
  const after = resultingBalance(data.currentBalance, signed);
  const negative = "value" in parsed && needsNegativeConfirm(after);
  const problem = formError({
    reason,
    amountText,
    unitLabel: data.unitLabel,
    direction,
    date,
    earliest: data.earliestDate,
    latest: data.latestDate,
    currentBalance: data.currentBalance,
    allowNegative,
  });
  const saving = addOpening.isPending || addAdjustment.isPending;

  const save = async () => {
    setServerError(null);
    const payload = { amount: signed, effectiveDate: date, reason: normaliseReason(reason), allowNegativeBalance: allowNegative };
    try {
      const result =
        kind === "ManualOpening"
          ? await addOpening.mutateAsync({ leaveTypeId, payload })
          : await addAdjustment.mutateAsync({ leaveTypeId, payload });
      toast.success(result.message);
      setAmountText("");
      setReason("");
      setAllowNegative(false);
    } catch (e) {
      if (isConflictError(e)) {
        setServerError(CONFLICT_MESSAGE);
        onRefetch();
      } else {
        setServerError(getErrorMessage(e));
      }
    }
  };

  return (
    <div className="space-y-5">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <p className="text-xs text-muted-foreground">Current balance</p>
          <p className="text-2xl font-semibold tabular-nums text-foreground">{data.currentBalanceText}</p>
        </div>
        <p className="text-sm text-muted-foreground">Leave year {data.leaveYearLabel}</p>
      </div>

      <fieldset className="space-y-3 rounded-xl border border-border p-4">
        <legend className="px-1 text-sm font-medium text-foreground">Change</legend>
        <div className="flex flex-wrap gap-4 text-sm">
          <label className="flex items-center gap-2">
            <input type="radio" name="b19-kind" checked={kind === "Adjustment"} onChange={() => setKind("Adjustment")} />
            Adjustment
          </label>
          <label className={`flex items-center gap-2 ${data.canAddOpening ? "" : "text-muted-foreground"}`}>
            <input
              type="radio"
              name="b19-kind"
              checked={kind === "ManualOpening"}
              disabled={!data.canAddOpening}
              onChange={() => setKind("ManualOpening")}
            />
            Opening balance
          </label>
        </div>
        {!allowed && blockedReason ? (
          <p className="text-sm text-muted-foreground" role="status">
            {blockedReason}
          </p>
        ) : null}

        {kind === "Adjustment" ? (
          <div className="flex gap-4 text-sm">
            <label className="flex items-center gap-2">
              <input type="radio" name="b19-direction" checked={direction === "add"} onChange={() => setDirection("add")} />
              Add
            </label>
            <label className="flex items-center gap-2">
              <input type="radio" name="b19-direction" checked={direction === "remove"} onChange={() => setDirection("remove")} />
              Remove
            </label>
          </div>
        ) : (
          <label className="flex items-center gap-2 text-sm">
            <input
              type="checkbox"
              checked={direction === "remove"}
              onChange={(e) => setDirection(e.target.checked ? "remove" : "add")}
            />
            This is leave owed (negative)
          </label>
        )}

        <div className="grid gap-4 md:grid-cols-2">
          <label className="block">
            <span className="text-xs font-medium text-muted-foreground">Amount ({data.unitLabel})</span>
            <input
              inputMode="decimal"
              value={amountText}
              onChange={(e) => setAmountText(e.target.value)}
              className="mt-1 w-full rounded-lg border border-input px-3 py-2 text-sm dark:bg-card"
              placeholder="7.60"
            />
          </label>
          <label className="block">
            <span className="text-xs font-medium text-muted-foreground">Effective date</span>
            <input
              type="date"
              min={data.earliestDate}
              max={data.latestDate}
              value={date}
              onChange={(e) => setDate(e.target.value)}
              className="mt-1 w-full rounded-lg border border-input px-3 py-2 text-sm dark:bg-card"
            />
          </label>
        </div>

        <label className="block">
          <span className="text-xs font-medium text-muted-foreground">Reason</span>
          <textarea
            value={reason}
            onChange={(e) => setReason(e.target.value)}
            maxLength={600}
            className="mt-1 min-h-20 w-full rounded-lg border border-input px-3 py-2 text-sm dark:bg-card"
          />
          <span className="mt-1 flex justify-between text-xs text-muted-foreground">
            <span>The employee can see this reason.</span>
            <span>{reasonCounter(reason)}</span>
          </span>
        </label>

        {"value" in parsed ? (
          <p className="text-sm text-foreground" role="status">
            Balance now {data.currentBalanceText} → after {formatBalanceAmount(after, data.unitLabel)}
          </p>
        ) : null}

        {negative ? (
          <label className="flex items-center gap-2 text-sm">
            <input type="checkbox" checked={allowNegative} onChange={(e) => setAllowNegative(e.target.checked)} />
            Allow a negative balance ({formatBalanceAmount(after, data.unitLabel)})
          </label>
        ) : null}

        {problem && (amountText || reason) ? <p className="text-xs text-muted-foreground">{problem}</p> : null}
        {serverError ? (
          <p className="text-sm text-error-600" role="alert">
            {serverError}
          </p>
        ) : null}

        <div className="flex justify-end">
          <Button type="button" onClick={() => void save()} disabled={!allowed || problem !== null} loading={saving}>
            Save
          </Button>
        </div>
      </fieldset>

      <ManualChangesList
        items={data.items}
        reverseItem={reverseItem}
        onReverse={setReverseItem}
        onCancelReverse={() => setReverseItem(null)}
        currentBalance={data.currentBalance}
        unitLabel={data.unitLabel}
        pending={reverse.isPending}
        onConfirmReverse={async (item, reverseReason, allowNegativeReverse) => {
          try {
            const result = await reverse.mutateAsync({
              entryId: item.entryId,
              leaveTypeId,
              payload: { reason: normaliseReason(reverseReason), allowNegativeBalance: allowNegativeReverse },
            });
            toast.success(result.message);
            setReverseItem(null);
          } catch (e) {
            if (isConflictError(e)) {
              toast.error(CONFLICT_MESSAGE);
              onRefetch();
            } else {
              toast.error(getErrorMessage(e));
            }
          }
        }}
      />
    </div>
  );
}

function ManualChangesList({
  items,
  reverseItem,
  onReverse,
  onCancelReverse,
  onConfirmReverse,
  currentBalance,
  unitLabel,
  pending,
}: {
  items: LeaveBalanceAdjustmentItem[];
  reverseItem: LeaveBalanceAdjustmentItem | null;
  onReverse: (item: LeaveBalanceAdjustmentItem) => void;
  onCancelReverse: () => void;
  onConfirmReverse: (item: LeaveBalanceAdjustmentItem, reason: string, allowNegative: boolean) => Promise<void>;
  currentBalance: number;
  unitLabel: string;
  pending: boolean;
}) {
  return (
    <section className="space-y-2" aria-labelledby="b19-manual-changes">
      <h3 id="b19-manual-changes" className="text-sm font-semibold text-foreground">
        Changes made by leave administrators
      </h3>
      {items.length === 0 ? (
        <p className="text-sm text-muted-foreground">No manual changes yet.</p>
      ) : (
        <ul className="divide-y divide-border rounded-xl border border-border">
          {items.map((item, index) => (
            <li key={`${item.date}-${index}`} className="space-y-2 px-4 py-3 text-sm">
              <div className="flex flex-wrap items-start justify-between gap-2">
                <div>
                  <span className="block text-xs font-medium uppercase tracking-wide text-muted-foreground">
                    {item.label} · {item.dateText}
                  </span>
                  {item.reason ? <span className="block">Reason: {item.reason}</span> : null}
                  <span className="block text-xs text-muted-foreground">
                    {item.recordedByName ?? "A leave administrator"} · {item.recordedAtText}
                  </span>
                </div>
                <div className="text-right">
                  <span className="block tabular-nums">{item.amountText}</span>
                  {item.isReversed ? (
                    <span className="block text-xs text-muted-foreground">Reversed on {item.reversedOnText}</span>
                  ) : item.canReverse ? (
                    <Button type="button" size="sm" variant="secondary" onClick={() => onReverse(item)}>
                      Reverse
                    </Button>
                  ) : null}
                </div>
              </div>
              {reverseItem === item ? (
                <ReversePanel
                  item={item}
                  currentBalance={currentBalance}
                  unitLabel={unitLabel}
                  pending={pending}
                  onCancel={onCancelReverse}
                  onConfirm={onConfirmReverse}
                />
              ) : null}
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

function ReversePanel({
  item,
  currentBalance,
  unitLabel,
  pending,
  onCancel,
  onConfirm,
}: {
  item: LeaveBalanceAdjustmentItem;
  currentBalance: number;
  unitLabel: string;
  pending: boolean;
  onCancel: () => void;
  onConfirm: (item: LeaveBalanceAdjustmentItem, reason: string, allowNegative: boolean) => Promise<void>;
}) {
  const [reason, setReason] = useState("");
  const [allowNegative, setAllowNegative] = useState(false);
  const after = resultingBalance(currentBalance, -item.amount);
  const negative = needsNegativeConfirm(after);
  const problem = reasonError(reason) ?? (negative && !allowNegative ? "Tick the box to allow a negative balance." : null);

  return (
    <div className="space-y-2 rounded-lg border border-border bg-muted/20 p-3" role="group" aria-label="Reverse this change">
      <p className="text-sm font-medium text-foreground">Reverse this change ({item.amountText})</p>
      <textarea
        value={reason}
        onChange={(e) => setReason(e.target.value)}
        maxLength={600}
        className="min-h-16 w-full rounded-lg border border-input px-3 py-2 text-sm dark:bg-card"
        aria-label="Reason for the reversal"
      />
      <span className="flex justify-between text-xs text-muted-foreground">
        <span>The employee can see this reason.</span>
        <span>{reasonCounter(reason)}</span>
      </span>
      <p className="text-xs text-muted-foreground">Balance after: {formatBalanceAmount(after, unitLabel)}</p>
      {negative ? (
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" checked={allowNegative} onChange={(e) => setAllowNegative(e.target.checked)} />
          Allow a negative balance ({formatBalanceAmount(after, unitLabel)})
        </label>
      ) : null}
      {problem && reason ? <p className="text-xs text-muted-foreground">{problem}</p> : null}
      <div className="flex justify-end gap-2">
        <Button type="button" size="sm" variant="ghost" onClick={onCancel}>
          Cancel
        </Button>
        <Button
          type="button"
          size="sm"
          variant="danger"
          disabled={problem !== null}
          loading={pending}
          onClick={() => void onConfirm(item, reason, allowNegative)}
        >
          Reverse
        </Button>
      </div>
    </div>
  );
}
