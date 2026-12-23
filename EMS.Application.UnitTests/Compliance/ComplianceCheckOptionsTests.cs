using System.ComponentModel.DataAnnotations;
using EMS.Application.Services.Compliance;

namespace EMS.Application.UnitTests.Compliance;

/// <summary>B20 §5.12 (AC-38): the defaults, and every boundary allowed or refused with a message naming the option.</summary>
public sealed class ComplianceCheckOptionsTests
{
    [Test]
    public void Defaults_AreTheRequirementsValues_AndValid()
    {
        var options = new ComplianceCheckOptions();

        Assert.Multiple(() =>
        {
            Assert.That(options.DocumentExpiryDays, Is.EqualTo(30));
            Assert.That(options.PendingLeaveDays, Is.EqualTo(5));
            Assert.That(options.AdjustmentWindowDays, Is.EqualTo(30));
            Assert.That(options.ManyAdjustmentsCount, Is.EqualTo(20));
            Assert.That(options.LargeTotalWindowDays, Is.EqualTo(7));
            Assert.That(options.LargeTotalDays, Is.EqualTo(10.00m));
            Assert.That(options.LargeTotalHours, Is.EqualTo(76.00m));
            Assert.That(Errors(options), Is.Empty);
        });
    }

    [TestCase(nameof(ComplianceCheckOptions.DocumentExpiryDays), 1, 365)]
    [TestCase(nameof(ComplianceCheckOptions.PendingLeaveDays), 1, 60)]
    [TestCase(nameof(ComplianceCheckOptions.AdjustmentWindowDays), 1, 365)]
    [TestCase(nameof(ComplianceCheckOptions.ManyAdjustmentsCount), 2, 1000)]
    [TestCase(nameof(ComplianceCheckOptions.LargeTotalWindowDays), 1, 90)]
    public void WholeNumberOptions_Boundaries(string name, int min, int max)
    {
        Assert.Multiple(() =>
        {
            Assert.That(Errors(With(name, min)), Is.Empty, $"{name} = {min}");
            Assert.That(Errors(With(name, max)), Is.Empty, $"{name} = {max}");
            Assert.That(Errors(With(name, min - 1)).Any(e => e.Contains($"ComplianceChecks:{name}", StringComparison.Ordinal)), Is.True, $"{name} = {min - 1}");
            Assert.That(Errors(With(name, max + 1)).Any(e => e.Contains($"ComplianceChecks:{name}", StringComparison.Ordinal)), Is.True, $"{name} = {max + 1}");
        });
    }

    [TestCase(nameof(ComplianceCheckOptions.LargeTotalDays), "0.01", "365")]
    [TestCase(nameof(ComplianceCheckOptions.LargeTotalHours), "0.01", "3000")]
    public void DecimalOptions_Boundaries(string name, string min, string max)
    {
        var low = decimal.Parse(min, System.Globalization.CultureInfo.InvariantCulture);
        var high = decimal.Parse(max, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Multiple(() =>
        {
            Assert.That(Errors(With(name, low)), Is.Empty);
            Assert.That(Errors(With(name, high)), Is.Empty);
            Assert.That(Errors(With(name, 0m)).Any(e => e.Contains($"ComplianceChecks:{name}", StringComparison.Ordinal)), Is.True);
            Assert.That(Errors(With(name, high + 0.01m)).Any(e => e.Contains($"ComplianceChecks:{name}", StringComparison.Ordinal)), Is.True);
        });
    }

    private static ComplianceCheckOptions With(string name, object value)
    {
        var options = new ComplianceCheckOptions();
        typeof(ComplianceCheckOptions).GetProperty(name)!.SetValue(options, value);
        return options;
    }

    private static List<string> Errors(ComplianceCheckOptions options)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true);
        return results.Select(r => r.ErrorMessage ?? string.Empty).ToList();
    }
}
