# Pukar.Usermanagement

JWT authentication, user/role administration, invitations, password reset, and service APIs.

> **Deployment note:** these projects (`Contracts`, `Domain`, `Application`, `Infrastructure`, `API`) are now **composed in-process by `EMS.API`**, which is the single deployable host and composition root. User Management keeps its own `UserManagementDbContext`, `UserManagementDb`, and EF migrations. `Pukar.Usermanagement.Host` is a stand-alone host used by `Pukar.Usermanagement.IntegrationTests`; EMS, `docker-compose.yml` and `npm run dev:all` do not use it — do not deploy it as a separate service for EMS. EMS registers everything through `AddPukarUserManagement(configuration, "UserManagementDb", useRsaSigning: false)` and serves the UM controllers via an MVC application part.

## Projects

| Project | Role |
|---------|------|
| `Pukar.Shared` | Shared helpers/exceptions (also used by EMS) |
| `Pukar.Usermanagement.Contracts` | Stable public API contracts, scopes, claim constants |
| `Pukar.Usermanagement.Domain` | Entities, `UserManagementDbContext`, migrations |
| `Pukar.Usermanagement.Application` | Services, options |
| `Pukar.Usermanagement.Infrastructure` | EF repositories, JWT (RS256 for the stand-alone Host, HS256 `Jwt:SigningKey` when composed in EMS.API), SMTP, DI |
| `Pukar.Usermanagement.API` | Controllers and auth extensions |
| `Pukar.Usermanagement.Host` | Stand-alone executable host, used by `Pukar.Usermanagement.IntegrationTests`. Not used by EMS, Docker Compose or `dev:all` |

## Stand-alone startup (not used by EMS)

EMS does not need this: in EMS, User Management runs inside `EMS.API` (see the [root README](../README.md)). To run the Host on its own, it needs its own settings first; none of them is in a committed file:

| Setting | Where it comes from |
|---------|--------------------|
| `ConnectionStrings:UserManagementDb` | Host user secrets (`UserSecretsId` `5d2f4db2-2c5b-4ce5-8c5c-0f9fb6af7d9b` in the Host csproj: `dotnet user-secrets set "ConnectionStrings:UserManagementDb" "<connection string>" --project Pukar.Usermanagement.Host`) or the environment variable `ConnectionStrings__UserManagementDb`. `appsettings.json` holds an empty value, so without it the Host stops with "Connection string 'ConnectionStrings:UserManagementDb' is required". |
| `Jwt:SigningKeyPemFile` (or `Jwt:SigningKeyPem`) | An RSA private key made with `tools/GenRsaKey` (below), kept **outside the repository**; point the setting at the file through user secrets or the environment. |
| `SeedAdmin:Password` | Only for a seed admin (`SeedAdmin:Enabled` is true in `appsettings.Development.json`). Blank means the seed is skipped. Set it in user secrets. |

```bash
dotnet run --project Pukar.Usermanagement.Host
```

Default URLs: `https://localhost:7098` / `http://localhost:5137` (see `launchSettings.json`). The Host's `Dockerfile` builds a stand-alone image; `docker-compose.yml` does not use it.

## Database

Use a **dedicated** SQL Server database (`UserManagementDb`), separate from EMS `AppDbContext`:

```json
"ConnectionStrings": {
  "UserManagementDb": "Server=...;Database=UserManagementDb;..."
}
```

Apply migrations with `EMS.API` as the startup project (the same command as the [root README](../README.md#database-migrations), which CI runs). From this folder (`Pukar.Usermanagement/`):

```bash
dotnet ef database update --project Pukar.Usermanagement.Domain --startup-project ../EMS.API --context UserManagementDbContext
```

The connection string comes from EMS.API's user secrets or the environment (`UM_CONNECTION`, or `ConnectionStrings__UserManagementDb`), or from `--connection`.

**Historical (done):** the one-off move of the `um` schema out of `EMSDevDB`. If you still had it there, the idempotent split migrator was used before cutover:

```bash
dotnet run --project tools/UmDbSplitMigrator -- --mode dry-run --source "<EMS>" --target "<UserManagementDb>"
dotnet run --project tools/UmDbSplitMigrator -- --mode apply --source "<EMS>" --target "<UserManagementDb>"
dotnet run --project tools/UmDbSplitMigrator -- --mode validate --source "<EMS>" --target "<UserManagementDb>"
```

Full cutover sequence (historical): [docs/ems-um-db-split-cutover.md](../docs/ems-um-db-split-cutover.md).

## Configuration

| Section | Purpose |
|---------|---------|
| `ConnectionStrings:UserManagementDb` | SQL Server database |
| `Jwt` | Issuer (`Pukar.Usermanagement`), audience (`ems`). Stand-alone Host: RSA key (`SigningKeyPem` or `SigningKeyPemFile`). EMS.API: symmetric `Jwt:SigningKey` only; it refuses the PEM settings |
| `SeedAdmin` | Optional default admin user on startup |
| `Smtp` | Invitation and password-reset email delivery; use Gmail SMTP with an app password for local development |
| `PasswordReset` | Password-reset token lifetime, request cooldown, cap of reset emails per inbox per hour across all addresses (`MaxEmailsPerHour`, default 3, silent) and background queue size (`QueueCapacity`, default 100) |
| `Registration` | Public self-registration switch (off by default), see below |
| `AuthRateLimiting` | Limits for the anonymous sign-in and password-recovery endpoints, see below |
| `SignInLockout` | Account lockout after repeated failed sign-ins (B13), see below |
| `ServiceClients:Ems` | EMS client-credentials (`client_id` + secret) for the internal endpoints; EMS.API seeds this client only when `ServiceClients:Ems:Secret` (`EMS_UM_SERVICE_CLIENT_SECRET` in Docker) is set |
| `Cors:AllowedOrigins` | Browser clients |

Generate a dev RSA key for the stand-alone Host (write it outside the repository):

```bash
dotnet run --project tools/GenRsaKey -- <folder outside the repository>/um-dev-rsa-key.pem
```

## Sign-in and registration protection

### Self-registration

`Registration:AllowSelfRegistration` (default `false`). When false, `POST /api/auth/register` returns **404** with `{ "code": "registration_disabled", "message": "Self-registration is not available. Ask your administrator for an invitation." }` for an empty body or any well-formed JSON body, creates nothing and issues no tokens. Malformed JSON, or JSON with the wrong value types, is rejected by the framework with its normal **400** before the action runs; nothing is created then either. A body over 16 KB gets **413** (see below). The check is the first thing `AuthService.RegisterAsync` does, so the answer is the same whether or not the email exists. Set it to `true` only for a standalone deployment that really wants open sign-up. In EMS, accounts come from employee invitations and the `SeedAdmin` account.

### Rate limiting

Both hosts (EMS.API in-process and `Pukar.Usermanagement.Host`) call `AddPukarUserManagementRateLimiting(configuration)` and `UsePukarUserManagementRateLimiting()` (after `UseCors`, before `UseAuthentication`). Limits are fixed windows held in memory per process (counters reset on restart; a multi-instance deployment would need a distributed limiter). Only the endpoints below are limited; there is no global limiter, and CORS preflight requests are not counted.

| Setting | Default | Applies to |
|---------|---------|------------|
| `AuthRateLimiting:Enabled` | `true` | Master switch. `false` turns every limit below off (local troubleshooting only). |
| `AuthRateLimiting:SignInPerIp:PermitLimit` / `:WindowSeconds` | `20` / `60` | `POST /api/auth/login`, per client IP |
| `AuthRateLimiting:SignInPerEmail:PermitLimit` / `:WindowSeconds` | `5` / `900` | `POST /api/auth/login`: **failed** sign-ins per (normalised email, client IP). Successful sign-ins never count. Checked by the sign-in service (B13). |
| `AuthRateLimiting:RegisterPerIp:PermitLimit` / `:WindowSeconds` | `5` / `3600` | `POST /api/auth/register`, per client IP |
| `AuthRateLimiting:RefreshPerIp:PermitLimit` / `:WindowSeconds` | `60` / `60` | `POST /api/auth/refresh`, per client IP |
| `AuthRateLimiting:ForgotPasswordPerIp:PermitLimit` / `:WindowSeconds` | `10` / `900` | `POST /api/auth/forgot-password`, per client IP |
| `AuthRateLimiting:ForgotPasswordPerEmail:PermitLimit` / `:WindowSeconds` | `3` / `3600` | `POST /api/auth/forgot-password`, every request per (normalised email, client IP) (on top of the per-user `PasswordReset:RequestCooldownSeconds` cooldown and the silent `PasswordReset:MaxEmailsPerHour` cap across all addresses) |
| `AuthRateLimiting:ResetPasswordPerIp:PermitLimit` / `:WindowSeconds` | `10` / `900` | `POST /api/auth/reset-password` and `POST /api/invitations/accept`, per client IP (separate counters, same settings) |

Every limit and window must be at least 1; anything else stops the host at startup with a message naming the setting.

**Per-email counters and memory.** The per-email key is the SHA-256 hex (64 characters) of the canonical email from `EmailNormalizer.Normalize` (trimmed, Unicode NFKC, upper-cased: the same form the account lookup uses), never the raw text. So every spelling that reaches one account (case, dotless `ı`, long `ſ`, full-width letters) shares one counter (B13). An email that is blank or longer than 320 characters gets no per-email counter; the per-IP limit and the normal validation still apply, so the caller gets the same answer as without the limiter. Counters live in the built-in partitioned fixed-window limiter, which removes a counter once its window has refilled and it has been idle briefly, so the store cannot grow without bound.

**Request size.** Sign-in, register, refresh, forgot-password, reset-password and invitation acceptance accept at most **16 KB** of body (`AuthRequestSizeLimitAttribute`). A larger declared `Content-Length` gets **413** with `{ "code": "request_too_large", "message": "The request is too large." }` before the body is read; a chunked body is cut off by the server at the same size.

When a limit is reached the API answers **429** with a whole-second `Retry-After` header and `{ "code": "rate_limited", "message": "Too many attempts. Please wait a moment and try again.", "retryAfterSeconds": <same number> }`. The password is not checked and the database is not touched. The answer is the same whether or not the account exists. CORS policies expose `Retry-After` so the web app can read it; the body carries the same number in case a proxy drops the header. Rejections are logged as warnings with the policy name and path only, never the email or password.

**Client IP.** The per-IP key is the connection's remote address (`"unknown"` when the host gives none). `X-Forwarded-For` and similar headers are **not** trusted: without a known reverse proxy they are chosen by the caller and would let anyone bypass the limit. Behind a shared IP (office NAT, Docker Desktop port forwarding, the Next.js dev rewrite proxy) many users count as one client, so the per-IP defaults are generous and the per-email limits do the account-specific work. Adding a reverse proxy needs `UseForwardedHeaders` with explicit `KnownProxies` first (a later task). Per-email limits are keyed by email **and** client IP (B13), so one IP can never use them to keep another person out.

### Account lockout after failed sign-ins (B13)

Two tiers, both short and capped, with an easy way back in:

1. **Per (email, client IP), in memory:** `AuthRateLimiting:SignInPerEmail` failed sign-ins (default 5 per 15 minutes). A running attempt holds a slot, so parallel requests cannot get past the limit. Other IPs, including the owner's, are not affected.
2. **Per account, on the user row:** `SignInLockout:AccountThreshold` failures (default 15) in one counting window (default 15 minutes, from its first failure) lock new password sign-ins for 1, 2, 4, 8, then 15 minutes (cap) — the n-th lockout since the last successful sign-in or password reset. Never permanent; admins are not exempt. The lockout count is forgotten one day after the last lockout ended, for real accounts and shadow states alike.

Every refusal from either tier is the same **429** `rate_limited` answer with `Retry-After` as the other limits. Wrong credentials stay **400** "Invalid email or password.", also on the failure that starts a lockout. An email with no active account (unknown or inactive) follows the same rules in an in-memory "shadow" state and is checked against a dummy BCrypt hash, so status, body, `Retry-After` and the number of password checks are the same whether or not the account exists. A completed password reset, an admin set-password (including invitation acceptance) and the seed-admin password reset clear both tiers at once. Existing sessions and token refresh are not affected by a lockout. Forgot-password only queues the request (204) and a background worker does the lookup, token and email, so its timing does not show whether an email exists.

| Setting | Default | Rule |
|---------|---------|------|
| `SignInLockout:Enabled` | `true` | Account (and shadow) lockout on or off |
| `SignInLockout:AccountThreshold` | `15` | At least 2 |
| `SignInLockout:CountingWindowSeconds` | `900` | At least 1 |
| `SignInLockout:BaseLockoutSeconds` | `60` | At least 1 |
| `SignInLockout:GrowthFactor` | `2` | 1 to 10 (1 = no growth) |
| `SignInLockout:MaxLockoutSeconds` | `900` | At least the base and at most 86 400 |
| `SignInLockout:ShadowMaxEntries` | `10000` | At least 100; oldest shadow states are dropped first |

**Single-IP rule.** When both tiers are on, start-up checks that one IP can never lock an account on its own: `AccountThreshold` must be greater than `SignInPerEmail:PermitLimit × (ceil(CountingWindowSeconds ÷ SignInPerEmail:WindowSeconds) + 1)` (defaults: 15 > 5 × 2 = 10). Otherwise the host stops with a message naming both settings. Lockout starts are logged as warnings with the user id (or "no active account"), lockout number and length only. Counters and shadow states are per process (one instance assumed); restarting clears them but not the account rows.

## Endpoints

### Public

| Route | Auth |
|-------|------|
| `POST /api/auth/login`, `refresh`, `revoke` | Anonymous (login and refresh rate limited) |
| `POST /api/auth/register` | Anonymous, **off by default** (404 `registration_disabled`); rate limited when on |
| `POST /api/auth/forgot-password`, `reset-password` | Anonymous, rate limited |
| `POST /api/auth/change-password` | User JWT |
| `GET/POST/PUT /api/users`, `api/roles` | Admin user JWT |
| `POST /api/invitations/accept` | Anonymous, rate limited |
| `GET /.well-known/jwks.json` | Anonymous (stand-alone Host with an RSA key; returns 404 on EMS.API) |
| `GET /health` | Anonymous |

### Internal (service JWT required)

| Route | Scope |
|-------|-------|
| `POST /api/internal/v1/service-token` | Client credentials (anonymous) |
| `POST /api/internal/v1/users/lookup` | `users.read` |
| `GET /api/internal/v1/users/by-email` | `users.read` |
| `POST /api/internal/v1/users/{id}/activate` | `users.manage` |
| `POST /api/internal/v1/users/{id}/deactivate` | `users.manage` |
| `POST /api/internal/v1/users/{id}/revoke-sessions` | `users.manage` |
| `PUT /api/internal/v1/users/{id}/roles` | `roles.manage` |
| `GET /api/internal/v1/roles/metadata` | `roles.manage` |
| `POST/GET/DELETE /api/internal/v1/invitations` | `invitations.manage` |

Forward audit context from EMS using headers `X-Initiating-User-Id` and `X-Initiating-User-Email`.

## Service scopes

- `users.read` — batch lookup, lookup by email
- `users.manage` — activate/deactivate, revoke sessions
- `roles.manage` — metadata, replace roles by normalized keys
- `invitations.manage` — create/list/resend/revoke invitations

## EMS integration

EMS composes User Management in-process in `EMS.API` (`AddPukarUserManagement(..., useRsaSigning: false)`): it issues and validates HS256 tokens with `Jwt:SigningKey` and calls the UM application services directly through in-process adapters. It does not use JWKS or service tokens. The internal `api/internal/v1/*` endpoints are kept for compatibility; the EMS service client is seeded only when `ServiceClients:Ems:Secret` (`EMS_UM_SERVICE_CLIENT_SECRET`) is set.

Claim contract of the stand-alone Host (historical for EMS): [docs/AUTH_CONTRACT.md](docs/AUTH_CONTRACT.md).

## Build & test

```bash
dotnet build Pukar.Usermanagement.sln
dotnet test Pukar.Usermanagement.sln
```
