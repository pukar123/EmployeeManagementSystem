# Leave Management Release Checklist (Workflow Deferred)

Use this checklist before releasing the non-workflow leave module.

## Backend

- [x] `dotnet build EmployeeManagementSystem.sln` passes.
- [x] Leave migration is applied in target environment.
- [x] Leave controllers are reachable and authenticated.
- [x] Contract docs match deployed endpoint behavior.

## Functional

- [x] Leave type CRUD works.
- [x] Leave policy rule CRUD works.
- [x] Leave request create/update/cancel works.
- [x] Leave balance validation blocks insufficient requests.
- [x] Leave request overlap validation blocks conflicting requests.
- [x] Leave attachment upload/download/delete works.
- [x] Manual accrual run endpoint executes successfully.
- [x] Leave-year reset endpoint executes successfully.
- [ ] Before the next leave-year reset, run the check in [leave-year reset correction](leave-year-reset-correction.md) and correct any balances a pre-B11 reset doubled.
- [x] Bulk import returns row-level outcomes.
- [ ] **B12 deploy:** after deploying B12 and before the next accrual run or leave-year reset, either skip accrual until the next period starts, or run the one-off backfill in [leave accrual runs backfill](leave-accrual-runs-backfill.md). Without one of these, the first run after the deploy accrues again any period already accrued before the deploy, and repeats any year reset already done.
- [ ] B12 behaviour changes to tell leave admins about: running accrual or a reset again for the same period is now a 200 that changes nothing ("Already accrued for …"). A Yearly rule accrues once per calendar year, not on every run. When two rules for one leave type are in effect, only the one with the latest effective-from date is applied. A balance changed at the same moment as an approval, cancellation, accrual or reset now gives a 409 "please try again", and nothing is saved.

## Frontend

- [x] Leave navigation item is visible for authorized users.
- [x] `/leave` page shows balances and requests.
- [x] Request submission and cancel actions work.
- [x] `/leave/admin` bulk import flow works.
- [x] Frontend uses `NEXT_PUBLIC_API_BASE_URL` and shared HTTP client.

## Deferred

- [x] Approval workflow remains deferred (no approve/reject routing in this release).
