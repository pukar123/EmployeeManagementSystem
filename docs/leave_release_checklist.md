# Leave release checklist

Use this checklist before releasing the leave module (requests, approval, balances, accrual and imports). The file name is kept so older links keep working.

## Backend

- [x] `dotnet build EmployeeManagementSystem.sln` passes.
- [x] Leave migration is applied in target environment.
- [x] Leave controllers are reachable and authenticated.
- [x] Contract docs match deployed endpoint behavior.

## Functional

- [x] Leave type CRUD works.
- [x] Leave policy rule CRUD works.
- [x] Leave request create/update/cancel works.
- [x] Approve and reject work for a leave admin and for the employee's current direct manager; a reviewer cannot decide their own request (`LeaveApprovalAccessServiceTests`, `LeaveApprovalServiceTests`, `LeaveAccessTests`).
- [x] Approval re-checks and deducts the balance (`B27_04_ApproveWithoutAClash_Returns200_AndDeductsTheBalance`).
- [x] Cancelling approved leave gives the balance back (`CancelAsync_RestoresUsedBalance_WhenRequestWasApproved`).
- [x] **My team** shows the manager's pending approvals (`GET /api/Manager/leave-approvals`).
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
- [x] Frontend uses `NEXT_PUBLIC_EMS_API_BASE_URL` and the shared HTTP client (`emsHttpClient`).

## Not in this module yet

- Accrual and leave-year reset have no screen and no scheduler; they run through the API only.
