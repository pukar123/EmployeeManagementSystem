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
