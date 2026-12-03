# EMS architecture (overview)

> **Single-host topology:** EMS runs as **one deployable process (`EMS.API`)** that composes User Management **in-process** as a separate bounded context. Two SQL databases remain (`EMSDevDB` via `AppDbContext`, `UserManagementDb` via `UserManagementDbContext`). EMS issues and validates JWTs locally (no remote JWKS) and calls UM through in-process anti-corruption adapters instead of HTTP.
>
> ```mermaid
> flowchart LR
>   Web[ems-web] --> Api[EMS.API single host]
>   Api --> EmsApp[EMS Application/Infrastructure]
>   EmsApp --> AppDb[AppDbContext]
>   AppDb --> EmsDb[(EMSDevDB)]
>   Api --> UmApp[UM Application/Infrastructure in-process]
>   UmApp --> UmCtx[UserManagementDbContext]
>   UmCtx --> UmDb[(UserManagementDb)]
> ```

This document is the **EMS-focused** map: diagrams and how requests flow through this solution today. The **canonical guide** for layering, naming, `Pukar.Shared`, `Pukar.Usermanagement`, frontend, Git, and checklists—reusable across **all** projects—is [ARCHITECTURE_AND_PATTERNS.md](ARCHITECTURE_AND_PATTERNS.md). For business goals, personas, capability scope, and roadmap context, see [business-perspective.md](business-perspective.md). Expand this file when you add authentication, validation pipelines, or deployment-specific concerns that are specific to EMS.

## Layering

```mermaid
flowchart TB
  subgraph api [EMS.API]
    Controllers[Controllers incl. in-process UM controllers]
    JwtValidate[JWT issue + validate in-process]
  end
  subgraph app [EMS.Application]
    DTOs[DTOs per area Employee Org Dept Location]
    Services[Services per entity]
    GatewayIf[IEmployeeUserManagementGateway]
    Mapping[Mapping helpers]
  end
  subgraph infra [EMS.Infrastructure]
    Repo[BaseRepository of T]
    InProcGateway[InProcess UM adapters]
  end
  subgraph domain [EMS.Domain]
    DbCtx[AppDbContext]
    Entities[DbModels]
    RepoIf[IBaseRepository of T]
  end
  subgraph um [User Management in EMS.API]
    UmServices[UM Application services]
    UmCtx[UserManagementDbContext]
    UmDb[(UserManagementDb)]
  end
  Controllers --> Services
  Controllers --> JwtValidate
  Services --> Mapping
  Services --> RepoIf
  Services --> GatewayIf
  InProcGateway -.-> GatewayIf
  InProcGateway -->|same process| UmServices
  Repo -.-> RepoIf
  Repo --> DbCtx
  DbCtx --> Entities
  UmServices --> UmCtx
  UmCtx --> UmDb
```

## EMS ↔ User Management service boundary

| Owner | Data / concerns |
|-------|-----------------|
| **EMS** | Employees, org structure, `RoleKey` assignments, `RoleKeyPermission` / `RoleKeyCapability`, menus, integration outbox |
| **User Management** | Users, roles, invitations, passwords, tokens, email delivery |

EMS never reads or writes UM tables. Identity work goes through Application interfaces (`IEmployeeUserManagementGateway`, the invitation service, the role metadata client) implemented in Infrastructure by in-process adapters (`InProcessEmployeeUserManagementGateway`, `InProcessEmployeeInvitationService`, `InProcessUserManagementRoleMetadataClient`) that call the UM application services in the same process. The two databases share no transaction: work that must reach both (a new employee gets an account and an invitation) goes through the EMS integration outbox, whose messages stay pending and retry with idempotency keys. The `503` `user_management_unavailable` answer is still mapped in the controllers, but there is no separate UM process that could be down.

History: the earlier two-host HTTP model is described in [ems-um-http-integration.md](ems-um-http-integration.md) (historical).

## Responsibility split

- **Controllers** accept HTTP requests and return DTOs; they do not reference EF Core or `DbContext` directly.
- **Application services** orchestrate use cases: load or create entities via `IBaseRepository<T>`, query with EF Core LINQ on `GetQueryable()` (an accepted trade-off; see the README [Design decisions](../README.md#design-decisions-and-trade-offs)), map to/from DTOs, call `SaveChangesAsync` through the repository.
- **Mappers** (static helpers in `EMS.Application/Mapping`) keep mapping logic in one place per aggregate.
- **Domain** owns persistence model, EF configuration, and migrations; **Infrastructure** implements `IBaseRepository<T>` using `AppDbContext`.
- **Employee–identity link:** at most one non-archived employee per `ExternalIdentityKey` (filtered unique index + application checks). Before applying that migration on a database, run the duplicate checks in [employee-external-identity-key-operations.md](employee-external-identity-key-operations.md).

## DTO conventions

- DTOs live under `EMS.Application/DTOs` grouped by business area (e.g. `Employee/`, `Organization/`, `Department/`, `Location/`). Each folder holds that area’s create/update request models and response model(s); add more types to the same folder when new tables relate to that area.
- **Create** and **Update** use separate request types (`Create*RequestModel`, `Update*RequestModel`).
- **Read** uses `*ResponseModel` for both detail and list (list is the same shape repeated).
- Namespaces match folders: `EMS.Application.DTOs.Employee`, `EMS.Application.DTOs.Organization`, etc.
- DTOs contain scalars and enums only (no navigation properties); foreign keys are expressed as `int` / nullable `int` as appropriate.

## Dependency injection

Registrations live in `EMS.API/Program.cs`: open-generic `IBaseRepository<>` → `BaseRepository<>`, plus scoped application services per entity area.

## Recent EMS changes

- **Navigation duplicate guard:** navigation output now includes backend dedupe protection for effective parent+route+label duplicates before tree serialization.
- **Sidebar safety:** frontend sidebar applies a defensive dedupe pass on navigation payload prior to rendering menu entries.
- **Permission UX:** menu permissions are now managed as a collapsible tree under user management with tri-state selection and per-branch bulk actions.
- **RBAC seed hardening:** startup seed logic now checks logical parent+route matches in addition to key checks to avoid duplicate logical menu rows.
- **Employee first password (invitation):** creating an employee queues `ProvisionEmployeeIdentity` in the outbox; User Management creates an inactive account with a random, unusable password and a single-use invitation valid for 24 hours. The employee opens the emailed `/accept-invitation` link and sets their own password, which activates the account. No predictable or temporary password exists. (The first admin comes from `SeedAdmin`; a password set by an admin in User management must be changed at next sign-in.)
- **Historical tracking:** employee changes now write effective-dated history rows for position, department, and manager transitions.
- **Automatic audit trail:** persistence-level save interception records who changed what and when for tracked entity changes.
- **Retention-safe employee deletion:** employee delete API behavior archives records (`IsArchived`) and computes `RetentionUntilUtc` from policy instead of hard delete.
- **Attendance reporting and analytics:** attendance now includes daily summaries, weekly/monthly aggregation, punctuality analytics (late/early), absenteeism analytics, and report export endpoints (CSV/XLSX/PDF).
- **Notification Center:** reusable `Pukar.Notifications` core with EMS producers, API inbox endpoints, and header bell UI — see [notifications.md](notifications.md).

## Notification Center flow

```mermaid
flowchart LR
  producers[EmsNotificationProducer] --> notifService[INotificationService]
  notifService --> notifRepo[INotificationRepository]
  notifRepo --> ntfTable[ntf.Notifications]
  bell[NotificationBell] --> notifApi[NotificationsController]
  notifApi --> notifService
```

## Attendance reporting flow

```mermaid
flowchart LR
  reportsPage[AttendanceReportsPage] --> reportHooks[AttendanceReportHooks]
  analyticsPage[AttendanceAnalyticsPage] --> analyticsHooks[AttendanceAnalyticsHooks]
  reportHooks --> reportService[AttendanceReportingService]
  analyticsHooks --> reportService
  reportService --> httpClient[SharedHttpClient]
  httpClient --> attendanceController[AttendanceController]
  attendanceController --> attendanceService[AttendanceService]
  attendanceService --> attendanceRepoIf[IAttendanceRepository]
  attendanceRepoIf --> attendanceRepo[AttendanceRepository]
  attendanceRepo --> appDbContext[AppDbContext]
```

## Historical tracking flow

```mermaid
flowchart TD
  employeeApi[EmployeesController] --> employeeService[EmployeeService]
  employeeService --> transitionDetect[DetectPositionDepartmentManagerDelta]
  transitionDetect --> historyWrite[WriteEmployeeHistoryRows]
  employeeService --> employeeWrite[UpdateEmployeeRow]
  employeeWrite --> repoSave[BaseRepositorySaveChanges]
  repoSave --> auditInterceptor[AuditSaveChangesInterceptor]
  auditInterceptor --> auditTable[AuditTrailEntries]
  historyWrite --> historyTables[EmployeePositionDepartmentManagerHistories]
  employeeService --> retentionApply[ApplyRetentionPolicyOnArchiveOrTermination]
```
