# EMS Web — Frontend documentation

This document describes the **Next.js** client in `ems-web`: architecture, configuration, and how it connects to its single API host, **EMS.API** (User Management — sign-in, users, roles, invitations — runs inside the same host). For backend domains, migrations, and Docker infrastructure, see the [repository root README](../../README.md) and [docs/architecture.md](../../docs/architecture.md).

---

## 1. Purpose

The web app is a **browser UI** for managing employees against the existing REST API. It is structured for **parallel frontend work**: clear feature folders, typed DTOs aligned with the .NET API, and no direct HTTP calls inside presentational components.

---

## 2. Technology stack

| Area | Choice |
|------|--------|
| Framework | Next.js 16 (App Router), React 19 |
| Language | TypeScript (strict) |
| Styling | Tailwind CSS v4 |
| Server/async state | TanStack React Query v5 |
| Client/UI state | Zustand |
| HTTP | Axios — `emsHttpClient` + `userManagementHttpClient` (`src/shared/api/http-client.ts`) |
| Forms & validation | react-hook-form + Zod |
| Toasts | Sonner |

---

## 3. Employee portal shell

Routes under **`/employee-portal`** (including **`/employee-portal/leave`**) render inside **`EmployeePortalShell`**: no admin sidebar, minimal header with **Main app** (to `/`), theme toggle, and user menu. Self-service leave lives at **`/employee-portal/leave`**; the main app **`/leave`** page may still show an employee picker for users whose roles include the **Leave** menu permission (`leave` menu key on the API).

---

## 4. Layered architecture (Clean / onion-style)

Layers map loosely to the backend style: **types** first, **infrastructure** (HTTP), **application** (hooks = use cases), **UI** (pages & components).

```mermaid
flowchart TB
  subgraph ui [UI Layer]
    Pages[src/app]
    FeatComp[features/*/components]
  end
  subgraph app [Application Layer]
    Hooks[features/*/hooks]
  end
  subgraph infra [Infrastructure Layer]
    Services[features/*/services]
    Http[shared/api/http-client]
  end
  subgraph domain [Domain types]
    Types[features/*/types]
  end
  Pages --> Hooks
  FeatComp --> Hooks
  Hooks --> Services
  Services --> Http
  Services --> Types
```

**Rules**

- **UI** imports **hooks** and **store** only; it does not import Axios or HTTP clients (except shared primitives like `getErrorMessage` / `ApiAvailabilityAlert`).
- **Hooks** call **services** and use React Query (`useQuery` / `useMutation`).
- **Services** are plain async functions: one module per feature area (e.g. `employeeService.ts`). EMS domain services use `emsHttpClient`; auth and UM admin use `userManagementHttpClient`.
- **Types** mirror API JSON (camelCase) for that feature.

---

## 5. Folder structure

```
ems-web/
├── docs/
│   └── FRONTEND.md          ← this file
├── public/                   (static assets, if any)
├── src/
│   ├── app/                  App Router: layouts, pages, global CSS
│   │   ├── layout.tsx
│   │   ├── page.tsx
│   │   ├── globals.css
│   │   └── employees/
│   │       └── page.tsx
│   ├── features/
│   │   └── employees/
│   │       ├── components/   Feature UI (table, form, dialogs)
│   │       ├── hooks/        useEmployees, mutations, etc.
│   │       ├── services/     employeeService, query-keys
│   │       ├── store/        Zustand UI store
│   │       ├── types/        TS types + Zod schemas
│   │       └── utils/        e.g. date helpers
│   ├── providers/
│   │   └── ReactQueryProvider.tsx
│   └── shared/
│       ├── api/              http-client, error helpers
│       ├── components/       Button, Modal, Spinner
│       └── utils/            cn(), etc.
├── Dockerfile
├── next.config.ts
├── package.json
└── README.md
```

When you add another bounded context (e.g. departments), add `src/features/departments/` with the same shape.

---

## 6. HTTP clients (one API host)

Both clients call the **EMS.API** origin. The second one is kept so existing imports keep working; it only points elsewhere if the deprecated `NEXT_PUBLIC_USER_MANAGEMENT_API_BASE_URL` is set.

| Client | Env | Owns |
|--------|-----|------|
| `emsHttpClient` | `NEXT_PUBLIC_EMS_API_BASE_URL` | Employees, directory/profile, departments, positions, sites, attendance, shifts, leave, tasks, EMS menus/capabilities, employee↔user orchestration (invite send/list/revoke, link-user, role sync) |
| `userManagementHttpClient` (deprecated) | Same EMS origin; `NEXT_PUBLIC_USER_MANAGEMENT_API_BASE_URL` only as a temporary fallback | Login, refresh, logout/revoke, change password, invitation **acceptance**, users, roles, user-role administration |

Token renewal calls `POST /api/auth/refresh` (on EMS.API), then retries the failed request on the **original** client.

### Availability states

`classifyApiError` / `ApiAvailabilityAlert` surface:

- **EMS unavailable** — network/5xx against EMS
- **User Management unavailable** — network/5xx against UM
- **Authentication expired** — `401` (session refresh failed or rejected)
- **Identity operation pending** — EMS `503` / `user_management_unavailable` while UM is down

### Public routes

`/login`, `/change-password`, and `/accept-invitation` are reachable without an admin shell. Invitation acceptance calls User Management directly via `authService.acceptInvitation`.

---

## 7. Environment variables

### Local development (`.env.local`, optional)

There is no example env file in `ems-web`; create `.env.local` (gitignored) only if you need a value other than the default.

| Variable | Required | Description |
|----------|----------|-------------|
| `NEXT_PUBLIC_EMS_API_BASE_URL` | No | EMS.API origin, **no trailing slash**. In `next dev`, unset means `http://127.0.0.1:5246` (the API's `http` profile). In a production build, empty means same origin through the Next.js rewrites. |
| `NEXT_PUBLIC_USER_MANAGEMENT_API_BASE_URL` | No (deprecated) | Temporary fallback only; when unset, User Management calls also go to the EMS.API origin. |

Legacy aliases `NEXT_PUBLIC_API_BASE_URL` (for the EMS origin) and `NEXT_PUBLIC_UM_API_BASE_URL` are still read as fallbacks.

The app loads the current organization from **EMS** `GET /api/Organizations` (single-tenant: first row). If none exists, the UI routes to **`/setup`**.

`NEXT_PUBLIC_*` variables are inlined into the **browser bundle** at build time. After changing them, restart `npm run dev` or rebuild for production.

### Docker / `docker compose` build

The **`ems-web`** image takes two **build arguments** (B14), both fixed when `next build` runs, so changing them requires a **rebuild**:

| Build argument | Compose value | Effect |
|----------------|---------------|--------|
| `EMS_API_INTERNAL_URL` | `http://ems-api:8080` | Where Next.js forwards `/api/*` and `/attachments/*` (the API inside the Docker network). With `output: "standalone"` the rewrites are written at build time. |
| `NEXT_PUBLIC_EMS_API_BASE_URL` | empty | Empty means the browser calls the web app's own origin, so no CORS is needed. Advanced: if set, the browser calls that API origin directly, the rewrites are turned off, and the API's `Cors:AllowedOrigins` must allow the web origin. |

`NEXT_PUBLIC_USER_MANAGEMENT_API_BASE_URL` is no longer a build argument: sign-in goes to EMS.API through the same rewrite.

---

## 8. Running locally (recommended for development)

1. Have SQL Server running (MongoDB is optional) and EMS.API's user secrets set (see the [root README](../../README.md#local-development)).
2. EMS.API's CORS allows `http://localhost:3000` in Development by default.
3. In `ems-web` (`dev:all` builds and runs EMS.API and `next dev`; `.env.local` is optional):

```bash
npm install
npm run dev:all
```

Open **http://localhost:3000**.

**Node.js:** EMS uses **Node 24 LTS** (`package.json` `engines`: `>=24.0.0`; CI and the Docker image use Node 24 too, B22). The floors of the tools themselves are lower (Next.js 16: 20.9; vitest 5: 22.12), but use Node 24.

---

## 9. Docker Compose (full stack)

From the **solution root** (copy `docker-compose.env.example` to `.env` and fill in every required value first):

```bash
docker compose up -d --build --wait
```

Services (every port is bound to `127.0.0.1`, so only this machine can reach them):

| Service | Port | Role |
|---------|------|------|
| `sqlserver` | 1433 | Shared instance; databases `EMSDevDB` and `UserManagementDb` |
| `mongodb` | 27017 | API logs |
| `ems-api` | 5246 | EMS.API, including sign-in and User Management (in-process) |
| `ems-web` | 3000 | Next.js UI; open `http://127.0.0.1:3000` |

There is no separate User Management host in Docker.

- **Same origin.** The browser only calls `http://127.0.0.1:3000`. Next.js forwards `/api/*` and `/attachments/*` to `http://ems-api:8080` (see the build arguments above).
- **Uploads.** Next.js buffers a forwarded request body only up to `experimental.proxyClientMaxBodySize` (default 10 MB) and silently cuts off the rest. `next.config.ts` sets it to `16mb`, above the API's 16 MiB upload request limit, so a 15 MB document reaches the API whole. CI uploads a 15 MB PDF through the web app to prove it.
- **Refresh.** With an empty `NEXT_PUBLIC_EMS_API_BASE_URL`, token refresh uses the relative path `/api/auth/refresh`.

`next.config.ts` sets `output: "standalone"` for the `Dockerfile` entrypoint (`node server.js`). The image runs as the non-root `nextjs` user.

---

## 10. API alignment (Employees)

The client targets the same contracts as the backend:

| Method | Path | Notes |
|--------|------|--------|
| GET | `/api/Employees` | List |
| GET | `/api/Employees/{id}` | Detail |
| POST | `/api/Employees` | Create body matches create DTO |
| PUT | `/api/Employees/{id}` | Update |
| DELETE | `/api/Employees/{id}` | 204 on success |

**Documents** (employee profile tab): `GET /api/Documents/types`, `GET /api/Documents?employeeId={id}`, `POST /api/Documents` (multipart), `PUT/DELETE /api/Documents/{id}`, `GET /api/Documents/{id}/file` (authenticated download). Types and hooks live under `src/features/documents/`.

**Shifts** (admin scheduling): `GET/POST /api/Shifts`, `GET/PUT/DELETE /api/Shifts/{id}` with optional `organizationId` and `employeeId` query filters. UI lives under `src/features/shifts/` with table and calendar views.

**Manager team** (`/manager/team`): `GET /api/Manager/team?organizationId={id}&managerId={id}` returns summary counts and a paginated list of direct reports for the scoped manager. Feature code lives under `src/features/manager/`.

**Notifications** (header bell): `GET /api/Notifications`, `GET /api/Notifications/unread-count`, `POST /api/Notifications/{id}/read`, `POST /api/Notifications/read-all`. Reusable feature folder: `src/features/notifications/` (`NotificationBell` mounted in admin and employee portal headers). Backend design: [notifications.md](../../docs/notifications.md).

Types live under `src/features/employees/types/`. Field names follow **camelCase** JSON (ASP.NET Core default). There is no `salary` field; job linkage is `jobPositionId` where applicable.

---

## 11. React Query conventions

- **Query keys** are centralized in `src/features/employees/services/query-keys.ts` (e.g. `['employees']`, `['employees', 'detail', id]`).
- **Mutations** invalidate list queries (and detail when updating) so lists stay fresh.
- **ReactQueryProvider** configures `QueryClient` defaults and mounts **React Query Devtools** in development (bottom-left) and **Sonner** toasts.

---

## 12. Zustand (UI-only state)

`src/features/employees/store/employee-ui-store.ts` holds **modal visibility**, **selected row for edit/delete**, and **form mode** (create vs edit). It does **not** perform HTTP; mutations stay in hooks.

---

## 13. Quality checks

```bash
npm run lint
npm run test
npm run build
```

`npm run test` runs the Vitest unit tests (`src/**/*.test.ts`, node environment). Among them, `api-routing.test.ts` sets two different test origins (`http://ems.test`, `http://um.test` in `vitest.config.ts`) and checks which client each auth, user, role, password and invitation call uses; this only proves the deprecated split when both variables are set — in real use every call goes to EMS.API. `npm run build` must succeed before relying on the Docker image.

---

## 14. Troubleshooting

| Symptom | Likely cause | What to try |
|---------|----------------|-------------|
| Overlay: “Error evaluating Node.js code” / `globals.css` | Tailwind v4 native binary missing (`@tailwindcss/oxide`) | Remove `node_modules` and `package-lock.json`, `npm install`, then `npm run build` again. |
| Network / CORS errors | API down or wrong public base URL | Confirm the EMS.API origin in browser devtools; ensure EMS.API's CORS includes `http://localhost:3000`. |
| “User Management unavailable” on login | EMS.API down, or the deprecated `NEXT_PUBLIC_USER_MANAGEMENT_API_BASE_URL` set to a wrong address | Start EMS.API (`npm run dev:api`), verify port `5246`, and remove the deprecated variable. |
| “EMS unavailable” after login | EMS.API down or wrong `NEXT_PUBLIC_EMS_API_BASE_URL` | Start EMS (`npm run dev:api`) and verify port `5246`. |
| “Identity operation pending” | EMS.API answered `503` `user_management_unavailable` for invite/link/role sync | Check the EMS.API logs and `GET /health` (User Management runs in the same host). |
| `401` / authentication expired | Refresh token invalid or refresh failed | Sign in again. |
| Docker web image stale env | `NEXT_PUBLIC_*` and `EMS_API_INTERNAL_URL` are fixed at **build** | Rebuild image: `docker compose build --no-cache ems-web`. |
| Docker upload over 10 MB arrives cut off | An image built before `proxyClientMaxBodySize` was set | Rebuild `ems-web`. |

---

## 15. Related documentation

| Document | Content |
|----------|---------|
| [ems-web/README.md](../README.md) | Short quick start in `ems-web` |
| [Root README](../../README.md) | Backend solution, Docker Compose overview, EMS.API |
| [docker-compose.env.example](../../docker-compose.env.example) | The `.env` values Docker Compose needs (passwords, signing key, admin) |

---

## 16. Conventions checklist (new feature)

1. Add **types** under `features/<name>/types/`.
2. Add **service** functions using **`emsHttpClient`** (EMS domain) or **`userManagementHttpClient`** (identity/admin). Keep auth/users/roles/password/invitation-accept calls on `userManagementHttpClient` (it resolves to EMS.API).
3. Add **query keys** and **hooks** (`useQuery` / `useMutation`).
4. Add **components**; wire **pages** under `src/app/`. Prefer `ApiAvailabilityAlert` for load failures.
5. Keep **env-specific** URLs in `.env.local` / Compose build args, not hard-coded in components.

---

## 17. Recent UI updates

### Sidebar navigation

- Sidebar rendering now applies a defensive dedupe pass to API menu data before mapping items to UI entries.
- Dedupe identity is based on effective parent and normalized route/label to prevent duplicate visible items (e.g. duplicate `Menu access`).

### Menu access management

- `User management > Menu access` now uses a tree structure instead of a flat table.
- Tree behavior includes:
  - recursive parent-child rendering from `parentMenuId`
  - branch expand/collapse
  - tri-state checkbox status for partial selections
  - branch-level `Select all` / `Clear all`
- Save flow remains compatible with existing backend API and still includes parent expansion logic before submit.

### Global command palette

- Header search opens a keyboard-accessible command palette (`Ctrl/Cmd+K`).
- Feature code lives under `src/features/command-palette/`.
- Search orchestration reuses existing EMS list APIs and permission-filtered navigation menus from `GET /api/Navigation/menus`.
- Quick actions navigate to target pages with `?action=create`, which feature sections handle via `useCreateActionParam`.
