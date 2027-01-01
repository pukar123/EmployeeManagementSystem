# Leave ledger: backfill and checks after deploying B17

B17 adds the leave ledger (`org.LeaveLedgerEntries`): every change to a leave balance is also recorded as a dated, signed entry that is never changed or deleted. From the deploy onwards, approval, cancellation, accrual (including catch-up for people who started or returned late) and the leave-year reset write their entries in the same save as the balance change. EMS is a personal portfolio project; the steps are written as they would be run against a real SQL Server database.

**B17 changes no balance data automatically.** The migration creates an empty ledger table and adds `org.LeaveAccrualRuns.RecordsLedgerEntries` (0 for every existing run). Balances that existed before the deploy have no entries until an admin runs the **backfill**, which writes one `Opening` entry per balance. Until then the consistency check lists those balances as `NoOpeningEntry`. Nothing in the balance amounts changes.

The backfill is an admin step, not part of the migration, so the doubled balances left by the old year reset (see [leave-year reset correction](leave-year-reset-correction.md)) can be reviewed and corrected first, and so it can be previewed and repeated.

## Endpoints (full admins only)

Both need the `AdminAccess` policy (a full admin: role Admin or Administrator, B30). A leave admin who is not an Admin gets 403: until B33, leave admins are not limited to their organisation, and these endpoints list employees and amounts across organisations.

- `POST /api/LeaveLedger/backfill` with body `{ "organizationId": null, "dryRun": true, "acceptFlaggedBalanceIds": [] }`. `dryRun` defaults to `true` (nothing is written). `organizationId` limits it to one organisation; leave it out for all.
- `GET /api/LeaveLedger/consistency?organizationId=` (the parameter is optional). Read only.

Use them from the OpenAPI page or any HTTP client, signed in as an Admin.

## What the backfill does

For each balance in scope:

1. **Already has an `Opening` entry** → counted in `alreadyHadOpening` and skipped. This is why running it again creates nothing.
2. **Looks doubled** (`CarryForwardAmount > 0` and `OpeningBalance = CarryForwardAmount`, the old reset's fingerprint) and its id is not in `acceptFlaggedBalanceIds` → skipped and listed in `flaggedSkipped` with `availableNow` and `availableIfCorrected`. If its id is accepted, it continues and the opening entry carries the note "Reviewed: matched the old year-reset doubling pattern and accepted as correct."
3. **Opening amount** = the balance's available amount (opening + accrued + adjusted + carry forward − used) minus the sum of any entries it already has. Entries written between the deploy and the backfill (an approval, say) are therefore never counted twice. If the balance already has entries and nothing is left to explain, it is counted in `notNeeded` (it was created under the ledger).
4. Otherwise it writes one `Opening` entry (0 or negative amounts included), dated the backfill date or, if earlier, the date of the balance's earliest entry, so the opening is always the first line.

All openings are written in **one save**: either all of them or none. If a balance changes while the backfill is saving, the answer is 409 "Some leave balances changed while the backfill was saving. Nothing was saved. Please run it again." Run it again. A real run ends with the consistency check (`consistencyAfter`).

## Runbook

1. **Before deploying B17:** take a database backup. Run the read-only check in [leave-year reset correction](leave-year-reset-correction.md) §1 and correct the reviewed rows (§3 there). This is what that document already asks for before B17.
2. **Deploy and migrate:** apply the EMS migrations with the README command from the repository root, then start the new API:

   ```
   dotnet ef database update --project EMS.Domain --startup-project EMS.API --context AppDbContext
   ```

3. **Preview:** as an Admin, `POST /api/LeaveLedger/backfill` with `{ "dryRun": true }`. Check that `openingEntriesCreated` is about the number of balances, and read `flaggedSkipped`.
4. **Decide on each flagged row:** a doubled one → correct it with the SQL in [leave-year reset correction](leave-year-reset-correction.md) §3. A legitimate one → note its `balanceId`.
5. **Run:** `{ "dryRun": false, "acceptFlaggedBalanceIds": [ ...the legitimate ids from step 4 ] }`. Check `consistencyAfter.balancesWithDifference` is 0 (or only rows still flagged and not yet fixed).
6. **Repeat** steps 4 and 5 for any rows still listed. Running it again creates nothing for balances already done.
7. **Afterwards:** `GET /api/LeaveLedger/consistency` at any time; expect `balancesWithDifference = 0`. Do steps 3 to 5 **before the next accrual run** where possible (the window is safe: entries written meanwhile are counted). **The year reset refuses to run** (400) while any balance in the organisation still looks doubled (`OpeningBalance = CarryForwardAmount > 0`) and has no opening entry, because a reset would turn the doubled amount into a real carry and erase the fingerprint. Its message lists the balance ids; correct or accept them (steps 4 and 5), then run the reset again.
8. **If something goes wrong:** the backfill only inserts ledger rows; no balance amount changes. Rolling the migration back (its `Down`) drops the ledger table and the run flag; the API must then be rolled back to the B16 code as well.

## Reading the consistency report

- `balancesChecked`, `balancesMatching`, `balancesWithDifference`; `items` lists at most 500 differing balances (`itemsTruncated` is true when there are more).
- Each item: `storedBalance` (the available amount, rounded to 2 places), `ledgerTotal`, `difference` (stored − ledger), `hasOpeningEntry`, `looksDoubledFromOldReset`, and `problem`:
  - `NoOpeningEntry`: the backfill has not been run for it, or it was skipped as flagged.
  - `Difference`: it has an opening, but its entries no longer add up to the stored amount. That means a balance was changed outside the app (for example by hand-written SQL). Find the change; correct it with a new entry once adjustments exist (B19), not by editing entries.
- A balance stored at 0 with no entries counts as matching.
- The check is read only. A change saved while it runs can show briefly as a difference; run it again.

## Things to know

- **Entries cannot be changed or deleted**, even with SQL: a trigger refuses any `UPDATE` or `DELETE` on `org.LeaveLedgerEntries` with error 51017. Corrections are new entries (adjustments and reversals come with B19).
- **Catch-up accrual.** Every accrual run now also accrues, for each leave type it runs, the ledger-era periods of the current leave year (from the latest reset start, or 1 January when no reset is recorded) to active employees who have no accrual entry for that period: new starters entered late (`DateJoined` on or before the period end) and people reactivated (Inactive → Active) on or before the period end. It uses the period's own rule and today's formula. Runs made before B17, and the records inserted by [leave accrual runs backfill](leave-accrual-runs-backfill.md), have `RecordsLedgerEntries = 0` and are never caught up. Re-running a month that was already accrued can now add leave for those people; the message says so.
- **Year reset and doubled balances.** A reset waits (400, "The leave-year reset was not run: … still look doubled by the old year reset …") until every balance in the organisation with the doubling fingerprint has an opening entry, that is, has been accepted by the backfill, or has been corrected so it no longer matches. Nothing is changed by the refused call.
- **Year reset.** The reset now records a `Forfeit` (leave above the cap, or a deficit written off), a `YearEndClose` (the carried amount out of the old year) and a `CarryForward` (the same amount into the new year). Its cap now comes from the rule in effect on the last day of the year being closed, even if that rule has been deactivated since; only when no rule was in effect that day is the latest active rule used.
- **Refunds after a reset stay partial**, as before B17: cancelling last year's approved leave after the reset restores only what `UsedAmount` still holds. The `Refund` entry records the amount actually restored, with a note.
- **Restored-from-archive employees** have no stored return date, so catch-up treats them as eligible for any missed ledger-era period of the current leave year.
