# Employee Management System (EMS)

[![CI](https://github.com/pukar123/employeemanagementsystem/actions/workflows/ci.yml/badge.svg?branch=development)](https://github.com/pukar123/employeemanagementsystem/actions/workflows/ci.yml?query=branch%3Adevelopment)

EMS is a **personal portfolio project**: a full-stack HR system built with ASP.NET Core (.NET 10) and Next.js. It covers employees and organisation structure, leave with manager approval, attendance, shifts, tasks, employee documents and in-app notifications. One ASP.NET Core host, `EMS.API`, serves the API and composes User Management (sign-in, users and roles) in the same process, with two SQL Server databases. The whole stack runs locally with Docker Compose.

## Tech stack

| Area | Technology |
|------|------------|
| Backend | ASP.NET Core / .NET 10 LTS (`net10.0`), EF Core 10, SQL Server 2022, Serilog with an optional MongoDB 7 log sink |
| Frontend | Next.js 16 (App Router), React 19, TypeScript, TanStack Query 5, Zustand 5, react-hook-form + zod, Tailwind CSS 4 |
| Tests | NUnit, Moq, NetArchTest, Vitest |
| Tooling | Docker Compose, GitHub Actions, Dependabot, Gitleaks |

## Features

- **Employees**: directory with filters and CSV export, duplicate check on create, automatic employee numbers, profile tabs, transfers (department, position, manager), future-dated changes applied automatically, termination, archive and restore, effective-dated history.
- **Organisation**: organisation set-up, departments, positions, sites and locations; onboarding checklist templates that can create tasks for preboarding staff.
- **Leave**: leave types and policy rules, requests with attachments, approve or reject by the employee's direct manager (on **My team**) or a leave admin, with the balance checked and deducted at approval; cancelling approved leave gives the balance back; bulk import. Accrual and leave-year reset run through the API (no screen yet).
- **Attendance**: check-in and check-out with breaks, manual entries, daily and period reports, punctuality and absenteeism analytics, CSV, XLSX and PDF export.
- **Shifts and tasks** with calendar views.
- **Employee documents** with expiry reminders, stored privately with checked uploads.
- **My team** dashboard for managers; **Employee Portal** for staff.
- **In-app notifications** ([docs/notifications.md](docs/notifications.md)).
- **Access control**: role keys mapped to menus and capabilities, managed in User management.
- **Sign-in**: invitation-only accounts (self-registration off), password reset by email, rate limits and progressive account lockout.
- **Audit rows** written on every save (no screen to read them yet).

## Run it in a few minutes (Docker)

You need only [Docker Desktop](https://www.docker.com/products/docker-desktop/). No .NET SDK or Node is needed for this path: both images build inside Docker.

1. From the repository root, copy the settings file: `copy docker-compose.env.example .env` (macOS/Linux: `cp docker-compose.env.example .env`).
2. Open `.env` and fill in the required values: `SQL_SA_PASSWORD`, `MONGO_ROOT_PASSWORD`, `JWT_SIGNING_KEY`, `SEED_ADMIN_PASSWORD` and `MONGO_EXPRESS_PASSWORD`. The file says how to generate each one. Compose names any value left empty, and the API refuses known, example or weak values.
3. Start the stack: `docker compose up -d --build --wait` (or double-click [start-ems-docker.bat](start-ems-docker.bat)).
4. Open <http://127.0.0.1:3000> and sign in with `SEED_ADMIN_EMAIL` (default `admin@localhost`) and your `SEED_ADMIN_PASSWORD`. On an empty database the first sign-in opens organisation set-up (`/setup`).
5. Stop with `docker compose down` (keeps the data). `docker compose down -v` deletes the databases and every uploaded file.

> **Local use only.** Every port is bound to `127.0.0.1`. Do not expose the stack beyond this machine before B32 (trusted proxy addresses) is done.
>
> **No email in Docker.** SMTP is not set, so invitation and password-reset emails are not sent, and an invited employee cannot get their invitation link there.

Volumes, back-up and the other services: [Docker Compose](#docker-compose-one-command).

<!--
## Screenshots
Uncomment this section when the pictures are added under docs/images/.
-->
<!-- SCREENSHOT 1: docs/images/employee-directory.png — Employee directory with filters -->
<!-- SCREENSHOT 2: docs/images/employee-profile.png — Employee profile tabs -->
<!-- SCREENSHOT 3: docs/images/my-team-leave-approvals.png — My team dashboard with leave approvals -->
<!-- SCREENSHOT 4: docs/images/leave.png — Leave balances and requests -->
<!-- SCREENSHOT 5: docs/images/attendance-reports.png — Attendance reports -->
<!-- SCREENSHOT 6: docs/images/menu-access.png — User management, menu access -->

## Design decisions and trade-offs

| Decision | Why | Trade-off |
|----------|-----|-----------|
| One host, two bounded contexts, two databases | Simple to run and deploy; User Management stays separate in code and data | The boundary is enforced by architecture tests, not by a process boundary. There is no distributed transaction, so cross-database work (a new employee gets an account and an invitation) goes through an outbox in the EMS database and is eventually consistent |
| EF Core in the Application layer | Services query with EF Core LINQ on `IBaseRepository<T>.GetQueryable()` (projections, `Include`, `AsNoTracking`) without a repository method per query | The Application layer depends on EF Core: a package reference, `IQueryable` and `IDbContextTransaction` on the repository interface, and one service that injects `AppDbContext` directly. Unit tests need EF-aware fakes (`MockQueryable.Moq`), and swapping the ORM would touch the services. `AppDbContext` and the migrations sit in `EMS.Domain`, so Domain is not persistence-free either |
| File storage on local disk, private by default | Private folder outside `wwwroot`, downloads only through access-checked endpoints, uploads checked by file signature | The storage classes live in `EMS.API/Services`, not in Infrastructure. Local disk suits one server (named Docker volumes), not several |
| Symmetric JWT key, in-process | One host issues and checks tokens; start-up refuses weak or example keys | A key change does **not** end existing sessions: it makes current access tokens invalid, but refresh tokens are stored (hashed) in the database and are not signed with the key, so the web app gets a new access token at its next request. There is no action yet to revoke every session at once. There is no public key set for other services (`/.well-known/jwks.json` returns 404) |
| Invitation-only accounts | No predictable first password; each employee sets their own | Needs SMTP; without it (as in Docker) invitations are not delivered |
| Tests at three levels, plus CI | Unit tests, API integration tests (in-memory and real SQL Server) and architecture rules; six required CI checks | Frontend tests are unit tests only (no component or end-to-end tests) |

## Project structure

| Project | Role |
|---------|------|
| `EMS.Domain` | Entities, EF Core `AppDbContext` (SQL Server), entity configurations, migrations, the design-time `AppDbContextFactory`, and `IBaseRepository<T>` (which exposes `IQueryable<T>`) |
| `EMS.Application` | DTOs grouped by area under `DTOs/`, application services (which query with EF Core LINQ), entity ↔ DTO mapping |
| `EMS.Infrastructure` | `BaseRepository<T>`, the in-process User Management adapters (`InProcess*`), the audit interceptor |
| `EMS.API` | ASP.NET Core host and composition root: controllers, DI wiring, start-up checks, Serilog, health checks, local-disk file storage (`Services/`) |
| `EMS.Application.UnitTests` | Unit tests for the application services |
| `EMS.API.IntegrationTests` | API tests on an in-memory database, plus a `SqlServer` category against a real SQL Server ([README](EMS.API.IntegrationTests/README.md)) |
| `EMS.ArchitectureTests` | Layer and User Management boundary rules (NetArchTest) |
| `Pukar.Usermanagement/` | User Management bounded context, composed in-process by `EMS.API`, with its own tests. Its `Pukar.Usermanagement.Host` is a stand-alone host that EMS does not use ([README](Pukar.Usermanagement/README.md)) |
| `Pukar.Notifications/` | In-app notification module |
| `ems-web` | Next.js (App Router) frontend: [quick start](ems-web/README.md), [frontend guide](ems-web/docs/FRONTEND.md) |
| `tools/UmDbSplitMigrator` | One-off tool from the User Management database split (historical) |

Coding rules for layering and naming live in [`.cursor/rules/`](.cursor/rules/).

## Tests and CI

```bash
dotnet test EmployeeManagementSystem.sln        # all .NET test projects
cd ems-web && npm test                         # frontend unit tests (Vitest)
```

The `SqlServer` integration tests are skipped unless `EMS_TEST_SQLSERVER` is set; see [EMS.API.IntegrationTests/README.md](EMS.API.IntegrationTests/README.md).

GitHub Actions (`.github/workflows/ci.yml`) runs six checks on every push and pull request: Backend build and test, Database migrations check, SQL Server integration tests, Frontend lint, test and build, Docker build and smoke test, and Secret scan. Details: [CONTRIBUTING.md](CONTRIBUTING.md#continuous-integration).

## Known limitations

- **Local use only**: every Docker port is bound to `127.0.0.1` (B32 is needed before exposing it).
- **No email in Docker**: invitations and password-reset emails are not sent there.
- **Leave accrual and leave-year reset** have no screen and no scheduler; they run through the API.
- **Audit trail**: rows are written, but there is no screen or endpoint to read them.
- **One organisation per database**: the API allows at most one organisation.

## Further documentation

- [docs/architecture.md](docs/architecture.md): EMS diagrams and request flow
- [docs/ARCHITECTURE_AND_PATTERNS.md](docs/ARCHITECTURE_AND_PATTERNS.md): layout, naming and patterns
- [docs/business-perspective.md](docs/business-perspective.md): goals, personas and capability scope
- [docs/END_USER_GUIDE.md](docs/END_USER_GUIDE.md): using the web app (HR, admins, employees)
- [docs/notifications.md](docs/notifications.md): notification types and triggers
- [docs/leave_non_workflow_contract.md](docs/leave_non_workflow_contract.md): leave API contract
- [CONTRIBUTING.md](CONTRIBUTING.md): branches and CI
- [ems-web/README.md](ems-web/README.md): frontend quick start

History (kept for reference, not current): [EMS ↔ UM HTTP integration](docs/ems-um-http-integration.md), [UM database split cutover](docs/ems-um-db-split-cutover.md), [role-key backfill](docs/role-key-backfill.md).

---

## Single-host architecture

There is **one deployable ASP.NET Core process: `EMS.API`**. User Management is composed **in-process** as a separate bounded context (its own `UserManagementDbContext`, EF migrations, application services, and controllers served from the same host). The two bounded contexts keep **two separate SQL databases** — `EMSDevDB` (`AppDbContext`) and `UserManagementDb` (`UserManagementDbContext`). There is no message broker; cross-database reliability uses the existing EMS database outbox. `Pukar.Usermanagement.Host` is a stand-alone host used only by User Management's own integration tests; EMS, Docker Compose and `npm run dev:all` do not use it.

```mermaid
flowchart LR
  Web[ems-web] --> Api[EMS.API single host]
  Api --> EmsApp[EMS Application and Infrastructure]
  EmsApp --> AppDb[AppDbContext]
  AppDb --> EmsDb[(EMSDevDB)]
  Api --> UmApp[UM Application and Infrastructure in-process]
  UmApp --> UmCtx[UserManagementDbContext]
  UmCtx --> UmDb[(UserManagementDb)]
```

## Authentication

The single host **issues** user JWTs at **`/api/auth/login`** and **validates** those same tokens in-process for protected EMS endpoints (no remote JWKS fetch). EMS endpoints require an `Authorization: Bearer <token>` header except **`/api/auth/*`** (login, refresh, revoke, forgot/reset password), invitation acceptance and **`/health`**. (`/.well-known/jwks.json` is anonymous but returns 404 on EMS.API: there is no RSA key, so there is no public key set.) OpenAPI (`/openapi/v1.json`) is anonymous in Development only.

**Public self-registration is off by default:** `POST /api/auth/register` returns 404 (`registration_disabled`) unless `Registration:AllowSelfRegistration` is `true`. People join through employee invitations; the first admin comes from `SeedAdmin`. **Sign-in, refresh, forgot/reset password, registration and invitation acceptance are rate limited** per client IP (sign-in and forgot-password also per email) and answer `429` with `Retry-After` when a limit is reached. The limits are settings (`AuthRateLimiting`); see [Pukar.Usermanagement/README.md](Pukar.Usermanagement/README.md#sign-in-and-registration-protection).

User accounts and roles are owned by the User Management bounded context and seeded from `EMS.API` (composition root) via the opt-in `SeedAdmin` configuration. EMS stores employee data and links employees to User Management accounts through `ExternalIdentityKey`. Every successfully created employee is automatically provisioned an inactive UM account + invitation through the `ProvisionEmployeeIdentity` outbox message.

The **ems-web** client signs in at **`/login`** and stores tokens in the browser. Point only `NEXT_PUBLIC_EMS_API_BASE_URL` at `EMS.API` (or leave it empty so the web app forwards `/api/*` to the API, as Docker does) — auth, users, roles, and invitations are all served by the same origin (see [ems-web/README.md](ems-web/README.md)). `NEXT_PUBLIC_USER_MANAGEMENT_API_BASE_URL` is retained only as a temporary backward-compatible fallback and is not used in Docker.

### First sign-in and passwords

- **First admin**: `SeedAdmin` (off in `appsettings.json`, on in Development and Docker) creates `admin@localhost` (or `SeedAdmin:Email`) with the password from user secrets (`SeedAdmin:Password`) or `SEED_ADMIN_PASSWORD` in Docker. Start-up refuses a blank, known, example or weak password (rules R6–R9 below). The admin is not asked to change it. `SeedAdmin:ResetExistingPassword` resets it once.
- **Employees**: creating an employee queues an outbox message. User Management then creates an **inactive** account with a random, unusable password and a single-use invitation that is valid for **24 hours** (stored hashed). The email links to `/accept-invitation`, where the employee **chooses their own password** (12+ characters with upper case, lower case, digit and symbol) and the account is activated. No temporary password exists or is shown to HR. HR can resend the invitation from the employee profile's **Access** tab. Without SMTP (as in Docker) the invitation is saved as failed and HR gets an `employee.invitation.failed` notification.
- **Admin-set passwords**: in **User management → Users** an admin can create a user with a password they type (not forced to change) or set a user's password. After an admin sets a password, the user must change it at their next sign-in (`/change-password`).

**Signing key (B14).** Tokens are signed and checked with `Jwt:SigningKey` only. The API refuses to start if the key is missing, shorter than 32 characters, or an example or previously published value, or if `Jwt:SigningKeyPem` / `Jwt:SigningKeyPemFile` is set. **Changing the key does not end existing sessions.** Access tokens signed with the old key stop working, but refresh tokens are stored (hashed) in the database and do not depend on the key, so a signed-in user's web app refreshes and carries on. There is no action yet to revoke every refresh token at once, so changing a leaked key alone does not sign anyone out.

## Docker Compose (one command)

> **Local use only.** Every port is bound to `127.0.0.1`. Before exposing the stack beyond this machine, B32 (trusted proxy addresses) must be done: behind the web app's forwarding, the API sees one address for every user.

[docker-compose.yml](docker-compose.yml) builds and starts the whole stack:

| Service | What | Port (this machine only) | Health check |
|---------|------|--------------------------|--------------|
| `sqlserver` | SQL Server 2022 (`EMSDevDB` and `UserManagementDb`) | `127.0.0.1:1433` | `sqlcmd SELECT 1` |
| `mongodb` | MongoDB 7 (API logs) | `127.0.0.1:27017` | `ping` |
| `ems-api` | EMS.API, environment `Docker`, non-root user | `127.0.0.1:5246` | `GET /health` |
| `ems-web` | Next.js web app, non-root user | `127.0.0.1:3000` | `GET /login` |
| `mongo-express` | Mongo admin tool, only with `--profile tools`, basic authentication on | `127.0.0.1:8081` | none |

**Start it** (Docker Desktop running), from the repository root:

```bash
copy docker-compose.env.example .env     # macOS/Linux: cp docker-compose.env.example .env
# edit .env: fill in every required value (the file says how to generate each one)
docker compose up -d --build --wait
```

Or double-click [start-ems-docker.bat](start-ems-docker.bat). Then open <http://127.0.0.1:3000> and sign in with `SEED_ADMIN_EMAIL` (default `admin@localhost`) and your `SEED_ADMIN_PASSWORD`. `--wait` returns when SQL Server, MongoDB, the API and the web app are all healthy. On first start the API creates and migrates both databases and creates the admin. The required values are empty in the example file, so until you fill them in compose stops before starting anything and names the variable. If a value is a placeholder, a known default or too weak, the API container stops with exit code 1 and one `EMS.API refused to start: ...` line, with no stack trace (see `docker compose logs ems-api`).

- **How the browser reaches the API.** The browser only talks to the web app (`http://127.0.0.1:3000`). Next.js forwards `/api/*` and `/attachments/*` to `http://ems-api:8080` inside the Docker network. That address is fixed when the web image is built (`EMS_API_INTERNAL_URL` build argument), so after changing it run `docker compose build ems-web`. Port 5246 is published for tools such as Postman.
- **Uploads up to 16 MB.** The web app forwards request bodies up to 16 MB (`experimental.proxyClientMaxBodySize` in `ems-web/next.config.ts`; Next.js's default of 10 MB would cut off a 15 MB document). The API allows 16 MiB per upload request and 15 MB per file. Any reverse proxy you put in front must also allow at least 16 MB (for example nginx `client_max_body_size 16m;`).
- **Mongo Express** (optional): `docker compose --profile tools up -d`, then <http://127.0.0.1:8081> with `MONGO_EXPRESS_USERNAME` / `MONGO_EXPRESS_PASSWORD` from `.env`.
- **Stop:** `docker compose down` (or [stop-ems-docker.bat](stop-ems-docker.bat)) keeps all data. **`docker compose down -v` deletes the volumes: both databases and every uploaded file.**
- **Databases only** (to run the API with `dotnet run`): `docker compose up -d sqlserver mongodb`, then see [Local development](#local-development).
- **No email in Docker.** SMTP is not set, so invitation and password-reset emails are not sent.

### Docker volumes

| Volume | Mounted at | Holds |
|--------|-----------|-------|
| `ems-sql-data` | `/var/opt/mssql` (sqlserver) | Both SQL Server databases |
| `ems-mongo-data` | `/data/db` (mongodb) | API logs |
| `ems-private-files` | `/app/App_Data/private` (ems-api) | Employee documents and leave attachments (private) |
| `ems-logo-files` | `/app/wwwroot/attachments/Organization` (ems-api) | Organisation logos (public) |

The volumes have fixed names, so these commands work whatever the clone folder is called. **Back up** (PowerShell or bash; one file per volume, written to the current folder):

```bash
docker run --rm -v ems-private-files:/data -v "${PWD}:/backup" alpine tar czf /backup/ems-private-files-2026-12-01.tar.gz -C /data .
docker run --rm -v ems-logo-files:/data -v "${PWD}:/backup" alpine tar czf /backup/ems-logo-files-2026-12-01.tar.gz -C /data .
```

**Restore** into a stopped API (`docker compose stop ems-api` first, `docker compose start ems-api` after):

```bash
docker run --rm -v ems-private-files:/data -v "${PWD}:/backup" alpine sh -c "rm -rf /data/* && tar xzf /backup/ems-private-files-2026-12-01.tar.gz -C /data && chown -R 1654:1654 /data"
docker run --rm -v ems-logo-files:/data -v "${PWD}:/backup" alpine sh -c "rm -rf /data/* && tar xzf /backup/ems-logo-files-2026-12-01.tar.gz -C /data && chown -R 1654:1654 /data"
```

The API runs as the image's non-root `app` user (id 1654). A new volume takes that owner from the image. **A volume created before B14 may be owned by root**, and the API then refuses to start with `Storage folder '...' is not writable by the API user`. Fix it once with:

```bash
docker compose run --rm --no-deps --user root --entrypoint chown ems-api -R app:app /app/App_Data/private /app/wwwroot/attachments/Organization
```

Older clones used volume names prefixed with the folder name (for example `employeemanagementsystem_ems-private-files`). To keep files from such a volume, back it up with the command above (using its old name) and restore into `ems-private-files`.

## Configuration

Settings live in `EMS.API/appsettings.json`, `appsettings.Development.json` (`dotnet run`) and `appsettings.Docker.json` (Docker). **None of the committed files holds a password, key or secret.** Secrets come from [user secrets](#local-development) in Development and from `.env` in Docker (see [docker-compose.env.example](docker-compose.env.example)). In production use environment variables (`__` for `:`, for example `Jwt__SigningKey`) or the host's secret store.

| Key | Purpose |
|-----|---------|
| `ConnectionStrings:DefaultConnection` | SQL Server for EMS `AppDbContext` → `EMSDevDB` (required; not in any committed file: user secret in Development, built from `SQL_SA_PASSWORD` in Docker, environment variable elsewhere) |
| `ConnectionStrings:UserManagementDb` | SQL Server for `UserManagementDbContext` → `UserManagementDb` (required, set the same way; must not equal `DefaultConnection`) |
| `ConnectionStrings:MongoLogs` | Optional (default empty = off). When set, turns on the Serilog MongoDB sink and the MongoDB health check |
| `Jwt:Issuer` / `Jwt:Audience` | Token issuer/audience (`Pukar.Usermanagement` / `ems`) |
| `Jwt:SigningKey` | Random key of 32+ characters that signs and checks tokens (required; user secret, or `JWT_SIGNING_KEY` in Docker) |
| `Jwt:SigningKeyPem`, `Jwt:SigningKeyPemFile` | Not supported by EMS.API: must stay empty |
| `SeedAdmin:Enabled` / `Email` / `Password` / `ResetExistingPassword` | Creates the first admin at start-up. Off in `appsettings.json`, on in Development and Docker. The password comes only from user secrets or `SEED_ADMIN_PASSWORD` |
| `Database:ApplyMigrationsOnStartup` | Applies both databases' migrations at start-up (`false` by default and in tests, `true` in Development and Docker). In production apply them with the `database update` commands in [Database migrations](#database-migrations) |
| `Cors:AllowedOrigins` | Browser origins allowed to call the API (a list: `Cors:AllowedOrigins:0`, `:1`, ...). Required outside Development. Development falls back to the local web app origins; Docker sets `http://localhost:3000` and `http://127.0.0.1:3000` (overridable with `EMS_CORS_ORIGIN_0/1`) |
| `Smtp:*` | Invitation / password-reset email delivery (optional; not set in Docker) |
| `Registration:AllowSelfRegistration` | Public self-registration (`false` by default; invitations are the way in) |
| `AuthRateLimiting:*` | Sign-in and password-recovery rate limits (on by default; settings listed in [Pukar.Usermanagement/README.md](Pukar.Usermanagement/README.md#sign-in-and-registration-protection)) |
| `Storage:PrivateRoot` | Folder for private uploads (default `App_Data/private`, relative to the content root; `/app/App_Data/private` in Docker); see [File storage](#file-storage) |
| `Storage:MovePublicFilesOnStartup` | Runs the repeatable move of old public files into the private root at start-up (`false` by default, `true` in Development and Docker) |

`ConnectionStrings:MongoDb` and `ConnectionStrings:Redis` were removed: no code used them.

### Start-up checks

The API checks its settings before it registers anything or touches a database, in every environment. If a rule fails it logs one line, `EMS.API refused to start: <reason>`, and exits with code 1 (no stack trace). The reason names the setting and how to set it; it never shows the value.

| Rule | Refuses to start when |
|------|----------------------|
| R1 | `Jwt:SigningKey` is missing or blank |
| R2 | `Jwt:SigningKey` has fewer than 32 characters (or 32 UTF-8 bytes) |
| R3 | `Jwt:SigningKey` is an example or previously published value, or contains `change-me` |
| R4 | `Jwt:SigningKeyPem` or `Jwt:SigningKeyPemFile` is set |
| R5 | `ConnectionStrings:DefaultConnection` or `ConnectionStrings:UserManagementDb` is missing or blank. No committed settings file holds one, so this applies in Development too until you set the user secrets |
| R6 | `SeedAdmin:Enabled` is true and `SeedAdmin:Password` is blank |
| R7 | the seed password is a known default (`Admin123!@#`, `Admin123!`) or an example, or contains `change-me` |
| R8 | the seed password does not meet `PasswordPolicy` (12+ characters with upper case, lower case, digit and symbol) |
| R9 | `SeedAdmin:Enabled` is true and `SeedAdmin:Email` is blank |
| R10 | outside Development, `Cors:AllowedOrigins` has no origin |
| R11 | the private root, its `Employee` or `Leave` folder, or the logo folder cannot be written (see [Docker volumes](#docker-volumes)) |

A warning (not a refusal) is logged outside Development when `Storage:MovePublicFilesOnStartup` is false but old document or leave files are still under `wwwroot/attachments`.

## Local development

Prerequisites: the [.NET 10 SDK](https://dotnet.microsoft.com/download) (any 10.0.100 or later 10.0 SDK; `global.json` keeps a newer major SDK from being used), a SQL Server you can reach (Docker, LocalDB or a named instance), Node.js 24 (LTS) or later for `ems-web`, and optionally MongoDB for the Serilog MongoDB sink.

dotnet-ef is a local tool, pinned in `.config/dotnet-tools.json` at the EF Core package version: run `dotnet tool restore` once from the repository root, and again whenever that file changes. After that, `dotnet ef` works from the root or any project folder, with no global install needed (if dotnet-ef is also installed globally, the local version is the one used).

To run the API on your machine (`dotnet run`, environment Development), give it its secrets once with [user secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets). They are stored in your user profile, never in the repository. From the repository root:

```bash
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=localhost,1433;Database=EMSDevDB;User Id=sa;Password=<your SA password>;TrustServerCertificate=True" --project EMS.API
dotnet user-secrets set "ConnectionStrings:UserManagementDb" "Server=localhost,1433;Database=UserManagementDb;User Id=sa;Password=<your SA password>;TrustServerCertificate=True" --project EMS.API
dotnet user-secrets set "Jwt:SigningKey" "<output of: openssl rand -base64 48>" --project EMS.API
dotnet user-secrets set "SeedAdmin:Password" "<your own admin password>" --project EMS.API
```

Optional: `dotnet user-secrets set "ConnectionStrings:MongoLogs" "mongodb://admin:<MONGO_ROOT_PASSWORD>@localhost:27017/ems-logs?authSource=admin" --project EMS.API` sends logs to MongoDB.

PowerShell key generator: `[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48))`.

Instead of the separate commands you can copy [EMS.API/secrets.example.json](EMS.API/secrets.example.json) to a file **outside the repository**, replace its `change-me` values, and load it in one go:

```bash
cat <your file> | dotnet user-secrets set --project EMS.API                    # bash
Get-Content <your file> | dotnet user-secrets set --project EMS.API            # PowerShell
```

| `secrets.example.json` key | What to put there |
|----------------------------|-------------------|
| `ConnectionStrings:DefaultConnection` | Your SQL Server connection to `EMSDevDB` (with your own password) |
| `ConnectionStrings:UserManagementDb` | The same server, database `UserManagementDb` |
| `ConnectionStrings:MongoLogs` | Optional Mongo URL for logs; leave empty to turn Mongo logging off |
| `Jwt:SigningKey` | A random key of 32+ characters (`openssl rand -base64 48`) |
| `SeedAdmin:Password` | Your own admin password (12+ characters with upper case, lower case, digit and symbol) |

Then `dotnet run --project EMS.API --launch-profile http` starts the API, applies migrations and creates the admin (`admin@localhost` unless you also set `SeedAdmin:Email`). Without the secrets (including the two connection strings, which no committed file provides) it refuses to start and names the missing setting and the command that fixes it. To reset a forgotten local admin password, set `SeedAdmin:ResetExistingPassword` to `true` in user secrets for one start, then remove it.

**Databases from Docker, API on the host:** fill in `.env`, run `docker compose up -d sqlserver mongodb`, and use your `SQL_SA_PASSWORD` in the two connection-string secrets above.

## File storage

- **Private files** (employee documents and leave attachments) are stored under `Storage:PrivateRoot` (default `EMS.API/App_Data/private`), outside `wwwroot`, as `Employee/{employeeId}/Documents/...` and `Leave/{leaveRequestId}/...`. The database keeps only the storage key relative to that folder. They are downloaded only through the signed-in, access-checked endpoints `GET /api/Documents/{id}/file` and `GET /api/LeaveAttachments/{id}/file`; API responses carry a `downloadUrl`, never a storage path. The API refuses to start if the private root is inside the web root.
- **Public files** are organisation logos only, under `wwwroot/attachments/Organization/{id}/`. Static files serve only `/attachments/Organization`; nothing else under `wwwroot` is reachable by URL.
- **Docker Compose** mounts the named volume `ems-private-files` at `/app/App_Data/private` and `ems-logo-files` at `/app/wwwroot/attachments/Organization`, so private files and logos survive a container rebuild (CI checks this). Backup and restore: [Docker volumes](#docker-volumes).
- **Moving old files.** Files uploaded before private storage lived under `wwwroot/attachments/Employee` and `wwwroot/attachments/Leave`. With `Storage:MovePublicFilesOnStartup=true` (already on in Development and Docker) the API moves them into the private root at start-up, updates each row's stored path and logs one summary line (moved, already private, paths updated, missing, skipped, orphans moved, conflicts). It never overwrites a file and leaves a row unchanged when its file is missing. To run it again, restart the API: a second run moves nothing. To turn it off, set the setting to `false`. Old containers had no volume, so their files cannot be recovered by this step.

## Database migrations

Run `dotnet tool restore` first (see [Local development](#local-development)) so `dotnet ef` is the pinned version.

**Before** `dotnet ef` or a **full rebuild** of **EMS.API**: **stop the running API** (stop debugging, close the `dotnet run` terminal, or run `powershell -NoProfile -File scripts\stop-ems-api.ps1`). If **EMS.API.exe** is still running, MSBuild usually fails with **MSB3027 / MSB3021** (“cannot copy … file is being used by another process”) because it locks DLLs under `EMS.API\bin\Debug\net10.0\`.

There are **two migration histories**, one per bounded context, kept in their respective Domain projects. Apply them using **`EMS.API` as the startup project** (so configuration loads from one place). Apply **User Management first**, then **EMS**.

PowerShell (note the backtick line-continuation):

```powershell
# User Management → UserManagementDb
dotnet ef database update `
  --project Pukar.Usermanagement/Pukar.Usermanagement.Domain `
  --startup-project EMS.API `
  --context UserManagementDbContext

# EMS → EMSDevDB
dotnet ef database update `
  --project EMS.Domain `
  --startup-project EMS.API `
  --context AppDbContext
```

> **Destructive migration (manual approval required):** `20260719091637_RemoveLegacyUserManagementTables` drops the legacy `[um]` schema from `EMSDevDB` and is **irreversible**. It is operator-gated: it performs no drop unless the marker table `[emp].[_UmLegacyDropApproved]` exists. Do **not** create that marker or run this cleanup until database-split validation and a verified backup are complete.

**Always pass `--context`.** EF finds two contexts for these projects (`AppDbContext` in EMS.Domain and `UserManagementDbContext` through the factory in EMS.API), so a command without `--context` stops with "More than one DbContext was found" (shown by CI in B16).

If the web app shows an error that it could not load the organisation and the API logs report SQL **`Invalid column name`** (for example on `Description`, `LogoRelativePath`, or `Motto`), your database is behind the code: run the commands above so pending migrations apply. If `dotnet ef` still fails to **build** after stopping the API, build EMS.API yourself and skip the build in `dotnet ef`:

```bash
dotnet build EMS.API
dotnet ef database update --project EMS.Domain --startup-project EMS.API --context AppDbContext --no-build
```

Add a new migration after model changes:

```bash
dotnet ef migrations add YourMigrationName --project EMS.Domain --startup-project EMS.API --context AppDbContext
```

Design-time: both contexts are created by design-time factories, not by starting the API: `AppDbContextFactory` (EMS.Domain) and `UserManagementDesignTimeDbContextFactory` (EMS.API). Neither holds a password.

- `AppDbContextFactory` reads `ConnectionStrings:DefaultConnection` from EMS.API's `appsettings.json` and `appsettings.Development.json` (which hold none), then EMS.API's [user secrets](#local-development) (the same ones `dotnet run` uses), then the environment variable `ConnectionStrings__DefaultConnection`. The last one found wins, so **an environment variable overrides the user secret**.
- `UserManagementDesignTimeDbContextFactory` uses `UM_CONNECTION` if it is set; otherwise `ConnectionStrings:UserManagementDb` (then `ConnectionStrings:UserManagement`) from the user secrets and environment variables, where again **the environment variable wins**.
- `--connection` on the command line always replaces both.
- With no connection string at all, each factory uses a password-less placeholder that points at no server and prints a one-line hint, so `migrations add`, `migrations list --no-connect` and `migrations has-pending-model-changes` still work; `database update` then needs a user secret, an environment variable or `--connection`.
- User Management's own `UserManagementDbContextFactory` (in `Pukar.Usermanagement.Infrastructure`) is not the one used with `--startup-project EMS.API`.

CI runs every `dotnet ef` command in this README and the other current Markdown documents as written, from the repository root on a Linux runner (the **Documented dotnet ef commands** step; PowerShell line continuations are joined, nothing runs in PowerShell), and also checks `migrations list --no-connect` for both contexts with nothing configured.

CI (**Database migrations check** job in `.github/workflows/ci.yml`) enforces two things on every push and pull request: there are **no pending model changes**, and **all EMS migrations apply cleanly to an empty SQL Server database**. If it fails:

- **Pending model changes**: an entity or configuration changed without a migration. Run the `migrations add` command above and commit the migration, its `.Designer.cs` and the updated `AppDbContextModelSnapshot.cs` together. Never hand-write a migration without its Designer file. CI checks this (B23); run `bash .github/scripts/check-migration-designers.sh` to check locally.
- **Migrations failed to apply**: the annotation shows the failing migration and SQL error. Fix it in a new migration; do not edit migrations that have already been applied elsewhere.
- **Schema, history or marker check**: the annotation lists expected and actual values. The legacy drop marker must never be created to make CI pass.

## Run the API

Set the user secrets in [Local development](#local-development) first (once). From the repository root:

```bash
dotnet run --project EMS.API
```

Launch URLs and profiles are defined in `EMS.API/Properties/launchSettings.json` (for example, the **`http`** profile serves HTTP at `http://localhost:5246`, and **`https`** adds `https://localhost:7056`).

## Run the API and Next.js frontend together

You can start **EMS.API** and the **Next.js** dev server in one terminal using [concurrently](https://www.npmjs.com/package/concurrently) (installed under **`ems-web`**). Run **`npm install`** inside **`ems-web`** first so dependencies exist.

From the **solution root** (same folder as `EmployeeManagementSystem.sln`):

```bash
cd ems-web
npm install
cd ..
npm run dev:all
```

Or from **`ems-web`** only:

```bash
cd ems-web
npm install
npm run dev:all
```

`ems-web/.env.local` is optional: in `next dev` the web app calls `http://127.0.0.1:5246` (the API's `http` profile) when `NEXT_PUBLIC_EMS_API_BASE_URL` is not set. To use another address, create `ems-web/.env.local` with, for example, `NEXT_PUBLIC_EMS_API_BASE_URL=http://127.0.0.1:5246`. On first launch with an empty `org.Organizations` table, the web app prompts for **organisation set-up** at `/setup` before the main navigation is available. The API enforces **at most one** organisation per database on create.

| npm script (from **solution root** or **`ems-web`**) | What it runs |
|------------------------------------------------------|----------------|
| `npm run dev:all` | Builds EMS.API, then runs EMS.API (`http` profile, `http://localhost:5246`) and `next dev`. |
| `npm run dev:https` | EMS.API with the **`https`** profile and `next dev`. Set a matching HTTPS origin in `NEXT_PUBLIC_EMS_API_BASE_URL` if you call the API over HTTPS. |
| `npm run dev:api` | API only (`http` profile). |
| `npm run dev` | Next.js only (expects the API to be running separately). |

Ensure [CORS](EMS.API/Program.cs) allows your web origin (for example `http://localhost:3000`). If `npm run dev:all` reports that port 3000 is already in use, stop the other Next.js process or free that port.

More detail: [ems-web/README.md](ems-web/README.md).

## API documentation (OpenAPI)

In the **Development** environment, the OpenAPI document is exposed for tooling (e.g. import into Postman or an OpenAPI viewer):

- Document URL: `/openapi/v1.json` (default for ASP.NET Core 10 OpenAPI; the document is OpenAPI 3.1)

There is no Swagger UI in this template; you can add one later (e.g. Swashbuckle or Scalar) if you want interactive docs in the browser.

## Main HTTP endpoints (not a complete list)

The full list is in the OpenAPI document (`/openapi/v1.json`, Development). The main resources under `api/{resource}`:

| Resource | Base route |
|----------|------------|
| Employees | `GET/POST /api/Employees`, `GET/PUT/DELETE /api/Employees/{id}` |
| Manager team | `GET /api/Manager/team?organizationId={id}&managerId={id}` — direct reports, summary counts, and operational indicators for the scoped manager |
| Organizations | `GET/POST /api/Organizations`, `GET/PUT/DELETE /api/Organizations/{id}` |
| Departments | `GET/POST /api/Departments`, `GET/PUT/DELETE /api/Departments/{id}` |
| Locations | `GET/POST /api/Locations`, `GET/PUT/DELETE /api/Locations/{id}` |
| Job positions | `GET /api/JobPositions?organizationId={id}`, `GET/POST/PUT/DELETE /api/JobPositions/{id}` |
| Documents | `GET /api/Documents/types`, `GET /api/Documents?employeeId={id}`, `GET/PUT/DELETE /api/Documents/{id}`, `POST /api/Documents` (multipart: file + metadata), `GET /api/Documents/{id}/file` (download). PDF, Word (`.docx`), PNG or JPEG, up to 15 MB, stored privately under `Employee/{employeeId}/Documents/...` in the [private root](#file-storage). Listing needs an `employeeId` the caller may see; listing every document is admin only and paged. |
| Leave | `/api/LeaveRequests` (create, update, cancel), `POST /api/LeaveRequests/{id}/approve` and `/reject`, `GET /api/Manager/leave-approvals`, plus `/api/LeaveTypes`, `/api/LeaveBalances`, `/api/LeavePolicyRules`, `/api/LeaveImports`, `/api/LeaveOperations` (accrual, year reset), `/api/LeaveAttachments` — see [docs/leave_non_workflow_contract.md](docs/leave_non_workflow_contract.md) |
| Attendance | `/api/Attendance` (check-in/out, breaks, manual entries, reports, analytics, `GET /api/Attendance/reports/export`) |
| Auth, users, roles | `/api/auth/*` (sign-in, refresh, password reset), User Management user, role and invitation endpoints, `/api/RoleKeyPermissions`, `/api/RoleKeyCapabilities` |
| Notifications | `GET /api/Notifications`, `GET /api/Notifications/unread-count`, `POST /api/Notifications/{id}/read`, `POST /api/Notifications/read-all` — see [docs/notifications.md](docs/notifications.md) |

**Employees** may reference an optional **`jobPositionId`** (nullable) pointing at a row in **`org.JobPositions`**. Job positions are scoped per organisation (`organizationId` on create; title and optional code are unique within the organisation). This replaces an older two-level Role/Job model so the name **JobPosition** stays distinct from application **user roles** (e.g. identity and authorisation).

**Health:** `GET /health` (includes both databases; MongoDB when `MongoLogs` is configured).

## Building

From the repository root (same folder as `EmployeeManagementSystem.sln`):

```bash
dotnet build EmployeeManagementSystem.sln
```

Release configuration:

```bash
dotnet build EmployeeManagementSystem.sln -c Release
```

## Tests

See [Tests and CI](#tests-and-ci): `dotnet test EmployeeManagementSystem.sln` runs every .NET test project and `cd ems-web && npm test` runs the frontend unit tests. The `SqlServer` integration tests need `EMS_TEST_SQLSERVER` ([EMS.API.IntegrationTests/README.md](EMS.API.IntegrationTests/README.md)).
