namespace EMS.Application.Services.Compliance;

/// <summary>
/// B20: one plain-English compliance check on data EMS already holds. Adding a check means one new class and one
/// <c>AddScoped&lt;IComplianceCheck, NewCheck&gt;()</c> line in <c>Program.cs</c>; <see cref="ComplianceHealthService"/>
/// and the web page show whatever is registered, in <see cref="SortOrder"/>.
/// </summary>
public interface IComplianceCheck
{
    /// <summary>Stable, unique, kebab-case key (for example "employees-without-manager"). Never shown as an id.</summary>
    string Key { get; }

    /// <summary>Display order on the page (ascending). Unique.</summary>
    int SortOrder { get; }

    /// <summary>Severity shown when the count is above 0.</summary>
    ComplianceSeverity Severity { get; }

    /// <summary>Grouping only: People, Documents, Leave, Logins, Onboarding or Leave changes.</summary>
    string Area { get; }

    /// <summary>
    /// The title, "why it matters" sentence and Fix link, with the configured numbers. Needs no database, so the page can
    /// still show the check when <see cref="RunAsync"/> fails.
    /// </summary>
    ComplianceCheckText Describe(ComplianceCheckContext context);

    /// <summary>Counts the items the check finds, with a fixed number of database round trips.</summary>
    Task<ComplianceCheckOutcome> RunAsync(ComplianceCheckContext context, CancellationToken cancellationToken);
}
