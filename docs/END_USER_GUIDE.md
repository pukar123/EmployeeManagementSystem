# Employee Management System — End User Guide

This guide explains how to use the **Employee Management System (EMS)** web application. It covers every feature available today and walks through common day-to-day tasks.

**Audience:** HR staff, operations managers, system administrators, and employees using the self-service portal.

---

## Table of contents

1. [What EMS does](#1-what-ems-does)
2. [Signing in](#2-signing-in)
3. [First-time organization setup](#3-first-time-organization-setup)
4. [Navigation and access](#4-navigation-and-access)
5. [Home dashboard](#5-home-dashboard)
6. [Organization profile](#6-organization-profile)
7. [Employees](#7-employees)
8. [Manager team dashboard](#manager-team-dashboard)
9. [Employee transfers](#8-employee-transfers)
9. [Departments](#9-departments)
10. [Job positions](#10-job-positions)
11. [Sites](#11-sites)
12. [Attendance](#12-attendance)
13. [Leave](#13-leave)
14. [Tasks](#14-tasks)
15. [Shifts](#15-shifts)
16. [User management](#16-user-management)
    - Employee capabilities editor at `/user-management/employee-capabilities`
17. [Employee portal (self-service)](#17-employee-portal-self-service)
18. [Recommended setup order](#18-recommended-setup-order)
19. [Common workflows](#19-common-workflows)
20. [Known limitations](#20-known-limitations)

---

## 1. What EMS does

EMS is a single place to manage your workforce and day-to-day operations:

- **People:** employee records, department and position transfers, employment status
- **Structure:** departments, job positions, work sites, organization branding
- **Operations:** attendance (check-in/out, breaks, reports), leave requests, task assignment
- **Access control:** users, roles, and menu-based permissions
- **Self-service:** a simplified **Employee Portal** for linked employees

The application is designed for **one organization per installation**. All data belongs to that organization.

---

## 2. Signing in

1. Open the EMS web address provided by your administrator (for local development this is typically `http://localhost:3000`).
2. Go to **Login** (`/login`).
3. Enter your **email** and **password**.
4. After signing in, you are taken to the **Home** page or to **organization setup** if no organization exists yet.

### Change your password

- Use **Change password** (`/change-password`) from the user menu in the header.
- **New employees** get an invitation email. Open its link (valid for 24 hours, single use) at `/accept-invitation` and **choose your own password** (12+ characters with upper case, lower case, digit and symbol). There is no temporary password.
- If an administrator **set your password** in **User management → Users**, you are asked to change it at your next sign-in.

### Sign out

- Open the **user menu** (top-right) and choose **Sign out**.

---

## 3. First-time organization setup

Before any other module works, an administrator must create the organization.

1. After login, if no organization exists, you are directed to **Create organization** (`/setup`).
2. Fill in:
   - **Name** and **Code** (required identifiers)
   - **Description** and **Motto** (optional)
   - **Active** status
   - **Logo** (optional image upload)
3. Save. You can update these details later under **Organization** (`/organization/setup`).

Until setup is complete, only **Home** and **Create organization** appear in the sidebar.

---

## 4. Navigation and access

### Sidebar menus

After organization setup, the left sidebar shows the modules your role is allowed to use. Typical menus include:

| Menu | Route | Purpose |
|------|-------|---------|
| Home | `/` | Dashboard and quick links |
| Employees | `/employees` | Employee records |
| My team | `/manager/team` | Manager operational dashboard (direct reports) |
| Departments | `/departments` | Department hierarchy |
| Attendance | `/attendance` | Check-in/out and history |
| ↳ Reports | `/attendance/reports` | Attendance summaries and export |
| ↳ Analytics | `/attendance/analytics` | Punctuality and absenteeism |
| Leave | `/leave` | Submit and view leave requests |
| ↳ Leave Admin | `/leave/admin` | HR overview, manual entry, import |
| ↳ Leave Setting | `/leave/admin/settings` | Configure leave types |
| Tasks | `/tasks` | Assign and track work |
| Task Calendar | `/tasks/calendar` | Calendar view of tasks |
| Shifts | `/shifts` | Schedule employee shifts |
| ↳ Shift Calendar | `/shifts/calendar` | Calendar view of shifts |
| Positions | `/positions` | Job titles and role inheritance |
| Sites | `/sites` | Physical work locations |
| Organization | `/organization/setup` | Company profile and logo |
| ↳ Onboarding | `/organization/onboarding` | Preboarding checklist templates |
| User management | `/user-management` | Users, roles, menu access |

### Global search (⌘K / Ctrl+K)

Use the search field in the top header or press **⌘K** (Mac) / **Ctrl+K** (Windows) to open the command palette. From there you can:

- Jump to any page your role is allowed to see
- Search employees, departments, positions, sites, and tasks
- Run quick actions such as **Add employee**, **Create department**, **Assign task**, or **Schedule shift** when your permissions allow them

Results are grouped by type. If you do not see a module or action, your administrator may need to grant the related menu or capability.

**Employee Transfers** (`/employee-transfers`) is reached from the Employees area; it is not a separate top-level menu item.

### Who sees what

Access is controlled by **roles** and **menu permissions**:

- The built-in **ADMIN** role can see every menu.
- Other roles only see menus granted in **User management → Menu access**.
- Employees with a linked login account can also use the **Employee Portal** (`/employee-portal`).

If you cannot see a module you expect, ask your administrator to check your **role assignments** and **menu access**.

### Theme

Use the **theme toggle** in the header to switch between light and dark mode.

---

## 5. Home dashboard

**Route:** `/`

The home page gives a quick overview:

- **Stat cards** — total employees and departments (click a card to open that module).
- **Quick links** — shortcuts to Positions, Tasks, Attendance, and Leave.
- **Organization link** — create or update organization details if needed.
- **Employee portal** — if your account is linked to an employee record, a link to open the self-service portal.

---

## 6. Organization profile

**Routes:** `/setup` (first create) · `/organization/setup` (edit)

### Create or update

1. Open **Organization** from the sidebar (or **Create organization** from Home).
2. Edit name, code, description, motto, and active flag.
3. **Upload or replace the logo** — the logo appears in the sidebar and header when configured.
4. Save changes.

### Onboarding checklists

**Route:** `/organization/onboarding` (under **Organization** in the sidebar)

1. Open **Organization → Onboarding** (or follow the link from organization settings).
2. Create one or more **templates** with checklist items (documents, equipment, account setup, induction, manager intro).
3. Set **due days from start** and optional priority per item; mark a template as **default** if desired.
4. When creating a **Preboarding** employee, optionally select a template and enable **Generate onboarding tasks**.

---

## 7. Employees

**Routes:** `/employees` (directory), `/employees/{id}` (profile)

Manage your workforce as lifecycle records—not just table rows.

### Directory (`/employees`)

- **Server-backed search** across name, email, employee number, and phone (mixed case and surrounding spaces are trimmed).
- **Filters:** employment status (including Preboarding), department, position, manager, site, and login-link status.
- See the **result count** and **active filter chips**; use **Clear all filters** to reset.
- **Archive view** shows archived employees with **Restore** when retention rules allow.
- **Export CSV** downloads the current filtered set (not only the current page); requires the **Export employee directory** capability.
- **Sortable columns** and **page size** controls are available in the directory header and pagination row.
- Click a name or **View profile** to open `/employees/{id}`.
- Employee numbers (for example `EMP014`) are stable identifiers in the directory—not row indexes.

### Employee capabilities (administrators)

The **Employees** menu controls navigation only. Data access is granted separately under **User management → Employee capabilities**:

| Capability | Allows |
|------------|--------|
| **View employees** | Directory, profiles, history |
| **Manage employees** | Create, edit, lifecycle, transfers, scheduled changes |
| **Employee account access** | Invitations, link user, roles, reactivate login |
| **Export employee directory** | CSV export |

Manage, account access, and export automatically include view.

### Login invitations

From the profile **Access** tab, users with account access can **Send invitation**. The employee receives an email with a single-use link (`/accept-invitation`) that expires in 24 hours. Delivery failures do not show success—the invitation stays pending for retry. **Restore** reopens the employee record only; login remains disabled until **Reactivate login** (active employees with account access).

### Scheduled changes

Future-dated terminations, archives, status changes, and transfers are scheduled from the profile (or via API) and appear under **Upcoming changes**. They apply automatically on the effective date (business timezone, default Australia/Sydney). Pending scheduled changes can be cancelled before they run.

### Employee profile (`/employees/{id}`)

Open any employee directly by URL. The profile has tabs:

| Tab | Contents |
|-----|----------|
| **Overview** | Contact details, **onboarding progress** (when applicable), and key employment summary; **Edit profile** for personal/contact fields only |
| **Employment** | Organization assignment, dates, linked **sites**, onboarding summary; **Transfer** for department, position, or manager changes |
| **History** | Readable timeline (names, effective dates, reasons, who made the change) |
| **Access** | Linked sign-in account status, inherited and direct roles; send login invitation or link an account |
| **Documents** | Upload, download, edit metadata, and delete employee documents (PDF, Word, or images) |

**Lifecycle actions** (on the profile, not in ordinary edit):

| Status | Meaning |
|--------|---------|
| Preboarding | Hired, not yet started |
| Active | Currently employed |
| Inactive | Temporarily not working |
| Terminated | Employment ended (requires effective date and reason) |
| Archived | Hidden from active lists; separate from termination |

Use **Change status**, **Terminate**, **Archive**, and **Restore**—never **Delete**. Archiving does not automatically terminate employment.

**Onboarding progress:** when a preboarding employee was created with an onboarding template, the **Overview** tab shows checklist progress. HR can mark items complete and adjust due dates; completed items use the same task workflow as **Tasks**.

### Add an employee (wizard)

1. Click **Add employee** on the directory.
2. Complete sections: **Personal** → **Employment** → **Organization** → **Review**.
3. Required fields are marked; optional fields include address **location** (geographical record) and work **sites** (assigned separately).
4. For **Preboarding** status, optionally choose an **onboarding template** and enable **Generate onboarding tasks** on the Employment step.
4. If a possible duplicate is found (same email, phone, or name + date of birth), review warnings such as “This email is already used by employee EMP014” before confirming.
5. After creation, choose **View profile**, **Add another employee**, or **Close**. The login invitation is created automatically when the employee is saved and emailed to them; there is no temporary password. Resend it from the profile **Access** tab if needed.

### Edit profile

- Personal and contact fields only on the profile **Edit** action.
- **Employment status** and **department / position / manager** are changed through dedicated lifecycle and **Transfer** actions—not the profile form.

### Terminology

| Term | Meaning |
|------|---------|
| **Sign in / Sign out** | EMS account session |
| **Site** | Work site (many-to-many on the employee) |
| **Address location** | Geographical address record (`location` in forms) |
| **Archive** | Soft-hide a retained record (not delete) |

### Link a sign-in account

From the profile **Access** tab:

1. The **Login invitation** panel shows the invitation that was sent when the employee was created. Use **Send invitation** / **Resend invitation** to email it (again); the employee sets their own password from the link. **Send login invitation** appears only when no account is linked.
2. To link an account that already exists, use **Link existing user**, pick it from the **User account** list (shown by email and user name) and click **Link login**.
3. Confirm **role** changes; inherited roles come from the job position.

### Employee documents

From the profile **Documents** tab (requires **View employees**; upload/edit/delete requires **Manage employees**):

1. Click **Upload document**.
2. Enter **name**, choose **document type** (Contract, Identification, Certificate, Other, or other types configured in the system), optional **issue** and **expiry** dates, and select a **file** (PDF, Word, or image; up to 16 MB).
3. Save. The document appears in the table with file kind, original filename, and dates.
4. Use **Download** to save a copy of the file.
5. Use **Edit** to change name, type, or dates (the file itself cannot be replaced—upload a new document instead).
6. Use **Delete** to remove the document and its stored file.

Expired documents show the expiry date in red when the date is in the past.

---

## Manager team dashboard

**Route:** `/manager/team`

Managers with the **My team** menu permission and a **linked employee profile** can open an operational dashboard for their **direct reports** (employees whose manager is the signed-in user).

### What you see

- **Summary cards** — active team members, pending leave requests, today’s attendance (present, absent, on leave, checked in), overdue tasks, and upcoming scheduled changes.
- **Team table** — searchable, filterable list of direct reports with per-person indicators and links to employee profiles.
- **Quick links** — shortcuts to Attendance, Leave, and Tasks.

### Administrators

Users with the **ADMIN** role can select any manager from a dropdown and view that manager’s team. Non-admin managers always see only their own direct reports; the API enforces this even if a different manager id is supplied.

### Access setup

1. Create or use a **Manager** role under **User management → Roles**.
2. Under **Menu access**, grant **My team** (`/manager/team`) plus any operational menus the manager needs (for example Attendance and Leave).
3. Assign the role to the manager’s user (directly or via their job position).
4. Ensure the manager’s user account is **linked** to their employee record (profile **Access** tab or invitation flow).

Managers without **View employees** capability can still open profiles for **direct reports only** from this dashboard.

---

## 8. Employee transfers

Transfers are recorded from the employee profile **Employment** tab (the former `/employee-transfers` route redirects to the directory).

1. Open the employee profile → **Employment** → **Transfer**.
2. Choose **department**, **position**, or **manager**.
3. Enter effective date and reason; confirm current vs new values.
4. The change appears immediately in **History** with readable names.

You need existing departments and positions before transferring.

---

## 9. Departments

**Route:** `/departments`

Maintain your org chart structure.

### Create a department

1. Click **Add department**.
2. Enter **name**, **code**, optional **parent department** (for hierarchy), and **active** flag.
3. Save.

### Edit, delete, and search

- Update any department from the list.
- Delete departments you no longer need (subject to validation if employees are assigned).
- Use **search** to find departments quickly.

---

## 10. Job positions

**Route:** `/positions`

Define job titles used when creating employees.

### Create a position

1. Click **Add position**.
2. Enter **title**, **code**, **description**, and **active** flag.
3. Save.

### Assign roles to a position

Positions can carry **default roles**. Employees assigned to that position **inherit** those roles automatically.

1. Open a position.
2. Assign one or more **roles**.
3. Save. New and existing employees on that position receive inherited access (unless overridden per employee).

---

## 11. Sites

**Route:** `/sites`

Manage physical or logical work locations.

1. **Add a site** with name, location, description, and active flag.
2. **Edit** or **delete** sites from the list.
3. **Search** to filter sites.

Sites can be linked to employees when editing their profile.

---

## 12. Attendance

**Routes:** `/attendance` · `/attendance/reports` · `/attendance/analytics`

### Daily attendance (`/attendance`)

1. **Select an employee** (HR/admin can work on behalf of any employee).
2. Choose a **date range** for the history table.
3. Use the action cards:
   - **Check in** — starts a work session. GPS coordinates are captured if the browser allows location access.
   - **Check out** — ends the current session.
   - **Start break** / **End break** — track break time within an open session.
   - **Manual entry** — add or correct a record for a specific date and time (administrative use).
4. Review the **summary** (worked minutes, break minutes) and **history table** for the selected period.

If location permission is denied, check-in and check-out still work; coordinates are simply omitted.

### Reports (`/attendance/reports`)

- Filter by **employee**, **department**, **date range**, and grouping (daily / weekly / monthly).
- View **summary cards** and a **trend chart**.
- **Export** the report in the available format for sharing or archiving.

### Analytics (`/attendance/analytics`)

- Review **punctuality** metrics (late arrivals, early departures).
- Review **absenteeism** trends.
- Adjust filters to focus on a team or time period.

---

## 13. Leave

**Routes:** `/leave` · `/leave/admin` · `/leave/admin/settings` · `/employee-portal/leave`

Leave is split between everyday requests, HR administration, and configuration.

> **Approvals:** a request is decided by the employee's **direct manager** on **My team** (`/manager/team`, leave approvals panel) or by a **leave admin**. Nobody can decide their own request. Approving re-checks the balance and deducts it; rejecting needs a reason. Cancelling approved leave gives the balance back. HR can also enter leave manually or via bulk import.

### Configure leave types first (`/leave/admin/settings`)

Before employees request leave:

1. Open **Leave → Leave Setting**.
2. **Add a leave type** — name, unit (**Days** or **Hours**), whether an attachment is required, and active flag.
3. Edit or retire types as policies change.

### Submit a leave request (`/leave`)

1. Open **Leave**.
2. If you manage others’ leave, **select the employee**; otherwise the form applies to your linked employee record.
3. Choose **leave type**, **start date**, **end date**, **amount** (days or hours), and **reason**.
4. Check **available balance** for the selected type before submitting.
5. Submit the request. It appears in your request list with status **Pending** until your manager or a leave admin approves or rejects it.
6. **Cancel** a request from the list if plans change.

### Leave admin (`/leave/admin`)

For HR and administrators:

- **Summary cards** — applied (pending), approved, and who is on leave today.
- **Manual leave entry** — record leave on behalf of any employee.
- **Bulk import** — paste CSV-style lines:
  ```
  employeeId,leaveTypeId,startDate,endDate,amount
  ```
  One row per request. Use employee and leave type IDs from the system.

### Employee portal leave (`/employee-portal/leave`)

Linked employees can view balances, recent requests, and submit or cancel their own leave without the full admin sidebar.

### Why is my balance this number? (B18)

Press **Why this balance?** on the available balance card, or next to a leave type in the **Balances** list on the portal leave page. The dialog lists every recorded change to that balance, oldest first: the date, what happened in plain English (for example "Accrued for 1–31 October 2026 at the monthly rate of 2.92 hours." or "Leave taken from 3 to 4 November 2026, approved by Mia Manager."), the amount and the running balance, which ends at your current balance. Pick another **leave year** to see earlier years; "All entries" shows everything. If the detailed history has not been set up yet, earlier changes appear as one "Not yet itemised" line so the total still matches.

Managers can open the same view for their direct reports from the employee profile's **Leave** tab, and leave admins for any employee (also from **Leave** with the employee picked). Anyone else sees "You don't have access to this employee's leave."

### Adjusting a balance, opening balances and voiding a run (B19)

Leave admins see **Adjust** next to each balance on an employee's **Leave** tab, and **Add opening balance** above the list (never on their own profile: someone else must change your leave). Every change needs a written reason of 10 to 500 characters, which the employee sees in "Why this balance?". Amounts are in the leave type's unit, at most 2 decimal places, up to 365 days or 3,000 hours per change; the date must be in the current leave year and not in the future. A change that would leave the balance below zero needs the "Allow a negative balance" box. An opening balance (leave brought in from outside EMS) is added to the balance, once per leave year. Nothing is ever edited or deleted: a mistake is fixed with **Reverse** in "Changes made by leave administrators", which writes the exact opposite entry.

Full admins also see **Accrual and year-reset runs** on the Leave Admin page. **Void** shows what it would undo (entries, employees, balances that would go below zero), then reverses every entry of the run so the period or leave year can be run again. An accrual can't be voided once its leave year has been reset (void the reset first), and a year reset can't be voided once anything has happened since (correct balances with adjustments instead).


### Compliance health check (B20)

Full admins see **Compliance** in the sidebar (`/compliance`). It lists plain-English checks on the data EMS already holds: employees with no manager, documents expiring within 30 days or already expired, leave types not accrued for the last completed period, leave requests waiting more than 5 days, employees with no login or a disabled or missing login, overdue onboarding tasks, and three checks on manual leave changes (two people adding leave to each other's balances, 20 or more changes by one person in 30 days, and large changes within 7 days). Each check shows a count, one sentence on why it matters and a button that opens the screen to fix it with the same items listed. There is no score. **Check again** works the counts out afresh. The numbers come from the `ComplianceChecks` settings ([compliance check settings](compliance-checks.md)).

**Manual leave changes** (`/compliance/leave-changes`, also full admins only) lists every opening balance, adjustment, reversal and voided run, newest first, with who made it, whose balance, the amount and the full reason. Filter by dates (at most 366 days, in UTC), type, leave type, who made it or the employee. It is read-only and shows the newest 1,000 changes; narrow the dates to see older ones.
---

## 14. Tasks

**Routes:** `/tasks` · `/tasks/calendar`

Assign and track work across the team.

### Create a task

1. Open **Tasks**.
2. Click **Add task** (or equivalent).
3. Set **employee**, **title**, **description**, **start date**, **due date**, and **priority**.
4. Save.

### Manage tasks

- **Table view** (`/tasks`) — sortable list with filters for search text and employee.
- **Calendar view** (`/tasks/calendar`) — see tasks on a calendar.
- **Update status:** Assigned → **In progress** → **Complete**, or mark **Blocked**.
- **Delete** tasks that are no longer needed.

Employees see and update their own tasks in the **Employee Portal** as well.

---

## 15. Shifts

**Routes:** `/shifts` · `/shifts/calendar`

Schedule work blocks for employees. Scheduled shifts appear in the **Employee Portal** schedule and can be started when their status is **Scheduled**.

### Schedule a shift

1. Open **Shifts**.
2. Click **Schedule shift**.
3. Select **employee**, enter **title**, optional **description** and **site**, and set **start** and **end** times.
4. Save. The shift is created with status **Scheduled**.

### Manage shifts

- **Table view** (`/shifts`) — list with filters for search text, employee, status, and date range.
- **Calendar view** (`/shifts/calendar`) — see shifts on a calendar; use employee and status filters above the calendar.
- **Edit** — update title, description, site, times, or status (for example mark **Completed** or **Cancelled**).
- **Delete** — remove shifts that are no longer needed.

If a shift overlaps another non-cancelled shift for the same employee, the app shows a conflict message from the server and does not save the change.

---

## 16. User management

**Routes:** `/user-management/users` · `/user-management/roles` · `/user-management/menu-access`

Administrator-only area for accounts and access control.

### Users

1. Open **User management → Users**.
2. **Create** a user with email, display name, and active flag.
3. **Edit** existing users.
4. **Assign roles** to control what they can access.
5. **Set or reset password** — passwords are never shown after creation; use reset for forgotten credentials.

### Roles

1. Open **Roles**.
2. **Create**, **edit**, or **delete** custom roles (name and description).
3. **System roles** (such as ADMIN) are protected and cannot be edited or deleted.

### Menu access

1. Open **Menu access**.
2. Select a **role**.
3. Use the **tree** of menus — expand branches, check or uncheck items, or use **Select all** / **Clear all** on a branch.
4. Parent menus are included automatically when a child is selected.
5. **Save**. Users with that role will only see granted items in the sidebar.

---

## 17. Employee portal (self-service)

**Routes:** `/employee-portal` · `/employee-portal/leave`

A simplified experience for employees whose login is **linked** to an employee record.

### Portal home

- **Next work** — highlights the upcoming shift or task.
- **Schedule** — interleaved list of shifts and open tasks.
- **Start** — begin the next eligible shift or task (when status allows).
- **Leave summary** — balances and recent requests with a link to **My leave**.

### My leave

Full self-service leave form scoped to the signed-in employee (no employee picker).

### Return to admin app

Use **Main app** in the portal header to go back to `/` (if your role has admin menus).

### Not linked?

If you see a message that your account is not linked to an employee, ask HR to use **Link login** on your employee record in the main **Employees** module.

---

## 18. Recommended setup order

For a new EMS installation, follow this order:

1. **Sign in** as administrator.
2. **Create the organization** (`/setup`).
3. **User management → Roles** — create roles for HR, managers, employees (if not using only ADMIN).
4. **User management → Menu access** — grant each role the menus they need.
5. **Departments**, **Positions**, and **Sites** — build structure before adding people.
6. **Positions → assign roles** — so job titles carry the right access.
7. **Leave → Leave Setting** — add at least one leave type.
8. **Employees** — add staff and **link login** accounts where self-service is needed.
9. **Attendance**, **Tasks**, **Shifts**, and **Leave** — begin daily operations.

---

## 19. Common workflows

### Onboard a new hire

1. Create **department** and **position** if they do not exist.
2. **Add employee** with join date and employment status **Active**.
3. Saving the employee sends the **login invitation** email automatically (resend from the **Access** tab if needed).
4. Assign **roles** (or rely on position-inherited roles).
5. Tell the employee to open the invitation link, **set their password**, sign in and open the **Employee Portal**.

### Move someone to a new team

1. Go to **Employee transfers**.
2. Select the employee.
3. Submit a **department transfer** (and **position transfer** if their title changes) with effective date and reason.
4. Confirm the update in **employee history**.

### Record attendance for someone who forgot to check in

1. Open **Attendance**.
2. Select the employee and date range.
3. Open **Manual entry** and enter check-in/check-out times.
4. Save and verify the history table.

### Grant a manager access to leave and attendance only

1. Create a **Manager** role under **Roles**.
2. Under **Menu access**, grant Home, **My team**, Attendance (and sub-menus if needed), and Leave.
3. Assign the role to the manager’s user (directly or via their job position).

### Import historical leave

1. Open **Leave Admin**.
2. Prepare CSV lines: `employeeId,leaveTypeId,startDate,endDate,amount`.
3. Paste into the import area and run the import.
4. Review summary counts and employee leave lists.

---

## 20. Known limitations

These items are **not** available in the current web UI or set-up:

| Area | Current behavior |
|------|------------------|
| Leave accrual and year reset | No screen and no scheduler; they run through the API only. |
| Email in Docker | SMTP is not set in the Docker set-up, so invitations and password-reset emails are not delivered there. |
| Recruiting / hiring pipeline | No job requisitions, candidates, or offer management. |
| Multi-organization | One organization per installation. |

For technical setup (API URL, Docker, development login), see the [repository README](../README.md) and [ems-web frontend guide](../ems-web/docs/FRONTEND.md).

---

## Document information

| | |
|---|---|
| **Purpose** | End-user working guide for EMS web features |
| **Update when** | New menus, workflows, or portal capabilities ship |
| **Related docs** | [Business perspective](business-perspective.md) · [Architecture](architecture.md) |

*Last updated: December 2026*
