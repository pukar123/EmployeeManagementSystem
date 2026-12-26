# EMS Web (Next.js)

Browser client for **EMS.API**, the single API host (User Management runs inside it): feature-based folders, **React Query**, **Zustand** and **Tailwind**. Two Axios instances exist (`emsHttpClient` and the deprecated `userManagementHttpClient`), but both call the EMS.API origin unless the deprecated User Management variable is set.

**Full frontend documentation:** **[docs/FRONTEND.md](docs/FRONTEND.md)** (architecture, API client, env, Docker, troubleshooting).

---

## Quick start

**Prerequisites:** Node.js **24+** (LTS), [.NET 10 SDK](https://dotnet.microsoft.com/download) if you use the combined scripts below, and EMS.API's CORS allowing `http://localhost:3000` (Development allows the local web app origins by default).

```bash
cd ems-web
npm install
```

`.env.local` is optional: in `next dev` the app calls `http://127.0.0.1:5246` (EMS.API's `http` profile) when `NEXT_PUBLIC_EMS_API_BASE_URL` is not set. To change it, create `.env.local` (there is no example file to copy):

| Variable | Purpose |
|----------|---------|
| `NEXT_PUBLIC_EMS_API_BASE_URL` | Single EMS.API origin for **all** calls — HR data plus auth, users, roles, and invitations (e.g. `http://localhost:5246` for the `http` launch profile). |
| `NEXT_PUBLIC_USER_MANAGEMENT_API_BASE_URL` | **Deprecated.** Optional temporary fallback only; when unset, User Management calls also target `NEXT_PUBLIC_EMS_API_BASE_URL`. |

**First run:** if the EMS database has no organization yet, the app opens **`/setup`**. Sign-in, invitation acceptance, and HR data all go to the single EMS.API host.

**Option A — EMS.API and web together (one terminal):**

```bash
npm run dev:all
```

Starts the single EMS.API host (`http://localhost:5246`) and `next dev` (`http://localhost:3000`).

**Option B — Next.js only (EMS.API already running):**

```bash
npm run dev
```

Open **http://localhost:3000**.

---

## Scripts

| Command | Description |
|---------|-------------|
| `npm run dev:all` | **EMS.API** and **`next dev`** via `concurrently` (single host) |
| `npm run dev:https` | Same with the HTTPS launch profile |
| `npm run dev:api` | EMS.API only |
| `npm run dev` | Next.js only |
| `npm run test` | Vitest unit tests (`src/**/*.test.ts`, node environment) |
| `npm run build` | Production build |
| `npm run start` | Serve production build |
| `npm run lint` | ESLint |

---

## Docker

From the **solution root**, after copying `docker-compose.env.example` to `.env` and filling it in: `docker compose up -d --build --wait` runs SQL Server (separate `EMSDevDB` and `UserManagementDb`), MongoDB, **ems-api** and **ems-web** (no separate User Management host). Open `http://127.0.0.1:3000`. The browser calls the web app's own origin and Next.js forwards `/api/*` and `/attachments/*` to `http://ems-api:8080` (the `EMS_API_INTERNAL_URL` build argument), with request bodies up to 16 MB (`experimental.proxyClientMaxBodySize`). Details: [docs/FRONTEND.md](docs/FRONTEND.md#9-docker-compose-full-stack) and the [root README](../README.md#docker-compose-one-command).

---

## Related

| Doc | |
|-----|---|
| Frontend (detailed) | [docs/FRONTEND.md](docs/FRONTEND.md) |
| EMS architecture (incl. User Management in-process) | [../docs/architecture.md](../docs/architecture.md) |
| Backend & Compose | [../README.md](../README.md) |
