# Leave API contract

This document defines the current leave-management API contract, including approval. (The file name is kept so older links keep working.)

All leave endpoints below require authenticated access.

## Lifecycle

- Request statuses: `Pending`, `ModifiedPending`, `Approved`, `Rejected`, `Cancelled`.
- A `Pending` or `ModifiedPending` request can be approved or rejected; any other status answers 400 ("Only pending leave requests can be approved or rejected.").
- **Who may decide:** a **leave admin**, or the employee's **current direct manager**, in the same organisation. Nobody may decide their own request, and the reviewer must have a linked employee record.
- **Approve** re-checks the balance and adds the amount to the balance's `UsedAmount` in the same save. **Cancelling** an approved request gives the amount back.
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

- `POST /api/LeaveOperations/accrual/run`
- `POST /api/LeaveOperations/year-reset/run`

See [leave-accrual-runs-backfill.md](leave-accrual-runs-backfill.md) and [leave-year-reset-correction.md](leave-year-reset-correction.md).

### Leave Imports

- `POST /api/LeaveImports/bulk`

## Error Semantics

- `404 Not Found`: target entity does not exist.
- `403 Forbidden`: the caller may not see or decide this request (not a leave admin or the current direct manager, own request, or no linked employee record).
- `409 Conflict`: the request or the balance was changed by someone else at the same time (for example two decisions at once, or the balance changed); reload and try again.
- `400 Bad Request`: business rule or validation failure (for example not pending, insufficient balance, missing rejection reason, comment too long).
