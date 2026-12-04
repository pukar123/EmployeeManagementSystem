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
- [ ] **B17 deploy:** follow [leave ledger backfill](leave-ledger-backfill.md): correct doubled balances first, apply the migration, then as an Admin run `POST /api/LeaveLedger/backfill` as a dry run, review `flaggedSkipped`, run it for real and check `GET /api/LeaveLedger/consistency` shows `balancesWithDifference = 0`. Do it before the next accrual run or year reset where possible.
- [x] Every balance change writes a ledger entry in the same save: approval (`L_U1_Approve_WritesOneTakenEntry_WithTheDeduction`), cancellation (`L_U2_CancelApproved_WritesOneRefund_ForTheFullAmount`), accrual and catch-up (`LeaveLedgerAccrualTests`), year reset (`LeaveLedgerYearResetTests`); a clash saves no entry (`SqlServer/LeaveLedgerSqlServerTests`).
- [ ] B17 behaviour changes to tell leave admins about: re-running accrual for a period that was already accrued can now add leave for people who started or returned since (the message says "… employee(s) who started or returned since were accrued for …"). The year reset's carry-forward cap now comes from the rule in effect on the last day of the year being closed (even if deactivated since), and the reset refuses to run while a balance still looks doubled by the old reset and has not been accepted or corrected through the ledger backfill. Leave policy rules can no longer have a negative accrual rate or carry-forward cap. The new ledger endpoints are for full Admins only until B33.
- [ ] B12 behaviour changes to tell leave admins about: running accrual or a reset again for the same period is now a 200 that changes nothing ("Already accrued for …"). A Yearly rule accrues once per calendar year, not on every run. When two rules for one leave type are in effect, only the one with the latest effective-from date is applied. A balance changed at the same moment as an approval, cancellation, accrual or reset now gives a 409 "please try again", and nothing is saved.

## Frontend

- [x] Leave navigation item is visible for authorized users.
- [x] `/leave` page shows balances and requests.
- [x] Request submission and cancel actions work.
- [x] `/leave/admin` bulk import flow works.
- [x] Frontend uses `NEXT_PUBLIC_EMS_API_BASE_URL` and the shared HTTP client (`emsHttpClient`).

## Not in this module yet

- Accrual and leave-year reset have no screen and no scheduler; they run through the API only.
