using System.Globalization;
using System.Text.Json;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;

namespace EMS.Application.Services.Leave;

/// <summary>
/// B18: turns one leave ledger entry (B17) into a short label and a plain-English sentence (requirements §4). A pure
/// function: the entry, the leave type's unit, a reviewer-name lookup and who is looking go in; text comes out. It
/// never throws: missing or unreadable inputs JSON, or a snapshot version other than 1, gives the type's fallback
/// sentence. The sign is never in the sentence; it is in the line's amount text.
/// </summary>
public static class LeaveLedgerDescriber
{
    /// <summary>The entry type name of the synthetic "not yet itemised" line (requirements §7).</summary>
    public const string NotYetItemisedType = "NotYetItemised";

    /// <summary>The entry type name sent for an entry type EMS does not know.</summary>
    public const string UnknownType = "Change";

    public const string NotYetItemisedLabel = "Not yet itemised";
    public const string NotYetItemisedDescription = "Balance before the detailed history started (not yet itemised).";

    private const int SupportedInputsVersion = 1;

    /// <summary>The text for one entry.</summary>
    /// <param name="entry">The ledger entry.</param>
    /// <param name="unit">The leave type's current unit.</param>
    /// <param name="reviewerName">
    /// Finds a person's name by employee id (the reviewer of a Taken entry, or since B19 the leave admin who recorded a
    /// manual opening, adjustment or reversal); returns null when not found.
    /// </param>
    /// <param name="viewerIsEmployee">True when the person looking is the employee ("you"), false otherwise ("the employee").</param>
    public static LeaveLedgerLineText Describe(
        LeaveLedgerEntry entry,
        LeaveUnit unit,
        Func<int, string?> reviewerName,
        bool viewerIsEmployee)
    {
        var inputs = ReadInputs(entry.InputsJson);
        try
        {
            return entry.EntryType switch
            {
                LeaveLedgerEntryType.Opening => new(
                    nameof(LeaveLedgerEntryType.Opening), "Opening balance", "Opening balance when the detailed history started.", null),
                LeaveLedgerEntryType.Accrual => new(
                    nameof(LeaveLedgerEntryType.Accrual), "Accrued", Accrual(entry, inputs, unit, viewerIsEmployee), null),
                LeaveLedgerEntryType.Taken => new(
                    nameof(LeaveLedgerEntryType.Taken), "Taken", Taken(inputs, reviewerName), null),
                LeaveLedgerEntryType.Refund => new(
                    nameof(LeaveLedgerEntryType.Refund), "Given back", Refund(inputs), RefundNote(entry, inputs, unit)),
                LeaveLedgerEntryType.YearEndClose => new(
                    nameof(LeaveLedgerEntryType.YearEndClose), "Year closed", YearEndClose(entry, inputs, unit), null),
                LeaveLedgerEntryType.CarryForward => new(
                    nameof(LeaveLedgerEntryType.CarryForward), "Carried forward", CarryForward(inputs, unit), null),
                LeaveLedgerEntryType.Forfeit => Forfeit(entry, inputs, unit),
                LeaveLedgerEntryType.ManualOpening => new(
                    nameof(LeaveLedgerEntryType.ManualOpening), "Opening balance (added)", ManualOpening(inputs, reviewerName), null, entry.Reason),
                LeaveLedgerEntryType.Adjustment => new(
                    nameof(LeaveLedgerEntryType.Adjustment), "Adjusted", Adjustment(entry, inputs, reviewerName), null, entry.Reason),
                LeaveLedgerEntryType.Reversal => Reversal(entry, inputs, unit, reviewerName),
                _ => new(UnknownType, UnknownType, "Balance changed.", null),
            };
        }
        finally
        {
            inputs?.Dispose();
        }
    }

    /// <summary>The reviewer's employee id from a Taken entry's inputs, or null when it cannot be read.</summary>
    public static int? ReviewerEmployeeId(LeaveLedgerEntry entry)
    {
        if (entry.EntryType != LeaveLedgerEntryType.Taken)
            return null;

        using var inputs = ReadInputs(entry.InputsJson);
        return inputs is not null && TryInt(inputs.RootElement, "reviewerEmployeeId", out var id) ? id : null;
    }

    /// <summary>
    /// The employee whose name the line needs: the reviewer of a Taken entry, or (B19) the leave admin who recorded a
    /// manual opening, adjustment or reversal. Null when there is none or it cannot be read.
    /// </summary>
    public static int? PersonEmployeeId(LeaveLedgerEntry entry)
    {
        if (entry.EntryType == LeaveLedgerEntryType.Taken)
            return ReviewerEmployeeId(entry);

        if (entry.EntryType is not (LeaveLedgerEntryType.ManualOpening or LeaveLedgerEntryType.Adjustment or LeaveLedgerEntryType.Reversal))
            return null;

        using var inputs = ReadInputs(entry.InputsJson);
        return inputs is not null && TryInt(inputs.RootElement, "recordedByEmployeeId", out var id) ? id : null;
    }

    /// <summary>
    /// B19: the line of an entry that has been reversed gets "Reversed on {date}." as its note, after any note it
    /// already has (the partial-refund note).
    /// </summary>
    public static LeaveLedgerLineText WithReversedNote(LeaveLedgerLineText text, DateTime reversedOnUtc)
    {
        var reversed = $"Reversed on {LeaveAmountText.Date(reversedOnUtc.Date)}.";
        var note = string.IsNullOrWhiteSpace(text.Note) ? reversed : $"{text.Note} {reversed}";
        return text with { Note = note };
    }

    /// <summary>" by Priya Shah", or " by a leave administrator" when the name is not known.</summary>
    private static string By(JsonDocument inputs, Func<int, string?> personName)
    {
        var name = TryInt(inputs.RootElement, "recordedByEmployeeId", out var id) ? personName(id) : null;
        return string.IsNullOrWhiteSpace(name) ? " by a leave administrator" : $" by {name.Trim()}";
    }

    private static string ManualOpening(JsonDocument? inputs, Func<int, string?> personName)
        => inputs is null ? "Opening balance added." : $"Opening balance added{By(inputs, personName)}.";

    private static string Adjustment(LeaveLedgerEntry entry, JsonDocument? inputs, Func<int, string?> personName)
    {
        if (inputs is null)
            return "Balance changed by a leave administrator.";

        var what = entry.Amount < 0 ? "Balance reduced" : "Balance increased";
        return $"{what}{By(inputs, personName)}.";
    }

    private static LeaveLedgerLineText Reversal(
        LeaveLedgerEntry entry,
        JsonDocument? inputs,
        LeaveUnit unit,
        Func<int, string?> personName)
    {
        const string type = nameof(LeaveLedgerEntryType.Reversal);
        var fallback = new LeaveLedgerLineText(type, "Reversed", "Reverses an earlier change.", null, entry.Reason);
        if (inputs is null)
            return fallback;

        var root = inputs.RootElement;
        var by = By(inputs, personName);
        var reversedType = TryString(root, "reversedEntryType");
        const string runVoided = "Reversed (run voided)";
        const string resetVoided = "Reversed (reset voided)";
        const string becauseReset = "because that year reset was voided";

        switch (reversedType)
        {
            case nameof(LeaveLedgerEntryType.ManualOpening) or nameof(LeaveLedgerEntryType.Adjustment):
            {
                if (!TryDate(root, "reversedRecordedAt", out var recordedAt) || !TryDecimal(root, "reversedAmount", out var amount))
                    return fallback;

                var what = reversedType == nameof(LeaveLedgerEntryType.ManualOpening)
                    ? "the opening balance added"
                    : "the adjustment made";
                return fallback with
                {
                    Description = $"Reverses {what} on {LeaveAmountText.Date(recordedAt)} ({LeaveAmountText.Signed(amount, unit)}){by}.",
                };
            }

            case nameof(LeaveLedgerEntryType.Accrual):
            {
                if (!TryDate(root, "periodStart", out var start) || !TryDate(root, "periodEnd", out var end))
                    return fallback;

                var period = new LeaveAccrualPeriod(start, end).Describe();
                return fallback with
                {
                    EntryLabel = runVoided,
                    Description = $"Reverses the accrual for {period} because that accrual run was voided{by}.",
                };
            }

            case nameof(LeaveLedgerEntryType.CarryForward):
            {
                if (!TryDate(root, "leaveYearStart", out var yearStart))
                    return fallback;

                return fallback with
                {
                    EntryLabel = resetVoided,
                    Description = $"Takes back the carry-forward into the leave year starting {LeaveAmountText.Date(yearStart)} {becauseReset}{by}.",
                };
            }

            case nameof(LeaveLedgerEntryType.YearEndClose):
            {
                if (!TryDate(root, "reversedEffectiveDate", out var yearEnd))
                    return fallback;

                return fallback with
                {
                    EntryLabel = resetVoided,
                    Description = $"Reopens the leave year ending {LeaveAmountText.Date(yearEnd)} {becauseReset}{by}.",
                };
            }

            case nameof(LeaveLedgerEntryType.Forfeit):
            {
                if (!TryDate(root, "reversedEffectiveDate", out var yearEnd))
                    return fallback;

                var writtenOff = string.Equals(TryString(root, "forfeitReason"), LeaveLedgerWriter.ForfeitDeficitWrittenOff, StringComparison.Ordinal);
                var what = writtenOff
                    ? "Puts back the shortfall written off"
                    : "Gives back the leave forfeited";
                return fallback with
                {
                    EntryLabel = resetVoided,
                    Description = $"{what} at the end of the leave year ending {LeaveAmountText.Date(yearEnd)} {becauseReset}{by}.",
                };
            }

            default:
                return fallback;
        }
    }

    private static string Accrual(LeaveLedgerEntry entry, JsonDocument? inputs, LeaveUnit unit, bool viewerIsEmployee)
    {
        var catchUp = entry.Source == LeaveLedgerSource.AccrualCatchUp;
        string? period = entry.PeriodStartDate.HasValue && entry.PeriodEndDate.HasValue
            ? new LeaveAccrualPeriod(entry.PeriodStartDate.Value.Date, entry.PeriodEndDate.Value.Date).Describe()
            : null;

        var sentence = period is null ? null : AccrualSentence(period, inputs, unit, viewerIsEmployee);
        if (sentence is null)
        {
            var what = period is null ? "Leave accrued" : $"Accrued for {period}";
            return catchUp ? $"{what} (catch-up)." : $"{what}.";
        }

        if (!catchUp)
            return sentence;

        var who = viewerIsEmployee ? "you" : "the employee";
        return $"{sentence} Added on {LeaveAmountText.Date(entry.RecordedAtUtc.Date)} because {who} started or returned after this period was first accrued.";
    }

    private static string? AccrualSentence(string period, JsonDocument? inputs, LeaveUnit unit, bool viewerIsEmployee)
    {
        if (inputs is null)
            return null;

        var root = inputs.RootElement;
        if (!TryDecimal(root, "rate", out var rate) || FrequencyWord(TryString(root, "frequency")) is not { } frequency)
            return null;

        var rateText = $"at the {frequency} rate of {LeaveAmountText.Size(rate, unit)}";
        if (!TryBool(root, "prorated", out var prorated) || !prorated)
            return $"Accrued for {period} {rateText}.";

        if (!TryInt(root, "workedDays", out var worked) || !TryInt(root, "daysInMonth", out var daysInMonth))
            return null;

        var who = viewerIsEmployee ? "you" : "the employee";
        string because;
        if (TryDate(root, "returnedOn", out var returnedOn))
            because = $"because {who} returned on {LeaveAmountText.Date(returnedOn)}";
        else if (TryDate(root, "dateJoined", out var joined))
            because = $"because {who} started on {LeaveAmountText.Date(joined)}";
        else
            return null;

        return string.Create(
            CultureInfo.InvariantCulture,
            $"Accrued for {period}: {worked} of {daysInMonth} days {rateText}, {because}.");
    }

    private static string Taken(JsonDocument? inputs, Func<int, string?> reviewerName)
    {
        if (inputs is null || LeaveDates(inputs.RootElement) is not { } dates)
            return "Leave taken (approved request).";

        // A reviewer who cannot be found loses only the name; the sentence never shows a number instead.
        var name = TryInt(inputs.RootElement, "reviewerEmployeeId", out var reviewerId) ? reviewerName(reviewerId) : null;

        var approved = string.IsNullOrWhiteSpace(name) ? "approved" : $"approved by {name.Trim()}";
        return $"Leave taken {dates}, {approved}.";
    }

    private static string Refund(JsonDocument? inputs)
    {
        if (inputs is null || LeaveDates(inputs.RootElement) is not { } dates)
            return "Given back: approved leave was cancelled.";

        return $"Given back: approved leave {dates} was cancelled.";
    }

    /// <summary>
    /// The partial-refund note in plain words with the unit, for example "Only 8.00 of 16.00 hours could be given back,
    /// because less leave was still recorded as used (for example after a year reset).". Only a partial refund has a
    /// note (B17); when the inputs cannot be read the stored note is shown as it is.
    /// </summary>
    private static string? RefundNote(LeaveLedgerEntry entry, JsonDocument? inputs, LeaveUnit unit)
    {
        if (string.IsNullOrWhiteSpace(entry.Note))
            return null;

        if (inputs is null || !TryDecimal(inputs.RootElement, "requestedAmount", out var requested))
            return entry.Note;

        var restored = LeaveAmountText.Round(entry.Amount).ToString("0.00", CultureInfo.InvariantCulture);
        return $"Only {restored} of {LeaveAmountText.Size(requested, unit)} could be given back, because less leave was still recorded as used (for example after a year reset).";
    }

    private static string YearEndClose(LeaveLedgerEntry entry, JsonDocument? inputs, LeaveUnit unit)
    {
        if (inputs is null)
            return "Leave year closed.";

        return $"Leave year ending {LeaveAmountText.Date(entry.EffectiveDate.Date)} closed. {LeaveAmountText.Size(entry.Amount, unit)} moved to the next leave year.";
    }

    private static string CarryForward(JsonDocument? inputs, LeaveUnit unit)
    {
        if (inputs is null || !TryDate(inputs.RootElement, "leaveYearStart", out var start))
            return "Carried forward into the new leave year.";

        var cap = TryDecimal(inputs.RootElement, "carryForwardCap", out var capValue)
            ? $"(up to {LeaveAmountText.Size(capValue, unit)} can be carried)"
            : "(no carry-forward limit)";
        return $"Carried forward into the leave year starting {LeaveAmountText.Date(start)} {cap}.";
    }

    private static LeaveLedgerLineText Forfeit(LeaveLedgerEntry entry, JsonDocument? inputs, LeaveUnit unit)
    {
        var reason = inputs is null ? null : TryString(inputs.RootElement, "reason");
        var writtenOff = reason is null
            ? entry.Amount > 0
            : string.Equals(reason, LeaveLedgerWriter.ForfeitDeficitWrittenOff, StringComparison.Ordinal);
        var type = nameof(LeaveLedgerEntryType.Forfeit);

        if (writtenOff)
        {
            var text = string.Equals(reason, LeaveLedgerWriter.ForfeitDeficitWrittenOff, StringComparison.Ordinal)
                ? $"Written off at the end of the leave year: the year ended {LeaveAmountText.Size(entry.Amount, unit)} below zero, and a negative balance is not carried forward."
                : "Written off at the end of the leave year.";
            return new(type, "Written off", text, null);
        }

        var description = "Forfeited at the end of the leave year.";
        if (string.Equals(reason, LeaveLedgerWriter.ForfeitAboveCap, StringComparison.Ordinal)
            && TryDecimal(inputs!.RootElement, "availableAtYearEnd", out var available)
            && TryDecimal(inputs.RootElement, "carryForwardCap", out var cap))
        {
            description =
                $"Forfeited at the end of the leave year: {LeaveAmountText.Size(available, unit)} was left and up to {LeaveAmountText.Size(cap, unit)} can be carried forward.";
        }

        return new(type, "Forfeited", description, null);
    }

    /// <summary>"from 3 to 4 November 2026" or "on 3 November 2026", or null when the dates cannot be read.</summary>
    private static string? LeaveDates(JsonElement root)
    {
        if (!TryDate(root, "startDate", out var start) || !TryDate(root, "endDate", out var end))
            return null;

        return start.Date == end.Date
            ? $"on {LeaveAmountText.Date(start)}"
            : $"from {LeaveAmountText.FromTo(start, end)}";
    }

    private static string? FrequencyWord(string? frequency) => frequency switch
    {
        nameof(AccrualFrequency.Monthly) => "monthly",
        nameof(AccrualFrequency.PayCycle) => "pay-cycle",
        nameof(AccrualFrequency.Yearly) => "yearly",
        _ => null,
    };

    /// <summary>The inputs snapshot when it is a JSON object with <c>"v": 1</c>; otherwise null (fallback text).</summary>
    private static JsonDocument? ReadInputs(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }

        if (document.RootElement.ValueKind == JsonValueKind.Object
            && TryInt(document.RootElement, "v", out var version)
            && version == SupportedInputsVersion)
        {
            return document;
        }

        document.Dispose();
        return null;
    }

    private static bool TryDecimal(JsonElement root, string name, out decimal value)
    {
        value = 0m;
        return root.TryGetProperty(name, out var property)
               && property.ValueKind == JsonValueKind.Number
               && property.TryGetDecimal(out value);
    }

    private static bool TryInt(JsonElement root, string name, out int value)
    {
        value = 0;
        return root.TryGetProperty(name, out var property)
               && property.ValueKind == JsonValueKind.Number
               && property.TryGetInt32(out value);
    }

    private static bool TryBool(JsonElement root, string name, out bool value)
    {
        value = false;
        if (!root.TryGetProperty(name, out var property))
            return false;

        if (property.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return false;

        value = property.GetBoolean();
        return true;
    }

    private static string? TryString(JsonElement root, string name)
        => root.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static bool TryDate(JsonElement root, string name, out DateTime value)
    {
        value = default;
        var text = TryString(root, name);
        return text is not null
               && DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }
}
