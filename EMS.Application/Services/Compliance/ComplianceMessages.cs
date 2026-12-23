using System.Globalization;

namespace EMS.Application.Services.Compliance;

/// <summary>B20: every message the compliance page and the "Manual leave changes" view can return.</summary>
public static class ComplianceMessages
{
    /// <summary>Not a full admin. The controller turns it into 403 with no body.</summary>
    public const string Denied = "You do not have access to the compliance health check.";

    public const string OrganizationNotFound = "Organization was not found.";

    public const string CouldNotRun = "This check could not run. Try again later.";

    public const string FromAfterTo = "The From date must be on or before the To date.";

    public const string ToInFuture = "The To date cannot be later than today.";

    public const string PageTooSmall = "Page must be 1 or greater.";

    public const string EmployeeSearchLength = "Employee search must be between 2 and 100 characters.";

    public const string UnknownKind = "Type must be all, manual, opening, adjustment, reversal or void.";

    /// <summary>The 1,000-row cap on paging (page × page size).</summary>
    public const string NarrowTheDates = "Only the newest 1,000 changes can be paged through. Narrow the dates to see older ones.";

    /// <summary>Shown above the table when more than 1,000 changes match.</summary>
    public const string CapMessage = "Showing the newest 1,000 changes. Narrow the dates to see older ones.";

    public static string RangeTooLong(int maxDays)
        => string.Create(CultureInfo.InvariantCulture, $"The dates can be at most {maxDays} days apart.");

    public static string PageSizeRange(int maxPageSize)
        => string.Create(CultureInfo.InvariantCulture, $"Page size must be between 1 and {maxPageSize}.");

    /// <summary>True for the messages that mean "not found" (404).</summary>
    public static bool IsNotFound(string message) => string.Equals(message, OrganizationNotFound, StringComparison.Ordinal);
}
