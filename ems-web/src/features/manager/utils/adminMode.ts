import type { EmployeeAccessCapabilities } from "@/features/employees/services/employeeAccessApi";

/**
 * B30: whether the My team page starts in admin mode (pick any manager). It follows the server's one admin rule
 * (`isAdmin` from /api/employee-access/me), never a guess from the four employees.* capabilities: an HR user who holds
 * all four is not an admin, and the server would refuse them the manager picker.
 */
export function startsInAdminMode(capabilities: EmployeeAccessCapabilities | null | undefined): boolean {
  return capabilities?.isAdmin === true;
}
