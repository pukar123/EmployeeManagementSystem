"use client";

import Link from "next/link";
import { useId, useMemo, useState, type ReactNode } from "react";
import { useSearchParams } from "next/navigation";
import { useOrganizationContext } from "@/providers/OrganizationProvider";
import { getErrorMessage } from "@/shared/api/http-client";
import { Button } from "@/shared/components/Button";
import { PageHeader } from "@/shared/components/PageHeader";
import { SearchInput } from "@/shared/components/SearchInput";
import { SearchableSelect } from "@/shared/components/SearchableSelect";
import { Spinner } from "@/shared/components/Spinner";
import { useDebouncedValue } from "@/shared/hooks/useDebouncedValue";
import { cn } from "@/shared/utils/cn";
import { useLeaveChangeOptions, useLeaveChanges } from "../hooks";
import type { LeaveChangeKind } from "../types/compliance.types";
import { isHttpStatus } from "../utils/httpStatus";
import {
  LEAVE_CHANGE_KINDS,
  PAGE_SIZES,
  parseLeaveChangesSearch,
  pageWithinCap,
  todayUtc,
  toLeaveChangesQuery,
  validateDateRange,
  withEmployeeSearch,
  type LeaveChangesFilters,
} from "../utils/leaveChangesFilters";

const inputClass =
  "w-full rounded-lg border border-input bg-background px-3 py-2 text-sm text-foreground shadow-sm focus:border-primary/50 focus:outline-none focus:ring-2 focus:ring-primary/20";

/**
 * B20: the read-only "Manual leave changes" view. Rows are numbered (#), never by id; reasons are shown in full to
 * admins only. A Fix link's `days` and `kind` set the first filters.
 */
export function LeaveChangesAuditSection() {
  const { organizationId } = useOrganizationContext();
  const searchParams = useSearchParams();
  const [today] = useState(() => todayUtc());
  const [filters, setFilters] = useState<LeaveChangesFilters>(() => parseLeaveChangesSearch(searchParams, today));
  const [searchText, setSearchText] = useState("");
  const employeeSearch = useDebouncedValue(searchText, 300);
  // Round 2 (Tester O3): when the debounced search changes, go back to page 1 (adjusted during render, no effect).
  const [searchedFor, setSearchedFor] = useState(employeeSearch);
  if (employeeSearch !== searchedFor) {
    setSearchedFor(employeeSearch);
    setFilters((prev) => withEmployeeSearch(prev, employeeSearch));
  }
  const ids = useId();
  const fieldId = (name: string) => `${ids}-${name}`;

  const dateError = validateDateRange(filters.from, filters.to, today);
  const effective = useMemo(() => ({ ...filters, employeeSearch }), [filters, employeeSearch]);

  const query = organizationId != null && dateError === null ? toLeaveChangesQuery(effective, organizationId) : null;

  const changesQuery = useLeaveChanges(query);
  const optionsQuery = useLeaveChangeOptions(organizationId, filters.from, filters.to, dateError === null);

  const update = (patch: Partial<LeaveChangesFilters>) => setFilters((prev) => ({ ...prev, ...patch, page: patch.page ?? 1 }));

  if (changesQuery.isError && isHttpStatus(changesQuery.error, 403)) {
    return <Message text="You don't have access to this page." />;
  }

  if (changesQuery.isError && isHttpStatus(changesQuery.error, 404)) {
    return <Message text="Your organisation is not set up yet, so there are no leave changes." />;
  }

  const data = changesQuery.data;
  const items = data?.items ?? [];
  const totalCount = data?.totalCount ?? 0;
  const pageSize = filters.pageSize;
  const pageCount = Math.max(1, Math.ceil(Math.min(totalCount, 1000) / pageSize));
  const people = optionsQuery.data?.people ?? [];
  const leaveTypes = optionsQuery.data?.leaveTypes ?? [];
  const canGoNext = filters.page < pageCount && pageWithinCap(filters.page + 1, pageSize);

  return (
    <div className="space-y-6">
      <PageHeader
        title="Manual leave changes"
        description="Opening balances, adjustments, reversals and voided runs, newest first. Dates and times are UTC."
        actions={
          <Link href="/compliance" className="text-sm font-medium text-primary hover:underline">
            Back to the compliance health check
          </Link>
        }
      />

      <div className="grid gap-3 rounded-xl border border-border bg-card p-4 shadow-sm sm:grid-cols-2 lg:grid-cols-3">
        <Field label="From" htmlFor={fieldId("from")}>
          <input id={fieldId("from")} type="date" className={inputClass} value={filters.from} max={today} onChange={(e) => update({ from: e.target.value })} />
        </Field>
        <Field label="To" htmlFor={fieldId("to")}>
          <input id={fieldId("to")} type="date" className={inputClass} value={filters.to} max={today} onChange={(e) => update({ to: e.target.value })} />
        </Field>
        <Field label="Type" htmlFor={fieldId("kind")}>
          <select
            id={fieldId("kind")}
            className={inputClass}
            value={filters.kind}
            onChange={(e) => update({ kind: e.target.value as LeaveChangeKind })}
          >
            {LEAVE_CHANGE_KINDS.map((kind) => (
              <option key={kind.value} value={kind.value}>
                {kind.label}
              </option>
            ))}
          </select>
        </Field>
        <Field label="Leave type" htmlFor={fieldId("leave-type")}>
          <select
            id={fieldId("leave-type")}
            className={inputClass}
            value={filters.leaveTypeId ?? ""}
            onChange={(e) => update({ leaveTypeId: e.target.value === "" ? null : Number(e.target.value) })}
          >
            <option value="">All leave types</option>
            {leaveTypes.map((type) => (
              <option key={type.value} value={type.value}>
                {type.label}
              </option>
            ))}
          </select>
        </Field>
        <Field label="Recorded by" htmlFor={fieldId("recorded-by")}>
          <SearchableSelect
            id={fieldId("recorded-by")}
            options={people}
            value={filters.recordedByUserId}
            onChange={(value) => update({ recordedByUserId: value })}
            placeholder="Anyone"
            emptyLabel="Anyone"
          />
        </Field>
        <Field label="Employee" htmlFor={fieldId("employee")}>
          <SearchInput
            id={fieldId("employee")}
            aria-label="Employee"
            value={searchText}
            onChange={(e) => {
              setSearchText(e.target.value);
              setFilters((prev) => ({ ...prev, page: 1 }));
            }}
            placeholder="Name or employee number"
          />
        </Field>
      </div>

      {dateError ? (
        <p className="text-sm text-destructive" role="alert">
          {dateError}
        </p>
      ) : changesQuery.isLoading ? (
        <div className="flex justify-center py-12">
          <Spinner />
        </div>
      ) : changesQuery.isError ? (
        <p className="text-sm text-destructive" role="alert">
          {getErrorMessage(changesQuery.error)}
        </p>
      ) : items.length === 0 ? (
        <p className="rounded-xl border border-border bg-card p-6 text-center text-sm text-muted-foreground">
          No manual leave changes in these dates.
        </p>
      ) : (
        <>
          {data?.isCapped && data.capMessage ? (
            <p className="text-sm text-muted-foreground" role="status">
              {data.capMessage}
            </p>
          ) : null}
          <div className={cn("overflow-x-auto rounded-xl border border-border", changesQuery.isFetching && "opacity-70")}>
            <table className="w-full min-w-[960px] text-left text-sm">
              <caption className="sr-only">Manual leave changes, newest first</caption>
              <thead className="border-b border-border bg-muted/50">
                <tr>
                  {["#", "When", "Recorded by", "Employee", "Leave type", "Change", "Applies to", "Reason", "Note"].map((heading) => (
                    <th key={heading} className="px-3 py-2 font-medium">
                      {heading}
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {items.map((item, index) => (
                  <tr key={`${item.whenText}-${item.kindLabel}-${index}`} className="border-b border-border/60 align-top">
                    <td className="px-3 py-2 tabular-nums">{(filters.page - 1) * pageSize + index + 1}</td>
                    <td className="whitespace-nowrap px-3 py-2">
                      <span className="block">{item.whenText}</span>
                      <span className="block text-xs text-muted-foreground">{item.kindLabel}</span>
                    </td>
                    <td className="px-3 py-2">{item.recordedByName}</td>
                    <td className="px-3 py-2">
                      <span className="block">{item.employeeName}</span>
                      {item.employeeNumber ? <span className="block text-xs text-muted-foreground">{item.employeeNumber}</span> : null}
                    </td>
                    <td className="px-3 py-2">{item.leaveTypeName}</td>
                    <td className="whitespace-nowrap px-3 py-2 tabular-nums">{item.amountText ?? "—"}</td>
                    <td className="px-3 py-2">{item.effectiveDateText}</td>
                    <td className="max-w-xs whitespace-pre-wrap px-3 py-2">{item.reason ?? "—"}</td>
                    <td className="px-3 py-2 text-muted-foreground">{item.note ?? ""}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <div className="flex flex-wrap items-center justify-between gap-3 text-sm">
            <label className="flex items-center gap-2 text-muted-foreground">
              <span>Rows per page</span>
              <select
                className="rounded-lg border border-input bg-background px-2 py-1 text-sm"
                value={pageSize}
                onChange={(e) => update({ pageSize: Number(e.target.value) })}
              >
                {PAGE_SIZES.map((size) => (
                  <option key={size} value={size}>
                    {size}
                  </option>
                ))}
              </select>
            </label>
            <div className="flex items-center gap-2">
              <Button type="button" size="sm" variant="secondary" disabled={filters.page <= 1} onClick={() => update({ page: filters.page - 1 })}>
                Previous
              </Button>
              <span className="tabular-nums text-muted-foreground">
                Page {filters.page} of {pageCount}
              </span>
              <Button type="button" size="sm" variant="secondary" disabled={!canGoNext} onClick={() => update({ page: filters.page + 1 })}>
                Next
              </Button>
            </div>
          </div>
        </>
      )}
    </div>
  );
}

/** Round 2 (review C5): a real <label> tied to its control, so screen readers announce each filter's name. */
function Field({ label, htmlFor, children }: { label: string; htmlFor: string; children: ReactNode }) {
  return (
    <div>
      <label htmlFor={htmlFor} className="mb-1 block text-xs font-medium uppercase tracking-wide text-muted-foreground">
        {label}
      </label>
      {children}
    </div>
  );
}

function Message({ text }: { text: string }) {
  return (
    <section className="rounded-xl border border-border bg-card p-8 text-center">
      <p className="text-sm text-muted-foreground">{text}</p>
    </section>
  );
}
