# Leave API contract

This document defines the current leave-management API contract, including approval. (The file name is kept so older links keep working.)

All leave endpoints below require authenticated access.

## Lifecycle

- Request statuses: `Pending`, `ModifiedPending`, `Approved`, `Rejected`, `Cancelled`.
- A `Pending` or `ModifiedPending` request can be approved or rejected; any other status answers 400 ("Only pending leave requests can be approved or rejected.").
- **Who may decide:** a **leave admin**, or the employee's **current direct manager**, in the same organisation. Nobody may decide their own request, and the reviewer must have a linked employee record.
- **Approve** re-checks the balance and adds the amount to the balance's `UsedAmount` in the same save. **Cancelling** an approved request gives the amount back.
- **Leave ledger (B17):** every balance change also writes an entry to `org.LeaveLedgerEntries` in the same save: `Taken` on approval, `Refund` on cancelling approved leave (the amount actually restored), `Accrual` for accrual runs and catch-ups, and `Forfeit`, `YearEndClose` and `CarryForward` for a year reset. Entries are never changed or deleted. There is no read endpoint for entries yet (B18).
- Approving sends the `leave.approved` notification and rejecting sends `leave.rejected` to the requesting employee.
- Leave admin operations (leave types and policy rules changes, summary, imports, accrual and year reset) need the leave-admin policy.
- All leave controllers return error payloads in the shape:
  - `{ "message": "..." }`

## Endpoints

### Leave Types

- `GET /api/LeaveTypes?organizationId={id}`
- `GET /api/LeaveTypes/{id}`
- `POST /api/LeaveTypes`
- `PUT /api/LeaveTypes/{id}`
- `DELETE /api/LeaveTypes/{id}`

### Leave Balances

- `GET /api/LeaveBalances/employee/{employeeId}`
- `GET /api/LeaveBalances/employee/{employeeId}/type/{leaveTypeId}`
- `GET /api/LeaveBalances/me/type/{leaveTypeId}/explanation?leaveYear=` (B18, the signed-in user's own balance; unlinked users get 403)
- `GET /api/LeaveBalances/employee/{employeeId}/type/{leaveTypeId}/explanation?leaveYear=` (B18, same View rule as reading balances: self, current direct manager, leave admin)

Balance items include `leaveTypeName` and `unitLabel` (`hours` or `days`) since B18. The explanation endpoints are read only: they list the leave ledger entries behind one balance, oldest first, each with a date, a plain-English description, the signed amount and a running total that ends at the balance. `leaveYear` is `current` (default), `all`, `before` (accepted only when it is offered, that is when entries fall before the first recorded year reset) or a leave-year start date (`yyyy-MM-dd`) from the response's `leaveYears`; anything else is 400. The current leave year has no end date, so entries dated after it (for example a year reset run a few days early) are listed too, each with its own date, and the current view always ends at the stored balance. At most 500 lines are returned; older ones are folded into the brought-forward amount in the database query. The response never holds an id. `status` is `Ready`, `NoBalance`, `HistoryNotStarted` (the B17 backfill has not been run for the balance; one "not yet itemised" line keeps the total equal to the balance) or `DoesNotAddUp` (it has an opening entry but the entries still differ from the balance).

### Leave Policy Rules

- `GET /api/LeavePolicyRules/leave-type/{leaveTypeId}`
- `GET /api/LeavePolicyRules/{id}`
- `POST /api/LeavePolicyRules`
- `PUT /api/LeavePolicyRules/{id}`
- `DELETE /api/LeavePolicyRules/{id}`

### Leave Requests

- `GET /api/LeaveRequests/employee/{employeeId}`
- `GET /api/LeaveRequests/{id}`
- `POST /api/LeaveRequests`
- `PUT /api/LeaveRequests/{id}`
- `POST /api/LeaveRequests/{id}/cancel`
- `POST /api/LeaveRequests/{id}/approve` — optional body `{ "comment": "..." }` (up to 1000 characters)
- `POST /api/LeaveRequests/{id}/reject` — body `{ "reason": "..." }`, reason required (up to 1000 characters)
- `GET /api/LeaveRequests/admin/summary` — leave admin only (applied, approved, rejected, cancelled and on-leave-today counts)

### Manager approvals

- `GET /api/Manager/leave-approvals` — pending requests the signed-in manager may decide (used by the approvals panel on **My team**, `/manager/team`)

### Leave Attachments

- `GET /api/LeaveAttachments/request/{leaveRequestId}`
- `POST /api/LeaveAttachments` (multipart form upload)
- `GET /api/LeaveAttachments/{id}/file`
- `DELETE /api/LeaveAttachments/{id}`

### Leave Operations (leave admin; API only, no screen or scheduler)

- `POST /api/LeaveOperations/accrual/run` — B17: every call also catches up active employees who started or returned after an earlier ledger-era period of the current leave year. The result has `employeesCaughtUp` and, per leave type, `catchUpEntries` and `catchUpSkippedPeriods` (periods whose rule was deleted). `alreadyAccrued` keeps its B12 meaning (no current-period accrual happened); when someone was caught up the message ends "… employee(s) who started or returned since were accrued for …".
- `POST /api/LeaveOperations/year-reset/run` — B17: the carry-forward cap comes from the rule in effect on the last day of the year being closed (active or not). 400 while any balance in the organisation still looks doubled by the old reset and has no ledger opening entry (see [leave-ledger-backfill.md](leave-ledger-backfill.md)).
- Leave policy rules (`POST`/`PUT /api/LeavePolicyRules`): 400 for a negative `accrualRatePerPeriod` or `maximumCarryForward` (B17).

See [leave-accrual-runs-backfill.md](leave-accrual-runs-backfill.md) and [leave-year-reset-correction.md](leave-year-reset-correction.md).

### Leave Ledger (full Admin only, `AdminAccess`; B17)

- `GET /api/LeaveLedger/consistency?organizationId={id}` (organisation optional) — compares each balance's stored available amount with the sum of its ledger entries: `checkedAtUtc`, `balancesChecked`, `balancesMatching`, `balancesWithDifference`, `itemsTruncated` and up to 500 `items` (`balanceId`, `organizationId`, `employeeId`, `employeeNumber`, `employeeName`, `leaveTypeId`, `leaveTypeName`, `storedBalance`, `ledgerTotal`, `difference`, `hasOpeningEntry`, `looksDoubledFromOldReset`, `problem` = `NoOpeningEntry` or `Difference`).
- `POST /api/LeaveLedger/backfill` — body `{ "organizationId": null, "dryRun": true, "acceptFlaggedBalanceIds": [] }` (`dryRun` defaults to true). Writes one `Opening` entry per balance that needs one, in one save, or only reports on a dry run. Result: `dryRun`, `balancesExamined`, `openingEntriesCreated`, `alreadyHadOpening`, `notNeeded`, `flaggedSkipped` and `flaggedAccepted` (`balanceId`, `organizationId`, `employeeNumber`, `employeeName`, `leaveTypeName`, `openingBalance`, `carryForwardAmount`, `availableNow`, `availableIfCorrected`), and `consistencyAfter` (the check's counts; null on a dry run). 409 when a balance changed while it was saving (nothing saved; run it again).

See [leave-ledger-backfill.md](leave-ledger-backfill.md).

### Leave Imports

- `POST /api/LeaveImports/bulk`

## Error Semantics

- `404 Not Found`: target entity does not exist.
- `403 Forbidden`: the caller may not see or decide this request (not a leave admin or the current direct manager, own request, or no linked employee record).
- `409 Conflict`: the request or the balance was changed by someone else at the same time (for example two decisions at once, or the balance changed); reload and try again. The same applies to accrual, year reset and the ledger backfill (nothing is saved; run it again).
- `400 Bad Request`: business rule or validation failure (for example not pending, insufficient balance, missing rejection reason, comment too long).
