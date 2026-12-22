using System.Globalization;
using System.Text.Json;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;

namespace EMS.Application.Services.Leave;

/// <summary>
/// Builds leave ledger entries (B17) for the four balance-changing paths and the backfill, and (B19) for manual openings,
/// adjustments and reversals, so every entry of a type has the same cause ids, dates and inputs snapshot. It only builds entries: the caller adds them with
/// <c>ILeaveLedgerRepository.AddAsync</c> and saves them in the same <c>SaveChanges</c> as the balance change.
/// </summary>
public static class LeaveLedgerWriter
{
    /// <summary>The <c>formula</c> recorded in accrual inputs; B42 will add its own value without rewriting history.</summary>
    public const string AccrualFormula = "B12";

    public const string ForfeitAboveCap = "AboveCap";
    public const string ForfeitDeficitWrittenOff = "DeficitWrittenOff";

    private static readonly JsonSerializerOptions InputsJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>Approved leave: −requested, dated the approval date (AC 5).</summary>
    public static LeaveLedgerEntry Taken(
        LeaveBalance balance,
        LeaveRequest request,
        decimal availableBefore,
        int reviewerEmployeeId,
        DateTime nowUtc,
        int? userId)
    {
        var entry = NewEntry(balance, LeaveLedgerEntryType.Taken, -request.RequestedAmount, nowUtc.Date, LeaveLedgerSource.Approval, nowUtc, userId);
        entry.LeaveRequestId = request.Id;
        entry.InputsJson = Json(new
        {
            v = 1,
            requestedAmount = request.RequestedAmount,
            unit = request.Unit.ToString(),
            startDate = Day(request.StartDateUtc),
            endDate = Day(request.EndDateUtc),
            reviewerEmployeeId,
            availableBefore,
        });
        return entry;
    }

    /// <summary>
    /// Cancelled approved leave: +the amount actually restored to the balance (D15, today's clamp kept), or null when
    /// nothing could be restored (D6). A partial restore gets a note (AC 7, 8).
    /// </summary>
    public static LeaveLedgerEntry? Refund(
        LeaveBalance balance,
        LeaveRequest request,
        decimal usedBefore,
        decimal usedAfter,
        DateTime nowUtc,
        int? userId)
    {
        var restored = usedBefore - usedAfter;
        if (restored <= 0)
            return null;

        var entry = NewEntry(balance, LeaveLedgerEntryType.Refund, restored, nowUtc.Date, LeaveLedgerSource.Cancellation, nowUtc, userId);
        entry.LeaveRequestId = request.Id;
        entry.InputsJson = Json(new
        {
            v = 1,
            requestedAmount = request.RequestedAmount,
            unit = request.Unit.ToString(),
            startDate = Day(request.StartDateUtc),
            endDate = Day(request.EndDateUtc),
            usedBefore,
            usedAfter,
            clampedAmount = request.RequestedAmount - restored,
        });
        if (restored < request.RequestedAmount)
            entry.Note = LeaveLedgerMessages.PartialRefundNote(restored, request.RequestedAmount);

        return entry;
    }

    /// <summary>
    /// An accrual for one period (AC 11, 15). <paramref name="newRun"/> is the run created in the same save (current
    /// period); otherwise <paramref name="recordedRunId"/> is the id of the period's recorded run (catch-up).
    /// </summary>
    public static LeaveLedgerEntry Accrual(
        LeaveBalance balance,
        LeavePolicyRule rule,
        LeaveAccrualPeriod period,
        LeaveAccrualAmount amount,
        DateTime asOfDate,
        DateTime dateJoined,
        DateTime? returnedOn,
        LeaveAccrualRun? newRun,
        int? recordedRunId,
        LeaveLedgerSource source,
        DateTime nowUtc,
        int? userId)
    {
        var entry = NewEntry(balance, LeaveLedgerEntryType.Accrual, amount.Amount, asOfDate.Date, source, nowUtc, userId);
        if (newRun is not null)
        {
            entry.LeaveAccrualRun = newRun;
            entry.LeaveAccrualRunId = newRun.Id == 0 ? null : newRun.Id;
        }
        else
        {
            entry.LeaveAccrualRunId = recordedRunId;
        }

        entry.LeavePolicyRuleId = rule.Id;
        entry.PeriodStartDate = period.Start.Date;
        entry.PeriodEndDate = period.End.Date;
        entry.InputsJson = Json(new
        {
            v = 1,
            formula = AccrualFormula,
            rate = rule.AccrualRatePerPeriod,
            frequency = rule.AccrualFrequency.ToString(),
            enableProration = rule.EnableProration,
            dateJoined = Day(dateJoined),
            returnedOn = returnedOn.HasValue ? Day(returnedOn.Value) : null,
            asOf = Day(asOfDate),
            daysInMonth = amount.DaysInMonth,
            workedDays = amount.WorkedDays,
            prorated = amount.Prorated,
        });
        return entry;
    }

    /// <summary>
    /// The year-reset entries for one balance, in order (AC 23 to 26): Forfeit (C − A, when C ≠ A), YearEndClose (−C)
    /// and CarryForward (+C) when C &gt; 0. Their sum is C − A, the change the reset makes to the stored balance.
    /// </summary>
    public static IReadOnlyList<LeaveLedgerEntry> YearReset(
        LeaveBalance balance,
        decimal availableAtYearEnd,
        decimal carriedForward,
        decimal? carryForwardCap,
        int? capRuleId,
        LeaveAccrualRun resetRun,
        DateTime leaveYearStart,
        DateTime nowUtc,
        int? userId)
    {
        var start = leaveYearStart.Date;
        var yearEnd = start.AddDays(-1);
        var entries = new List<LeaveLedgerEntry>();

        var forfeit = carriedForward - availableAtYearEnd;
        if (forfeit != 0)
        {
            var aboveCap = forfeit < 0;
            var entry = NewResetEntry(balance, LeaveLedgerEntryType.Forfeit, forfeit, yearEnd, resetRun, nowUtc, userId);
            entry.LeavePolicyRuleId = aboveCap ? capRuleId : null;
            entry.InputsJson = Json(new
            {
                v = 1,
                reason = aboveCap ? ForfeitAboveCap : ForfeitDeficitWrittenOff,
                availableAtYearEnd,
                carryForwardCap,
                carriedForward,
            });
            entries.Add(entry);
        }

        if (carriedForward > 0)
        {
            var inputs = Json(new
            {
                v = 1,
                availableAtYearEnd,
                carryForwardCap,
                carriedForward,
                leaveYearStart = Day(start),
            });

            var close = NewResetEntry(balance, LeaveLedgerEntryType.YearEndClose, -carriedForward, yearEnd, resetRun, nowUtc, userId);
            close.InputsJson = inputs;
            entries.Add(close);

            var carry = NewResetEntry(balance, LeaveLedgerEntryType.CarryForward, carriedForward, start, resetRun, nowUtc, userId);
            carry.InputsJson = inputs;
            entries.Add(carry);
        }

        return entries;
    }

    /// <summary>The backfill's opening entry (AC 34): the amount not yet explained by the balance's entries.</summary>
    public static LeaveLedgerEntry Opening(
        LeaveBalance balance,
        decimal amount,
        DateTime effectiveDate,
        decimal existingLedgerTotal,
        bool looksDoubledFromOldReset,
        string? note,
        DateTime nowUtc,
        int? userId)
    {
        var entry = NewEntry(balance, LeaveLedgerEntryType.Opening, amount, effectiveDate.Date, LeaveLedgerSource.Backfill, nowUtc, userId);
        entry.Note = note;
        entry.InputsJson = Json(new
        {
            v = 1,
            openingBalance = balance.OpeningBalance,
            accruedAmount = balance.AccruedAmount,
            usedAmount = balance.UsedAmount,
            adjustedAmount = balance.AdjustedAmount,
            carryForwardAmount = balance.CarryForwardAmount,
            balanceAsOf = Day(balance.BalanceAsOfUtc),
            existingLedgerTotal,
            looksDoubledFromOldReset,
        });
        return entry;
    }

    /// <summary>
    /// B19: a leave admin's manual opening (<see cref="LeaveLedgerEntryType.ManualOpening"/>) or adjustment
    /// (<see cref="LeaveLedgerEntryType.Adjustment"/>), with its reason. No request or run (the cause check).
    /// </summary>
    public static LeaveLedgerEntry Manual(
        LeaveBalance balance,
        LeaveLedgerEntryType type,
        decimal amount,
        DateTime effectiveDate,
        string reason,
        int? recordedByEmployeeId,
        decimal balanceBefore,
        decimal balanceAfter,
        bool allowNegativeBalance,
        DateTime nowUtc,
        int? userId)
    {
        if (type is not (LeaveLedgerEntryType.ManualOpening or LeaveLedgerEntryType.Adjustment))
            throw new ArgumentOutOfRangeException(nameof(type), type, "Only a manual opening or an adjustment.");

        var entry = NewEntry(balance, type, amount, effectiveDate.Date, LeaveLedgerSource.ManualAdjustment, nowUtc, userId);
        entry.Reason = reason;
        entry.InputsJson = Json(new
        {
            v = 1,
            kind = type.ToString(),
            recordedByEmployeeId,
            balanceBefore,
            balanceAfter,
            allowNegativeBalance,
        });
        return entry;
    }

    /// <summary>
    /// B19: the exact negative of <paramref name="original"/>, on the same balance and dated like it, pointing at it
    /// (<see cref="LeaveLedgerEntry.ReversesEntryId"/>). <paramref name="source"/> is
    /// <see cref="LeaveLedgerSource.ManualReversal"/> for a leave admin's "Reverse" or
    /// <see cref="LeaveLedgerSource.RunVoid"/> for a voided run (then <paramref name="run"/> is that run). It never
    /// carries the run id: the reversal links to the original, which links to the run.
    /// </summary>
    public static LeaveLedgerEntry Reversal(
        LeaveBalance balance,
        LeaveLedgerEntry original,
        LeaveLedgerSource source,
        string reason,
        int? recordedByEmployeeId,
        LeaveAccrualRun? run,
        decimal balanceBefore,
        decimal balanceAfter,
        DateTime nowUtc,
        int? userId)
    {
        if (source is not (LeaveLedgerSource.ManualReversal or LeaveLedgerSource.RunVoid))
            throw new ArgumentOutOfRangeException(nameof(source), source, "Only a manual reversal or a run void.");
        if (original.LeaveBalanceId != balance.Id)
            throw new ArgumentException("A reversal must be on the same balance as the entry it reverses.", nameof(original));

        var entry = NewEntry(balance, LeaveLedgerEntryType.Reversal, -original.Amount, original.EffectiveDate.Date, source, nowUtc, userId);
        entry.ReversesEntryId = original.Id;
        entry.Reason = reason;

        string? runKind = null;
        string? periodStart = null;
        string? periodEnd = null;
        string? leaveYearStart = null;
        if (run is not null)
        {
            runKind = run.RunKind == LeaveAccrualRunKind.YearReset ? "YearReset" : "Accrual";
            if (run.RunKind == LeaveAccrualRunKind.YearReset)
            {
                leaveYearStart = Day(run.PeriodStartDate);
            }
            else
            {
                periodStart = Day(original.PeriodStartDate ?? run.PeriodStartDate);
                periodEnd = Day(original.PeriodEndDate ?? run.PeriodEndDate);
            }
        }

        entry.InputsJson = Json(new
        {
            v = 1,
            reversedEntryType = original.EntryType.ToString(),
            reversedAmount = original.Amount,
            reversedEffectiveDate = Day(original.EffectiveDate),
            reversedRecordedAt = Day(original.RecordedAtUtc),
            recordedByEmployeeId,
            runKind,
            periodStart,
            periodEnd,
            leaveYearStart,
            forfeitReason = original.EntryType == LeaveLedgerEntryType.Forfeit ? ForfeitReasonOf(original) : null,
            balanceBefore,
            balanceAfter,
        });
        return entry;
    }

    /// <summary>"AboveCap" or "DeficitWrittenOff" for a Forfeit entry (from its inputs, or its sign when unreadable).</summary>
    public static string ForfeitReasonOf(LeaveLedgerEntry forfeit)
    {
        if (!string.IsNullOrWhiteSpace(forfeit.InputsJson))
        {
            try
            {
                using var document = JsonDocument.Parse(forfeit.InputsJson);
                if (document.RootElement.ValueKind == JsonValueKind.Object
                    && document.RootElement.TryGetProperty("reason", out var reason)
                    && reason.ValueKind == JsonValueKind.String)
                {
                    var text = reason.GetString();
                    if (text is ForfeitAboveCap or ForfeitDeficitWrittenOff)
                        return text;
                }
            }
            catch (JsonException)
            {
                // Fall back to the sign below.
            }
        }

        return forfeit.Amount > 0 ? ForfeitDeficitWrittenOff : ForfeitAboveCap;
    }

    /// <summary>
    /// The fingerprint of the old year-reset bug (B11, <c>docs/leave-year-reset-correction.md</c> §1): the carry was
    /// written into both <see cref="LeaveBalance.OpeningBalance"/> and <see cref="LeaveBalance.CarryForwardAmount"/>.
    /// </summary>
    public static bool LooksDoubledFromOldReset(LeaveBalance balance)
        => balance.CarryForwardAmount > 0 && balance.OpeningBalance == balance.CarryForwardAmount;

    private static LeaveLedgerEntry NewResetEntry(
        LeaveBalance balance,
        LeaveLedgerEntryType type,
        decimal amount,
        DateTime effectiveDate,
        LeaveAccrualRun resetRun,
        DateTime nowUtc,
        int? userId)
    {
        var entry = NewEntry(balance, type, amount, effectiveDate, LeaveLedgerSource.YearReset, nowUtc, userId);
        entry.LeaveAccrualRun = resetRun;
        entry.LeaveAccrualRunId = resetRun.Id == 0 ? null : resetRun.Id;
        return entry;
    }

    private static LeaveLedgerEntry NewEntry(
        LeaveBalance balance,
        LeaveLedgerEntryType type,
        decimal amount,
        DateTime effectiveDate,
        LeaveLedgerSource source,
        DateTime nowUtc,
        int? userId)
        => new()
        {
            OrganizationId = balance.OrganizationId,
            LeaveBalance = balance,
            LeaveBalanceId = balance.Id,
            EmployeeId = balance.EmployeeId,
            LeaveTypeId = balance.LeaveTypeId,
            EntryType = type,
            Amount = amount,
            EffectiveDate = effectiveDate.Date,
            RecordedAtUtc = nowUtc,
            Source = source,
            RecordedByUserId = userId,
        };

    private static string Json<T>(T inputs) => JsonSerializer.Serialize(inputs, InputsJsonOptions);

    private static string Day(DateTime value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
