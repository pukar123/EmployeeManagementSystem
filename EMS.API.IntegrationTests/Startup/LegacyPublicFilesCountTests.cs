using EMS.API.Bootstrap;
using EMS.API.IntegrationTests.Storage;

namespace EMS.API.IntegrationTests.Startup;

/// <summary>B14 U12: the W1 detector counts old public files under Employee and Leave only.</summary>
[TestFixture]
public sealed class LegacyPublicFilesCountTests
{
    [Test]
    public void U12_CountsEmployeeAndLeaveFiles_InEverySubFolder_AndIgnoresLogos()
    {
        using var temp = new TempFolder();
        temp.Write("wwwroot/attachments/Employee/1/Documents/a.pdf", "a");
        temp.Write("wwwroot/attachments/Employee/2/Documents/b.pdf", "b");
        temp.Write("wwwroot/attachments/Leave/9/c.png", "c");
        temp.Write("wwwroot/attachments/Organization/1/logo.png", "logo");

        var (employeeFiles, leaveFiles) = LegacyPublicFilesWarningHostedService.CountLegacyFiles(temp.Combine("wwwroot"));

        Assert.That(employeeFiles, Is.EqualTo(2));
        Assert.That(leaveFiles, Is.EqualTo(1));
    }

    [Test]
    public void U12_MissingFolders_CountAsZero()
    {
        using var temp = new TempFolder();

        var (employeeFiles, leaveFiles) = LegacyPublicFilesWarningHostedService.CountLegacyFiles(temp.Combine("wwwroot"));

        Assert.That(employeeFiles, Is.Zero);
        Assert.That(leaveFiles, Is.Zero);
    }
}
