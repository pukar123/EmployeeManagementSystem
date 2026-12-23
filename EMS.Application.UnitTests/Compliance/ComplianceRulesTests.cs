using EMS.Application.Services.Compliance;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using static EMS.Application.UnitTests.Compliance.ComplianceTestData;

namespace EMS.Application.UnitTests.Compliance;

/// <summary>B20 §5: the shared definitions.</summary>
public sealed class ComplianceRulesTests
{
    [TestCase(AccrualFrequency.Monthly, "2027-01-01", "2026-12-01", "2026-12-31")]
    [TestCase(AccrualFrequency.Monthly, "2027-01-31", "2026-12-01", "2026-12-31")]
    [TestCase(AccrualFrequency.Monthly, "2027-03-01", "2027-02-01", "2027-02-28")]
    [TestCase(AccrualFrequency.Monthly, "2028-02-29", "2028-01-01", "2028-01-31")]
    [TestCase(AccrualFrequency.Monthly, "2028-03-01", "2028-02-01", "2028-02-29")]
    [TestCase(AccrualFrequency.PayCycle, "2027-01-01", "2026-12-01", "2026-12-31")]
    [TestCase(AccrualFrequency.PayCycle, "2027-01-31", "2026-12-01", "2026-12-31")]
    [TestCase(AccrualFrequency.PayCycle, "2027-03-01", "2027-02-01", "2027-02-28")]
    [TestCase(AccrualFrequency.PayCycle, "2028-02-29", "2028-01-01", "2028-01-31")]
    [TestCase(AccrualFrequency.Yearly, "2027-01-01", "2026-01-01", "2026-12-31")]
    [TestCase(AccrualFrequency.Yearly, "2027-01-31", "2026-01-01", "2026-12-31")]
    [TestCase(AccrualFrequency.Yearly, "2027-03-01", "2026-01-01", "2026-12-31")]
    [TestCase(AccrualFrequency.Yearly, "2028-02-29", "2027-01-01", "2027-12-31")]
    [TestCase(AccrualFrequency.Monthly, "2026-12-23", "2026-11-01", "2026-11-30")]
    public void LastCompletedAccrualPeriod(AccrualFrequency frequency, string today, string start, string end)
    {
        var period = ComplianceRules.LastCompletedAccrualPeriod(frequency, DateTime.Parse(today, System.Globalization.CultureInfo.InvariantCulture));

        Assert.That(period.Start, Is.EqualTo(DateTime.Parse(start, System.Globalization.CultureInfo.InvariantCulture)));
        Assert.That(period.End, Is.EqualTo(DateTime.Parse(end, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [TestCase(EmploymentStatus.Active, false, Org, true)]
    [TestCase(EmploymentStatus.Preboarding, false, Org, true)]
    [TestCase(EmploymentStatus.Inactive, false, Org, false)]
    [TestCase(EmploymentStatus.Terminated, false, Org, false)]
    [TestCase(EmploymentStatus.Active, true, Org, false)]
    [TestCase(EmploymentStatus.Active, false, OtherOrg, false)]
    public void CurrentEmployee(EmploymentStatus status, bool archived, int organizationId, bool expected)
    {
        var employee = Emp(1, "Someone", status, archived, organizationId: organizationId);

        Assert.That(ComplianceRules.IsCurrentEmployee(Org).Compile()(employee), Is.EqualTo(expected));
    }

    [TestCase("2026-12-22T23:59:59", false, true)]
    [TestCase("2026-12-23T00:00:00", true, false)]
    [TestCase("2027-01-22T23:59:59", true, false)]
    [TestCase("2027-01-23T00:00:00", false, false)]
    public void ExpiryWindow_Boundaries(string expiry, bool soon, bool expired)
    {
        var document = new Document
        {
            ExpiryDate = DateTime.Parse(expiry, System.Globalization.CultureInfo.InvariantCulture),
            EmployeeDocuments = { new EmployeeDocument { IsActive = true, Employee = Emp(1, "Holder") } },
        };

        Assert.Multiple(() =>
        {
            Assert.That(ComplianceRules.IsExpiringSoon(Org, Now.Date, 30).Compile()(document), Is.EqualTo(soon));
            Assert.That(ComplianceRules.IsExpired(Org, Now.Date).Compile()(document), Is.EqualTo(expired));
        });
    }

    [TestCase("101", 101)]
    [TestCase(" 101 ", 101)]
    [TestCase("abc", null)]
    [TestCase("  ", null)]
    [TestCase(null, null)]
    public void ParseUserId(string? key, int? expected)
        => Assert.That(ComplianceRules.ParseUserId(key), Is.EqualTo(expected));
}
