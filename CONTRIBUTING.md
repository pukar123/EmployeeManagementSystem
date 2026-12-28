# Contributing and Git workflow

## Branch model: Development → Pre-Prod → Prod

| Branch | Role |
|--------|------|
| `development` | Integration branch. All feature work merges here via pull request. |
| `pre-prod` | UAT / stabilization. Promoted from `development` after QA. |
| `prod` | Production-aligned code. Promoted from `pre-prod` after UAT sign-off. |

Do **not** commit directly to `development`, `pre-prod`, or `prod`. Use **feature branches** cut from `development`, then delete the feature branch after the PR is merged.

```text
feature/*  →  (PR)  →  development  →  (promote)  →  pre-prod  →  (promote)  →  prod
```

### Daily developer flow

1. `git fetch origin` and `git checkout development` then `git pull`.
2. `git checkout -b feature/short-description`.
3. Commit and `git push -u origin feature/short-description`.
4. Open a **Pull Request** into **`development`**. After review, merge the PR.
5. Delete the remote feature branch (GitHub offers this after merge). Locally: `git checkout development && git pull && git branch -d feature/short-description`.

### Release promotions

- **development → pre-prod**: Open a PR when the dev build is ready for UAT; merge after QA.
- **pre-prod → prod**: Open a PR after UAT approval; tag releases on `prod` as needed (e.g. `v1.0.0`).

### Long-lived branches on GitHub

These branches already exist on `origin`: `development`, `pre-prod`, `prod` (initially aligned with `master`). New work targets **`development`** by default.

---

## GitHub one-time setup (default branch + protection)

Enforcement (“never touch” long-lived branches) is done on GitHub with **branch protection** and by making **`development`** the **default branch**.

### Option A — Script (recommended)

1. Create a [Personal Access Token](https://github.com/settings/tokens) (classic) with scope **`repo`** (full control of private repositories), or a fine-grained token with **Administration** and **Contents** on this repository.
2. In PowerShell from the repo root:

   ```powershell
   $env:GITHUB_TOKEN = "your_token_here"
   .\scripts\Set-GitHubBranchPolicies.ps1
   ```

   This sets the default branch to **`development`** and applies protection to **`development`**, **`pre-prod`**, and **`prod`**: pull request required before merge, force-push disabled, branch deletion disabled.

### Option B — Web UI

1. **Default branch**  
   Repository **Settings** → **General** → **Default branch** → switch to **`development`** → **Update**.

2. **Branch protection** (repeat for each branch: `development`, `pre-prod`, `prod`)  
   **Settings** → **Branches** → **Add branch protection rule**  
   - **Branch name pattern**: exact branch name (e.g. `development`).  
   - Enable **Require a pull request before merging** (set required approvals as your team needs).  
   - Enable **Do not allow bypassing the above settings** (optional but strict).  
   - Disable **Allow force pushes**.  
   - Enable **Do not allow deletions** (if available in your plan/UI).

   Alternatively use **Rules** → **Rulesets** (new UI) with the same intent for those three branches.

---

## Optional tooling

- Install [GitHub CLI](https://cli.github.com/) (`gh`) for PRs and API tasks from the terminal.
- dotnet-ef is a local tool pinned in `.config/dotnet-tools.json`: run `dotnet tool restore` once from the repository root, and again whenever that file changes. `dotnet ef` then works from the root or any project folder with no global install (a global dotnet-ef, if you have one, is not the one used).

### Moving .NET versions

`global.json` (the SDK band), the EF Core and ASP.NET Core package versions (with Microsoft.Extensions and Microsoft.Bcl.Cryptography), and `.config/dotnet-tools.json` (dotnet-ef) move together in one change. `EMS.ArchitectureTests` (`PlatformVersionTests`) fails if they differ.

## Continuous integration

GitHub Actions (`.github/workflows/ci.yml`) runs on every push and every pull request:

- **Backend build and test**: `dotnet restore`, `dotnet build` and `dotnet test` for `EmployeeManagementSystem.sln` (.NET 10), and a separate build of `Pukar.Usermanagement/tools/GenRsaKey` (it is in no solution). The SDK comes from `global.json` at the repository root (the .NET 10 band, `rollForward: latestFeature`), which `setup-dotnet` reads (`global-json-file`), so neither CI nor a machine with a newer SDK (for example 11.0) builds with anything but a .NET 10 SDK; each .NET job shows the SDK and runtimes as a notice. The backend job also lists every vulnerable package, transitive ones included (`dotnet list package --vulnerable --include-transitive`), as a notice; restore lists NuGet audit warnings (NU190x) and the build lists obsoletion warnings as annotations (B21). Compile errors and failed tests show as annotations on the check run; the test result (`.trx`) files are kept as a workflow artifact for 7 days.
- **Frontend lint, test and build**: `npm ci`, then **Audit production dependencies** (`npm audit --omit=dev --audit-level=high`: any high or critical advisory in a production dependency fails the job, B15), then `npm run lint`, `npm test` and `npm run build` in `ems-web` (Node 24 LTS, B22). Lint errors, failed tests, audit findings and build errors show as annotations. Build-only tools (`shadcn`, `@svgr/webpack`) are development dependencies, so they are not in the production audit or the runtime image.

- **Database migrations check**: its first step, **Migration Designer files (B23)** (`.github/scripts/check-migration-designers.sh`, no SDK or database needed), fails if a migration in `EMS.Domain/Database/Migrations` or `Pukar.Usermanagement.Domain/Migrations` has no `.Designer.cs`, a Designer has no matching migration, a Designer's `[Migration]` id differs from its file name or its `[DbContext]` names the wrong context, a migration file holds those attributes itself, an id is used twice, an unlisted `.cs` file is in a Migrations folder, or a model snapshot is in a folder the script does not list; run it locally from the repository root with `bash .github/scripts/check-migration-designers.sh`. The job then restores dotnet-ef from `.config/dotnet-tools.json` (`dotnet tool restore` at the repository root, B24), shows the dotnet-ef version it uses (run from `EMS.API`, as the EF steps are) as a notice and fails if that is not the manifest's version, then builds `EMS.API` (Release). Every EF command it runs passes `--context` (`AppDbContext` or `UserManagementDbContext`), which `dotnet ef` needs here because it finds both contexts. With no connection string configured (B14), it runs `migrations list --no-connect` for both contexts (the design-time factories fall back to a placeholder) and `migrations has-pending-model-changes` (the EF model must match the latest migration snapshot) and applies every EMS migration (with `--connection`) to a new, empty SQL Server 2022 database in a throwaway service container. It then checks the `org.LeaveRequests` decision columns, the `org.LeaveBalances.RowVersion` column, the `org.LeaveAccrualRuns` indexes (two unique filtered indexes) and check constraints (B12, three since B19), the `org.LeaveLedgerEntries` columns (name, type, length and nullability), its indexes (with unique and filter flags), its six check constraints, its enabled INSTEAD OF UPDATE, DELETE trigger and `org.LeaveAccrualRuns.RecordsLedgerEntries` (bit, not null, default 0) (B17; B19 adds the `Reason` and `ReversesEntryId` columns, `UX_LeaveLedgerEntries_Reverses` and the `_Reason` and `_Reversal` checks), the `org.LeaveAccrualRuns` void columns (`VoidedAtUtc`, `VoidedByUserId`, `VoidReason`) and its `RowVersion`, its `CK_LeaveAccrualRuns_Void` check and that both B12 unique indexes are limited to live runs (`[VoidedAtUtc] IS NULL` in the filter) (B19), that `__EFMigrationsHistory` has one row per migration ending with the newest one, and that the `[emp].[_UmLegacyDropApproved]` marker does **not** exist. CI never creates that marker. It then does the same for the User Management context (`UserManagementDbContext`, startup project `EMS.API`): `has-pending-model-changes`, applies every UM migration to a second empty database (`UM_CI_Migrations`), checks the B13 sign-in lockout columns on `um.Users` (`FailedSignInCount`, `FailedSignInWindowStartUtc`, `LastFailedSignInAtUtc`, `LockoutCount`, `LockoutEndUtc`), and that the UM history table (`dbo.__EFMigrationsHistory`, not the context's `um` schema) has one row per `[Migration]` attribute in `Pukar.Usermanagement.Domain/Migrations` ending with the newest one. Last, the **Documented dotnet ef commands** step (B16, `.github/scripts/check-doc-ef-commands.py`) runs every `dotnet ef` command written in a tracked `*.md` file (it leaves out documents with a historical or "not done" banner and the dated records in `docs/dev-org/`, and lists in its log what it left out and why) as written: continuation lines are joined and the command is split like a POSIX shell would and run without a shell on the Linux runner, from the repository root, against two more throwaway databases (connection strings from environment variables, as a developer's user secrets would give them). It fails if a documented command fails, names no `--project`, holds a `<placeholder>`, leaves out `--context` for EMS.Domain or Pukar.Usermanagement.Domain, or uses `--no-build` with no build of EMS.API before it. So write a `dotnet ef` command in a current document only as a complete command, from the repository root, that works when copied.
- **SQL Server integration tests**: builds `EMS.API.IntegrationTests` (Release) and runs only the `SqlServer`-category tests against a throwaway SQL Server 2022 service container (`EMS_TEST_SQLSERVER` is set in the job). Each fixture migrates and drops its own databases. Failed tests show as annotations, and the job fails if no SqlServer test ran or any was skipped. See `EMS.API.IntegrationTests/README.md`, "SQL Server tests".

- **Docker build and smoke test** (B14): writes a `.env` of throwaway random values (masked; never committed) and checks its keys match `docker-compose.env.example`, checks the compose file (and that a missing required value stops compose), builds both images, starts the stack with `docker compose up -d --wait` and then checks: every published port is bound to `127.0.0.1`, Mongo Express is not running, neither app container runs as root, and the API can write its storage folders. `.github/scripts/docker-smoke.sh` then signs in through the web app with the `.env` admin (the old default password gets 400), uploads a 15 MB PDF through `http://127.0.0.1:3000/api/Documents` and downloads it with the same SHA-256 and `Content-Security-Policy: sandbox` (B15), gets the API's 413 `file_too_large` for 15 MB + 1 byte, uploads a logo, recreates the API container and checks the document and logo are still there, checks the API refuses an example key, a short key and a known admin password, and that Mongo Express (tools profile) answers 401 without and 200 with the `.env` password. B21 adds: every pinned .NET image in both .NET Dockerfiles (and, since B22, the pinned `node:24-alpine` image in `ems-web/Dockerfile`) must still be fetchable by its digest (a tag that has moved on to a newer digest is only a warning that a refresh is due), the running API container shows its ASP.NET Core 10 runtime and OS (Ubuntu), `docker compose stop ems-api` must stop the API on SIGTERM within the grace period (exit code 0 or 143, never 137) with the host's shutdown message, and the stand-alone `Pukar.Usermanagement.Host` image is built. Failures show as annotations; container logs (with `.env` values replaced) are kept as a workflow artifact for 7 days.

- **Secret scan** (B15): the Gitleaks CLI (version and SHA-256 written in the workflow; MIT licence, no licence key, no third-party action) scans the full git history reachable from the checked-out commit with the default rules plus `.gitleaks.toml`, and fails on any finding. Findings are printed as annotations with commit, file, line and rule only; values are always redacted. `.gitleaksignore` may list fingerprints only from commits before the B14 merge (`76fa79c`); a guard step fails otherwise, so a new leak must be removed (and the secret changed), never ignored. A self-test generates a token at run time in a throwaway repository and checks the scanner reports it. Allowlist entries in `.gitleaks.toml` must name both the file and the exact value, with a comment saying why it is not a secret.

### Pinned versions and Dependabot (B15)

- Every action in `.github/workflows/ci.yml` is pinned to a full 40-character commit SHA, with the version in a comment. Every container image (`FROM` in the three Dockerfiles, `image:` in `docker-compose.yml` and the two SQL Server service containers in the workflow) is written `name:tag@sha256:<digest>`. The Docker job's **Check images and actions are pinned** step (`.github/scripts/check-pins.sh`) fails if any is not.
- `.github/dependabot.yml` opens weekly pull requests into `development` (Monday 07:00 Sydney time) for npm (`ems-web`), NuGet, GitHub Actions, Dockerfiles and Docker Compose, grouped so related packages move together. Runtime majors (.NET, Node) and `@types/node` majors are ignored: they are deliberate tasks.
- Updated by hand: the two `mcr.microsoft.com/mssql/server` service images in the workflow (keep their digest equal to `docker-compose.yml` when a Docker Compose update changes it), and the Gitleaks version and SHA-256 in the Secret scan job.
- Dependabot alerts and security updates are repository settings (Settings → Code security), not part of the file.

All six checks (Backend build and test, Database migrations check, SQL Server integration tests, Frontend lint, test and build, Docker build and smoke test, Secret scan) must be green before a pull request is merged into `development`.
