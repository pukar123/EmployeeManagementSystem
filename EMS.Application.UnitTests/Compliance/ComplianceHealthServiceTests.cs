using EMS.Application.Services.Compliance;
using EMS.Application.Services.Leave;
using EMS.Application.UnitTests.Leave;
using EMS.Domain.DbModels;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Pukar.Shared;
using static EMS.Application.UnitTests.Compliance.ComplianceTestData;

namespace EMS.Application.UnitTests.Compliance;

/// <summary>B20 §3 and §4 (AC-1, AC-2, AC-5, AC-9, AC-11, AC-26, AC-53): the service around the checks.</summary>
public sealed class ComplianceHealthServiceTests
{
    public static ComplianceHealthService Service(
        IEnumerable<IComplianceCheck> checks,
        bool isAdmin = true,
        ComplianceCheckOptions? options = null,
        Microsoft.Extensions.Logging.ILogger<ComplianceHealthService>? logger = null)
    {
        var access = new Mock<ILeaveAdminAccessService>();
        access.Setup(a => a.IsAdminAsync(It.IsAny<CancellationToken>())).ReturnsAsync(isAdmin);
        var organizations = Repository(new List<Organization> { new() { Id = Org, Name = "Org", IsActive = true } });
        return new ComplianceHealthService(
            checks,
            access.Object,
            organizations.Object,
            Microsoft.Extensions.Options.Options.Create(options ?? new ComplianceCheckOptions()),
            new FixedTimeProvider(Now),
            logger ?? NullLogger<ComplianceHealthService>.Instance);
    }

    [Test]
    public void NotAnAdmin_IsDenied_AndNoCheckRuns()
    {
        var check = new FakeCheck("a", 10, 1);

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => Service([check], isAdmin: false).RunAsync(Org));

        Assert.That(ex!.Message, Is.EqualTo(ComplianceMessages.Denied));
        Assert.That(check.Runs, Is.EqualTo(0));
    }

    [Test]
    public void UnknownOrganization_IsNotFound_AndNoCheckRuns()
    {
        var check = new FakeCheck("a", 10, 1);

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => Service([check]).RunAsync(99));

        Assert.That(ex!.Message, Is.EqualTo(ComplianceMessages.OrganizationNotFound));
        Assert.That(check.Runs, Is.EqualTo(0));
    }

    [Test]
    public async Task Checks_RunOneAfterAnother_InSortOrder_WithOneClock()
    {
        var log = new List<string>();
        var checks = new[] { new FakeCheck("c", 30, 0, log), new FakeCheck("a", 10, 2, log), new FakeCheck("b", 20, 1, log) };

        var result = await Service(checks).RunAsync(Org);

        Assert.Multiple(() =>
        {
            Assert.That(log, Is.EqualTo(new[] { "a", "b", "c" }));
            Assert.That(result.Checks.Select(x => x.Key), Is.EqualTo(new[] { "a", "b", "c" }));
            Assert.That(checks.Select(x => x.SeenNow).Distinct(), Is.EqualTo(new DateTime?[] { Now }));
            Assert.That(checks.Max(x => x.MaxConcurrent), Is.EqualTo(1));
            Assert.That(result.CheckedAtUtc, Is.EqualTo(Now));
            Assert.That(result.CheckedAtText, Is.EqualTo("23 December 2026, 10:00 (UTC)"));
            Assert.That(result.OrganizationId, Is.EqualTo(Org));
        });
    }

    [Test]
    public async Task SeverityAndStatus_FollowTheCount()
    {
        var checks = new IComplianceCheck[]
        {
            new FakeCheck("warning", 10, 3, severity: ComplianceSeverity.Warning),
            new FakeCheck("notice", 20, 1, severity: ComplianceSeverity.Notice),
            new FakeCheck("clear", 30, 0, severity: ComplianceSeverity.Warning),
        };

        var result = await Service(checks).RunAsync(Org);
        var byKey = result.Checks.ToDictionary(x => x.Key);

        Assert.Multiple(() =>
        {
            Assert.That(byKey["warning"].Severity, Is.EqualTo("Warning"));
            Assert.That(byKey["warning"].Status, Is.EqualTo("Attention"));
            Assert.That(byKey["notice"].Severity, Is.EqualTo("Notice"));
            Assert.That(byKey["notice"].Status, Is.EqualTo("Attention"));
            Assert.That(byKey["clear"].Severity, Is.Null);
            Assert.That(byKey["clear"].Status, Is.EqualTo("AllClear"));
            Assert.That(byKey["clear"].Message, Is.Null);
        });
    }

    [Test]
    public async Task FailingCheck_CouldNotRun_AndTheOthersStillRun()
    {
        var after = new FakeCheck("after", 30, 2);
        var checks = new IComplianceCheck[] { new FakeCheck("before", 10, 1), new FakeCheck("broken", 20, 0, fails: true), after };

        var result = await Service(checks).RunAsync(Org);
        var broken = result.Checks.Single(x => x.Key == "broken");

        Assert.Multiple(() =>
        {
            Assert.That(result.Checks, Has.Count.EqualTo(3));
            Assert.That(broken.Count, Is.Null);
            Assert.That(broken.CountText, Is.Null);
            Assert.That(broken.Severity, Is.Null);
            Assert.That(broken.Status, Is.EqualTo("CouldNotRun"));
            Assert.That(broken.Message, Is.EqualTo(ComplianceMessages.CouldNotRun));
            Assert.That(broken.Title, Is.EqualTo("Title of broken"), "the words come from Describe");
            Assert.That(after.Runs, Is.EqualTo(1));
            Assert.That(result.Checks.Single(x => x.Key == "after").Count, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task FailingCheck_IsLoggedWithTheKeyTypeAndMessage_NotTheExceptionObject()
    {
        var logger = new RecordingLogger();

        await Service([new FakeCheck("broken", 10, 0, fails: true)], logger: logger).RunAsync(Org);

        Assert.That(logger.Entries, Has.Count.EqualTo(1));
        var (message, exception) = logger.Entries[0];
        Assert.Multiple(() =>
        {
            Assert.That(exception, Is.Null, "the exception object is not logged");
            Assert.That(message, Is.EqualTo("Compliance check broken could not run: InvalidOperationException: The check failed."));
        });
    }

    [Test]
    public void Cancellation_IsNotCaught()
    {
        var checks = new IComplianceCheck[] { new FakeCheck("cancelled", 10, 0, cancels: true) };

        Assert.ThrowsAsync<OperationCanceledException>(() => Service(checks).RunAsync(Org));
    }

    [Test]
    public async Task NewCheck_AppearsInItsSortPosition_WithNoOtherChange()
    {
        var checks = new IComplianceCheck[] { new FakeCheck("first", 10, 0), new FakeCheck("third", 30, 0), new FakeCheck("new-one", 15, 4) };

        var result = await Service(checks).RunAsync(Org);

        Assert.That(result.Checks.Select(x => x.Key), Is.EqualTo(new[] { "first", "new-one", "third" }));
        Assert.That(result.Checks[1].CountText, Is.EqualTo("4 things"));
    }

    [TestCase(1, "employee", "employees", "1 employee")]
    [TestCase(0, "employee", "employees", "0 employees")]
    [TestCase(3, "document", "documents", "3 documents")]
    [TestCase(1, "document", "documents", "1 document")]
    [TestCase(2, "leave type", "leave types", "2 leave types")]
    [TestCase(1, "leave type", "leave types", "1 leave type")]
    [TestCase(1, "leave request", "leave requests", "1 leave request")]
    [TestCase(4, "leave request", "leave requests", "4 leave requests")]
    [TestCase(1, "task", "tasks", "1 task")]
    [TestCase(5, "task", "tasks", "5 tasks")]
    [TestCase(1, "pair", "pairs", "1 pair")]
    [TestCase(2, "pair", "pairs", "2 pairs")]
    [TestCase(1, "person", "people", "1 person")]
    [TestCase(0, "person", "people", "0 people")]
    public void CountText_SingularAndPlural(int count, string singular, string plural, string expected)
        => Assert.That(ComplianceText.Count(count, singular, plural), Is.EqualTo(expected));

    private sealed class RecordingLogger : Microsoft.Extensions.Logging.ILogger<ComplianceHealthService>
    {
        public List<(string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(
            Microsoft.Extensions.Logging.LogLevel logLevel,
            Microsoft.Extensions.Logging.EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
            => Entries.Add((formatter(state, exception), exception));
    }

    /// <summary>A check that returns a fixed count and records how it was run.</summary>
    private sealed class FakeCheck : IComplianceCheck
    {
        private static int _running;
        private readonly int _count;
        private readonly bool _fails;
        private readonly bool _cancels;
        private readonly List<string>? _log;

        public FakeCheck(
            string key,
            int sortOrder,
            int count,
            List<string>? log = null,
            ComplianceSeverity severity = ComplianceSeverity.Notice,
            bool fails = false,
            bool cancels = false)
        {
            Key = key;
            SortOrder = sortOrder;
            Severity = severity;
            _count = count;
            _log = log;
            _fails = fails;
            _cancels = cancels;
        }

        public string Key { get; }

        public int SortOrder { get; }

        public ComplianceSeverity Severity { get; }

        public string Area => "People";

        public int Runs { get; private set; }

        public DateTime? SeenNow { get; private set; }

        public int MaxConcurrent { get; private set; }

        public ComplianceCheckText Describe(ComplianceCheckContext context)
            => new($"Title of {Key}", "Why it matters.", "/somewhere", "Open it");

        public async Task<ComplianceCheckOutcome> RunAsync(ComplianceCheckContext context, CancellationToken cancellationToken)
        {
            var running = Interlocked.Increment(ref _running);
            MaxConcurrent = Math.Max(MaxConcurrent, running);
            try
            {
                Runs++;
                SeenNow = context.NowUtc;
                _log?.Add(Key);
                await Task.Yield();
                if (_cancels)
                    throw new OperationCanceledException();
                if (_fails)
                    throw new InvalidOperationException("The check failed.");
                return new ComplianceCheckOutcome(_count, ComplianceText.Count(_count, "thing", "things"), Describe(context));
            }
            finally
            {
                Interlocked.Decrement(ref _running);
            }
        }
    }
}
