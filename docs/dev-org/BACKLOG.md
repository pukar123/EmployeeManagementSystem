# EMS Build Backlog

Run: 20261115-2230-EMS-strategy · Owner: Product Owner · Created: 2026-11-15
Source: `05-priorities.md` (High priority tier, plus the first competitiveness items). EMS is a personal portfolio project.

## Format rules (for the scheduled agent)
- One task per `## Bxx — Title` heading. Work tasks in ID order; start a task only when every task in its `Depends-on` line is `Done`.
- The `Status:` line is the only line the agent changes. Allowed values: `Todo`, `In progress`, `Done`, `Blocked`.
- When setting `Blocked`, add one line directly below it: `Blocked-reason: <plain-language reason>`. Remove that line when unblocked.
- When setting `Done`, add one line directly below it: `Done-note: <date> <run id or branch>`.
- CEO standing decision (2026-11-15): all gates are approved for scheduled runs, including `Risk: High` tasks. Risk levels are still recorded and reported in the weekly email.
- Every task must leave the build and test check (B01) green.

---

## B01 — Automatic build and test check, and tidy leftovers
Status: Done
Done-note: 2026-11-17 feature/b01-ci-build-check
Risk: Medium
Areas: backend, frontend, ci
Depends-on: none
Sources: C8, C17, C20
Goal: Add a GitHub Actions workflow that, on every push and pull request, builds the .NET solution, runs all .NET tests, and runs the frontend lint, tests and production build. Make it pass: fix any compile errors left by the uncompiled manager leave-approval feature (except migration problems, which are B02), fix the architecture-test breach in the Departments controller by handling the conflict in the service, and remove template leftovers (WeatherForecast, Class1, UnitTest1, the placeholder integration test, the `.csproj.user` file) and add `artifacts/` to `.gitignore`.
Acceptance:
- The workflow runs on push and pull request and shows a green result on the branch.
- All existing .NET tests and architecture tests run and pass; no placeholder tests remain.
- Frontend lint, tests and build pass in the workflow.
- The Departments controller no longer references EF Core; duplicate-name conflicts still return the same response.
- WeatherForecast endpoint no longer exists.
- If the repository is not on GitHub with Actions enabled, set Blocked and say so.

## B02 — Repair and verify the manager leave-approval migration
Status: Done
Done-note: 2026-11-18 feature/b02-leave-approval-migration
Risk: High
Areas: backend, migration
Depends-on: B01
Sources: C17
Goal: The last feature's database migration and model snapshot were written by hand and never compiled. Regenerate or correct them with the EF tools so the migration has its designer file, the snapshot matches the model, and there are no pending model changes. No change to the intended database shape.
Acceptance:
- The migration `AddLeaveRequestDecisionFields` has a matching designer file.
- The EF "pending model changes" check reports none, and is added to the B01 workflow.
- Applying all migrations to an empty database succeeds in the workflow (or locally, with evidence).
- The decision fields (reviewer, reviewed time, rejection reason) are unchanged from the intended design.

## B03 — Integration test harness for "who can do what"
Status: Done
Done-note: 2026-11-19 feature/b03-access-test-harness
Risk: Low
Areas: backend
Depends-on: B01
Sources: C8
Goal: Create real API integration tests that start the API in memory with a test database and sign in as different kinds of users (no role, ordinary employee, manager, admin). Add a simple reusable way to write "this user calling this endpoint gets this result" tests, so every security task after this one adds its own cases. Start with endpoints that are already protected correctly.
Acceptance:
- Tests run in the B01 workflow with no external services needed beyond what the workflow provides.
- Helper lets a test sign in as a user with chosen roles and an optional linked employee.
- At least five cases pass for already-protected endpoints (for example role-key permissions admin-only, an employee reading their own portal).
- A short note in the test project explains how to add a case.

## B04 — Lock role assignment and admin-only setup endpoints
Status: Done
Done-note: 2026-11-20 feature/b04-lock-admin-endpoints
Risk: High
Areas: backend
Depends-on: B03
Sources: C2, C1
Goal: Stop ordinary users changing who is an admin or how the organisation is set up. Require admin access for changing job-position roles, and for creating, changing or deleting organisations, departments, sites, locations, job positions, menus, leave types, leave policy rules, the leave accrual and year-reset runs, and leave imports. Use one named policy per area (for example "organisation admin", "leave admin") that maps to the admin role for now, so finer roles can be added later. Reading lists needed for dropdowns stays open to signed-in users.
Acceptance:
- A non-admin changing a job position's roles gets 403, and no roles are synced to employees.
- A non-admin gets 403 on every create, change and delete action listed above; an admin succeeds.
- Signed-in users can still read departments, positions, locations and leave types used by forms.
- Integration tests cover each controller listed (at least one denied and one allowed case each).

## B05 — Close public self-registration and slow down password guessing
Status: Done
Done-note: 2026-11-21 feature/b05-close-registration
Risk: High
Areas: backend, frontend
Depends-on: B03
Sources: C1, C7
Goal: Turn off anonymous self-registration by default behind a setting, since staff join through invitations. Add rate limiting to the sign-in, registration, refresh, forgot-password and reset-password endpoints, per address and per email, returning a clear "too many attempts, try again shortly" message that the login screen shows.
Acceptance:
- With default settings, the register endpoint returns 404 or 403 and creates no user.
- Invitation acceptance still works.
- Repeated sign-in attempts beyond the limit return 429 with a retry time; the login page shows a friendly message.
- Forgot-password is limited per email so it cannot flood an inbox.
- Integration tests cover registration off, and the rate limit triggering.

## B06 — Fix the Leave permission leak
Status: Done
Done-note: 2026-11-22 feature/b06-leave-permission-leak
Risk: High
Areas: backend
Depends-on: B03
Sources: C5
Goal: Having the ordinary Leave page currently lets staff view balances, create or cancel requests and download medical certificates for any employee. Change the check so only leave admins can act on other employees' leave, managers can see their direct reports' leave (reusing the existing approval scoping), and everyone else can act only on their own.
Acceptance:
- (Reviewer 2026-11-20) The leave approval service treats any role with the `leave.admin` menu as a leave admin while the `LeaveAdmin` policy is admin-only; make both use the same definition.
- An employee with only the Leave page is denied another employee's balances, requests and attachments.
- A leave admin is allowed.
- A manager can view a direct report's requests and balances but not those of someone outside their team.
- Employees still see and manage their own leave as before.
- Unit and integration tests cover all four cases.

## B07 — Make attendance safe
Status: Done
Done-note: 2026-11-23 feature/b07-safe-attendance
Risk: High
Areas: backend, frontend
Depends-on: B03
Sources: C1
Goal: Anyone can currently clock in, clock out or enter manual time for anyone. Self actions (check-in, check-out, breaks) must work out the employee from the signed-in user. Acting for someone else, manual entries and organisation-wide reports and exports need an attendance-admin policy; managers may view their direct reports' attendance. Keep the admin attendance page working for admins.
Acceptance:
- An ordinary employee can check in and out only for themselves, whatever employee ID is sent.
- Manual entries and changes for another employee need attendance admin; others get 403.
- Reports and exports are limited to the caller's own records, their direct reports (managers) or everyone (admins).
- The admin attendance page still works for an admin.
- Integration tests cover self, other-employee, manager and admin cases.

## B08 — Private storage and authorised downloads for documents and leave attachments
Status: Done
Done-note: 2026-11-24 feature/b08-private-file-storage
Risk: High
Areas: backend, frontend
Depends-on: B04
Sources: C3
Goal: Employee documents and leave attachments are stored in the public web folder and can be downloaded without logging in. Move them to a private storage folder set in configuration, serve them only through the existing authorised download endpoints, and stop returning storage paths to the browser (return a download link instead). Include a one-off, repeatable step that moves existing files. The organisation logo stays public.
Acceptance:
- Requesting an old public attachment URL without signing in returns 404.
- Downloads work through the authorised endpoints for permitted users.
- Response models no longer include storage paths.
- A documented, repeatable step moves existing files; running it twice does no harm.
- The attachment storage rule file is updated to separate public and private files.

## B09 — Access checks and paging for documents
Status: Done
Done-note: 2026-11-25 feature/b09-document-access
Risk: High
Areas: backend, frontend
Depends-on: B08
Sources: C1, C16
Goal: Any signed-in user can list or download any employee's documents. Add access checks using the existing employee access rules: employees see their own documents, managers their direct reports', and document admins everyone's. Listing all documents requires admin, and lists are paged.
Acceptance:
- An employee cannot list, download, change or delete another employee's documents (403).
- A manager can view direct reports' documents only.
- An admin can list all documents, with paging.
- The employee profile documents section still works.
- Integration tests cover the four cases.

## B10 — Safe upload rules
Status: Done
Done-note: 2026-11-26 feature/b10-safe-uploads
Risk: High
Areas: backend
Depends-on: B08
Sources: C6
Goal: Uploads currently accept dangerous file types and keep the uploaded file extension. Create one shared upload checker used by documents, leave attachments and the logo: allow only listed types, check the extension, the declared type and the file's actual content signature together, and save with an extension the server chooses. Drop SVG for logos. Downloads are sent as attachments with "do not guess the type" protection.
Acceptance:
- (Reviewer 2026-11-24) User-supplied file names and extensions no longer reach the stored file key or the download Content-Disposition unsanitised; add nosniff on downloads.
- An HTML file renamed or declared as PDF is rejected.
- Valid PDF, Word and image files are accepted and saved with the server's extension.
- SVG logos are rejected; PNG and JPEG are accepted.
- Downloads carry attachment and no-sniff headers.
- Unit tests cover each allowed type and at least three disguised files.

## B11 — Fix the leave-year reset double count
Status: Done
Done-note: 2026-11-27 feature/b11-year-reset-double-count
Risk: High
Areas: backend
Depends-on: B04
Sources: D1
Goal: After a leave-year reset, the carried-forward amount is counted twice, so available leave is doubled. Correct the reset so the carried amount is counted once, matching the available-balance formula, and add tests for reset with and without a carry-forward limit.
Acceptance:
- After a reset, available balance equals the capped carried-forward amount, not twice it.
- The carry-forward limit is respected.
- Unit tests cover: no limit, a limit lower than the balance, and a zero balance.
- A note explains how to check and correct any balances affected in an existing database (no automatic data change).

## B12 — Accrual can run only once per period; protect balances from collisions
Status: Done
Done-note: 2026-11-29 feature/b12-accrual-once-per-period
Risk: High
Areas: backend, migration
Depends-on: B11
Sources: C4, C16
Goal: Each accrual run adds leave again, even for a period already accrued. Record each completed run by organisation, leave type and period, unique per period, so a repeat run adds nothing and says so. Add a concurrency check to leave balances so an approval and an accrual at the same moment cannot overwrite each other. Load balances in one query instead of one per employee.
Acceptance:
- (Reviewer 2026-11-28) Prove the balance clash on SQL Server with the B27 one-shot clash pattern (generalise the interceptor from leave requests to leave balances).
- (Reviewer 2026-11-27) Year resets get the same protection: one recorded run per organisation and leave-year start, so repeating a reset does nothing, using the same clash protection as accrual.
- Running accrual twice for the same period changes balances only once; the second run reports "already accrued".
- Simultaneous updates to the same balance produce a clear conflict, not a lost update.
- New migration adds the run record and the concurrency token; it applies cleanly in the workflow.
- Accrual for a new period still works.
- Unit tests cover first run, repeat run and a concurrency conflict.

## B13 — Account lockout after repeated failed sign-ins
Status: Done
Risk: High
Areas: backend, migration, frontend
Depends-on: B05
Sources: C7
Goal: Add progressive lockout in User Management: after a set number of failed sign-ins, the account is locked for a short, growing period. A successful sign-in or password reset clears the count. The login screen explains the lockout without revealing whether the email exists.
Done-note: 2026-12-01 feature/b13-account-lockout
Acceptance:
- (Reviewer 2026-11-28) The SQL Server fixture can add interceptors to the User Management database as well, if lockout tests need one.
- (Reviewer 2026-11-21) Per-email sign-in and forgot-password limits count only failed attempts, keyed per email and address, so nobody can keep a known user (e.g. the admin) locked out by spamming their email.
- (Reviewer 2026-11-21) Sign-in and forgot-password take the same time whether or not the email exists (dummy password check for unknown users; reset email sent in the background).
- After the configured number of failures, sign-in is refused for the lockout period even with the right password.
- The counter resets after a successful sign-in or password reset.
- The message is the same whether or not the email exists.
- Migration adds the failure count and lockout time to users; it applies cleanly.
- Unit and integration tests cover lockout, expiry and reset.

## B14 — Secrets out of the repository; Docker that works with one command
Status: Done
Risk: High
Areas: backend, docker
Depends-on: B01
Sources: C9, C10, C21
Goal: Remove the committed database password, signing key and default admin password; provide an example settings file and use user secrets or the `.env` file instead. The API refuses to start if the signing key is the example value. Fix the Docker build so it includes every project it needs, use a Docker-specific environment whose seed admin password comes from `.env`, wait for the database to be healthy, keep database ports local-only and put the Mongo admin tool behind an optional profile with a password.
Done-note: 2026-12-02 feature/b14-secrets-and-docker
Acceptance:
- (Reviewer 2026-11-26) Any proxy in front of the API allows request bodies of at least 16 MB; smoke-test a 15 MB document upload through the Next.js rewrites.
- (Reviewer 2026-11-24) If the container runs as non-root, the image creates and owns the private-files volume folder; document backing up the `ems-private-files` volume; add a logo volume; log a warning at start-up in Production if old public files exist and the move step is off.
- No real secrets remain in tracked settings files; an example file documents each value.
- The API refuses to start with the example signing key.
- `docker compose up` from a clean clone with a filled-in `.env` builds and starts the API and web app.
- No known default admin password is used in the Docker path.
- The workflow builds the Docker images.

## B15 — Frontend security upgrades and automatic scanning
Status: Done
Risk: Medium
Areas: frontend, ci
Depends-on: B01
Sources: C15, C10
Goal: Upgrade the vulnerable direct frontend packages (Next.js, axios, zod), move build-only tools (shadcn CLI, SVG loader) to development dependencies, turn on Dependabot for npm, NuGet and GitHub Actions, and add a secret scan (Gitleaks) to the workflow.
Done-note: 2026-12-03 feature/b15-frontend-security
Acceptance:
- (Reviewer 2026-12-02) Pin the Docker base and service images (SQL Server, Mongo, Mongo Express, .NET, Node) to digests.
- (Reviewer 2026-11-26) Downloads and logo files also send a `Content-Security-Policy: sandbox` header.
- The production dependency audit shows no critical or high issues in direct packages (any remaining are listed with a reason).
- Frontend lint, tests and build still pass.
- Dependabot configuration is present for npm, NuGet and Actions.
- The secret scan runs in the workflow and passes.

## B16 — Honest docs and README refresh
Status: Done
Risk: Low
Areas: docs, frontend
Depends-on: B14
Sources: C11, C13, C19, C23, D5, D7
Goal: Bring the docs in line with the code. Rewrite the top of the README as a clear summary of a personal portfolio project, with a feature list, "run in a few minutes" using the fixed Docker setup, a build-status badge, and a short "design decisions" section that honestly explains trade-offs (including EF Core in the application layer). Align the coding rules, DEV-ORG version line and leave docs; remove Redis from the stack claims; mark retired documents as historical; check and correct the first-password description. Fix the two screens that show raw IDs to show names.
Done-note: 2026-12-04 feature/b16-docs-refresh
Acceptance:
- (Reviewer 2026-12-02) Check the dotnet ef commands in README/CONTRIBUTING against the B14 design-time factories, and bring the stand-alone UM Host docs and settings up to date (it is not used by Docker any more).
- (Reviewer 2026-11-24) Refresh docs/dev-org/02-system-inventory.md for private storage and the changes since B01.
- README states it is a personal portfolio project and matches the current single-host design.
- No document claims Redis is used; DEV-ORG shows net9.0.
- Leave docs no longer say approval is deferred.
- The first-password description matches the code.
- Transfer forms show the current department or position name, or "Not assigned".
- Placeholders are left for screenshots for the CEO to add.

## B17 — Leave ledger foundation
Status: Done
Risk: High
Areas: backend, migration
Depends-on: B12
Sources: Idea 8, C4, D1
Goal: Record every change to a leave balance as a dated entry: opening balance, accrual for a period, leave taken on approval, refund on cancellation, carry-forward and reset. Each entry says what caused it and the rule and inputs used. For now the stored balance is kept and updated alongside the entries, and a check confirms both agree. Existing balances get a single "opening" entry so the history starts from today.
Done-note: 2026-12-20 feature/b17-leave-ledger
Acceptance:
- (Reviewer 2026-11-29) Employees hired or reactivated after a period has been accrued get that period (prorated) on their own, instead of missing it because the run record is per leave type.
- (Reviewer 2026-11-27) A year reset is recorded as a carry-forward entry (not an opening entry), leave above the cap or a deficit is recorded as a "forfeit" entry, and the backfill flags any balance that still looks doubled (see docs/leave-year-reset-correction.md).
- Approval, cancellation, accrual and year reset each write a ledger entry in the same save as the balance change.
- The sum of entries equals the stored balance for every employee and leave type; a check reports any difference.
- A repeatable backfill creates opening entries for existing balances and does nothing if run twice.
- Migration applies cleanly in the workflow.
- Unit tests cover each entry type.

## B18 — "Why is my balance this number?" view
Status: Done
Risk: Medium
Areas: backend, frontend
Depends-on: B17
Sources: Idea 8
Goal: Show employees, their managers and leave admins a plain-English list of the entries that make up a leave balance, for example "+2.92 hours accrued for 1–31 October at 38 hours a week". Employees see only their own; access follows the B06 rules.
Done-note: 2026-12-22 feature/b18-balance-explainer
Acceptance:
- (Reviewer 2026-11-27) The portal balance card shows the leave type name, not "Leave type #id".
- The employee portal leave page has a "Why this balance?" view per leave type.
- Each line shows date, plain-English description and amount, with a running total that matches the balance.
- Managers and leave admins can open it from the employee's leave details; others get 403.
- No raw IDs are shown.
- Tests cover access rules and the running total.

## B19 — Balance adjustments and opening balances with reasons
Status: Done
Risk: High
Areas: backend, frontend
Depends-on: B18
Sources: Idea 8, inventory 1.7 gap
Goal: Today a balance can only change through accrual runs. Let leave admins set an opening balance or make an adjustment, always with a written reason, recorded as a ledger entry and in the audit trail. Adjustments cannot be edited or deleted; a mistake is fixed with a reversing adjustment.
Done-note: 2026-12-23 feature/b19-balance-adjustments
Acceptance:
- (Reviewer 2026-11-29) Admins can void a wrong accrual or reset run with a reason, so the period can be run again correctly.
- Leave admins can add an opening balance or adjustment with a required reason; others get 403.
- The entry appears in the "Why this balance?" view with the reason.
- Entries cannot be edited or deleted; a reversal entry is offered instead.
- The audit trail records who made the adjustment.
- Unit and integration tests cover permission, required reason and reversal.

## B20 — Compliance health check, first set of checks
Status: Done
Risk: High
Areas: backend, frontend
Depends-on: B12
Sources: Idea 7
Goal: Add an admin page listing plain-English checks using data EMS already holds, each with a count, a short "why this matters" note and a link to fix it. First set: employees with no manager, documents expiring within 30 days, leave accrual not run for the last completed period, leave requests pending more than 5 days, employees with no linked login, and overdue onboarding tasks. Read-only, no score.
Done-note: 2026-12-24 feature/b20-compliance-health-check
Acceptance:
- (Reviewer 2026-12-23, B19) Flag unusual manual balance changes: two leave admins adjusting each other's balances, many adjustments by one person, or large totals in a short time; and give admins a simple audit view of adjustments and run voids.
- Only admins can open the page (403 for others).
- Each check shows a count and links to the screen that fixes it.
- Each check has a one-sentence explanation in plain English.
- Counts are correct against seeded test data (unit tests per check).
- Adding a new check needs only one new class plus its registration.

## B21 — Upgrade from .NET 9 to .NET 10 (LTS)
Status: Done
Risk: High
Areas: backend, ci, docker
Depends-on: B02
Sources: Reviewer 2026-11-17 (B01 review)
Goal: .NET 9 left Microsoft support on 10 November 2026, so EMS no longer gets security fixes. Move every project, the CI workflow and the Dockerfiles to .NET 10 (the current long-term-support release), update packages that must move with it (EF Core, ASP.NET Core), and keep every test green.
Done-note: 2026-12-26 feature/b21-dotnet10
Acceptance:
- All projects target net10.0; CI uses the .NET 10 SDK and passes.
- EF Core and ASP.NET Core packages are on matching 10.x versions; no pending model changes.
- Dockerfiles use .NET 10 images.
- Docs that name the .NET version are updated.

## B22 — Move the frontend and CI from Node 20 to a supported Node version
Status: Done
Risk: Medium
Areas: frontend, ci, docker
Depends-on: B01
Sources: Reviewer 2026-11-17 (B01 review)
Goal: Node 20 reached end of life in April 2026. Move CI, the ems-web Dockerfile, the package.json engines field and CONTRIBUTING.md to Node 22 or 24 LTS, keeping lint, tests and build green.
Done-note: 2026-12-27 feature/b22-node-upgrade (no vitest 5 Dependabot PR existed to close: Dependabot has never run, see RUN-LOG)
Acceptance:
- (Tester 2026-12-22) The full npm audit shows 7 dev/test-only issues (2 critical: vitest, tinypool; 5 moderate: @vitest/mocker, css-what, css-select, svgo, semver); the production audit is still 0. Upgrading vitest to 5.x clears most of them.
- (Reviewer 2026-12-03) Also move to vitest 5 (clears the dev-only tinypool critical left by B15), update the pinned node image digest and the Dependabot ignore on Node majors, and close the vitest 5 Dependabot PR this unblocks. Suggested next: the production web image still runs Node 20 (end of life).
- CI runs the frontend on the new Node version and passes.
- ems-web Dockerfile and `engines` match it.
- CONTRIBUTING.md names the new version.

## B23 — CI check that every migration has its Designer file
Status: Done
Risk: Low
Areas: ci, migration
Depends-on: B02
Sources: Reviewer 2026-11-18 (B02 review)
Goal: EF Core silently skips a migration that has no Designer file or no `[Migration]` attribute, and the current migration-history check counts those same attributes, so CI would not catch the exact mistake B02 fixed. Add a CI step that fails, with a clear annotation, if any migration `.cs` file has no matching `.Designer.cs` with a `[Migration]` attribute.
Done-note: 2026-12-28 feature/b23-designer-check (proved on probe/b23-designer-check)
Acceptance:
- CI fails with an annotation naming the file when a migration has no Designer or no attribute (proved on a throwaway branch).
- CI passes on development as it stands.

## B24 — Keep the EF tools version in one place
Status: Done
Risk: Low
Areas: ci, backend
Depends-on: B02
Sources: Reviewer 2026-11-18 (B02 review)
Goal: The dotnet-ef version is set separately in the CI workflow from the SDK and about 20 EF package references, so the .NET 10 upgrade (B21) could leave them out of step. Add a local tool manifest (`.config/dotnet-tools.json`) used by CI and developers, and note in B21 that the SDK, EF packages and tool manifest move together.
Done-note: 2026-12-29 feature/b24-ef-tool-manifest (SQL Server image line was already met in B15/B17)
Acceptance:
- (Reviewer 2026-12-26, B21) global.json is now committed (10.0.100, latestFeature); add the dotnet-ef local tool manifest at the same version as the EF packages (10.0.16) and point the docs and CI at it.
- (Reviewer 2026-12-04, B16) The README and CONTRIBUTING say how to install dotnet-ef (the local tool manifest from this task).
- (Reviewer 2026-11-28) Pin the SQL Server image tag (currently 2022-latest) in both CI jobs.
- CI restores dotnet-ef from the tool manifest, not a hard-coded global install, and stays green.
- README explains `dotnet tool restore`.

## B25 — Fix the web-access (CORS) settings so EMS starts outside Development
Status: Done
Risk: High
Areas: backend, docker
Depends-on: B03
Sources: Developer, Tester and Reviewer 2026-11-19 (B03)
Goal: Program.cs reads the allowed web origins from the wrong setting name (`Cors` as a list) while appsettings and docker-compose use `Cors:AllowedOrigins`. Outside Development no origins are found and the API stops at start-up, so the Production Docker image cannot run, and docker-compose's `EMS_CORS_ORIGIN_*` values are ignored. Read the origins from `Cors:AllowedOrigins` (as the User Management host does), keep the "no origins outside Development = refuse to start" safety rule, and remove the test-only `Cors:0` workaround from the integration test host.
Done-note: 2026-12-02 feature/b14-secrets-and-docker (folded into B14)
Acceptance:
- An integration test starts the API as Production with `Cors:AllowedOrigins` set and it starts; with none set it still refuses to start.
- docker-compose origin variables are honoured.
- The test-only `Cors:0` setting is gone and all tests stay green.

## B26 — Test harness: request bodies and a temporary file area
Status: Done
Risk: Low
Areas: backend
Depends-on: B03
Sources: Reviewer 2026-11-19 (B03 review)
Goal: The "who can do what" tests can only send requests without a body, and the test API writes into the source tree's `EMS.API/wwwroot`. Add support for JSON and file-upload bodies in access cases, and point the test API at a temporary folder that is cleaned up, before the document and upload tasks (B08–B10). If B04 already adds body support, only the file area remains.
Done-note: 2026-12-30 feature/b26-harness-uploads (JSON bodies and temporary folders were already in place; added upload bodies)
Acceptance:
- (2026-11-24) The temporary file area part was delivered in B08 (each test factory gets temporary web and private folders); only request-body extras remain if any.
- An access case can send a JSON body and a file upload.
- Tests never write inside the repository folders.

## B27 — Optional SQL Server test database for checks InMemory can't make
Status: Done
Done-note: 2026-11-28 feature/b27-sqlserver-test-fixture
Risk: Low
Areas: backend, ci
Depends-on: B03
Sources: Reviewer 2026-11-19 (B03 review)
Goal: The in-memory test database ignores case-insensitive matching, foreign keys and the clash protection (row versions), so tests of sign-in lockout, accrual and balance protection could pass falsely. Add an opt-in fixture that runs selected integration tests against the SQL Server container in CI, and list the InMemory limits in the test README. Should be done before B12.
Acceptance:
- (Reviewer 2026-11-25) Include a SQL Server test that editing a document without changing its owner does not break the unique employee-document link index.
- Tests marked for SQL Server run in CI against a real SQL Server and pass.
- A test proves a concurrent update is rejected on SQL Server.
- README lists the InMemory limits and when to use the SQL Server fixture.

## B28 — Only admins can grant roles (close the remaining self-promotion routes)
Status: Done
Risk: High
Areas: backend
Depends-on: B04
Sources: Reviewer 2026-11-20 (B04 review)
Goal: B04 locked job-position roles, but a user with the ordinary `employees.access` capability can still give anyone, including themselves, the ADMIN role through `PUT employees/{id}/roles/direct-overrides` and `PUT employees/{id}/linked-user/roles`, and a user with `employees.manage` can transfer themselves into a position that grants ADMIN. Add an admin-only guard in the services that grant or change roles (direct overrides, linked-user roles, and position changes that would add ADMIN), so the rule holds however the request arrives.
Done-note: 2026-12-31 feature/b28-admin-only-role-grants (7 routes plus scheduled changes re-checked when they apply)
Acceptance:
- (Reviewer 2026-11-22) A non-admin cannot grant any role that carries the `leave.admin` menu (or other admin-level menus) through these routes either — since B06 such a role unlocks all leave, medical certificates, accrual and year reset.
- A non-admin with `employees.access` gets 403 when granting ADMIN via direct overrides or linked-user roles; nothing changes.
- A non-admin with `employees.manage` cannot move anyone (including themselves) into a position that grants ADMIN.
- Admins can still do all three; "who can do what" tests cover each route.

## B29 — Stop the site staff list leaking personal details
Status: Done
Risk: High
Areas: backend
Depends-on: B04
Sources: Reviewer 2026-11-20 (B04 review)
Goal: `GET api/Sites/{id}/employees` returns date of birth, phone, email and archive reason to any signed-in user, without the `employees.view` check used elsewhere. Apply the same employee-visibility rules (or return only names and positions to users without `employees.view`).
Done-note: 2027-01-01 feature/b29-site-staff-privacy (403 without employees.view; no other leaking endpoint found)
Acceptance:
- A plain employee gets either 403 or a list without personal details; an admin or `employees.view` holder sees what they see today.
- Integration tests cover both.

## B30 — One definition of "admin" across EMS
Status: Done
Risk: High
Areas: backend
Depends-on: B04
Sources: Reviewer 2026-11-20 (B04 review)
Goal: EMS decides "is this user an admin" in three ways: the new named policies, `[Authorize(Roles = Admin)]` attributes (case-sensitive) and a service-level ADMIN/ADMINISTRATOR list. A user with the "Administrator" role passes some checks and fails others. Make every check use the one shared admin rule and switch the remaining attributes to named policies.
Done-note: 2027-01-02 feature/b30-one-admin-definition (rule in Pukar.Shared/Authorization/AdminRoles.cs; ADMINISTRATOR is a full admin everywhere)
Acceptance:
- (Reviewer 2026-12-31, B28) Build on AdminLevelAccess (EMS.Application/Services/Authorization), the single admin-level definition B28 introduced; the architecture test should catch more than the three literal role names.
- (Reviewer 2026-12-24, B20) The compliance page and manual-changes list use the single admin definition.
- A single shared admin check is used by every policy, attribute and service.
- Tests show ADMIN and ADMINISTRATOR users get the same results everywhere.

## B31 — Friendly "not allowed" messages and a safe /setup page
Status: Done
Risk: Low
Areas: frontend, backend
Depends-on: B04
Sources: Reviewer 2026-11-20 (B04 review)
Goal: When the API refuses an action the web app shows "Request failed with status code 403", and `/setup` sends non-admins to a form that now always fails. Show a plain message ("You don't have permission to do this. Ask an administrator.") for 403 responses, and only show the setup flow to admins.
Done-note: 2027-01-03 feature/b31-friendly-403-setup
Acceptance:
- Any 403 shows the friendly message.
- Non-admins never see the /setup form.

## B32 — Correct client addresses behind a proxy, and IPv6-aware limits
Status: Todo
Risk: High
Areas: backend, docker
Depends-on: B05
Sources: Reviewer 2026-11-21 (B05 review)
Goal: The sign-in rate limits key on the connection address. Behind Docker Desktop, the Next.js proxy or a reverse proxy, every user looks like the same address (or "unknown"), so one attacker could block sign-in for everyone with about 21 requests a minute. Separately, each IPv6 address gets its own bucket, so an attacker with a /64 range can bypass per-address limits. Add trusted forwarded-header handling with known proxies/networks from configuration (never trust forwarded headers by default), group IPv6 addresses by /64 and map IPv4-mapped addresses, and log a warning when the address is unknown. Do with or before B14.
Acceptance:
- (Reviewer 2026-12-02) In Docker every request reaches the API through the ems-web container: Next.js rewrites add only x-forwarded-host, so the API sees the web container's address for every user and all per-address limits (including B13's per-(email, address) limit) become one shared bucket; a client-sent X-Forwarded-For also passes straight through the rewrite. Decide how the API learns the real client address behind the web app (ems-web sets it from the socket and drops any client-sent value), trust only the web container, and prove it in the Docker smoke test. Until then the Docker stack stays local-only (127.0.0.1).
- (Reviewer 2026-12-01) The B13 per-(email, address) sign-in limit and lockout counters key on the real client address once trusted proxies are set, with IPv6 grouped by /64, so many addresses behind one proxy cannot spread failures.
- With a configured trusted proxy, limits key on the real client address; without one, forwarded headers are ignored.
- Two IPv6 addresses in the same /64 share a bucket.
- Integration tests cover both, and the Docker/compose setup documents the proxy setting.

## B33 — Keep leave admins inside their own organisation
Status: Todo
Risk: High
Areas: backend
Depends-on: B06
Sources: Reviewer 2026-11-22 (B06 review)
Goal: Since B06 a role given the `leave.admin` menu counts as a leave admin, but nothing limits that person to their own organisation: they can run accrual or year reset, edit leave types and see the summary and any employee's leave across organisations. Scope leave-admin actions to the caller's linked employee's organisation (full admins keep cross-organisation access).
Acceptance:
- (BA and Reviewer 2027-01-01, B29) employees.view holders see employees in every organisation (directory, export, employee by id, history, site staff list); limit them to their own organisation.
- (Reviewer 2026-12-24, B20) The compliance page and the manual-changes list follow organisation scoping if more than one organisation per instance is ever allowed.
- (Reviewer 2026-12-23, B19) Balance adjustments, manual openings and reversals, and (once opened to leave admins) run voids, are limited to the leave admin's own organisation.
- (Reviewer 2026-12-22, B18) The balance explanation endpoint for another employee follows the same organisation scoping (leave admins see only their own organisation).
- (Reviewer 2026-11-29) The accrual balance query also filters by organisation.
- (Reviewer 2026-11-25) Document admins (roles given the `documents.admin` menu) are limited to their own organisation too.
- (Reviewer 2026-11-23) The same organisation limit applies to attendance admins (roles given the `attendance.admin` menu): manual entries, acting for others, reports and exports stay within their own organisation.
- A non-admin leave admin gets 403 for another organisation's leave operations, types, summary and employees' leave.
- Within their own organisation everything works as today; admins are unaffected.
- Integration tests cover both.

## B34 — Cancelling leave already taken needs approval
Status: Todo
Risk: High
Areas: backend, frontend
Depends-on: B06
Sources: Reviewer 2026-11-22 (B06 review)
Goal: An employee can cancel approved leave after it has started or finished and get the days back without anyone approving it. Only allow self-cancellation of approved leave before it starts; after that, cancellation must be done or approved by a leave admin or the manager, with a reason. Fits alongside the leave ledger (B17, B19).
Acceptance:
- An employee cancelling approved leave that has started gets a clear refusal; before the start date it still works.
- A leave admin can cancel with a reason and the balance is restored once.
- Tests cover before, during and after the leave dates.

## B35 — Fill leave access test gaps
Status: Todo
Risk: Low
Areas: backend
Depends-on: B06
Sources: Tester 2026-11-22 (B06 test report)
Goal: Add the missing end-to-end tests: a manager of an archived employee is denied; the manager approvals queue shows only direct reports; a leave admin can reject, run accrual and year reset; a user with no role is refused the admin summary.
Acceptance:
- Each case above has an integration test that passes in CI.

## B36 — Attendance dates and lateness in the organisation's time zone
Status: Todo
Risk: High
Areas: backend, frontend
Depends-on: B07
Sources: Reviewer 2026-11-23 (B07 review)
Goal: Attendance work dates and the 'late' rule use UTC, so a morning check-in in Sydney is recorded on the previous day and 'late after 09:15' is measured in UTC, so effectively nobody is ever late. Store an organisation time zone (default Australia/Sydney), compute work dates, lateness and daily/period summaries in that zone, and show local times in the app.
Acceptance:
- (Reviewer 2026-12-31, B28) Position changes, terminations and status changes compare "effective now"/"today" with UTC: in Sydney, "now" is refused as future from 11:00 to midnight (10:00 in winter), a date-only "today" is refused all day, and "later today" counts as future. Use the organisation's date.
- (BA 2026-12-24, B20) Compliance checks ("5 days pending", "expiring within 30 days", the last completed period) use the organisation's time zone, not UTC.
- (Reviewer 2026-12-22, B18) The balance explanation's "today" and current leave year use the organisation's time zone, not UTC.
- (Reviewer 2026-11-29) Accrual periods use the organisation's time zone, not the UTC date.
- A 08:30 Sydney check-in is dated that Sydney day and is on time; 09:30 is late.
- Summaries and exports group by local date.
- Daylight-saving changes are handled (tests on both sides of the change).

## B37 — Only one open attendance session per person
Status: Todo
Risk: Medium
Areas: backend, migration
Depends-on: B27
Sources: Reviewer 2026-11-23 (B07 review)
Goal: Two check-ins sent at the same moment can create two open sessions for one person. Add a database rule (filtered unique index on employee + open session) and turn the clash into a clear 'already checked in' response.
Acceptance:
- (Reviewer 2026-11-28) Prove "two check-ins at once" with the B27 one-shot clash pattern rather than racing two real requests (see the integration test README).
- Two simultaneous check-ins create exactly one open session (proved on the SQL Server test database from B27).
- The second caller gets a clear 409 message.

## B38 — Protect check-in location data
Status: Todo
Risk: Medium
Areas: backend, frontend
Depends-on: B07
Sources: Reviewer 2026-11-23 (B07 review)
Goal: Managers currently see the precise GPS position of their reports' check-ins, and when an admin clocks someone in, the admin's own location is saved against that person. Do not record a location for actions done on someone else's behalf, and show managers only whether a location was captured (or a coarse area), keeping precise coordinates for attendance admins.
Acceptance:
- Admin-on-behalf actions store no location.
- Managers' views and exports contain no precise coordinates; attendance admins still see them.
- Tests cover each role.

## B39 — Record who changed attendance times
Status: Todo
Risk: Medium
Areas: backend, frontend
Depends-on: B07
Sources: Reviewer 2026-11-23 (B07 review)
Goal: When an attendance admin sets or corrects a time (manual entry or clocking someone in or out), there is no visible record of who did it or why, and no sensible limits. Require a reason for admin-set times, record the admin and reason on the record, limit how far back or forward a time can be set, and show 'entered by' in the admin views.
Acceptance:
- Admin-set times require a reason and store who set them.
- Times outside the allowed window are rejected with a clear message.
- Admin views and exports show who entered the time.

## B40 — Attendance exports show names, not raw IDs
Status: Todo
Risk: Low
Areas: backend
Depends-on: B07
Sources: Reviewer 2026-11-23 (B07 review)
Goal: PDF and Excel attendance exports show an EmployeeId column and no names, which goes against the project rule of never showing raw database IDs to people. Show employee number and name instead.
Acceptance:
- Exports show employee number and name; no raw database ID column.
- Export tests updated.

## B41 — Restricted document types managers can't open
Status: Todo
Risk: High
Areas: backend, frontend, migration
Depends-on: B09
Sources: Reviewer 2026-11-25 (B09 review)
Goal: Since B09, managers can view and download their direct reports' documents, including passports, visas and medical files. Add an "restricted" flag to document types (set on identity, visa and medical types by default) so managers see that such a document exists but can't open or download it; the employee and document admins still can.
Acceptance:
- Document types have a restricted flag, editable by document admins.
- A manager gets the document listed without a download link and 403 on download for restricted types; non-restricted types work as today.
- Employees and document admins are unaffected; tests cover each case.

## B42 — Correct accrual amounts for each period type
Status: Todo
Risk: High
Areas: backend
Depends-on: B12
Sources: Reviewer 2026-11-29 (B12 review)
Goal: Yearly accrual rules are still prorated by the number of days in the month the run happens, and since B12 a yearly rule runs only once a year, so that result is permanent. Switching a rule's frequency can also skip a year. Make the amount added match the period: a full yearly amount once per leave year (prorated only for people who started or left part-way), monthly amounts per month, and handle frequency changes without skipping or doubling.
Acceptance:
- (Reviewer 2026-12-05, B17) Catch-up accrual: use the rate that applied to each missed period (not the rule's current rate); a run dated before the period ends must not give a later starter more leave than an earlier one; time spent archived is not caught up.
- Worked examples for monthly and yearly rules, full-year and part-year employees, give the expected amounts.
- Changing a rule from monthly to yearly (and back) mid-year neither skips nor doubles leave.
- Unit tests cover each example; existing B12 run-record behaviour is unchanged.

## B43 — Let the real owner sign in while their account is under attack
Status: Todo
Risk: High
Areas: backend, frontend
Depends-on: B13
Sources: Reviewer 2026-12-01 (B13 review, C2)
Goal: Since B13, an attacker with about 12 addresses (then 3–6 per lock) can keep a known account, such as the admin, from starting new sign-ins, and a password reset gives every attacker address its allowance back. Existing sessions keep working. Let the genuine owner get in: finishing a password reset signs them in directly, and a device that signed in successfully before can bypass the account lock (a signed trusted-device cookie), while attacker addresses keep their limits after a reset.
Acceptance:
- Completing a password reset signs the user in, even while the account is locked.
- A trusted device can sign in with the right password during a lock; an untrusted one cannot.
- A reset does not clear other addresses' failure limits.
- Tests cover each case and the generic message for unknown emails is unchanged.

## B44 — Harden the sign-in lockout for several servers and edge cases
Status: Todo
Risk: Medium
Areas: backend
Depends-on: B13
Sources: Reviewer 2026-12-01 (B13 review, C5–C12); Tester 2026-12-01 (F2, F4)
Goal: The B13 lock and its in-memory counters work within one running copy of the API only, which is fine today. Before running more than one copy, move the counters to shared storage. Also tidy the small gaps: a reset and a failure write can race; attempts already in progress can slip past a fresh lock; the reset queue silently drops a request when full (log it); Retry-After can be wrong on parallel bursts; a dropped connection skips the failure count; there is no overall cap on counter entries; shadow history for unknown emails is lost after a restart; the dummy password hash is created lazily (small timing gap); sign-in success doesn't re-check a lock starting at the same moment.
Acceptance:
- Counters and locks are shared between API copies (or start-up refuses more than one copy without shared storage).
- Each listed gap has a test or a documented decision.
- Counter memory stays bounded under a flood of distinct emails and addresses.

## B45 — One email form in the database for sign-in and duplicates
Status: Todo
Risk: High
Areas: backend, migration
Depends-on: B13
Sources: Tester 2026-12-01 (B13 round 2 and 3); Reviewer 2026-12-01 (C1)
Goal: B13 made sign-in accept a user only on an exact match of the canonical email form, because SQL Server's default collation treats some different spellings (ß/ss, æ/ae, invisible characters) as equal. Registration and admin create/update still check duplicates with that collation. Make the stored NormalizedEmail use a binary collation with a unique index, re-save any non-ASCII emails stored before B13 in the canonical form, and check duplicates by the canonical form.
Acceptance:
- Migration sets a binary collation on NormalizedEmail and keeps it unique; it applies cleanly on SQL Server.
- A one-off step re-saves existing non-ASCII emails in canonical form; ASCII emails are unchanged.
- Duplicate checks at registration and admin create/update use the canonical form; tests on SQL Server cover ß/ss and invisible-character spellings.

## B46 — Tidy-ups after the secrets and Docker change
Status: Todo
Risk: Medium
Areas: backend, docker, frontend
Depends-on: B14
Sources: Reviewer and Tester 2026-12-02 (B14 review)
Goal: Small follow-ups from B14. A 32-character signing key with little randomness, and the test-only signing keys, are accepted in any environment; refuse the test keys outside tests and warn on low-entropy keys in Production. A refused API under `docker compose up` restarts in a loop (`restart: unless-stopped`); stop after a refusal or document it. The same-origin token refresh fix in ems-web has no test. The weak-admin-password refusal names only the first failed rule; name them all. The user-secrets package sits in EMS.Domain for the design-time factory; move AppDbContextFactory into EMS.API so the domain stays free of host packages.
Acceptance:
- (Reviewer 2027-01-03, B31) Website tidy-ups: uploads refresh the sign-in before retrying (today an upload can say "session expired" while the user is still signed in); consider "refresh this page" wording for the 401 message; share the one spinner between the two setup pages.
- (Reviewer and Tester 2027-01-02, B30) Admin rule tidy-ups: two architecture-test gaps (one-line lists in AT-7 and the other noted), one policy-wiring inconsistency, public role lists, role changes only applying at next sign-in (document or refresh), parity matrix rows for the two missing LeaveAdmin examples and a service-token persona.
- (Reviewer 2027-01-01, B29) The two Low notes in the B29 review.
- (Reviewer and Tester 2026-12-31, B28) Role-guard tidy-ups: R3–R5 return 503 when User Management is unavailable; a cancelled scheduled change says plainly when it was refused because the scheduler is no longer an admin; correct requirement AC-24 wording (messages no longer name roles).
- (Reviewer 2026-12-30, B26) Test harness tidy-ups: a failed leave upload in LeaveAccessTests says which request it was for again (LeaveAccessTests.cs:327), and the other small notes in the B26 review.
- (Reviewer 2026-12-29, B24) EF tool manifest tidy-ups: the CI version notice check matches exactly, not a substring (ci.yml:237); invalid manifest JSON fails the test with a clear message instead of throwing; the no-global-install guard also catches other spellings of a global tool install; confirm Dependabot updates .config/dotnet-tools.json once it runs.
- (Reviewer 2026-12-28, B23) Migration Designer check tidy-ups: read migration ids with `while read` so an id containing a space gives a proper annotation (R7); also recognise qualified or aliased Migration attributes (R6); optionally check that a migration and its Designer share a class name; escape annotation text (also in check-pins.sh); try the script once in Git Bash or macOS bash.
- (Reviewer and Tester 2026-12-27, B22) Node 24 tidy-ups: a check that flags the npm overrides once @svgr/webpack/svgo no longer need them, and pin the domutils override exactly; write clearMocks into the vitest config explicitly; deny (or approve) the unrs-resolver install script to stop the npm 11 warning; rename vitest.config.ts to .mts; correct CONTRIBUTING and dependabot.yml comments about Dependabot, the default branch and the prod branch to match the real GitHub settings.
- (Reviewer and Tester 2026-12-26, B21) .NET 10 tidy-ups: extend the non-root USER test to the UM Host Dockerfile; audit restores of projects outside the solution; replace the legacy Microsoft.Extensions.Http.Polly package with the current resilience package; simplify the CI steps the Reviewer marked as overengineered; a test that sends one real email through the MailKit path (e.g. to a local test SMTP server).
- (Reviewer and Tester 2026-12-24, B20) Compliance tidy-ups: the manual-changes list SQL test also asserts the total round trips (7), not only the difference; the remaining Low notes in the B20 review.
- (Reviewer and Tester 2026-12-23, B19) Adjustment and void tidy-ups: a SQL Server race test for a reset void against an adjustment or approval on a balance the reset never touched; the year-reset guard also checks that the ledger sum equals the stored balance; fewer duplicate audit rows (unchanged run rows on every adjustment, every balance on a reset void); the runs list makes one query per run; accessibility gaps in the adjust and void dialogs; the runs card shows a spinner to leave admins before hiding; an accrual void does not roll back BalanceAsOfUtc (documented).
- (Reviewer and Tester 2026-12-22, B18) Balance explanation tidy-ups: a SQL Server test that runs the database-side 500-line cap and brought-forward total; the "doesn't add up" wording for managers points to a check only admins can open; the leave year change shows a spinner flash; component tests for the dialog once a DOM test set-up exists.
- (Reviewer and Tester 2026-12-20, B17) Leave ledger tidy-ups: the backfill runs as one big transaction with an audit row per balance (batch it); entry dates come from two different clocks (use one); the migration's Down drops all ledger history (document or keep a copy); deleting an organisation gives a 500 (already the case before B17); accepting a flagged balance whose amount is already fully explained by entries writes no Opening entry, so the year reset keeps refusing — clear the flag in that case and add a test; add a test for the no-tracking ledger read.
- (Reviewer 2026-12-04, B16) An admin action to sign everyone out (revoke all refresh tokens), because changing the signing key does not end existing sessions; document it in the README key-rotation steps.
- (Reviewer 2026-12-04, B16) Small doc/code tidy-ups: local development has no email (say how to test invitations locally), US spellings lower down the README, and the unused Http* User Management adapters are removed or marked.
- (Reviewer and Tester 2026-12-03, B15) Secret scan and pin follow-ups: the CI SQL Server digest is checked against compose; the pin guard finds files by pattern, not a fixed list; Dependabot groups action majors separately; the four old probe/* branches are scanned once (or deleted); the scan also reports low-entropy SQL_SA_PASSWORD values in env files and passwords in mongodb:// URIs; the .gitleaksignore comments are corrected (the old values still appear in the deny list, tests, smoke script and docs on purpose); the smoke test no longer prints the old default admin password; a real-browser upload and download is tried after the axios upgrade.
- Test signing keys are refused outside the Testing environment; a Production start with a low-entropy key logs a warning.
- A settings refusal under Docker does not restart in a tight loop (or the README says what to expect), proven in the smoke test.
- A unit test covers the same-origin token refresh.
- The admin-password refusal lists every rule that failed.
- EMS.Domain no longer references the user-secrets package; dotnet ef still works as documented (CI no-connect step stays green).

## B47 — Sharpen the unusual balance-change checks
Status: Todo
Risk: Medium
Areas: backend, frontend
Depends-on: B20
Sources: Reviewer 2026-12-24 (B20 review, C2 and C3)
Goal: The "many changes" and "large total" checks add up every change a person made across all staff, including opening balances, so loading opening balances at go-live raises a warning. Count per employee (or per recorder per employee), leave out manual openings, and make each check's fix link open the manual-changes list filtered to the flagged rows.
Acceptance:
- A go-live batch of opening balances raises no unusual-change warning.
- Many adjustments to one employee by one person, or a large total for one employee in a short time, still raise it, with tests at each threshold.
- The fix link opens the manual-changes list filtered to the flagged person, employee and dates.

## B48 — Run accrual and the year reset from the Leave Admin page
Status: Todo
Risk: High
Areas: frontend, backend
Depends-on: B19, B20
Sources: BA 2026-12-24 (B20, N8)
Goal: Accrual runs and the year reset can only be started through the API today, so the compliance check "accrual not run for the last completed period" can only send admins to the Leave Admin page. Add buttons there to preview and run accrual for a period and the year reset, with the same rules and confirmations as the API.
Acceptance:
- Full admins can preview and run accrual for a period and the year reset from the Leave Admin page; others don't see the buttons and get 403 from the API.
- The run shows what changed and links to the "Why this balance?" view.
- The compliance check's fix link opens this screen.

## B49 — Protect admins from removal and lock-out
Status: Todo
Risk: High
Areas: backend
Depends-on: B28
Sources: Reviewer and Tester 2026-12-31 (B28 review)
Goal: A non-admin with `employees.manage` can terminate or archive an admin, which removes all of that person's User Management roles, so every admin could be removed. An admin can also remove the last admin, including themselves, and lock everyone out. Only admins may terminate, archive or deactivate someone who holds an admin-level role, and the last active admin can never be removed or demoted. Also cover changing an admin's sign-in email (account takeover), noted in the B28 requirements.
Acceptance:
- (Reviewer 2027-01-02, B30) Renaming or deleting a role is refused (or needs explicit confirmation and is audited) when it would make holders admin-level or remove admin-level access from them — today renaming a widely held role to "Administrator" makes every holder a full admin, bypassing the B28 grant guard.
- (Reviewer 2027-01-02, B30) An admin setting another admin's password (including the seeded admin) is audited, signs the target out everywhere and, if B49 adds a second-approver rule, needs it; since B30 this applies to Administrator-role users too.
- A non-admin gets 403 when terminating, archiving or deactivating an employee with an admin-level role; nothing changes and the refusal is audited.
- Removing, demoting, archiving or terminating the last active admin is refused with a clear message, for admins too.
- Only admins can change an admin's sign-in email.
- "Who can do what" tests cover each route.

## B50 — Guard full employee records at the service, not only the controller
Status: Todo
Risk: Medium
Areas: backend
Depends-on: B29
Sources: Reviewer 2027-01-01 (B29 review, C1)
Goal: EmployeeService.GetAllAsync and GetByIdAsync return the full employee record (date of birth, phone, email, archive reason) with no visibility check of their own, so a new endpoint that reuses them would leak personal data again; B29's architecture test only catches new uses of the mapper. Move the employees.view check into those service methods (or give them a guarded wrapper) and extend the architecture test to cover them.
Acceptance:
- Calling either method without employees.view (and not admin) is refused inside the service.
- Existing screens and tests behave as today.
- The architecture test fails if a new caller bypasses the guarded methods.
