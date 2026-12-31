using EMS.Application.Services.Employees;
using EMS.Application.Services.EmployeeSites;
using EMS.Domain.DbModels;
using EMS.Domain.Repositories.Interface;
using Moq;
using Pukar.Shared;

namespace EMS.Application.UnitTests.EmployeeSites;

/// <summary>B29: the site staff list checks the caller may view employees before it looks anything up.</summary>
public class EmployeeSiteServiceTests
{
    [Test]
    public void GetEmployeesForSiteAsync_RefusedCaller_ThrowsBeforeTheSiteIsLookedUp()
    {
        var access = new Mock<IEmployeeAccessService>();
        access.Setup(a => a.EnsureCanViewEmployeesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new BusinessRuleException(EmployeeAccessMessages.Denied));
        var sites = new Mock<IBaseRepository<Site>>(MockBehavior.Strict);
        var links = new Mock<IBaseRepository<EmployeeSite>>(MockBehavior.Strict);
        var employees = new Mock<IBaseRepository<Employee>>(MockBehavior.Strict);
        var sut = new EmployeeSiteService(links.Object, employees.Object, sites.Object, access.Object);

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => sut.GetEmployeesForSiteAsync(1));

        Assert.That(ex!.Message, Is.EqualTo(EmployeeAccessMessages.Denied));
        sites.VerifyNoOtherCalls();
        links.VerifyNoOtherCalls();
        employees.VerifyNoOtherCalls();
    }

    [Test]
    public async Task GetEmployeesForSiteAsync_AllowedCaller_MissingSite_ReturnsNull()
    {
        var access = new Mock<IEmployeeAccessService>();
        var sites = new Mock<IBaseRepository<Site>>();
        sites.Setup(s => s.GetByIdAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync((Site?)null);
        var sut = new EmployeeSiteService(
            Mock.Of<IBaseRepository<EmployeeSite>>(), Mock.Of<IBaseRepository<Employee>>(), sites.Object, access.Object);

        var result = await sut.GetEmployeesForSiteAsync(1);

        Assert.That(result, Is.Null);
        access.Verify(a => a.EnsureCanViewEmployeesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
}
