using EMS.Application.Services.Compliance.Checks;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using MockQueryable;
using Moq;
using static EMS.Application.UnitTests.Compliance.ComplianceTestData;

namespace EMS.Application.UnitTests.Compliance;

/// <summary>B20 C4 (AC-20, AC-21): leave requests waiting more than 5 days (120 hours, strict).</summary>
public sealed class LeaveRequestsWaitingCheckTests
{
    private static ILeaveRequestRepository Requests(List<LeaveRequest> requests)
    {
        var mock = new Mock<ILeaveRequestRepository>();
        mock.Setup(r => r.GetQueryable()).Returns(() => requests.BuildMock());
        return mock.Object;
    }

    public static List<LeaveRequest> C4Seed()
    {
        var current = Emp(1, "Current");
        var archived = Emp(2, "Archived", archived: true);
        var terminated = Emp(3, "Gone", EmploymentStatus.Terminated);
        var other = Emp(4, "Other", organizationId: OtherOrg);
        var id = 0;

        LeaveRequest Request(Employee owner, LeaveRequestStatus status, DateTime submitted, DateTime? updated = null)
            => new()
            {
                Id = ++id,
                OrganizationId = owner.OrganizationId,
                EmployeeId = owner.Id,
                Employee = owner,
                LeaveTypeId = 1,
                StartDateUtc = Utc(2026, 12, 1),
                EndDateUtc = Utc(2026, 12, 1),
                RequestedAmount = 1m,
                Status = status,
                SubmittedAtUtc = submitted,
                UpdatedAtUtc = updated ?? submitted,
            };

        return
        [
            Request(current, LeaveRequestStatus.Pending, Utc(2026, 12, 10)),
            Request(current, LeaveRequestStatus.ModifiedPending, Utc(2026, 12, 1), Utc(2026, 12, 22)),
            Request(current, LeaveRequestStatus.Pending, Utc(2026, 12, 18, 10, 0, 0)),
            Request(current, LeaveRequestStatus.Pending, Utc(2026, 12, 18, 9, 59, 59)),
            Request(current, LeaveRequestStatus.Pending, Utc(2026, 12, 20)),
            Request(current, LeaveRequestStatus.Approved, Utc(2026, 11, 1)),
            Request(current, LeaveRequestStatus.Rejected, Utc(2026, 11, 1)),
            Request(current, LeaveRequestStatus.Cancelled, Utc(2026, 11, 1)),
            Request(archived, LeaveRequestStatus.Pending, Utc(2026, 11, 1)),
            Request(other, LeaveRequestStatus.Pending, Utc(2026, 11, 1)),
            Request(terminated, LeaveRequestStatus.Pending, Utc(2026, 11, 1)),
        ];
    }

    [Test]
    public async Task C4Seed_CountsThree()
    {
        var seed = C4Seed();
        var outcome = await new LeaveRequestsWaitingCheck(Requests(seed)).RunAsync(Context(), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Count, Is.EqualTo(3), "r1, r2 (from its first submission) and r4 (120 hours and 1 second)");
            Assert.That(outcome.CountText, Is.EqualTo("3 leave requests"));
            Assert.That(outcome.Text.Title, Is.EqualTo("Leave requests waiting more than 5 days"));
            Assert.That(outcome.Text.FixRoute, Is.EqualTo("/manager/team"));
        });
        AssertOneSentence(outcome.Text.WhyItMatters);
        AssertFixRouteHasNoIds(outcome.Text.FixRoute, seed.Select(r => r.Id));
    }

    [Test]
    public async Task ExactlyFiveDays_IsNotCounted_OneSecondMoreIs()
    {
        var current = Emp(1, "Current");
        var exactly = new LeaveRequest { Id = 1, OrganizationId = Org, Employee = current, EmployeeId = 1, Status = LeaveRequestStatus.Pending, SubmittedAtUtc = Now.AddHours(-120) };
        var more = new LeaveRequest { Id = 2, OrganizationId = Org, Employee = current, EmployeeId = 1, Status = LeaveRequestStatus.Pending, SubmittedAtUtc = Now.AddHours(-120).AddSeconds(-1) };

        Assert.That((await new LeaveRequestsWaitingCheck(Requests([exactly])).RunAsync(Context(), CancellationToken.None)).Count, Is.EqualTo(0));
        Assert.That((await new LeaveRequestsWaitingCheck(Requests([more])).RunAsync(Context(), CancellationToken.None)).Count, Is.EqualTo(1));
    }
}
