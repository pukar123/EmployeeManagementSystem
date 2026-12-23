"use client";

import Link from "next/link";
import { useId } from "react";
import { useOrganizationContext } from "@/providers/OrganizationProvider";
import { getErrorMessage } from "@/shared/api/http-client";
import { Badge } from "@/shared/components/Badge";
import { Button } from "@/shared/components/Button";
import { PageHeader } from "@/shared/components/PageHeader";
import { Spinner } from "@/shared/components/Spinner";
import { cn } from "@/shared/utils/cn";
import { useComplianceChecks } from "../hooks";
import type { ComplianceCheckResult } from "../types/compliance.types";
import { severityTone, sortChecks } from "../utils/complianceDisplay";
import { isHttpStatus } from "../utils/httpStatus";
import { fixLinkAccessibleName } from "../utils/leaveChangesFilters";

const linkButtonClass =
  "inline-flex items-center justify-center gap-2 rounded-xl px-3 py-1.5 text-xs font-medium transition-all duration-200 focus-visible:outline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";

/**
 * B20: the compliance health check. One card per check, things to look at first. Each card shows the count, why it
 * matters and a Fix link to the screen that fixes it. There is no score, total or percentage, and no names.
 */
export function ComplianceHealthSection() {
  const { organizationId } = useOrganizationContext();
  const checksQuery = useComplianceChecks(organizationId);

  if (checksQuery.isError && isHttpStatus(checksQuery.error, 403)) {
    return <Message text="You don't have access to this page." />;
  }

  if (checksQuery.isError && isHttpStatus(checksQuery.error, 404)) {
    return <Message text="Your organisation is not set up yet, so there is nothing to check." />;
  }

  const data = checksQuery.data;
  const checks = data ? sortChecks(data.checks) : [];

  return (
    <div className="space-y-6">
      <PageHeader
        title="Compliance health check"
        description={data ? `Checked at ${data.checkedAtText}` : "Checks on the data EMS already holds."}
        actions={
          <Button
            type="button"
            variant="secondary"
            loading={checksQuery.isFetching}
            disabled={organizationId == null}
            onClick={() => void checksQuery.refetch()}
          >
            Check again
          </Button>
        }
      />

      {checksQuery.isLoading ? (
        <div className="flex justify-center py-16">
          <Spinner />
        </div>
      ) : checksQuery.isError ? (
        <p className="text-sm text-destructive" role="alert">
          {getErrorMessage(checksQuery.error)}
        </p>
      ) : (
        <div className="grid gap-4 md:grid-cols-2">
          {checks.map((check) => (
            <CheckCard key={check.key} check={check} />
          ))}
        </div>
      )}

      <Link
        href="/compliance/leave-changes"
        className="block rounded-xl border border-border bg-card p-4 shadow-soft transition-colors hover:bg-muted/60"
      >
        <span className="block text-base font-medium text-foreground">Manual leave changes</span>
        <span className="mt-1 block text-sm text-muted-foreground">
          Every opening balance, adjustment, reversal and voided run, with who made it and why.
        </span>
      </Link>
    </div>
  );
}

function CheckCard({ check }: { check: ComplianceCheckResult }) {
  const tone = severityTone(check.severity);
  const couldNotRun = check.status === "CouldNotRun";
  const allClear = check.status === "AllClear";
  const titleId = useId();

  return (
    <article className="flex flex-col gap-3 rounded-xl border border-border bg-card p-4 shadow-soft">
      <div className="flex items-start justify-between gap-3">
        <div className="space-y-1">
          <p className="text-xs font-semibold uppercase tracking-widest text-muted-foreground">{check.area}</p>
          <h2 id={titleId} className="text-base font-medium text-foreground">
            {check.title}
          </h2>
        </div>
        {couldNotRun ? null : <Badge variant={tone.variant}>{tone.label}</Badge>}
      </div>

      {couldNotRun ? (
        <p className="text-sm text-muted-foreground">This check could not run. Try again later.</p>
      ) : (
        <p className={cn("text-3xl font-semibold tabular-nums", allClear ? "text-muted-foreground" : "text-foreground")}>
          {check.countText}
        </p>
      )}

      <p className="text-sm text-muted-foreground">{check.whyItMatters}</p>

      <div>
        <Link
          href={check.fixRoute}
          aria-label={fixLinkAccessibleName(check.fixLabel, check.title)}
          aria-describedby={titleId}
          className={cn(
            linkButtonClass,
            allClear || couldNotRun
              ? "border border-border bg-card text-foreground shadow-soft hover:bg-muted/60"
              : "bg-brand-gradient text-white shadow-brand-glow hover:brightness-110",
          )}
        >
          {check.fixLabel}
        </Link>
      </div>
    </article>
  );
}

function Message({ text }: { text: string }) {
  return (
    <section className="rounded-xl border border-border bg-card p-8 text-center">
      <p className="text-sm text-muted-foreground">{text}</p>
    </section>
  );
}
