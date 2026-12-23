using EMS.Application.Services.Compliance.Checks;
using EMS.Application.Services.Notifications;
using EMS.Application.Services.Tasks;
using EMS.Application.UnitTests.Leave;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using Moq;
using static EMS.Application.UnitTests.Compliance.ComplianceTestData;

namespace EMS.Application.UnitTests.Compliance;

/// <summary>B20 C6 (AC-25, AC-30): overdue onboarding tasks, and the tasks list filter that shows the same tasks.</summary>
public sealed class OnboardingTasksOverdueCheckTests
{
    public static List<TaskItem> C6Seed()
    {
        var current = Emp(1, "Current");
        var archived = Emp(2, "Archived", archived: true);
        var other = Emp(3, "Other", organizationId: OtherOrg);
        var id = 0;

        TaskItem Item(Employee owner, TaskWorkflowStatus status, DateTime? due, bool onboarding = true)
            => new()
            {
                Id = ++id,
                EmployeeId = owner.Id,
                Employee = owner,
                OrganizationId = null,
                Title = $"Task {id}",
                Status = status,
                DueAtUtc = due,
                AssignedAtUtc = Utc(2026, 11, 1),
                UpdatedAtUtc = Utc(2026, 11, 1).AddMinutes(id),
                EmployeeOnboardingChecklistId = onboarding ? 5 : null,
            };

        return
        [
            Item(current, TaskWorkflowStatus.Assigned, Utc(2026, 12, 20)),
            Item(current, TaskWorkflowStatus.InProgress, Utc(2026, 12, 23, 9, 59)),
            Item(current, TaskWorkflowStatus.Blocked, Utc(2026, 12, 1)),
            Item(current, TaskWorkflowStatus.Completed, Utc(2026, 12, 1)),
            Item(current, TaskWorkflowStatus.Assigned, Utc(2026, 12, 23, 10, 0)),
            Item(current, TaskWorkflowStatus.Assigned, null),
            Item(current, TaskWorkflowStatus.Assigned, Utc(2026, 12, 1), onboarding: false),
            Item(archived, TaskWorkflowStatus.Assigned, Utc(2026, 12, 1)),
            Item(other, TaskWorkflowStatus.Assigned, Utc(2026, 12, 1)),
            Item(current, TaskWorkflowStatus.Assigned, Utc(2026, 12, 24)),
        ];
    }

    [Test]
    public async Task C6Seed_CountsThree()
    {
        var seed = C6Seed();
        var outcome = await new OnboardingTasksOverdueCheck(Repository(seed).Object).RunAsync(Context(), CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(outcome.Count, Is.EqualTo(3), "t1, t2 and t3 (Blocked); due exactly now is not overdue");
            Assert.That(outcome.CountText, Is.EqualTo("3 tasks"));
            Assert.That(outcome.Text.FixRoute, Is.EqualTo("/tasks?filter=overdue-onboarding"));
        });
        AssertOneSentence(outcome.Text.WhyItMatters);
        AssertFixRouteHasNoIds(outcome.Text.FixRoute, seed.Select(t => t.Id));
    }

    [Test]
    public async Task TasksList_OverdueOnboardingOnly_ReturnsTheSameThreeTasks()
    {
        var seed = C6Seed();
        var service = new TaskService(
            Repository(seed).Object,
            Repository(new List<Employee>()).Object,
            Mock.Of<IEmsNotificationProducer>(),
            new FixedTimeProvider(Now));

        var tasks = await service.GetAllAsync(overdueOnboardingOnly: true, organizationId: Org);
        var all = await service.GetAllAsync();

        Assert.Multiple(() =>
        {
            Assert.That(tasks.Select(t => t.Id), Is.EquivalentTo(new[] { 1, 2, 3 }));
            Assert.That(all, Has.Count.EqualTo(seed.Count), "without the filter nothing changes");
        });
    }

    [Test]
    public void TasksList_OverdueOnboardingOnly_WithoutOrganization_IsRefused()
    {
        var service = new TaskService(
            Repository(new List<TaskItem>()).Object,
            Repository(new List<Employee>()).Object,
            Mock.Of<IEmsNotificationProducer>(),
            new FixedTimeProvider(Now));

        var ex = Assert.ThrowsAsync<Pukar.Shared.BusinessRuleException>(() => service.GetAllAsync(overdueOnboardingOnly: true));
        Assert.That(ex!.Message, Is.EqualTo(TaskService.OverdueOnboardingOrganizationMessage));
    }
}
