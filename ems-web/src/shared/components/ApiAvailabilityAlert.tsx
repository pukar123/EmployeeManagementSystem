"use client";

import { apiAlertTitle } from "@/shared/api/api-alert-title";
import { getErrorMessage } from "@/shared/api/http-client";

type Props = {
  error: unknown;
  className?: string;
};

/** Renders a dedicated banner for known dual-API failure modes, and "Not allowed" for a 403. */
export function ApiAvailabilityAlert({ error, className }: Props) {
  const message = getErrorMessage(error);
  const title = apiAlertTitle(error);

  return (
    <div
      role="alert"
      className={
        className ??
        "rounded-lg border border-destructive/40 bg-destructive/10 px-4 py-3 text-sm text-destructive"
      }
    >
      <p className="font-medium">{title}</p>
      <p className="mt-1 text-destructive/90">{message}</p>
    </div>
  );
}
