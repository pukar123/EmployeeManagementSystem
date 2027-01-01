# EMS.API.IntegrationTests — "who can do what"

These tests start the real EMS.API in memory and call its endpoints as different kinds of signed-in user. Each case reads "this user, calling this endpoint, gets this status". They exist so that a later change cannot quietly loosen access without CI going red.

EMS is a personal portfolio project.

## What is real and what is swapped

Real (production registrations): token issuing (`IJwtTokenService`), bearer token validation, the global "must be signed in" rule, the admin policies (`AdminAccess`, `RoleAdmin`, `OrganizationAdmin`, `MenuAdmin`, and since B30 `ShiftAdmin`, `TaskAdmin`, `OnboardingAdmin` and the User Management `UmUserAdmin` and `UmRoleAdmin` mean "is an admin": role ADMIN or ADMINISTRATOR in any case, the one shared rule `Pukar.Shared.Authorization.AdminRoles`; `LeaveAdmin` means "admin or `leave.admin` menu" since B06; `AttendanceAdmin` means "admin or `attendance.admin` menu" since B07; `DocumentAdmin` means "admin or `documents.admin` menu" since B09), and every EMS access service (linked employee, leave admin, attendance admin, document admin and document access, menu and capability checks, manager scope).

Swapped for tests only (`Harness/EmsApiFactory.cs`):

- both databases use EF Core InMemory, with a new database for each test fixture (the SQL Server fixtures use real databases instead, see [SQL Server tests](#sql-server-tests));
- background and seed hosted services are removed (the harness runs the RBAC seed itself);
- Mongo logging is turned off and email goes to a no-op sender;
- the host runs in the `Testing` environment with a test-only signing key, `SeedAdmin:Enabled = false` and one CORS origin in `Cors:AllowedOrigins:0` (B25; the old `Cors:0` workaround is gone). Migrations never run at start-up (`Database:ApplyMigrationsOnStartup` is false by default); a fixture may switch the environment with the `environment` setting;
- each factory has its own temporary web root and private storage root (`{temp}/ems-tests-{guid}/wwwroot` and `/private`, exposed as `Factory.WebRootPath` and `Factory.PrivateRootPath`), deleted when the factory is disposed, so no test writes into `EMS.API/wwwroot` or `EMS.API/App_Data`; the start-up file move (`PrivateFileMoveHostedService`) is removed and `Storage:MovePublicFilesOnStartup` is `false`;
- the real role sync service (`IEmployeeRoleSyncService`) is wrapped, not replaced, by `RecordingEmployeeRoleSyncService`, which notes every call in `Factory.RoleSyncs` and then runs the real service;
- a test-only startup filter (`Harness/TestClientIpStartupFilter.cs`) sets the client IP from the `X-Test-Client-Ip` request header, so rate-limit tests can act as several clients. TestServer otherwise gives every request no IP (one shared `"unknown"` bucket). Production code never reads this header, nor `X-Forwarded-For`.

The auth rate limits (`AuthRateLimiting`) are on, with production defaults, in every fixture. The access fixtures mint tokens in-process and never call `/api/auth/*`, so they never reach a limit.

## Fixtures

| Fixture | What it covers |
|---|---|
| `Access/WhoCanDoWhatTests.cs` | Read-only "who can do what" cases on the shared `TestSeed` (B03). B18 (I1 to I13): the balance explanation endpoints follow the B06 View rule (self, current direct manager, leave admin, admin get 200; other employees, the `leave` and `leave.admin.settings` roles and users with no link get 403; no token gets 401); the fixture adds the `LeaveAccessSeed` roles and `LeaveExplainerSeed` rows for them. B19 (P1 to P7): the four balance adjustment endpoints are 200 for an unlinked leave admin and an admin, the three run endpoints (list, void preview, void) are 200 for an admin and 403 for a leave admin who is not an admin (full admins only until B33); employees, managers, the `leave` and `leave.admin.settings` roles and users with no role get 403, a leave admin linked to E1 gets 403 on E1's own balance, no token gets 401, and an id that does not exist is 403 without access and 404 with it (`Access/LeaveAdjustmentSeed.cs` access rows, ids 71xx). B20 (P1 to P3): the compliance checks, the "Manual leave changes" view and its filter options are 200 for an admin, 403 for a leave admin, a document admin, an attendance admin, a role granted only the `compliance` menu, a manager, an employee and a user with no role, 401 with no token, and an unknown organisation is 404 for an admin but 403 for anyone else (`Access/ComplianceSeed.cs` roles). |
| `Access/LeaveAdjustmentTests.cs` | B19: manual openings, adjustments and reversals through the API on InMemory: one entry with the trimmed reason, shown in "Why this balance?" as "Balance increased by Mia Manager." with its reason and audited (ledger entry Added and balance Modified, with the actor); an opening creates a missing balance and adds to a backfill opening, a second one in the leave year is 400; a reversal is the exact negative, a second reversal and a reversal of a reversal are 400, the list flags the reversed adjustment and holds no id but `entryId`, and the original line's note says "Reversed on …"; reason, amount, date and negative-balance rules are 400s that save nothing; history not complete, archived, no balance and own balance are refused. Organisation 7201 rows (`Access/LeaveAdjustmentSeed.cs`, ids 72xx). |
| `Access/LeaveRunVoidTests.cs` | B19: an accrual void reverses every entry of the run (catch-ups included) in one save and the period then accrues every employee again under a new run; a second void and a pre-ledger run are 400; the void's run and balance changes are audited, its reversals are not. A reset void restores the year-end amounts (negative only with the confirmation), unblocks accrual before its start (G2) and the year resets again as new; a later accrual run or an approval after the reset blocks its void. Own organisations (`Access/LeaveRunVoidSeed.cs`, ids 73xx). |
| `Access/ComplianceHealthTests.cs` | B20: every compliance check through the API on `Access/ComplianceSeed.cs` (ids 98xx in O1, with User Management users for M1, E1, E2 and a disabled one): the counts match the seed, every result has its fields, a one-sentence "why", a Fix route with no id and the severity rule, the response has no score and is `no-store`, an empty organisation is all clear, the Fix screens (directory, documents, tasks) list what the checks counted, and a test-only check registered in the factory appears in its sort position. `ComplianceChecks:PendingLeaveDays = 0` stops the API at start-up with the option named. |
| `Access/LeaveChangeAuditTests.cs` | B20: an opening, an adjustment and its reversal through the B19 endpoints, an accrual run and its void, then the "Manual leave changes" view: one row per change and one for the void (none for its reversal entries), names, amounts, reasons and the reversal note, the admin email fallback, the filters, the 400s, the 1,000-row cap in a second organisation that never shows in the first, and no ids in the JSON. Own organisations 9811 and 9812. |
| `Access/LeaveBalanceExplanationTests.cs` | B18 (I14 to I21): "Why is my balance this number?" through the API. E1's own explanation lists Opening, Accrual, Taken (approved by "Mia Manager") and a partial Refund with running totals 40.00, 42.92, 26.92 and 34.92, ending at the stored balance; a balance with no entries is `HistoryNotStarted` with one "not yet itemised" line; an opening entry that does not match the balance is `DoesNotAddUp` with both totals in the message; no balance is `NoBalance` (200); the raw JSON has no `id`/`...Id` property and no `inputsJson`; a former and an archived report are 403 for their old manager (no body); an unknown leave type is 404 for an admin and 403 for someone without access; balance list items carry `leaveTypeName` and `unitLabel`. Adds `Access/LeaveExplainerSeed.cs` rows (ids 94xx), dated in the current year. |
| `Access/RoleGrantAccessTests.cs` | B28: only an admin can give or remove an admin-level role (ADMIN, ADMINISTRATOR, or a role with the `leave.admin`, `attendance.admin` or `documents.admin` menu) on every route that changes who holds a role: direct overrides, linked-user roles, position transfer, create employee, scheduled position change, link an existing login and send an invitation. Non-admin HR users (`employees.access`, `employees.manage`) and a leave admin get 403 with a generic `{ message }` (round 2: it never names roles; the audit row does), for themselves and others, when adding or removing such a role (including the removal a role sync would make); nothing changes (rows, login roles, position, history, scheduled changes, link, invitations, no sync) and exactly one `EmployeeRoleGrant` / `Refused` audit row is written. Ordinary roles work as before, an unchanged admin role does not block, admins and ADMINISTRATOR can do everything, the capability check still comes first (bare 403, no audit) and a missing employee is 404. Scheduled position moves are checked again when the job applies them, as the person who scheduled them (round 2): an admin's move applies; a non-admin's move that would now give or take away an admin-level role (a demotion or promotion in between, or a change with no recorded scheduler) is cancelled with a reason and one `ScheduledPositionChangeApplied` Refused row, and nothing changes; scheduling a move into the current position is 400. The outbox gives an admin-created employee in an admin position its login and ADMIN, and a refused create queues nothing; the position roles, role menus and capabilities, menus and User Management user and role screens stay admin-only; the internal roles route refuses a user token; accepting an invitation changes no roles. Swaps the employee number allocator for `Harness/SequentialEmployeeNumberAllocator.cs` (InMemory cannot run its SQL). Own rows (`Access/RoleGrantSeed.cs`, ids 28xx); every test adds its own target employees. |
| `Access/RoleGrantWithoutRoleMetadataTests.cs` | B28 AC-5: with no User Management roles at all (so no role metadata), a non-admin still cannot give ADMIN through direct overrides, and an ordinary role still works. |
| `Access/RoleGrantAuditFailureTests.cs` | B28 AC-27: when the refused-attempt audit row cannot be written (`Harness/FailingAuditTrailRepository.cs`), the request is still refused with the 403 message and nothing changes. |
| `Access/AdminParityTests.cs` | B30: one definition of "admin". A parity matrix over about 45 endpoints (shifts, tasks, onboarding templates, the User Management users and roles screens, every `AdminAccess`, `RoleAdmin`, `OrganizationAdmin` and `MenuAdmin` endpoint, the leave, attendance and document admin areas, the employee and manager team service checks, navigation): the four admin names (`Admin`, `ADMINISTRATOR`, `Administrator`, `administrator`) get the identical status, never 401 or 403, and for read rows the identical item count; on every admin-only row the employee, manager, HR (all four `employees.*` capabilities), leave, attendance and document admins and a user with no role still get 403 and no token 401. `GET api/employee-access/me` returns `isAdmin` (true for every admin name, false for HR). Writes use a new name or row per persona, or an id that does not exist, so the personas do not change each other's answers. Own rows (HR role capabilities, E2 tasks ids 30000 to 30010) plus the leave, explainer, adjustment and compliance access seeds. |
| `Access/SiteStaffAccessTests.cs` | B29: `GET api/Sites/{siteId}/employees` (the full employee record) is only for admins (ADMIN, ADMINISTRATOR) and roles with `employees.view` or a capability that implies it (`employees.manage`, `employees.access`, `employees.export`). A plain employee (even for their own site), a manager without `employees.view` (even where a direct report works) and a signed-in user with no role get a bare 403, also for a missing or soft-deleted site; no token is 401. Allowed callers get the same list as before (every linked employee, archived ones with their archive reason included, all fields, by last name then first name; an O2 site still lists its O2 staff until B33) and 404 for a missing or deleted site. Own rows (`Access/SiteStaffSeed.cs`, ids 29xx). |
| `Access/AdminSetupAccessTests.cs` | B04: role assignment and setup writes are admin-only, their reads stay open. Adds its own rows (`Access/AdminSetupSeed.cs`), so its writes never touch the shared seed. |
| `Access/LeaveAccessTests.cs` | B06: leave requests, balances and attachments are reachable only by the employee, their current direct manager (read and approve only, no attachments) and leave admins (admin or `leave.admin` menu); the `LeaveAdmin` policy and the admin summary follow the same rule. Adds its own rows and attachment files (`Access/LeaveAccessSeed.cs`, written under the private root since B08) and removes the files afterwards. B17 (L-I6): both `/api/LeaveLedger` endpoints are 200 for an Admin and 403 for a leave admin who is not an Admin, an employee, a manager and a user with no role; 401 without a token. |
| `Access/AttendanceAccessTests.cs` | B07: check-in, check-out and breaks are for the caller's own linked employee (server times) unless the caller is an attendance admin (admin or `attendance.admin` menu); manual entries need the `AttendanceAdmin` policy; records and summaries are for self, attendance admins and the current direct manager; reports, analytics and exports are scoped on the server (self, self plus direct reports, or everyone for attendance admins), with content checks on the counts, the absenteeism head count and the CSV rows. Adds its own rows (`Access/AttendanceAccessSeed.cs`, ids 98xx); each state-changing case uses its own employee or open session. |
| `Access/DocumentAccessTests.cs` | B09: employee documents are for the employee, their current direct manager (read-only, needs `manager.team`) and document admins (admin or `documents.admin` menu); `employees.view` and `employees.manage` grant nothing over documents. Uploads, changes and deletes need the `DocumentAdmin` policy, and a refused upload writes no row and no file. Listing every document is for document admins only; lists are paged (default 25, at most 100) and scoped on the server. Unknown ids are 403 for non-admins (404 or an empty page for document admins). Also checks the `documents.admin` seed row and the portal's `canManageAllDocuments` flag. Adds its own rows and files (`Access/DocumentAccessSeed.cs`, ids 87xx, files under the factory's private root); each change case uses its own document. |
| `Access/LeaveYearResetTests.cs` | B11: the leave-year reset (`POST /api/LeaveOperations/year-reset/run`, as admin) carries each balance's leftover leave once, capped by the leave type's carry-forward limit: carry 10 / 0 / 15 for 15 available with limit 10, −3 available, and 15 available with no limit; opening, accrued, used and adjusted become 0 and the balance endpoint's `availableAmount` equals the carry. Running it again for the same start returns 200 with `alreadyReset = true` and `balancesReset = 0` and leaves every amount the same (B12). Adds its own organisation and rows (`Access/LeaveYearResetSeed.cs`, ids 95xx). B17 (L-I7): the seeded balances get their opening entries from the ledger backfill in set-up, and every case ends with `Harness/LedgerAssert.cs` (sum of entries = stored balance). |
| `Access/LeaveAccrualRunTests.cs` | B12 (I1 to I7): accrual (`POST /api/LeaveOperations/accrual/run`) runs once per leave type and period: the first run accrues and creates a missing balance, the same month again is a 200 with `alreadyAccrued = true` and the "Already accrued for 1–30 November 2026" message and changes nothing, the next month accrues once more. A reset for the same start again is a 200 with `alreadyReset = true`; an older reset after a newer one (G1) and accrual dated before the latest reset (G2) are 400s; employees get 403 and anonymous callers 401. Adds its own organisations and rows (`Access/LeaveAccrualRunSeed.cs`, ids 93xx). B17 (L-I7): opening entries from the ledger backfill in set-up, and `LedgerAssert` after every case. |
| `Access/LeaveLedgerTests.cs` | B17 (L-I1 to L-I5): the leave ledger through the API. Approve then cancel writes one `Taken` (−3.00, with the approver's user id) and one `Refund`; re-running an accrued November after a new hire is entered is a 200 with `alreadyAccrued = true`, `employeesCaughtUp = 1` and a message naming November, and writes one catch-up entry (0.61) pointing at the November run; the year reset writes `Forfeit` −5 / `YearEndClose` −10 / `CarryForward` +10 (E11), `Forfeit` +3 (E12) and −15 / +15 (E13) and the consistency endpoint then reports no difference; the backfill is a dry run by default, writes openings once (zero included), holds back the doubled-looking balance until it is accepted by id; the consistency endpoint lists a hand-made difference (0.50) and a balance with no opening. Every case ends with `LedgerAssert`. Adds its own organisations and rows (`Access/LeaveLedgerSeed.cs`, ids 92xx; 91xx is taken by the safe-upload fixture). |
| `Access/FileStorageTests.cs` | B08: documents and leave attachments are stored in the private root and downloadable only through `GET .../{id}/file` (401 without a token; leave keeps the B06 403); old public URLs and every other web-root path return 404 while logos stay public; responses carry `downloadUrl` and no storage path; unsafe stored paths return 404 and delete never touches a file outside the private root. |
| `Storage/PrivateFileStoreTests.cs` | B08: plain unit tests (no host) for the private store's path safety, including the sibling-folder regression, saving, safe delete and the "private root inside the web root" start-up check. |
| `Storage/PublicToPrivateFileMoverTests.cs`, `Storage/PrivateFileMoveHostedServiceTests.cs` | B08: the repeatable move from `wwwroot/attachments` into the private root (EF Core InMemory, temporary folders), and that a failing move never stops start-up. |
| `Storage/StorageStartupCheckTests.cs` | B08: the API does not start when `Storage:PrivateRoot` is inside the web root. |
| `Startup/StartupSettingsCheckTests.cs` | B14 U1–U11: plain unit tests (no host) for the start-up rules R1–R10: missing, short (characters and UTF-8 bytes), known or `change-me` signing keys; RSA key set; blank EMS connection string; seed admin with a blank, known, `change-me` or weak password or a blank email (and seed off with no password passes); no CORS origin outside Development; `Cors:AllowedOrigins` is the setting read; no message contains the refused value. |
| `Startup/StartupRefusalTests.cs` | B14 I1–I13: the real host refuses to start with an example key, a 31-character key, a known or empty seed password, and in Production without a CORS origin, and starts in Production with `Cors:AllowedOrigins:0`. The W1 warning for old public files is logged once in Production with the move off (captured with `Harness/RecordingLogger.cs`), and not with the move on, with no files, or in Development. On Linux, a read-only private root stops start-up (R11). |
| `Startup/LegacyPublicFilesCountTests.cs` | B14 U12: the W1 detector counts files under `attachments/Employee` and `attachments/Leave` only, and a missing folder counts as zero. |
| `Auth/RegistrationClosedTests.cs` | B05: default settings. Self-registration returns 404 and creates nothing; invitation acceptance and sign-in still work. |
| `Auth/SignInPerIpLimitTests.cs` | B05: sign-in per-IP limit (3 in this host), the shared 429 shape, CORS headers on a 429, other endpoints unaffected. |
| `Auth/PerEmailLimitTests.cs` | B05: per-email limits for sign-in and forgot-password (2 in this host), across IPs, with email normalisation, and no counter for an email over 320 characters. |
| `Auth/OtherAuthEndpointLimitTests.cs` | B05: per-IP limits for forgot-password, refresh, reset-password and invitation acceptance (2 each in this host). |
| `Auth/RateLimitingDisabledTests.cs` | B05: `AuthRateLimiting:Enabled = false` turns every limit off (B13_15b: including failed sign-ins per email and address). |
| `Auth/AccountLockoutTests.cs` | B13: sign-in lockout end to end with a fake clock, counted password checks, a gated email sender and a counted forgot-password queue. |
| `Auth/SignInLockoutDisabledTests.cs` | B13_15a: `SignInLockout:Enabled = false` never locks. |
| `SqlServer/AccountLockoutSqlServerTests.cs` | B13_S1–S4: lockout columns after migration, case forms, parallel failures and serialised saves (`SqlServer/SignInSaveGateInterceptor.cs`). |
| `Auth/AuthRequestSizeTests.cs` | B05 review: a body over 16 KB on any anonymous auth action gets 413; normal bodies are unaffected. |
| `SqlServer/SqlServerHarnessTests.cs` | B27-01 (SQL Server): both test databases exist, every EMS and User Management migration is applied (none pending), and the RBAC seed ran. |
| `SqlServer/LeaveConcurrencyTests.cs` | B27-02 to B27-04 (SQL Server): a stale second save of a leave request throws `DbUpdateConcurrencyException` and the first change and a new `RowVersion` are kept; an approve that meets a test-only one-shot clash (`SqlServer/OneShotClashInterceptor.cs`, generalised in B12) returns 409 with the conflict message and saves neither the status nor the balance deduction; the same approve without the clash returns 200 and deducts the balance. |
| `SqlServer/LeaveAccrualRunConcurrencyTests.cs` | B12 S1 to S9 (SQL Server): a second accrual record for the same organisation, leave type and period, or a second year-reset record for the same start (no leave type), is refused by its filtered unique index; the kind/leave-type check constraint refuses mismatched rows; with a one-shot balance clash armed, approve and cancel return 409 with the balance conflict message, accrual and year reset return 409 with nothing saved and no run record, and the clash's change is always kept; a re-run then works once. Accrual that meets another run's record for the same period returns 409 `AccrualRunCollision`. `LeaveBalances.RowVersion` is generated on insert and changes on update. |
| `SqlServer/LeaveLedgerSqlServerTests.cs` | B17 L-S1 to L-S12 (SQL Server): the ledger table's indexes (with unique and filter flags), its four check constraints, the enabled INSTEAD OF UPDATE, DELETE trigger and `LeaveAccrualRuns.RecordsLedgerEntries` (bit, not null, default 0); `UPDATE` and `DELETE` of an entry fail with error 51017 and change nothing; a second opening, a second `Taken` for a request, a second accrual for a balance and run, a positive `Taken`, an accrual with no run and an opening with a request id are refused. With a one-shot balance clash (`OneShotClashInterceptor.ArmBalanceTouch`, which changes only the row version), approve, cancel, accrual, year reset and backfill return 409 and save no entry, and a re-run then works. Two catch-ups at once (`ArmLedgerAccrualInsert`) give one 409 and exactly one entry; two approvals on the same balance held until both have read it (`SqlServer/LeaveBalanceSaveBarrierInterceptor.cs`) give one 200 and one 409 and one `Taken` entry. The backfill writes openings once and holds back the flagged balance; a run record inserted with the B12 backfill script's column list gets `RecordsLedgerEntries = 0` and is never caught up. Every case ends with `LedgerAssert`. |
| `SqlServer/LeaveAdjustmentSqlServerTests.cs` | B19 S1 to S7 (SQL Server): the `Reason` and `ReversesEntryId` columns, `UX_LeaveLedgerEntries_Reverses` (unique, filtered), the self foreign key (no cascade), the new and widened check constraints, the run void columns and both B12 unique indexes limited to live runs; rows breaking a B19 rule are refused (reversal without a target, adjustment without or with a short reason, opening of 0, a non-reversal pointing at an entry, a second reversal, a void without a reason) and B19 entries cannot be changed (51017). An adjustment during a balance clash is 409 with no entry and no audit row; two reversals of one entry, an adjustment and an approval, and an adjustment and a year reset at once each give one 200 and one 409. Every reversal saved is the exact negative of its original. |
| `SqlServer/LeaveRunVoidSqlServerTests.cs` | B19 S8 to S13 (SQL Server): a void during a balance clash is 409 with no reversal and the run still live; two voids of one run at once give one 409 and one set of reversals; after a void and a re-run there are two run rows and a direct insert of a second live run is refused by `UX_LeaveAccrualRuns_Accrual_Period`; a reset void then re-run works; a reset void after a real approval is 400. The migration's `Down` on a database without B19 rows restores the B17 shape (trigger untouched) and refuses with 51019 once a voided run exists. |
| `SqlServer/ComplianceQueryBudgetSqlServerTests.cs` | B20 S1 and S2 (SQL Server): with `SqlServer/CommandCountingInterceptor.cs`, every compliance check sends the same number of commands for a 1× and a 10× seed (2 for the accrual check, 1 for each other) and counts exactly ten times more, which also proves every query translates; the audit view sends the same number of commands for a page of 3 and of 30 rows. |
| `SqlServer/DocumentLinkTests.cs` | B27-05 and B27-06 (SQL Server, B09 regression): editing a document with the same owner keeps exactly one active `EmployeeDocuments` row; owner A to B and back to A leaves one row per employee, A active and B retired. |
| `SqlServer/SignInEmailCaseTests.cs` | B27-07 and B27-08 (SQL Server, base for B13): sign-in with a differently cased email returns 200 for the seeded user; a `NormalizedEmail` that differs only in case is refused by the unique index, and a different-case `==` query finds the existing row. |

## Running

```
dotnet test EMS.API.IntegrationTests
```

Without `EMS_TEST_SQLSERVER` the SQL Server fixtures are reported as skipped; everything else runs on InMemory. See [SQL Server tests](#sql-server-tests).

## Adding a case

Most cases are one row in a fixture's `StatusCases()` (for example `Access/WhoCanDoWhatTests.cs`). The `Case(...)` helper lives on `AccessTestFixture`, so every fixture uses the same row shape.

### 1. Choose a user

Use `TestUsers`:

| User | Meaning |
|---|---|
| `TestUsers.Anonymous` | no token |
| `TestUsers.NoRole` | signed in, no roles, no linked employee |
| `TestUsers.Employee(TestSeed.E1)` | role `Employee`, linked to E1 |
| `TestUsers.Manager(TestSeed.M1)` | role `Manager`, linked to M1 |
| `TestUsers.Admin` | role `Admin`, no linked employee |
| `TestUsers.AdminWithUntrustedSigningKey` | Admin token signed with a key the API does not trust |
| `TestUsers.LinkedTo(TestSeed.E2, "HR")` | any role names, linked to a seeded employee |
| `TestUsers.Unlinked("HR")` | any role names, no linked employee |

"Linked" means the token's `sub` equals the employee's `ExternalIdentityKey`. Role names are upper-cased by EMS into role keys (`Manager` becomes `MANAGER`).

### 2. Use `TestSeed` names, never numbers

`TestSeed.O1.Id`, `TestSeed.M1.EmployeeId`, `TestSeed.E1.EmployeeId`, `TestSeed.E2.EmployeeId`.

Starting data: organisation O1; M1 (manager), E1 (reports to M1), E2 (no manager). Menus and ADMIN rights come from the real RBAC seed. `MANAGER` has the `manager.team` menu. `EMPLOYEE` has no rights.

### 3. Add the row

Allowed:

```csharp
yield return Case("B04-1", TestUsers.Manager(TestSeed.M1), HttpMethod.Get, EmployeeProfile(TestSeed.E1), HttpStatusCode.OK);
```

Denied (signed in, not allowed):

```csharp
yield return Case("B04-2", TestUsers.Employee(TestSeed.E1), HttpMethod.Get, AdminMenuAccess, HttpStatusCode.Forbidden);
```

Not signed in:

```csharp
yield return Case("B04-3", TestUsers.Anonymous, HttpMethod.Get, EmployeePortal, HttpStatusCode.Unauthorized);
```

With a JSON body (an allowed create or update). Pass the API's own request model; it is sent as camelCase JSON, the same shape the web client sends:

```csharp
yield return Case("B04-14", TestUsers.Admin, HttpMethod.Post, "/api/Departments", HttpStatusCode.Created,
    new DepartmentDTO { OrganizationId = TestSeed.O1.Id, Name = "B04 Dept", IsActive = true });
```

A denied case needs no body: authorisation runs before model binding, so the request is refused first.

With a file upload (B26). Pass an `UploadBody` instead of a JSON body; it is sent as `multipart/form-data`, the same shape the web client sends. Take the file bytes from `Harness/UploadTestFiles.cs` (`UploadBody.Pdf` uses `UploadTestFiles.Pdf`), and give every allowed upload its own file name:

```csharp
yield return Case("B26-01", TestUsers.Admin, HttpMethod.Post, "/api/Documents", HttpStatusCode.Created,
    UploadBody.Pdf("b26-01 contract.pdf", "B26-01",
        ("employeeId", E1.ToString(CultureInfo.InvariantCulture)),
        ("documentTypeId", DocumentAccessSeed.TypeContract.ToString(CultureInfo.InvariantCulture)),
        ("name", "B26-01 upload")));
```

Use `new UploadBody(files, fields)` with `UploadFilePart` for other file types or more than one file. The request content is built fresh for every send, so one `UploadBody` can be sent more than once. Never pass a `MultipartFormDataContent` (or any `HttpContent`) as the body: the case fails with an `ArgumentException` before anything is sent. Uploaded files land under `Factory.PrivateRootPath` (documents, leave attachments) or `Factory.WebRootPath` (public logos), never in the repository. Tests that check stored bytes, file names or download headers keep their own helpers (`SafeUploadTests`, `FileStorageTests`).

`ExpectStatusAsync(user, method, path, expected, body)` takes the same optional body (JSON or `UploadBody`) in a normal `[Test]`.

To check the response body as well, write a normal `[Test]` that calls `ExpectStatusAsync(...)` (it returns the body) and then `ParseJson(...)`. See the C4 to C6 tests for examples.

### 4. Check what happened behind the response

- `Factory.QueryDatabaseAsync(db => ...)` reads the EMS database in a fresh scope, for example to show a refused delete left the row in place.
- `Factory.ChangeDatabaseAsync(db => ...)` adds a fixture's own rows in a fresh scope and saves them (use it from the fixture's `[OneTimeSetUp]`).
- `Factory.RoleSyncs.Calls` lists every `SyncEmployeesForPositionAsync` and `SyncEmployeeAsync` call the API started. A "no sync ran" check is only meaningful next to an allowed case that shows a sync is recorded (see B04-01 to B04-03).

A failed case reports the user, the method and path, the expected and actual status, and the start of the response body, so the CI annotation explains the failure on its own.

## Auth endpoint and rate-limit tests

Fixtures that call the anonymous auth endpoints derive from `Harness/AuthEndpointTestFixture.cs` (itself an `AccessTestFixture`):

- **Settings per fixture.** Override `HostSettings` to give the fixture's host its own settings, for example low limits: `["AuthRateLimiting:SignInPerIp:PermitLimit"] = "3"`. They are applied after the harness defaults. Each fixture has its own host, so its limiter counters start at zero.
- **One counter per test.** Tests in a fixture share the host, so every test uses its own client IPs (the `clientIp` argument, sent as `X-Test-Client-Ip`) and its own email addresses. Use long windows (minutes) and never wait for a window to end, so a slow CI run cannot reset a counter mid-test.
- **Calling.** `PostAsync(description, path, body, clientIp, origin)` sends JSON anonymously; `PostEmptyJsonAsync` sends an empty JSON body; `GetAsAsync` calls as a `TestUser`. Each returns an `AuthCallResult` (status, body, headers).
- **Checking.** `AssertStatus`, `AssertNotRateLimited`, and `AssertRateLimited`, which checks the whole 429 contract: `Retry-After` in whole seconds (at least 1), JSON `code = rate_limited`, the fixed message, and `retryAfterSeconds` equal to the header.
- **Seeding User Management.** `SeedUserAsync(email, password)` adds a user hashed by the API's own `IPasswordHasher`; `SeedInvitationAsync(email)` adds an inactive user with a pending invitation and returns the raw token; `FindUserAsync(email)` reads one back. Underneath they use `Factory.ChangeUserManagementDatabaseAsync((db, services) => ...)` and `Factory.QueryUserManagementDatabaseAsync(db => ...)`, which mirror the EMS database helpers.

Self-registration is off by default, so never create test users through `/api/auth/register`; seed them.

## Rules

- **Cases that change data create their own rows.** All tests in a fixture share one database, and the starting cases only read. If a case creates, updates or deletes something, it adds the rows it needs first (or lives in its own fixture class deriving from `AccessTestFixture`, which gets its own database). Never change the shared seed rows.
- **Do not run fixtures in parallel.** `Program.cs` sets the static Serilog logger.
- **Files stay in the factory's temporary folders.** Documents and leave attachments live under `Factory.PrivateRootPath` (the host's `Storage:PrivateRoot`); public files under `Factory.WebRootPath`. Plant or check files only there, never in the repository. Both folders are deleted when the factory is disposed; `LeaveAccessTests` also deletes its request folders in `[OneTimeTearDown]`.
- **Know what InMemory cannot do.** Cases that need a real database (clash protection, unique indexes, case-insensitive matching, rollbacks) belong in a SQL Server fixture; see [SQL Server tests](#sql-server-tests). Do not force them through InMemory.

## SQL Server tests

A few rules only a real SQL Server checks. These fixtures (folder `SqlServer/`, category `SqlServer`) run against SQL Server 2022 and are skipped unless `EMS_TEST_SQLSERVER` is set (B27).

### What InMemory does not do

- No real transactions or rollbacks.
- `rowversion` is never generated, so there are no concurrency conflicts.
- Unique indexes (including filtered ones) are not enforced.
- Foreign keys and delete behaviour are not enforced.
- String comparison is ordinal (case-sensitive), where SQL Server's default collation (`SQL_Latin1_General_CP1_CI_AS`) is case-insensitive.
- No raw SQL or sequences (for example employee number allocation).
- Migrations are not applied: the schema comes from the model, not the migrations.

### When to use the SQL Server fixture

When a test depends on any item above: clash protection (B12 balances), unique rules (B09 document links, B37 one open attendance session), case-insensitive lookups (B13 lockout per email), or rollbacks.

### How

- Derive from `Harness/SqlServerTestFixture.cs` (itself an `AccessTestFixture`, so `ExpectStatusAsync`, `Case`, `ParseJson` and the `Factory` helpers work the same). It is `[Category("SqlServer")]` and `[NonParallelizable]`; derived fixtures inherit both.
- Each fixture gets two new databases on the server, `ems_t_{guid}` (EMS) and `um_t_{guid}` (User Management). They are created by applying every migration with `MigrateAsync` (User Management first, then EMS), then the real RBAC seed runs. Both are dropped after the fixture; a failed drop is only a warning.
- **Seed your own rows and let the database assign ids.** Use `Seed` (`Harness/SqlServerSeed.cs`) in the fixture's `[OneTimeSetUp]`: it adds organisations, employees (linked to a fresh user id, so `TestUsers.LinkedTo(employee, ...)` works), menus for role keys, leave types, balances, requests, document types, documents and User Management users, and returns their ids. Never use `TestSeed` or explicit ids: they are identity columns on SQL Server.
- Keep cases deterministic: no "send two requests at once and hope". For a clash, override `CreateAppInterceptors` with a test-only one-shot interceptor, as `LeaveConcurrencyTests` does.
- If `EMS_TEST_SQLSERVER` is set but the server cannot be reached or a migration fails, every test in the fixture fails (never skips) with the name of the failed step. Connection strings and the password are never written to the output.

### Run locally

Start a SQL Server 2022 container, set `EMS_TEST_SQLSERVER` to a server-level connection string (any database name in it is ignored), and run only these tests:

```
docker run -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD=<your-local-password> -p 1433:1433 -d mcr.microsoft.com/mssql/server:2022-latest
export EMS_TEST_SQLSERVER="Server=localhost,1433;User Id=sa;Password=<your-local-password>;TrustServerCertificate=True"
dotnet test EMS.API.IntegrationTests --filter TestCategory=SqlServer
```

(PowerShell: `$env:EMS_TEST_SQLSERVER = "..."`.) Set the variable in your shell only, never in `appsettings*.json` or any committed file. Without it these tests are skipped. A run that is killed can leave `ems_t_...` / `um_t_...` databases behind; drop them by name (`DROP DATABASE [ems_t_...]`).

### CI

The job **SQL Server integration tests** builds this project, starts its own SQL Server 2022 service container (CI-only throwaway password in the workflow) and runs `dotnet test --filter "TestCategory=SqlServer"`. Failed tests show as annotations, the TRX is kept as the `dotnet-test-results-sqlserver` artifact, and the job fails if no SqlServer test ran or any was skipped. It then warns if a test database was left behind. The `Backend build and test` job still runs these fixtures without the variable, so there they are skipped.
