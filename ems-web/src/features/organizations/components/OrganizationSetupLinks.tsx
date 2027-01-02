"use client";

import Link from "next/link";
import { useEmployeeCapabilities } from "@/features/employees/hooks/useEmployeeCapabilities";
import { isConfirmedAdmin, SETUP_PENDING_FOR_NON_ADMIN } from "@/features/organizations/utils/setupAccess";
import { useOrganizationContext } from "@/providers/OrganizationProvider";

const linkClass =
  "inline-flex items-center rounded-xl border border-input bg-background px-4 py-2 text-sm font-medium text-foreground shadow-soft transition hover:border-primary/40 hover:bg-muted/60";

/** Home links to create or update the organisation. Only an admin gets the links (B31); others see plain text. */
export function OrganizationSetupLinks() {
  const { needsSetup, isLoading, isError, currentOrganization } = useOrganizationContext();
  const employeeAccess = useEmployeeCapabilities();

  if (isLoading || isError || employeeAccess.isLoading) {
    return null;
  }

  const isAdmin = isConfirmedAdmin({
    capabilitiesLoading: employeeAccess.isLoading,
    capabilitiesError: employeeAccess.isError,
    isAdmin: employeeAccess.capabilities.isAdmin,
  });

  if (needsSetup) {
    if (!isAdmin) {
      return <p className="mt-4 text-sm text-muted-foreground">{SETUP_PENDING_FOR_NON_ADMIN}</p>;
    }
    return (
      <p className="mt-4">
        <Link href="/setup" className={linkClass}>
          Create organization
        </Link>
        <span className="ml-3 text-sm text-muted-foreground">Required before managing employees and related data.</span>
      </p>
    );
  }

  if (!currentOrganization) {
    return null;
  }

  const current = (
    <>
      Current: <span className="font-medium text-muted-foreground">{currentOrganization.name}</span>
    </>
  );

  if (!isAdmin) {
    return <p className="mt-4 text-sm text-muted-foreground">{current}</p>;
  }

  return (
    <p className="mt-4">
      <Link href="/organization/setup" className={linkClass}>
        Update organization
      </Link>
      <span className="ml-3 text-sm text-muted-foreground">{current}</span>
    </p>
  );
}
