import type { LucideIcon } from "lucide-react";
import {
  ArrowLeftRight,
  Briefcase,
  Building2,
  CalendarDays,
  Clock3,
  Home,
  ListTodo,
  MapPin,
  PlusCircle,
  Settings,
  UserCircle,
  Users,
} from "lucide-react";

export type EmsNavItem = {
  href: string;
  label: string;
  icon: LucideIcon;
};

/** Routes when organization setup is required (matches AppNav `needsSetup` branch). */
export const emsNavItemsSetup: readonly EmsNavItem[] = [
  { href: "/", label: "Home", icon: Home },
  { href: "/setup", label: "Create organization", icon: PlusCircle },
] as const;

/**
 * The setup-time routes for this user (B31): "Create organization" only for an admin, since only an admin
 * can create the organisation. Pass a confirmed admin flag (false while loading or on error).
 */
export function setupNavItems(isAdmin: boolean): readonly EmsNavItem[] {
  return isAdmin ? emsNavItemsSetup : emsNavItemsSetup.filter((item) => item.href !== "/setup");
}

/** Main app routes when organization exists (matches AppNav `mainLinks` + Organization). */
export const emsNavItemsMain: readonly EmsNavItem[] = [
  { href: "/", label: "Home", icon: Home },
  /** Shown only during setup fallback nav; main shell uses API menus. Portal CTA on home uses eligibility. */
  { href: "/employee-portal", label: "Employee portal", icon: UserCircle },
  { href: "/employees", label: "Employees", icon: Users },
  { href: "/employee-transfers", label: "Transfers", icon: ArrowLeftRight },
  { href: "/departments", label: "Departments", icon: Building2 },
  { href: "/attendance", label: "Attendance", icon: Clock3 },
  { href: "/leave", label: "Leave", icon: CalendarDays },
  { href: "/tasks", label: "Tasks", icon: ListTodo },
  { href: "/tasks/calendar", label: "Task Calendar", icon: CalendarDays },
  { href: "/positions", label: "Positions", icon: Briefcase },
  { href: "/sites", label: "Sites", icon: MapPin },
  { href: "/organization/setup", label: "Organization", icon: Settings },
] as const;

export function getEmsNavItems(needsSetup: boolean, isAdmin: boolean): readonly EmsNavItem[] {
  return needsSetup ? setupNavItems(isAdmin) : emsNavItemsMain;
}

export function isNavActive(pathname: string, href: string): boolean {
  if (href === "/") return pathname === "/";
  return pathname === href || pathname.startsWith(`${href}/`);
}
