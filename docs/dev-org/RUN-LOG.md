# EMS dev-org run log

## 2026-11-16 — (no task) scheduled run blocked
- Outcome: Blocked
- What changed: nothing. The cloud scheduled run could read the repo but could not push (its fresh session lacked repository push access). A blocker email was sent.
- Needs the CEO: pause the old "EMS daily build" scheduled task; nightly builds now run from the delivery manager's conversation, which has push access.

## 2026-11-17 — B01 Automatic build and test check, and tidy leftovers
- Outcome: Done
- What changed:
  - Every push and pull request now gets an automatic GitHub check that compiles the whole .NET solution, runs all .NET tests, and runs the frontend lint, tests and production build.
  - Failures show up on GitHub by name: failing tests, compile errors (file and line) and lint errors.
  - The Departments update now handles a duplicate-name clash in the business layer instead of the controller, with the same response as before and three new tests.
  - Template leftovers (WeatherForecast, Class1, UnitTest1, the fake integration test) and 244 build output files committed by mistake are gone; build output folders are now ignored.
  - Before this, the roadmap branch (manager leave approval plus the dev-org plan) was merged into development (PR #1).
- Risk: Medium (auto-approved by CEO standing decision)
- Tests: for the first time EMS was compiled and tested for real, on GitHub: 151 of 151 .NET tests passed in 5 test projects. Frontend checks also ran in the team workspace: lint 0 errors, 35 of 35 tests passed, build OK. The Tester deliberately broke a test, the compile and lint on a throwaway branch and confirmed each failure was reported. The manager leave-approval feature compiled cleanly.
- Reviewer: strengths — safe, read-only CI with no secrets; clear failure reports; Departments fix in the right layer with tests. Cons — .NET 9 is out of Microsoft support since 10 Nov 2026 (Medium, new task B21); Node 20 is past end of life (Medium, new task B22); smaller Low items noted in the review (CI runs twice per PR commit; actions pinned by tag; nothing enforces "green before merge" yet).
- PR: see the B01 pull request into development
- Needs the CEO: (1) delete the throwaway branch `probe/b01-ci-failure` on GitHub (Branches page > bin icon) — it holds deliberately failing commits and must not be merged; the team's session was not allowed to delete branches. (2) Optional: turn on branch protection for `development` requiring the "Backend build and test" and "Frontend lint, test and build" checks, so nothing can merge while red.

## 2026-11-18 — B02 Repair and verify the manager leave-approval migration
- Outcome: Done
- What changed:
  - The leave-approval database change now has its missing companion file, so EF treats it like every other migration. The database design itself is unchanged.
  - GitHub now runs a third automatic check, "Database migrations check", on every change. It starts a throwaway SQL Server, applies every migration to an empty database, and confirms the code and database model match.
  - It also confirms the leave decision fields (reviewer, review time, decision comment, clash protection) exist exactly as designed, and that the guarded legacy-table clean-up is never triggered.
  - README and CONTRIBUTING explain the new check and how to fix each kind of failure.
- Risk: High (auto-approved by CEO standing decision)
- Tests: all on GitHub: 151 of 151 .NET tests passed; no pending model changes; 33 of 33 migrations applied to an empty SQL Server 2022 database; columns verified. A deliberate model change on a throwaway branch was correctly caught. Frontend checks passed.
- Reviewer: strengths — correct and verified line for line; the check is safe (throwaway database, no secrets) and proven to catch drift. Cons — CI wouldn't spot a migration missing its companion file (Medium, new task B23); the EF tools version is set in a separate place from the packages, which matters for the .NET 10 upgrade (Medium, new task B24); minor Low items in the review.
- PR: see the B02 pull request into development
- Needs the CEO: delete the throwaway branches `probe/b01-ci-failure` and `probe/b02-pending-model` on GitHub (Branches page > bin icon); the team's session is not allowed to delete branches.

## 2026-11-19 — B03 Integration test harness for "who can do what"
- Outcome: Done
- What changed:
  - EMS now has real "who can do what" tests: each one starts the whole API in memory, signs in with a real token as a chosen kind of user (no role, employee, manager, admin, or a stranger with a fake token) and checks the answer.
  - 11 starting cases cover endpoints that were already protected: anonymous and fake-token users are refused, only admins see role permissions, employees see their own portal but not other people's profiles, and managers can see their direct reports but not others.
  - Every future security task can add its own case in one line; a short guide in the test project explains how.
  - Failure messages say exactly who called what and what came back, e.g. "Employee linked to E1 -> GET /api/RoleKeyPermissions/ADMIN: expected 200, got 403".
- Risk: Low (auto)
- Tests: on GitHub, 162 of 162 .NET tests passed (11 new); frontend and database checks green. The Tester proved a deliberately wrong case produces a clear failure message.
- Reviewer: strengths — tests use the real sign-in and permission checks, not a bypass; fast (11 tests in under a second); only one tiny production change. Cons — a real start-up bug found: outside Development EMS reads its web-access (CORS) settings from the wrong name and refuses to start, so the Production Docker image would not run (High, new task B25); tests can't send request bodies yet and write into the source folder (Medium, B26); the in-memory test database can give false confidence on concurrency and case rules (Medium, B27).
- PR: see the B03 pull request into development
- Needs the CEO: (1) consider moving B25 (start-up bug) up the order — it is small but blocks any non-Development deployment; (2) delete throwaway branches `probe/b01-ci-failure`, `probe/b02-pending-model`, `probe/b03-failing-case` on GitHub.

## 2026-11-20 — B04 Lock role assignment and admin-only setup endpoints
- Outcome: Done
- What changed:
  - Only admins can now change which roles a job position grants, so an ordinary user can no longer hand ADMIN to everyone in a position.
  - Only admins can create, change or delete organisations (including the logo), departments, sites (and who works there), locations, job positions and menus.
  - Only admins can manage leave types and leave rules, run leave accrual or the year reset, or import leave in bulk.
  - Everyone signed in can still read these lists, so dropdowns and forms keep working. No screens or database changed.
  - Four named access rules (roles, organisation setup, menus, leave admin) all use one shared "is an admin" check, so finer roles can be added later.
- Risk: High (auto-approved by CEO standing decision)
- Tests: on GitHub, 218 of 218 .NET tests passed (56 new). Every one of the 11 controllers has an "ordinary user refused" and an "admin allowed" test; the role tests also prove no roles were passed on to employees when refused. Frontend and database checks green.
- Reviewer: strengths — sound admin check that can't be forged; every write covered; strong tests. Cons — two older problems found that undercut this work: users with the ordinary `employees.access` permission can still make anyone (including themselves) an admin through two other routes (High, new task B28); the site staff list shows date of birth, phone and email to any signed-in user (High, B29); "admin" is defined three different ways across EMS (Medium, B30); the web app shows a raw "403" message and the /setup page misleads non-admins (Medium, B31); leave-admin rule mismatch added to B06.
- Release note: custom (non-admin) roles that were given setup menus can still open those screens but can no longer save.
- PR: see the B04 pull request into development
- Needs the CEO: (1) strongly consider moving B28 (self-promotion to admin) and B29 (personal-details leak) up to run next — they are small and serious; (2) delete throwaway branches `probe/b01-ci-failure`, `probe/b02-pending-model`, `probe/b03-failing-case` on GitHub.

## 2026-11-21 — B05 Close public self-registration and slow down password guessing
- Outcome: Done (2 build rounds)
- What changed:
  - Anyone could previously create an account through the API. Public sign-up is now off by default (a setting can turn it back on); staff join through invitations, which still work, and first-time setup is unaffected.
  - Sign-in, token refresh, forgot-password, reset-password, invitation acceptance and registration are now rate-limited per address, and sign-in and forgot-password also per email, so password guessing and inbox flooding are slowed down. All limits are settings with sensible defaults.
  - When a limit is hit, the app shows a friendly "Too many attempts — try again in N seconds" message, and a blocked token refresh no longer signs people out.
  - Oversized sign-in requests are refused, and the email-based limits store only a fixed-size fingerprint of each email, so they can't be used to fill the server's memory.
- Risk: High (auto-approved by CEO standing decision)
- Tests: on GitHub, 263 of 263 .NET tests passed (45 new across EMS and User Management); 48 of 48 frontend tests passed (13 new) and the frontend lint and build passed in the team workspace.
- Reviewer: strengths — limits in the right place, configurable, no personal details in errors or logs; no other anonymous route creates users; test-only parts can't reach production. Cons — one High problem introduced by this change (the email-based limiter could be used to exhaust memory) was found and fixed before merge (round 2). Remaining: behind a proxy or Docker every user may share one address, so one attacker could block sign-in for everyone, and IPv6 ranges can dodge the limits (High once proxied, new task B32); email-based limits count every attempt, so someone could keep a known user from signing in, and response times still hint whether an email exists (Medium, added to B13).
- PR: see the B05 pull request into development
- Needs the CEO: delete throwaway branches `probe/b01-ci-failure`, `probe/b02-pending-model`, `probe/b03-failing-case` on GitHub. Consider moving B28/B29 (self-promotion to admin; personal-details leak) up the order.

## 2026-11-22 — B06 Fix the Leave permission leak
- Outcome: Done
- What changed:
  - Before, anyone who could open the ordinary Leave page could view and change any employee's leave, and download their medical certificates. Now staff see and manage only their own leave.
  - A direct manager can see their team's leave requests and balances (and approve or reject, as before), but cannot create, change or cancel them, and cannot open attachments, which are usually medical certificates.
  - "Leave admin" now means one thing everywhere: an admin, or a role an admin has given the Leave Admin menu. By default only ADMIN has that menu, so nothing changes until an admin grants it to, say, an HR role, which can then run leave admin tasks.
  - The leave summary, which had no access check at all, is now leave-admin only, and uploads are checked before the file is saved.
  - The Leave Admin page no longer fires one request per employee when it is refused.
- Risk: High (auto-approved by CEO standing decision)
- Tests: on GitHub, 363 of 363 .NET tests passed (100 new, including 56 "who can do what" rows for leave). Frontend lint, 48 tests and build passed in the team workspace.
- Reviewer: strengths — every leave endpoint uses the right check, one leave-admin rule, no new route to other people's data, tests barely slower. Cons — leave admins aren't yet limited to their own organisation (Medium, new task B33); B28 must also stop people granting themselves a leave-admin role (added to B28); employees can cancel leave they've already taken and get the days back without approval (Medium, B34); a few test gaps (Low, B35). Attachment storage is still public until B08.
- PR: see the B06 pull request into development
- Needs the CEO: (1) confirm you're happy that roles you give the Leave Admin menu can run leave admin tasks (accrual, year reset, leave types) — by default only ADMIN has it; (2) delete throwaway branches `probe/b01-ci-failure`, `probe/b02-pending-model`, `probe/b03-failing-case` on GitHub.

## 2026-11-23 — B07 Make attendance safe
- Outcome: Done
- What changed:
  - Before, anyone signed in could clock in, clock out, take breaks or enter manual time for anyone. Now staff can only do these for themselves; sending someone else's employee is refused and nothing is recorded, and the server always uses the real time for ordinary staff.
  - Manual time entry and acting for someone else are for attendance admins only: admins, or a role an admin gives the new "Attendance admin" menu (given to ADMIN automatically; nobody else by default).
  - Reports, summaries and exports now show your own records, or your direct reports' too if you are a manager, or everyone for attendance admins. The limit is applied in the database, so changing the request can't widen it.
  - The attendance, reports and analytics pages hide the employee picker and manual entry for everyone except attendance admins.
- Risk: High (auto-approved by CEO standing decision)
- Tests: on GitHub, 495 of 495 .NET tests passed (132 new, including 40 "who can do what" cases for attendance). Frontend lint, 48 tests and build passed in the team workspace.
- Reviewer: strengths — every attendance action now checked on the server; same clear pattern as leave; limits applied in the database; managers lose access immediately when a report moves. Cons — attendance admins aren't limited to their own organisation (added to B33); attendance uses UTC, so a morning check-in in Sydney lands on the previous day and nobody is ever counted late (new task B36, High); two check-ins at the same moment can open two sessions (B37); managers see precise GPS locations and admin actions save the admin's location against the person (B38); no record of who set an admin time (B39); exports show raw IDs instead of names (B40).
- PR: see the B07 pull request into development
- Needs the CEO: delete throwaway branches `probe/b01-ci-failure`, `probe/b02-pending-model`, `probe/b03-failing-case` on GitHub; consider moving B28/B29 (self-promotion to admin; personal-details leak) and B36 (time zone) up the order.

## 2026-11-24 — B08 Private storage and authorised downloads for documents and leave attachments
- Outcome: Done
- What changed:
  - Employee documents and leave attachments (often medical certificates) used to sit in the public web folder, so anyone with the link could download them without signing in. They now live in a private folder outside the web folder, and the old public links return "not found". The organisation logo stays public.
  - Files can only be downloaded through signed-in download links, which keep the existing permission checks; the app no longer sends storage paths to the browser.
  - A safe, repeatable step moves existing files into private storage at start-up (on in Development and Docker; off by default in Production). It never overwrites and copes with missing files. No database change was needed.
  - One shared path check now guards every file read, write, delete and move, which also fixes a small folder-name loophole left from B06.
  - Docker keeps private files in their own volume, and your attachment-storage rule files now describe the public/private split.
- Risk: High (auto-approved by CEO standing decision)
- Tests: on GitHub, 547 of 547 .NET tests passed (52 new, including old public links returning 404 and logos still working). Frontend lint, 55 tests and build passed in the team workspace. Tests now use temporary folders instead of writing into the project.
- Reviewer: strengths — one path-safety check used everywhere; only the logo folder is public; the API refuses to start if private storage is misconfigured inside the web folder; no personal file names in logs. No new Medium or worse issues. Low items folded into existing tasks: file names in downloads (B10); Docker non-root volume, backup and a start-up warning (B14); docs refresh (B16). Documents still need per-employee access checks (B09, next).
- PR: see the B08 pull request into development
- Needs the CEO: when you next run EMS in Production, turn on `Storage:MovePublicFilesOnStartup` once so older files are moved; delete throwaway branches `probe/b01-ci-failure`, `probe/b02-pending-model`, `probe/b03-failing-case` on GitHub.

## 2026-11-25 — B09 Access checks and paging for documents
- Outcome: Done (2 build rounds)
- What changed:
  - Before, any signed-in user could list or download any employee's documents. Now employees see their own documents, managers can view their current direct reports' documents (read-only), and only document admins can upload, edit, delete or see everyone's.
  - "Document admin" means an admin, or a role an admin gives the new "Documents" menu (given to ADMIN automatically; nobody else by default).
  - Document lists are now paged (25 per page by default, up to 100).
  - New "Documents" admin page listing all documents with employee names, and a read-only "My documents" section on the employee portal (employees couldn't see their own documents before).
  - Fixed an older bug where editing a document's details failed on a real SQL Server database, and the document-expiry notification now opens the employee's own documents instead of the admin page.
- Risk: High (auto-approved by CEO standing decision)
- Tests: on GitHub, 665 of 665 .NET tests passed (118 new, including about 40 "who can do what" cases for documents). Frontend lint, 59 tests and build passed in the team workspace.
- Reviewer: strengths — every document action checked on the server; same pattern as leave and attendance; paging done in the database without extra queries. Cons — managers can open their reports' passports, visas and medical files (Medium, new task B41 "restricted document types"); document admins aren't limited to their own organisation (added to B33); the edit bug fix needs a SQL Server test (added to B27).
- Release note: roles that could see staff details (`employees.view`/`employees.manage`) no longer see documents unless an admin gives them the new Documents menu.
- PR: see the B09 pull request into development
- Needs the CEO: decide whether any HR role should get the Documents menu; delete throwaway branches `probe/b01-ci-failure`, `probe/b02-pending-model`, `probe/b03-failing-case` on GitHub.

## 2026-11-26 — B10 Safe upload rules
- Outcome: Done (2 build rounds)
- What changed:
  - Before, uploads accepted risky file types and kept whatever name and extension the uploader sent. Now one shared upload check is used for employee documents, leave attachments and the organisation logo.
  - Allowed types: documents PDF, Word (.docx), PNG and JPEG up to 15 MB; leave attachments PDF, PNG and JPEG up to 15 MB; logo PNG, JPEG and WebP up to 5 MB. SVG logos and old .doc files are no longer accepted.
  - A file is only accepted if its name, its declared type and its actual contents all agree, so a web page renamed as a PDF, a program renamed as a picture or a Word file with macros is refused with a clear message.
  - Files are saved under names the server chooses; the original name is kept only as a cleaned display name. Downloads are sent as files to save (never opened as web pages) with protective headers, including for older files.
  - Fixed a bug where uploading a new logo deleted the old one before checking the new one.
- Risk: High (auto-approved by CEO standing decision)
- Tests: on GitHub, 831 of 831 .NET tests passed (166 new, including more than 20 disguised-file cases). Frontend lint, 91 tests and build passed.
- Reviewer: strengths — one check used everywhere; type, extension and contents must all match; downloads can never run as a web page; no personal file names in logs. One Medium problem introduced (a specially built Word file could use a lot of memory before being refused) was fixed before merge in round 2. Low items folded into B14 (proxy upload size) and B15 (extra protective header).
- Release note: an existing SVG logo will no longer show; re-upload it as PNG, JPEG or WebP.
- PR: see the B10 pull request into development
- Needs the CEO: re-upload the organisation logo if it is an SVG; delete throwaway branches `probe/b01-ci-failure`, `probe/b02-pending-model`, `probe/b03-failing-case` on GitHub.

## 2026-11-27 — B11 Fix the leave-year reset double count
- Outcome: Done
- What changed:
  - The leave-year reset counted carried-over leave twice, so everyone started the new year with double their carry (for example 15 days left with a 10-day carry limit became 20 days instead of 10; with no limit it compounded every year). It now counts the carry once and respects the carry limit.
  - Zero and negative year-end balances carry nothing, as before.
  - New guide `docs/leave-year-reset-correction.md` explains how to find balances that were already doubled, how to tell them apart from real opening balances, and how to correct them by hand safely. Nothing in the database was changed automatically. The leave release checklist now reminds you to run this check before the next reset.
- Risk: High (auto-approved by CEO standing decision)
- Tests: on GitHub, 849 of 849 .NET tests passed (18 new: 16 worked examples with and without a carry limit, zero and negative balances, plus two tests through the year-reset endpoint).
- Reviewer: strengths — one-line, well-explained fix; nothing else depended on the old behaviour; strong worked-example tests. Cons — running the reset twice after new-year activity still rolls that activity into the carry (Medium, added to B12); the correction guide needed a way to tell doubled rows from real opening balances (added to the guide before merge); notes for the leave ledger (B17) and the portal's "Leave type #id" label (B18).
- PR: see the B11 pull request into development
- Needs the CEO: if you have a database that has been through a leave-year reset, follow docs/leave-year-reset-correction.md before the next reset; delete throwaway branches `probe/b01-ci-failure`, `probe/b02-pending-model`, `probe/b03-failing-case` on GitHub.

## 2026-11-28 — B27 Optional SQL Server test database for checks InMemory can't make
- Outcome: Done (run before B12, as the approved backlog says, so B12's clash protection can be proven on a real database)
- What changed:
  - EMS's tests normally use a pretend in-memory database, which ignores some real database rules (clash protection, unique rules, case-insensitive matching). There is now a fourth automatic GitHub check, "SQL Server integration tests", that runs selected tests against a real SQL Server.
  - Each test group gets its own freshly built pair of databases, which are deleted afterwards. Local runs and the other checks are unchanged.
  - First tests prove: two people saving the same leave request at once get a clear conflict and nothing is lost; editing a document no longer breaks on a real database (the B09 fix); signing in works whatever letter case the email is typed in, and duplicate emails differing only by case are refused.
  - The test guide explains the in-memory limits and when to use the real-database tests.
- Risk: Low (auto)
- Tests: all four GitHub checks green; the new check ran 8 of 8 tests (about 80 seconds, alongside the others). The Tester also broke the check on purpose four ways (wrong password, unreachable server, no tests matched, setting missing) and each failed loudly with a clear message and no passwords shown.
- Reviewer: strengths — well isolated, can't go green with nothing run, realistic clash test. No Medium or worse issues. Small notes folded into B12, B13, B24 and B37.
- PR: see the B27 pull request into development
- Needs the CEO: delete throwaway branches `probe/b01-ci-failure`, `probe/b02-pending-model`, `probe/b03-failing-case` and `probe/b27-misconfigured` on GitHub.

## 2026-11-29 — B12 Accrual can run only once per period; protect balances from collisions
- Outcome: Done (2 build rounds)
- What changed:
  - Each leave accrual run used to add leave again, even for a period already done. EMS now records every completed accrual (per organisation, leave type and period) and every year reset (per organisation and leave year). Repeating one changes nothing and says "already accrued" or "already reset".
  - Leave balances now have clash protection: if an approval, a cancellation, an accrual and a reset touch the same balance at once, one wins and the other gets a clear "please try again" instead of silently overwriting. Other unexpected database errors are no longer disguised as "try again".
  - Balances for a run are loaded in one database query instead of one per employee.
  - Behaviour changes: yearly rules now add leave once per year (before, every run added a full year's amount); if two rules apply to one leave type, only the newest counts; an older reset date or an accrual before the latest reset is refused.
  - Database change: a new runs table and a clash-protection column on leave balances (applied and checked automatically on GitHub).
- Risk: High (auto-approved by CEO standing decision)
- Tests: all four GitHub checks green: 896 .NET tests passed plus all 17 real SQL Server tests (9 new, proving the duplicate-run rule and the balance clash on a real database); migrations apply cleanly with no pending changes.
- Reviewer: strengths — the run record and clash protection are correct on SQL Server and genuinely proven. Two problems introduced were fixed before merge: the first run after this update could add a period again if it was already accrued before the update (now covered by a release note and a safe one-off script, docs/leave-accrual-runs-backfill.md), and every database error had been reported as "try again". Remaining: people hired after a period has run miss that period (added to B17); yearly amounts are still prorated by the month (new task B42, High); smaller notes added to B19, B33 and B36.
- PR: see the B12 pull request into development
- Needs the CEO: when you deploy this, before the next accrual either skip accrual until next month or follow docs/leave-accrual-runs-backfill.md once; delete throwaway branches `probe/b01-ci-failure`, `probe/b02-pending-model`, `probe/b03-failing-case`, `probe/b27-misconfigured` on GitHub.


## 2026-12-01 — B13 Account lockout after repeated failed sign-ins
- Outcome: Done (3 build rounds after the Tester and Reviewer found problems)
- What changed:
  - Wrong passwords are now limited in two layers. One device can try a given email 5 times in 15 minutes. After 15 failures in 15 minutes from anywhere, the account is locked for 1 minute, then 2, 4, 8, up to 15 minutes at most. Nobody is ever locked out for good.
  - The message is the same whether or not the email exists, the response takes the same time, and the login screen points to "Forgot password".
  - A successful sign-in, a password reset, an admin setting a password or accepting an invitation clears the count. Lock history is forgotten a day after the last lock.
  - "Forgot password" now answers straight away and sends the email in the background, still at most 3 reset emails an hour to one inbox.
  - Look-alike spellings of an email (different letter case, unusual letters, invisible characters) can no longer be used to get extra attempts or to find out whether an account exists. Only the exact email signs in.
  - Database change: lockout columns on users (applied and checked automatically on GitHub).
- Risk: High (auto-approved by CEO standing decision)
- Tests: all four GitHub checks green: 975 .NET tests passed plus all 23 real SQL Server tests (including new ones proving the look-alike spellings can't touch the real account); 94 frontend tests; migrations apply cleanly with no pending changes.
- Reviewer: strengths — careful design that never locks anyone out permanently and doesn't reveal which emails exist. Three problems introduced were fixed before merge (look-alike spellings, the weakened "forgot password" email limit, lock history giving away real accounts). Remaining: a determined attacker with many addresses can still block new sign-ins of a known account for a while (new task B43); the lock works on one server only plus small edge cases (new task B44); storing emails in one exact form in the database (new task B45); a line added to B32.
- PR: see the B13 pull request into development
- Needs the CEO: nothing new. When deploying, any user whose email has non-English letters and was saved before this change may need an admin to re-save their email (B45 will make this automatic). Still open: delete the throwaway `probe/*` branches on GitHub and pause the old "EMS daily build" scheduled task.

## 2026-12-02 — B14 Secrets out of the repository; Docker that works with one command (also B25)
- Outcome: Done (3 build rounds after the Tester and Reviewer found problems)
- What changed:
  - Passwords and keys are gone from the project's settings files: the database password, the sign-in signing key and the default admin password. On your computer they now live in .NET "user secrets"; in Docker they come from a private `.env` file that is never saved to GitHub.
  - EMS refuses to start, with one clear message naming what's wrong, if a required setting is missing, the signing key is the example or too short, or the admin password is a known default. It stops cleanly instead of crashing.
  - Docker now works with one command: everything starts in the right order, waits for the database to be healthy, runs without administrator rights, and is reachable only from your own computer. The database viewer needs a password and is optional.
  - Uploads up to 16 MB work through the website (before, anything over 10 MB was cut off); bigger files get a clear "too large" answer.
  - The start-up bug in the web-access (CORS) setting (B25) is fixed.
  - The database tools developers use on their own computer read the same private settings, and a new automatic check keeps them working.
  - New fifth automatic GitHub check, "Docker build and smoke test": builds and starts the whole system, signs in, uploads and downloads a 15 MB file, and confirms the bad-setting refusals.
- Risk: High (auto-approved by CEO standing decision)
- Tests: all five GitHub checks green: 1083 .NET tests passed plus all 23 real SQL Server tests; 98 frontend tests; migrations apply cleanly with no pending changes; the Docker smoke test passed every step.
- Reviewer: strengths — no secrets left in the code, solid Docker set-up, every upload hop checked. Two problems introduced were fixed before merge (refusals crashed instead of stopping cleanly; a missing database setting wasn't caught), plus one the fixes caused (local database tools stopped working). Remaining: in Docker every visitor looks like the same address, so "too many attempts" limits are shared (added to B32; Docker stays local-only until then); small tidy-ups (new task B46); notes added to B15 and B16.
- PR: see the B14 pull request into development
- Needs the CEO:
  - Change every password and key that was ever in the code (they stay readable in GitHub's history): the SQL Server `sa` password, the Mongo password, the admin password, and stop using the old signing keys. Everyone will need to sign in again.
  - On your computer, run the four `dotnet user-secrets set` commands from the README once (database connections, signing key, admin password). EMS won't start locally until you do, and it will name what's missing.
  - For Docker: copy `docker-compose.env.example` to `.env` and fill in every empty value, then run `start-ems-docker.bat`.
  - Optional: make "Docker build and smoke test" a required check on GitHub.
  - Still open: delete the throwaway `probe/*` branches on GitHub and pause the old "EMS daily build" scheduled task.

## 2026-12-03 — B15 Frontend security upgrades and automatic scanning
- Outcome: Done (2 build rounds)
- What changed:
  - The website's packages (Next.js, axios, zod and others) are upgraded: known security problems in what ships went from 31 (3 critical, 17 high) to none. Build-only tools moved out of the shipped app. Three problems remain in the test runner only, which doesn't ship; they go with the Node upgrade (B22).
  - New sixth automatic check, "Secret scan": it blocks any new password or key from being added to the code, including EMS's own kinds (database passwords, the sign-in key, the admin password). The old leaked values are marked as known without writing them down again, and the scan fails rather than quietly passing if something breaks.
  - GitHub will suggest dependency updates weekly (website packages, .NET packages, GitHub tools and Docker images), aimed at the development branch.
  - Docker images and GitHub tools are locked to exact versions, so a tampered update can't slip in, and a check keeps them locked.
  - Downloaded documents, exports and logos carry a protective header, so a harmful file disguised as a document can't run scripts when opened.
- Risk: Medium (auto-approved)
- Tests: all six GitHub checks green: 1090 .NET tests, 23 real SQL Server tests, 102 frontend tests, migrations, Docker smoke test (which also confirms the new download header) and the secret scan with its self-tests.
- Reviewer: strengths — correct upgrades, careful supply-chain locking, downloads protected without breaking them. One problem introduced (the scan didn't recognise EMS's kind of secrets) was fixed before merge. Remaining: the website's Docker image still runs on Node 20, which no longer gets security updates (B22 raised to Medium, suggested next); small scan and pin tidy-ups added to B46.
- PR: see the B15 pull request into development
- Needs the CEO:
  - Change the old passwords and keys listed after B14, if not done yet (the scan now recognises their kind, but not those exact old values once rotated away).
  - On GitHub: turn on Dependabot alerts (Settings → Code security), and optionally make "Secret scan" and "Docker build and smoke test" required checks.
  - Consider moving B22 (Node upgrade) to next in the roadmap.
  - Still open: delete the throwaway probe/* branches and pause the old "EMS daily build" scheduled task.

## 2026-12-04 — B16 Honest docs and README refresh
- Outcome: Done (2 build rounds)
- What changed:
  - The README now opens as a clear summary of EMS as a personal portfolio project: what it does, how to run it in a few minutes with Docker, a build-status badge (visible to you while the repository is private) and an honest "design decisions" section with the trade-offs.
  - Docs now match the code: new employees get a 24-hour invitation and choose their own password (the old "FirstName@123" starting password is gone from every doc); leave approval is described as working, not "deferred", in the docs and on three leave screens; Redis is no longer claimed; the coding rules describe sign-in as part of the main system; the system inventory is refreshed. Six retired documents are marked as historical.
  - The README's database commands were broken and are fixed. A permanent automatic check now runs every database command written in the docs, so they can't drift from the code again.
  - The two transfer screens show the current department or position name (or "Not assigned") instead of a raw ID. The change-password page no longer mentions a "temporary password".
  - Corrected a claim made after B14: changing the sign-in key does NOT sign everyone out, because sessions are renewed from the database.
- Risk: Low (auto)
- Tests: all six GitHub checks green, including the new docs-commands step; 119 frontend tests (15+ new for the transfer screens).
- Reviewer: strengths — clear, honest README with every claim checked against the code. The false sign-out claim was fixed before merge. Remaining small items: an admin "sign everyone out" action and minor tidy-ups (added to B46); a dotnet-ef install step (added to B24).
- PR: see the B16 pull request into development
- Needs the CEO:
  - Add six screenshots under docs/images/ (the places are marked in the README, hidden until you add them).
  - Update the Project's own copy of DEV-ORG.md after merge (Redis removed).
  - Important correction: changing the sign-in key does not sign anyone out. Until the "sign everyone out" action exists (B46), changing passwords is what protects accounts.
  - Still open: change the old passwords and keys, turn on Dependabot alerts, consider moving B22 up, delete the probe/* branches, pause the old "EMS daily build" scheduled task.

## 2026-12-20 — B17 Leave ledger foundation
- Outcome: Done (2 build rounds; finished on 20 Dec after the nightly runs stopped on 5 Dec when a usage limit was hit mid-run)
- What changed:
  - Every change to a leave balance is now kept as a dated record that can never be edited or deleted: the starting balance, leave added each period, leave taken when approved, leave given back when cancelled, and at year end what was carried over and what was lost above the cap. Each record says what caused it, and it is saved at the same moment as the balance change, so the two can't drift apart.
  - People hired or brought back part-way through a leave year now get the periods they missed for that year, worked out the same way as before.
  - Leave rules can no longer have a negative rate or cap. The year-end reset uses the cap from the rule that was in force on the last day of the year, and it refuses to run while any balance still looks doubled from the old reset bug.
  - Two admin tools: a check that the records add up to every balance, and a one-off step that creates starting records for existing balances (it only previews by default, sets aside balances that look doubled, and does nothing if run twice).
  - Database change: a new leave-records table (applied and checked automatically on GitHub).
- Risk: High (auto-approved by CEO standing decision)
- Tests: all six GitHub checks green: 1147 .NET tests passed plus all 35 real SQL Server tests (including tests where two changes hit the same balance at once); migrations apply cleanly with no pending changes.
- Reviewer: strengths — every balance change has its record in the same save, the year-end maths is right, and catch-up never adds leave twice. Three problems found were fixed before merge (negative rates, a future rule's cap, and resetting before the doubled-balance check). Remaining: three catch-up edge cases added to B42; small tidy-ups added to B46, including one rare case where the year-end reset could stay blocked.
- PR: see the B17 pull request into development
- Needs the CEO:
  - After deploying, follow docs/leave-ledger-backfill.md once: preview the starting-records step, fix any balances it flags as doubled (or accept the ones that are genuinely right), then run it. The year-end reset won't run until this is done.
  - Choices made with the recommended defaults (tell me if you want them different): at year end a negative balance is written off back to zero, as before; cancelling last year's leave after the reset gives back only part of it (full fix in B34); people restored from archive get the leave they missed.
  - Still open: change the old passwords and keys from B14, turn on Dependabot alerts, add the README screenshots, consider moving B22 (Node) up, delete the probe/* branches, pause the old "EMS daily build" scheduled task.

## 2026-12-22 — B18 "Why is my balance this number?" view
- Outcome: Done (2 build rounds)
- What changed:
  - Employees have a "Why this balance?" button for each leave type on their leave page. It lists every change behind the balance in plain English, oldest first, with dates, amounts and a running total that ends at the real balance, for example "+2.92 hours accrued for October at the monthly rate of 2.92 hours".
  - Managers and leave admins can open the same view from a new Leave tab on the employee's profile and from the leave admin page; anyone else gets "access denied", without learning whether the person exists.
  - Balance cards show the leave type's name instead of "Leave type #".
  - Before the B17 starting-records step has been run, earlier history shows as one "not yet itemised" line so the total still adds up. If the records ever don't match the balance, the screen says so and shows both numbers.
  - No database change.
- Risk: Medium (auto)
- Tests: all six GitHub checks green: 1239+ .NET tests including 13 new "who can see what" cases; 138 frontend tests. The website's shipped packages still have no known security problems (7 problems exist in test-only tools; added to B22).
- Reviewer: strengths — the total is exact, the wording is plain English, and access is checked before anything is read. One problem introduced (the list could miss the carry-over after an early year-end reset) was fixed before merge. Remaining small items added to B33, B36 and B46.
- PR: see the B18 pull request into development
- Needs the CEO:
  - Employees now see the name of the person who approved their leave. That's the default I chose; say if you'd rather hide it.
  - Leave admins can see every organisation's staff until B33 is done.
  - Still open: run the B17 starting-records step after deploying, change the old passwords and keys from B14, turn on Dependabot alerts, add README screenshots, consider moving B22 (Node and test tools) up, delete the probe/* branches, pause the old "EMS daily build" scheduled task.

## 2026-12-23 — B19 Balance adjustments and opening balances with reasons
- Outcome: Done (2 build rounds)
- What changed:
  - Leave admins can set an opening balance for an employee or adjust a balance up or down, always with a written reason (10 to 500 characters). Each change is saved for good, appears in the "Why this balance?" view with its reason and who made it, and is recorded in the audit trail.
  - Mistakes can't be edited or deleted; they are fixed by reversing the change, which can happen only once. Changes must be dated in the current leave year and not in the future; taking a balance below zero needs an extra confirmation; nobody can change their own balance; only one manual opening per balance per year.
  - Full admins can cancel ("void") a wrong accrual or year-end run with a reason. Every change that run made is reversed in one go, and the period can then be run again correctly. A year-end reset can't be cancelled once anything has happened after it.
  - Database change: new columns and checks on the leave records and runs (applied and checked automatically on GitHub).
- Risk: High (auto-approved by CEO standing decision)
- Tests: all six GitHub checks green: 1444 .NET tests and all 50 real SQL Server tests, including tests where a cancel and another change hit at the same moment; 157 frontend tests.
- Reviewer: strengths — a change can't be reversed twice, a re-run after a cancel can't add leave twice, and the database change is safe. Three problems introduced were fixed before merge (a rare way to get leave twice when cancelling a run, an opening balance that could block the year-end reset, and changes still allowed in an already closed year). Remaining: spotting two leave admins quietly raising each other's balances (added to B20), limiting all of this to the leave admin's own organisation (B33), and small tidy-ups (B46).
- PR: see the B19 pull request into development
- Needs the CEO:
  - Cancelling whole runs is for full admins only until B33 is done; leave admins can adjust single balances. Say if you want this different.
  - Until B20 adds a report, nothing flags two leave admins adjusting each other's balances; the audit trail records every change and who made it.
  - Still open: run the B17 starting-records step after deploying, change the old passwords and keys from B14, turn on Dependabot alerts, add README screenshots, consider moving B22 (Node and test tools) up, delete the probe/* branches, pause the old "EMS daily build" scheduled task.

## 2026-12-24 — B20 Compliance health check, first set of checks
- Outcome: Done (2 build rounds)
- What changed:
  - New admin-only health-check page with 11 plain-English checks, each with a count, a one-line reason it matters and a link to the screen that fixes it: staff with no manager (including a team lead whose own manager has left), documents expiring within 30 days and documents already expired, leave accrual not run for the last completed period, leave requests waiting more than 5 days, staff with no login and staff whose login is disabled or missing, overdue onboarding tasks, and three checks for unusual manual balance changes (two leave admins changing each other's balances, many changes by one person, large totals in a short time).
  - New admin-only list of every manual leave change: adjustments, reversals and cancelled runs, with who did it, when, for which employee, the amount and the reason. It is never cached or logged, and signing out clears it from the browser.
  - Adding a new check takes one new piece of code; no tests need changing.
  - No database change.
- Risk: High (raised from Low because the change list shows names, amounts and reasons; auto-approved by CEO standing decision)
- Tests: all six GitHub checks green: 1656 .NET tests and all 52 real SQL Server tests (including one proving each check's database work doesn't grow with more data); 201 frontend tests.
- Reviewer: strengths — admin-only, never cached or logged, simple to extend. Fixed before merge: the missed team-lead case, screen-reader labels, and clearing the browser's data on sign-out. Remaining: the unusual-change checks can raise false alarms when opening balances are loaded (new task B47); a button to run accrual from the Leave Admin page (new task B48); small items added to B30, B33, B36 and B46.
- PR: see the B20 pull request into development
- Needs the CEO:
  - Choices made with the recommended defaults, easy to change: the change list stays in this task; the unusual-change checks start at two leave admins changing each other's balances within 30 days, one person making 20 changes in 7 days, or more than 76 hours changed in 10 days. Unlike the original plan, a team lead whose own manager has left now counts as "no manager".
  - Still open: run the B17 starting-records step after deploying, change the old passwords and keys from B14, turn on Dependabot alerts, add README screenshots, consider moving B22 (Node and test tools) up, delete the probe/* branches, pause the old "EMS daily build" scheduled task.

## 2026-12-26 — B21 Upgrade from .NET 9 to .NET 10 (LTS)
- Outcome: Done (2 build rounds). The 24 Dec run stalled overnight waiting for a web-search permission nobody could answer; it was restarted on 25 Dec with the research done by the delivery manager. Future runs do their own research so this can't happen again.
- What changed:
  - All 20 projects now run on .NET 10, which Microsoft supports until November 2028 (.NET 9 stopped getting security fixes in November 2026). All Microsoft packages moved to the same .NET 10 version, and a new test keeps them in step.
  - The Docker images now use .NET 10 on Ubuntu, still without administrator rights (the stand-alone sign-in service image too), and EMS shuts down cleanly when Docker stops it.
  - A settings file in the project fixes the .NET version, so your computer builds EMS the same way GitHub does even if a newer .NET is installed.
  - Package security: the scan now reports no known security problems in any package EMS uses (compression, email and sign-in packages updated).
  - The Docker image check now only fails if a locked image can no longer be downloaded, not every time Microsoft rebuilds it.
  - No database change.
- Risk: High (auto-approved by CEO standing decision)
- Tests: all six GitHub checks green: 1664 .NET tests and all 52 real SQL Server tests; 201 frontend tests; migrations unchanged and up to date.
- Reviewer: strengths — nothing left on .NET 9, versions locked together, every .NET 10 change proved in the checks. Four problems were fixed before merge (false alarms on the image check, sign-in packages out of step, no project-wide .NET version setting, two packages with known problems). Remaining: small tidy-ups added to B24 and B46.
- PR: see the B21 pull request into development
- Needs the CEO:
  - Install the .NET 10 SDK on your computer (any 10.0 version from 10.0.100 up); EMS won't build with .NET 9 any more.
  - Still open: run the B17 starting-records step after deploying, change the old passwords and keys from B14, turn on Dependabot alerts, add README screenshots, delete the probe/* branches, pause the old "EMS daily build" scheduled task.

## 2026-12-27 — B22 Move the website and CI from Node 20 to Node 24
- Outcome: Done (1 build round)
- What changed:
  - The website now runs on Node 24, which gets updates until April 2028 (Node 20 stopped in April 2026): the GitHub checks, the website's Docker image (locked to an exact version) and the project settings all match.
  - The website's testing tool moved to Vitest 5; all 201 website tests pass unchanged.
  - The package security scan now shows no warnings at all, for the live website and the build tools (it was 9, including 2 critical). A few build-time packages that had no fixed release are forced to safe versions; the website's 109 icons were checked and build exactly as before.
  - No change to how the website looks or behaves.
- Risk: Medium (auto)
- Tests: all six GitHub checks green; 201 website tests; both package scans clean.
- Reviewer: strengths — a tight change, every Docker image now checked, the forced versions are narrow. No problems introduced worth fixing before merge; small tidy-ups added to B46.
- PR: see the B22 pull request into development
- Needs the CEO:
  - Important: Dependabot (the weekly update suggestions and security alerts set up in B15) has never run, because GitHub reads its settings from your default branch, which is `master` and is 94 changes behind. Please, in GitHub Settings → General, change the default branch to `development`, then in Settings → Code security turn on Dependabot alerts and Dependabot security updates. The repository's scripts/Set-GitHubBranchPolicies.ps1 does the branch part and also adds branch protection (there is none today).
  - Install Node 24 on your computer.
  - Still open: install the .NET 10 SDK (B21), run the B17 starting-records step after deploying, change the old passwords and keys from B14, add README screenshots, delete the probe/* branches, pause the old "EMS daily build" scheduled task.

## 2026-12-28 — B23 GitHub check that every database change has its design file
- Outcome: Done (1 build round)
- What changed:
  - EMS's database changes each come in two files. If the second (the "design" file) is missing or misnamed, EMS silently skips that change, and the old checks didn't notice. A new step at the start of the "Database migrations check" now fails, naming the file, if any change is missing its design file, has a mismatched name, or a design file has no matching change.
  - It passes on all 43 existing changes (36 for EMS, 7 for sign-in). On a throwaway copy with one design file deleted and one misnamed, it failed and named both, before anything else ran.
  - Two documents that wrongly said this mistake was already caught are corrected.
- Risk: Low (auto)
- Tests: all six GitHub checks green; the Tester ran every failing case on spare copies and each gave the right message.
- Reviewer: approved; four small edge-case notes added to B46.
- PR: see the B23 pull request into development
- Needs the CEO:
  - Delete five throwaway branches on GitHub (the proxy won't let me): probe/b23-designer-check, probe/b01-ci-failure, probe/b02-pending-model, probe/b03-failing-case, probe/b27-misconfigured.
  - Still important: in GitHub Settings → General change the default branch to `development`, then turn on Dependabot alerts and security updates in Settings → Code security (Dependabot has never run).
  - Still open: install the .NET 10 SDK and Node 24, run the B17 starting-records step after deploying, change the old passwords and keys from B14, add README screenshots, pause the old "EMS daily build" scheduled task.

## 2026-12-29 — B24 Keep the database tool's version in one place
- Outcome: Done (1 build round)
- What changed:
  - The database tool (dotnet-ef) used for database changes is now listed with its exact version in one project file. Your computer and the GitHub checks both install it with one command, `dotnet tool restore`, instead of the checks installing their own copy.
  - An existing test now checks that file against the database packages, so the tool, the packages and the .NET version can't drift apart; it was shown to fail when they did.
  - The README and contributor guide explain the one-time `dotnet tool restore`.
  - The other item on this task (locking the database server version used by the checks) was already done earlier.
- Risk: Low (auto)
- Tests: all six GitHub checks green first time.
- Reviewer: approved; three small notes added to B46.
- PR: see the B24 pull request into development
- Needs the CEO:
  - On your computer, run `dotnet tool restore` once in the project folder (after installing the .NET 10 SDK).
  - Still important: in GitHub Settings → General change the default branch to `development`, then turn on Dependabot alerts and security updates in Settings → Code security.
  - Still open: install Node 24, delete the probe/* branches on GitHub, run the B17 starting-records step after deploying, change the old passwords and keys from B14, add README screenshots, pause the old "EMS daily build" scheduled task.

## 2026-12-30 — B26 Test harness: request bodies and file uploads
- Outcome: Done (1 build round)
- What changed:
  - The automatic "who can do what" tests could already send requests with data and never write into the project folders (both done in earlier tasks). The one gap was file uploads: these tests can now include a file upload as part of an access check, built fresh each time, with clear messages when something fails.
  - The existing document and leave upload tests now use it; they still send the same files and expect the same answers.
  - Only test code changed; nothing in EMS itself.
- Risk: Low (auto)
- Tests: all six GitHub checks green; 9 new harness tests.
- Reviewer: approved; small notes added to B46.
- PR: see the B26 pull request into development
- Needs the CEO:
  - Still important: in GitHub Settings → General change the default branch to `development`, then turn on Dependabot alerts and security updates in Settings → Code security.
  - Still open: install the .NET 10 SDK and Node 24 (then `dotnet tool restore`), delete the probe/* branches on GitHub, run the B17 starting-records step after deploying, change the old passwords and keys from B14, add README screenshots, pause the old "EMS daily build" scheduled task.

## 2026-12-31 — B28 Only admins can grant powerful roles
- Outcome: Done (2 build rounds)
- What changed:
  - Closed a real security gap: before this, an ordinary staff member who could edit employees could make themselves (or anyone) an admin, or quietly remove admin from someone. There were seven ways to do it: changing roles directly, changing a login's roles, moving someone into a job position that carries admin, creating an employee straight into such a position, scheduling a future position change, linking a login, and sending an invitation.
  - Now one rule covers all of them: only an admin can add or remove the admin role or the leave, attendance or documents admin powers, for anyone including themselves. A refused attempt gets a plain "not allowed" message, nothing changes, and the attempt is recorded in the audit trail. Ordinary roles work as before.
  - Scheduled position changes are checked again when they take effect, as the person who booked them; if that person isn't an admin at that moment and the change would add or remove admin, it is cancelled and recorded. Changes booked before this update are checked the same way.
  - The screens that decide which powers a role carries were already admin-only; tests now prove it.
  - No database change.
- Risk: High (auto-approved by CEO standing decision)
- Tests: all six GitHub checks green; 1827 .NET tests including 100+ new "who can do what" cases, some running the real background jobs.
- Reviewer: strengths — one clear rule in one place, every route covered, refusals change nothing and are audited. A gap found in testing (scheduled changes only checked when booked) was fixed before merge. Remaining: stopping non-admins archiving or ending an admin's employment and stopping the last admin being removed (new task B49); a time-zone bug in "effective now" dates (added to B36); small items in B30 and B46.
- PR: see the B28 pull request into development
- Needs the CEO:
  - Before deploying, run the SQL check in the release notes to list any position changes booked before this update; they will be re-checked when they apply.
  - Still important: in GitHub Settings → General change the default branch to `development`, then turn on Dependabot alerts and security updates in Settings → Code security.
  - Still open: install the .NET 10 SDK and Node 24 (then `dotnet tool restore`), delete the probe/* branches, run the B17 starting-records step after deploying, change the old passwords and keys from B14, add README screenshots, pause the old "EMS daily build" scheduled task.

## 2027-01-01 — B29 Stop the site staff list showing personal details
- Outcome: Done (1 build round)
- What changed:
  - The site staff list used to show every employee's date of birth, phone, email and archive reason to anyone signed in. Now anyone without permission to view employees gets "access denied" (without even learning whether the site exists); admins and people with that permission see exactly what they did before.
  - No screen in the website used this list, so nothing changes for anyone in the app.
  - A full search found no other place leaking personal details this way.
  - A new automatic check flags new code that sends out full employee records.
  - No database change.
- Risk: High (auto-approved by CEO standing decision)
- Tests: all six GitHub checks green first time; 28 new tests.
- Reviewer: approved. Remaining: make the check itself live in the employee service so a future screen can't reuse it unguarded (new task B50); limit employee viewers to their own organisation (added to B33).
- PR: see the B29 pull request into development
- Needs the CEO:
  - Consider moving B49 (protect admins from being removed) up the roadmap.
  - Still important: in GitHub Settings → General change the default branch to `development`, then turn on Dependabot alerts and security updates in Settings → Code security.
  - Still open: install the .NET 10 SDK and Node 24 (then `dotnet tool restore`), delete the probe/* branches, run the B17 starting-records step and the B28 pre-release check before deploying, change the old passwords and keys from B14, add README screenshots, pause the old "EMS daily build" scheduled task.

## 2027-01-02 — B30 One definition of "admin" across EMS
- Outcome: Done (1 build round)
- What changed:
  - EMS decided "is this person an admin?" in 36 places and three different ways, so someone with the "Administrator" role got in on some screens and was refused on others. Now one rule is used everywhere: a role named ADMIN or ADMINISTRATOR, in any capitals, is a full admin.
  - Eight automatic checks stop anyone adding a different admin check later; 44 tests confirm ADMIN and Administrator get the same answer in every area.
  - Website: the "My team" screen no longer guesses whether you're an admin.
  - Who gains what: only people with the "Administrator" role, who now also get the admin screens they were refused before (shifts, tasks, onboarding templates, managing sign-ins, passwords and roles, menus and organisation settings). Nobody loses anything.
  - No database change.
- Risk: High (auto-approved by CEO standing decision)
- Tests: all six GitHub checks green on every push; about 180 new tests; website checks pass.
- Reviewer: approved; confirmed a non-admin can't create or rename a role to "Administrator". Two older risks that B30 now also gives to Administrator users were added to B49: an admin can set another admin's password with no record and without signing them out, and an admin can rename a widely held role to "Administrator" to make all its holders admins at once.
- PR: see the B30 pull request into development
- Needs the CEO:
  - Please confirm you're happy that anyone with the "Administrator" role is a full admin, including setting other users' passwords. If Administrator was meant to be a lesser role, say so and I'll change it.
  - Strongly suggest moving B49 (protect admins) up the roadmap.
  - Still important: in GitHub Settings → General change the default branch to `development`, then turn on Dependabot alerts and security updates in Settings → Code security.
  - Still open: install the .NET 10 SDK and Node 24 (then `dotnet tool restore`), delete the probe/* branches, run the B17 starting-records step and the B28 pre-release check before deploying, change the old passwords and keys from B14, add README screenshots, pause the old "EMS daily build" scheduled task.

## 2027-01-03 — B31 Friendly "not allowed" messages and a safe setup page
- Outcome: Done (1 build round)
- What changed:
  - When EMS refuses something, the website now says "You don't have permission to do this. Ask an administrator." instead of "Request failed with status code 403". If EMS gives a specific reason (for example a leave approval rule), that plain reason shows instead.
  - Other errors get plain wording too (session expired, not found, already changed by someone else, file too large, too many attempts, something went wrong), and uploads and downloads use the same messages. Technical error details can no longer reach the screen.
  - Both setup pages (first-time setup and organisation setup) are for admins only: anyone else sees "not available", and the setup links are hidden from them.
  - Website only; the server already refused these correctly.
- Risk: Low (auto)
- Tests: all six GitHub checks green first time; 241 website tests including 25 new ones.
- Reviewer: approved; small polish notes added to B46.
- PR: see the B31 pull request into development
- Needs the CEO:
  - Strongly suggest moving B49 (protect admins) up the roadmap.
  - Still important: in GitHub Settings → General change the default branch to `development`, then turn on Dependabot alerts and security updates in Settings → Code security.
  - Still open: confirm Administrator = full admin (B30), install the .NET 10 SDK and Node 24 (then `dotnet tool restore`), delete the probe/* branches, run the B17 starting-records step and the B28 pre-release check before deploying, change the old passwords and keys from B14, add README screenshots, pause the old "EMS daily build" scheduled task.
