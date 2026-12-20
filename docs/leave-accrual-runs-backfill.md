# Leave accrual runs: one-off backfill after deploying B12

B12 records every accrual run (per organisation, leave type and period) and every leave-year reset (per organisation and leave-year start) in `org.LeaveAccrualRuns`, so the same period is never accrued or reset twice. EMS is a personal portfolio project; the steps are written as they would be run against a real SQL Server database.

**B12 changes no data automatically.** The migration creates an empty `org.LeaveAccrualRuns` table, and nothing in code backfills it, because the existing data does not say for certain which periods were accrued. So the **first** accrual run after the deploy for a period that was already accrued before the deploy would accrue it **again**. In the same way, a leave-year reset done before the deploy could be repeated, which rolls new-year activity into the carry (the B11 problem).

Do **one** of the following after deploying B12 and **before the next accrual run or year reset**:

- **Simplest safe option:** do not run accrual for the current period. Wait until the next period starts (next month for Monthly and PayCycle rules, next calendar year for Yearly rules), then run as normal. Do not run a year reset for a leave year that was already reset before the deploy. Nothing needs to be written to the database.
- **Backfill option:** run the script below. It records the current period as "already accrued" where the balances show it was, and records year resets already done. It is idempotent: every insert is guarded by `NOT EXISTS`, and the filtered unique indexes refuse duplicates, so running it twice changes nothing.

Take a database backup first, and try the script on a copy of the database.

## How "already accrued" is detected

There is no `LastAccruedAtUtc` column. The accrual run sets each balance's `BalanceAsOfUtc` to the run's as-of date and adds to `AccruedAmount`. A year reset sets `BalanceAsOfUtc` to the leave-year start and sets `AccruedAmount` to 0. So, for an organisation and leave type, the current period counts as already accrued when at least one of its balances has:

- `BalanceAsOfUtc` inside the current period, **and**
- `AccruedAmount > 0` (this rules out rows that only a reset touched).

The current period follows the service's rules (B12 requirements 3.1), using the UTC date as the service does:

| Rule frequency | Period |
|---|---|
| Monthly (1), PayCycle (2) | the calendar month of today |
| Yearly (3) | the calendar year of today |

The rule used is the one the service would pick: active, in effect today, with the latest `EffectiveFromDateUtc`, then the highest `Id`.

Year resets cannot be detected reliably (EMS has no stored leave-year start), so the operator lists them by hand in step 3.

## 1. Preview (read-only)

```sql
DECLARE @Today date = CAST(SYSUTCDATETIME() AS date);

WITH LatestRule AS (
    SELECT r.Id, r.OrganizationId, r.LeaveTypeId, r.AccrualFrequency,
           ROW_NUMBER() OVER (PARTITION BY r.OrganizationId, r.LeaveTypeId
                              ORDER BY r.EffectiveFromDateUtc DESC, r.Id DESC) AS rn
    FROM org.LeavePolicyRules AS r
    WHERE r.IsActive = 1
      AND r.EffectiveFromDateUtc <= @Today
      AND (r.EffectiveToDateUtc IS NULL OR r.EffectiveToDateUtc >= @Today)
),
CurrentPeriod AS (
    SELECT lr.Id AS RuleId, lr.OrganizationId, lr.LeaveTypeId, lr.AccrualFrequency,
           CASE WHEN lr.AccrualFrequency = 3 THEN DATEFROMPARTS(YEAR(@Today), 1, 1)
                ELSE DATEFROMPARTS(YEAR(@Today), MONTH(@Today), 1) END AS PeriodStart,
           CASE WHEN lr.AccrualFrequency = 3 THEN DATEFROMPARTS(YEAR(@Today), 12, 31)
                ELSE EOMONTH(@Today) END AS PeriodEnd
    FROM LatestRule AS lr
    WHERE lr.rn = 1
)
SELECT cp.OrganizationId, cp.LeaveTypeId, cp.RuleId, cp.AccrualFrequency, cp.PeriodStart, cp.PeriodEnd,
       (SELECT COUNT(*) FROM org.LeaveBalances AS b
        WHERE b.OrganizationId = cp.OrganizationId AND b.LeaveTypeId = cp.LeaveTypeId) AS Balances,
       (SELECT COUNT(*) FROM org.LeaveBalances AS b
        WHERE b.OrganizationId = cp.OrganizationId AND b.LeaveTypeId = cp.LeaveTypeId
          AND b.BalanceAsOfUtc BETWEEN cp.PeriodStart AND cp.PeriodEnd
          AND b.AccruedAmount > 0) AS BalancesAccruedThisPeriod,
       (SELECT MAX(b.BalanceAsOfUtc) FROM org.LeaveBalances AS b
        WHERE b.OrganizationId = cp.OrganizationId AND b.LeaveTypeId = cp.LeaveTypeId) AS LatestBalanceAsOf,
       CASE WHEN EXISTS (SELECT 1 FROM org.LeaveAccrualRuns AS ar
                         WHERE ar.OrganizationId = cp.OrganizationId AND ar.LeaveTypeId = cp.LeaveTypeId
                           AND ar.RunKind = 1
                           AND ar.PeriodStartDate <= cp.PeriodEnd AND ar.PeriodEndDate >= cp.PeriodStart)
            THEN 1 ELSE 0 END AS AlreadyRecorded
FROM CurrentPeriod AS cp
ORDER BY cp.OrganizationId, cp.LeaveTypeId;

-- Year resets: balances that look freshly reset (only CarryForwardAmount set) grouped by their as-of date.
SELECT b.OrganizationId, b.BalanceAsOfUtc AS PossibleLeaveYearStart, COUNT(*) AS ResetLookingBalances
FROM org.LeaveBalances AS b
WHERE b.OpeningBalance = 0 AND b.AccruedAmount = 0 AND b.UsedAmount = 0 AND b.AdjustedAmount = 0
GROUP BY b.OrganizationId, b.BalanceAsOfUtc
ORDER BY b.OrganizationId, b.BalanceAsOfUtc;
```

Check each accrual row where `BalancesAccruedThisPeriod > 0` and `AlreadyRecorded = 0`. Those are the rows step 2 will record. If one of them was **not** really accrued this period (for example, a balance was edited by hand), leave it out by adding its `OrganizationId`/`LeaveTypeId` to the exclusion in step 2.

Use the year-reset query and your own records to confirm which organisations were reset, and for which leave-year start date.

## 2. Record the current accrual period where it was already applied

```sql
SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @Today date = CAST(SYSUTCDATETIME() AS date);

WITH LatestRule AS (
    SELECT r.Id, r.OrganizationId, r.LeaveTypeId, r.AccrualFrequency,
           ROW_NUMBER() OVER (PARTITION BY r.OrganizationId, r.LeaveTypeId
                              ORDER BY r.EffectiveFromDateUtc DESC, r.Id DESC) AS rn
    FROM org.LeavePolicyRules AS r
    WHERE r.IsActive = 1
      AND r.EffectiveFromDateUtc <= @Today
      AND (r.EffectiveToDateUtc IS NULL OR r.EffectiveToDateUtc >= @Today)
),
CurrentPeriod AS (
    SELECT lr.Id AS RuleId, lr.OrganizationId, lr.LeaveTypeId, lr.AccrualFrequency,
           CASE WHEN lr.AccrualFrequency = 3 THEN DATEFROMPARTS(YEAR(@Today), 1, 1)
                ELSE DATEFROMPARTS(YEAR(@Today), MONTH(@Today), 1) END AS PeriodStart,
           CASE WHEN lr.AccrualFrequency = 3 THEN DATEFROMPARTS(YEAR(@Today), 12, 31)
                ELSE EOMONTH(@Today) END AS PeriodEnd
    FROM LatestRule AS lr
    WHERE lr.rn = 1
)
INSERT INTO org.LeaveAccrualRuns
    (OrganizationId, LeaveTypeId, RunKind, AccrualFrequency, LeavePolicyRuleId,
     PeriodStartDate, PeriodEndDate, AsOfDate,
     EmployeesProcessed, BalancesCreated, BalancesUpdated, CompletedAtUtc, CompletedByUserId)
OUTPUT inserted.Id, inserted.OrganizationId, inserted.LeaveTypeId, inserted.PeriodStartDate, inserted.PeriodEndDate
SELECT cp.OrganizationId, cp.LeaveTypeId, 1, cp.AccrualFrequency, cp.RuleId,
       cp.PeriodStart, cp.PeriodEnd, @Today,
       0, 0, 0, SYSUTCDATETIME(), NULL          -- zero counts and no user: marks a backfilled record
FROM CurrentPeriod AS cp
WHERE EXISTS (SELECT 1 FROM org.LeaveBalances AS b
              WHERE b.OrganizationId = cp.OrganizationId AND b.LeaveTypeId = cp.LeaveTypeId
                AND b.BalanceAsOfUtc BETWEEN cp.PeriodStart AND cp.PeriodEnd
                AND b.AccruedAmount > 0)
  AND NOT EXISTS (SELECT 1 FROM org.LeaveAccrualRuns AS ar
                  WHERE ar.OrganizationId = cp.OrganizationId AND ar.LeaveTypeId = cp.LeaveTypeId
                    AND ar.RunKind = 1
                    AND ar.PeriodStartDate <= cp.PeriodEnd AND ar.PeriodEndDate >= cp.PeriodStart)
  -- AND NOT (cp.OrganizationId = /* id */ AND cp.LeaveTypeId = /* id */)   -- exclusions from the preview
;

-- The OUTPUT rows must match the preview rows with BalancesAccruedThisPeriod > 0 and AlreadyRecorded = 0.
COMMIT;  -- or ROLLBACK if they do not
```

## 3. Record year resets already done before the deploy

List each organisation and leave-year start that was already reset in the `@Resets` table, then run:

```sql
SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @Resets TABLE (OrganizationId int NOT NULL, LeaveYearStart date NOT NULL);
INSERT INTO @Resets (OrganizationId, LeaveYearStart) VALUES
    (/* organisation id */, '2026-07-01');     -- one row per reset already done

INSERT INTO org.LeaveAccrualRuns
    (OrganizationId, LeaveTypeId, RunKind, AccrualFrequency, LeavePolicyRuleId,
     PeriodStartDate, PeriodEndDate, AsOfDate,
     EmployeesProcessed, BalancesCreated, BalancesUpdated, CompletedAtUtc, CompletedByUserId)
OUTPUT inserted.Id, inserted.OrganizationId, inserted.PeriodStartDate, inserted.PeriodEndDate
SELECT rs.OrganizationId, NULL, 2, NULL, NULL,
       rs.LeaveYearStart, DATEADD(DAY, -1, DATEADD(YEAR, 1, rs.LeaveYearStart)), rs.LeaveYearStart,
       0, 0, 0, SYSUTCDATETIME(), NULL
FROM @Resets AS rs
WHERE EXISTS (SELECT 1 FROM org.Organizations AS o WHERE o.Id = rs.OrganizationId)
  AND NOT EXISTS (SELECT 1 FROM org.LeaveAccrualRuns AS ar
                  WHERE ar.OrganizationId = rs.OrganizationId
                    AND ar.RunKind = 2
                    AND ar.PeriodStartDate = rs.LeaveYearStart);

COMMIT;  -- or ROLLBACK if the OUTPUT rows are not the ones listed
```

Once a reset is recorded, the app also refuses accrual dated before that leave-year start, and resets for an earlier start (guards G1 and G2).

## 4. Check

Run the preview again: every accrual row you recorded now shows `AlreadyRecorded = 1`. Running step 2 or step 3 again inserts no rows. An accrual run for the current period now returns 200 with `alreadyAccrued = true`, and a reset for a recorded start returns `alreadyReset = true`. Neither changes any balance.

## Things to know

- **Frequency switches.** "Already accrued" means an overlapping recorded period. After a Monthly to Yearly switch mid-year, the yearly period overlaps the recorded months, so that year's yearly accrual is skipped. After a Yearly to Monthly switch, the rest of the year is blocked, as intended. The leave ledger (B17) does not change this; avoid switching frequency mid-year until B42 handles it.
- **Records inserted by this script are not ledger runs (B17).** The script's column list has no `RecordsLedgerEntries`, so the column default (0) applies. B17's per-employee catch-up only looks at runs with `RecordsLedgerEntries = 1` (runs made by B17 or later code), so it never treats a period recorded here as missed by everyone. See [leave ledger backfill](leave-ledger-backfill.md).
- **Periods use the UTC date**, as the service does. Early on the 1st of a month in Australia it is still the previous month in UTC.
- **The script has not been run by the automated tests.** CI checks the table, indexes and constraints it relies on, but not this SQL. Try it on a copy of the database first.
