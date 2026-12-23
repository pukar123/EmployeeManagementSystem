# Compliance health check settings (B20)

The compliance health check (`/compliance`, full admins only) counts problems in data EMS already holds and links each
count to the screen that fixes it. The numbers it uses come from the `ComplianceChecks` section of
`EMS.API/appsettings.json`. The defaults below are written there. A value outside its range stops the API at start-up
with a message naming the option. No secret is involved, so nothing goes in `.env`.

| Option | Default | Allowed | Used by |
|---|---|---|---|
| `DocumentExpiryDays` | 30 | 1–365 | "Documents expiring within N days" and the Documents list `expiry=soon` filter |
| `PendingLeaveDays` | 5 | 1–60 | "Leave requests waiting more than N days" (elapsed UTC time, 24 hours a day) |
| `AdjustmentWindowDays` | 30 | 1–365 | The reciprocal and "many changes" checks (rolling, UTC) |
| `ManyAdjustmentsCount` | 20 | 2–1000 | "People who made N or more manual leave changes" |
| `LargeTotalWindowDays` | 7 | 1–90 | "Large manual leave changes in a short time" (rolling, UTC) |
| `LargeTotalDays` | 10.00 | 0.01–365 | The large-changes check, for days-based leave types |
| `LargeTotalHours` | 76.00 | 0.01–3000 | The large-changes check, for hours-based leave types |

Every "today" and "now" is UTC until B36 brings the organisation's time zone.

## Adding a check

Write one class that implements `IComplianceCheck` in `EMS.Application/Services/Compliance/Checks/` and add one
`builder.Services.AddScoped<IComplianceCheck, NewCheck>();` line in `EMS.API/Program.cs`. Nothing else is needed: the
page shows every registered check, and no test holds the list or number of checks. To prove the new check's count,
add its unit test, its key and count to `ComplianceSeed.ExpectedCounts`, and (for the SQL Server query budget) its key
to `Seeded` and, if it needs more than one query, to `Budgets` in `ComplianceQueryBudgetSqlServerTests`.
