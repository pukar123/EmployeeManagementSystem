using System.Text.Json;
using EMS.Application.DTOs.Leave;
using EMS.Application.Services.Authorization;
using EMS.Application.Services.Leave;
using EMS.Domain.DbModels;
using EMS.Domain.Enums;
using EMS.Domain.Repositories.Interface;
using Microsoft.EntityFrameworkCore;
using MockQueryable;
using Moq;
using Pukar.Shared;

namespace EMS.Application.UnitTests.Leave;

/// <summary>
/// B17 L-U14 to L-U16 (backfill part): the opening-entry backfill (worked examples E14 to E16, AC 33 to 38) and the
/// consistency check (E17, AC 29 and 30). The clock is fixed at 10 December 2026, the backfill date.
/// </summary>
public class LeaveLedgerServiceTests
{
    private const int OrganizationId = 1;
    private const int CurrentUserId = 42;

    private static readonly DateTime BackfillDay = Utc(2026, 12, 10);

    private List<LeaveBalance> _balances = null!;
    private FakeLeaveLedgerRepository _ledger = null!;
    private Mock<ILeaveBalanceRepository> _balanceRepository = null!;

    [SetUp]
    public void SetUp()
    {
        _balances = [];
        _ledger = new FakeLeaveLedgerRepository();
        _balanceRepository = new Mock<ILeaveBalanceRepository>();
        _balanceRepository.Setup(x => x.GetQueryable()).Returns(() => _balances.BuildMock());
        _balanceRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
    }

    private LeaveLedgerService CreateSut()
    {
        var identity = new Mock<IIdentityContext>();
        identity.Setup(x => x.GetCurrent()).Returns(new UserIdentitySnapshot { UserId = CurrentUserId });
        return new LeaveLedgerService(_balanceRepository.Object, _ledger, identity.Object, new FixedTimeProvider(BackfillDay.AddHours(3)));
    }

    // ---------- L-U14: backfill ----------

    [Test]
    public async Task L_U14_E14_RealRun_WritesAnOpeningEqualToTheAvailableAmount()
    {
        var balance = AddBalance(1, opening: 0m, accrued: 14.20m, used: 3m, carry: 5m);

        var result = await CreateSut().BackfillAsync(new LeaveLedgerBackfillRequestModel { DryRun = false });

        var entry = _ledger.Entries.Single();
        var inputs = Inputs(entry);
        Assert.Multiple(() =>
        {
            Assert.That(entry.EntryType, Is.EqualTo(LeaveLedgerEntryType.Opening));
            Assert.That(entry.Amount, Is.EqualTo(16.20m));
            Assert.That(entry.EffectiveDate, Is.EqualTo(BackfillDay), "the backfill date");
            Assert.That(entry.Source, Is.EqualTo(LeaveLedgerSource.Backfill));
            Assert.That(entry.LeaveBalance, Is.SameAs(balance));
            Assert.That(entry.LeaveBalanceId, Is.EqualTo(1));
            Assert.That(entry.LeaveRequestId, Is.Null);
            Assert.That(entry.LeaveAccrualRunId, Is.Null);
            Assert.That(entry.RecordedByUserId, Is.EqualTo(CurrentUserId));
            Assert.That(entry.Note, Is.Null);
            Assert.That(inputs.GetProperty("openingBalance").GetDecimal(), Is.EqualTo(0m));
            Assert.That(inputs.GetProperty("accruedAmount").GetDecimal(), Is.EqualTo(14.20m));
            Assert.That(inputs.GetProperty("usedAmount").GetDecimal(), Is.EqualTo(3m));
            Assert.That(inputs.GetProperty("carryForwardAmount").GetDecimal(), Is.EqualTo(5m));
            Assert.That(inputs.GetProperty("existingLedgerTotal").GetDecimal(), Is.EqualTo(0m));
            Assert.That(inputs.GetProperty("looksDoubledFromOldReset").GetBoolean(), Is.False);

            Assert.That(result.DryRun, Is.False);
            Assert.That(result.BalancesExamined, Is.EqualTo(1));
            Assert.That(result.OpeningEntriesCreated, Is.EqualTo(1));
            Assert.That(result.ConsistencyAfter, Is.Not.Null);
            Assert.That(result.ConsistencyAfter!.BalancesWithDifference, Is.EqualTo(0));
            Assert.That(result.ConsistencyAfter.BalancesMatching, Is.EqualTo(1));
        });
        _balanceRepository.Verify(x => x.Update(balance), Times.Once);
        _balanceRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task L_U14_DryRun_CountsButWritesNothing()
    {
        AddBalance(1, opening: 0m, accrued: 14.20m, used: 3m, carry: 5m);
        AddBalance(2, opening: 0m, accrued: 0m, used: 0m, carry: 0m);

        var result = await CreateSut().BackfillAsync(new LeaveLedgerBackfillRequestModel());

        Assert.Multiple(() =>
        {
            Assert.That(result.DryRun, Is.True, "dry run is the default");
            Assert.That(result.OpeningEntriesCreated, Is.EqualTo(2), "would create, zero balance included");
            Assert.That(result.ConsistencyAfter, Is.Null);
            Assert.That(_ledger.Entries, Is.Empty);
        });
        _balanceRepository.Verify(x => x.Update(It.IsAny<LeaveBalance>()), Times.Never);
        _balanceRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Test]
    public async Task L_U14_SecondRun_CreatesNothing()
    {
        AddBalance(1, opening: 0m, accrued: 14.20m, used: 3m, carry: 5m);
        AddBalance(2, opening: 0m, accrued: 0m, used: 0m, carry: 0m);
        var sut = CreateSut();

        var first = await sut.BackfillAsync(new LeaveLedgerBackfillRequestModel { DryRun = false });
        var second = await sut.BackfillAsync(new LeaveLedgerBackfillRequestModel { DryRun = false });

        Assert.Multiple(() =>
        {
            Assert.That(first.OpeningEntriesCreated, Is.EqualTo(2));
            Assert.That(_ledger.Entries.Single(x => x.LeaveBalanceId == 2).Amount, Is.EqualTo(0m), "a zero opening");
            Assert.That(second.OpeningEntriesCreated, Is.EqualTo(0));
            Assert.That(second.AlreadyHadOpening, Is.EqualTo(2));
            Assert.That(_ledger.Entries, Has.Count.EqualTo(2));
        });
        _balanceRepository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once, "the repeat saves nothing");
    }

    [Test]
    public async Task L_U14_E15_EntriesWrittenBeforeTheBackfill_AreNotCountedTwice()
    {
        // Stored 14.20 after a Taken −2.00 dated 8 December, written between deploy and backfill.
        AddBalance(1, opening: 0m, accrued: 14.20m, used: 5m, carry: 5m);
        AddEntry(1, LeaveLedgerEntryType.Taken, -2m, Utc(2026, 12, 8));

        await CreateSut().BackfillAsync(new LeaveLedgerBackfillRequestModel { DryRun = false });

        var opening = _ledger.Entries.Single(x => x.EntryType == LeaveLedgerEntryType.Opening);
        Assert.Multiple(() =>
        {
            Assert.That(opening.Amount, Is.EqualTo(16.20m));
            Assert.That(opening.EffectiveDate, Is.EqualTo(Utc(2026, 12, 8)), "no later than the Taken entry");
            Assert.That(Inputs(opening).GetProperty("existingLedgerTotal").GetDecimal(), Is.EqualTo(-2m));
            Assert.That(_ledger.Entries.Sum(x => x.Amount), Is.EqualTo(14.20m));
        });
    }

    [Test]
    public async Task L_U14_E16_ADoubledLookingBalance_IsSkippedAndListed_ThenAcceptedById()
    {
        AddBalance(5, opening: 10m, accrued: 4m, used: 1m, carry: 10m);

        var skipped = await CreateSut().BackfillAsync(new LeaveLedgerBackfillRequestModel { DryRun = false });

        var flagged = skipped.FlaggedSkipped.Single();
        Assert.Multiple(() =>
        {
            Assert.That(_ledger.Entries, Is.Empty);
            Assert.That(skipped.OpeningEntriesCreated, Is.EqualTo(0));
            Assert.That(flagged.BalanceId, Is.EqualTo(5));
            Assert.That(flagged.EmployeeNumber, Is.EqualTo("EMP-105"));
            Assert.That(flagged.EmployeeName, Is.EqualTo("Pat Person"));
            Assert.That(flagged.LeaveTypeName, Is.EqualTo("Annual"));
            Assert.That(flagged.OpeningBalance, Is.EqualTo(10m));
            Assert.That(flagged.CarryForwardAmount, Is.EqualTo(10m));
            Assert.That(flagged.AvailableNow, Is.EqualTo(23m));
            Assert.That(flagged.AvailableIfCorrected, Is.EqualTo(13m));
            Assert.That(skipped.ConsistencyAfter!.BalancesWithDifference, Is.EqualTo(1), "still listed until decided");
        });

        var accepted = await CreateSut().BackfillAsync(new LeaveLedgerBackfillRequestModel
        {
            DryRun = false,
            AcceptFlaggedBalanceIds = [5],
        });

        var entry = _ledger.Entries.Single();
        Assert.Multiple(() =>
        {
            Assert.That(accepted.FlaggedAccepted.Single().BalanceId, Is.EqualTo(5));
            Assert.That(accepted.FlaggedSkipped, Is.Empty);
            Assert.That(entry.Amount, Is.EqualTo(23m));
            Assert.That(entry.Note, Is.EqualTo("Reviewed: matched the old year-reset doubling pattern and accepted as correct."));
            Assert.That(Inputs(entry).GetProperty("looksDoubledFromOldReset").GetBoolean(), Is.True);
            Assert.That(accepted.ConsistencyAfter!.BalancesWithDifference, Is.EqualTo(0));
        });
    }

    [Test]
    public async Task L_U14_E16_AfterTheCorrection_TheRerunWritesTheCorrectedOpening()
    {
        var balance = AddBalance(5, opening: 10m, accrued: 4m, used: 1m, carry: 10m);
        await CreateSut().BackfillAsync(new LeaveLedgerBackfillRequestModel { DryRun = false });
        balance.OpeningBalance = 0m; // The CEO's correction (leave-year-reset-correction.md §3).

        await CreateSut().BackfillAsync(new LeaveLedgerBackfillRequestModel { DryRun = false });

        Assert.That(_ledger.Entries.Single().Amount, Is.EqualTo(13m));
    }

    [Test]
    public async Task L_U14_ABalanceCreatedUnderTheLedger_NeedsNoOpening()
    {
        AddBalance(1, opening: 0m, accrued: 1.67m, used: 0m, carry: 0m);
        AddEntry(1, LeaveLedgerEntryType.Accrual, 1.67m, Utc(2026, 11, 30));

        var result = await CreateSut().BackfillAsync(new LeaveLedgerBackfillRequestModel { DryRun = false });

        Assert.Multiple(() =>
        {
            Assert.That(result.NotNeeded, Is.EqualTo(1));
            Assert.That(result.OpeningEntriesCreated, Is.EqualTo(0));
            Assert.That(_ledger.Entries, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task L_U14_OneOrganisation_OnlyTouchesItsBalances()
    {
        AddBalance(1, opening: 0m, accrued: 3m, used: 0m, carry: 0m);
        AddBalance(2, opening: 0m, accrued: 3m, used: 0m, carry: 0m, organizationId: 2);

        var result = await CreateSut().BackfillAsync(new LeaveLedgerBackfillRequestModel { OrganizationId = 2, DryRun = false });

        Assert.Multiple(() =>
        {
            Assert.That(result.BalancesExamined, Is.EqualTo(1));
            Assert.That(_ledger.Entries.Single().LeaveBalanceId, Is.EqualTo(2));
        });
    }

    // ---------- L-U15: consistency ----------

    [Test]
    public async Task L_U15_ReportsDifferencesAndMissingOpenings_AndCountsMatchingBalances()
    {
        AddBalance(1, opening: 0m, accrued: 13m, used: 0m, carry: 0m);          // E17: stored 13.00, entries 12.50
        AddEntry(1, LeaveLedgerEntryType.Opening, 12.50m, Utc(2026, 12, 1));
        AddBalance(2, opening: 8m, accrued: 0m, used: 0m, carry: 0m);           // pre-ledger, no entries
        AddBalance(3, opening: 0m, accrued: 0m, used: 0m, carry: 0m);           // stored 0, no entries: matches
        AddBalance(4, opening: 0m, accrued: 5m, used: 2m, carry: 0m);           // matches
        AddEntry(4, LeaveLedgerEntryType.Opening, 5m, Utc(2026, 12, 1));
        AddEntry(4, LeaveLedgerEntryType.Taken, -2m, Utc(2026, 12, 2));

        var report = await CreateSut().CheckConsistencyAsync(null);

        var difference = report.Items.Single(x => x.BalanceId == 1);
        var noOpening = report.Items.Single(x => x.BalanceId == 2);
        Assert.Multiple(() =>
        {
            Assert.That(report.BalancesChecked, Is.EqualTo(4));
            Assert.That(report.BalancesMatching, Is.EqualTo(2));
            Assert.That(report.BalancesWithDifference, Is.EqualTo(2));
            Assert.That(report.ItemsTruncated, Is.False);
            Assert.That(report.CheckedAtUtc, Is.EqualTo(BackfillDay.AddHours(3)));

            Assert.That(difference.StoredBalance, Is.EqualTo(13m));
            Assert.That(difference.LedgerTotal, Is.EqualTo(12.50m));
            Assert.That(difference.Difference, Is.EqualTo(0.50m));
            Assert.That(difference.HasOpeningEntry, Is.True);
            Assert.That(difference.Problem, Is.EqualTo("Difference"));
            Assert.That(difference.EmployeeNumber, Is.EqualTo("EMP-101"));
            Assert.That(difference.LeaveTypeName, Is.EqualTo("Annual"));

            Assert.That(noOpening.StoredBalance, Is.EqualTo(8m));
            Assert.That(noOpening.LedgerTotal, Is.EqualTo(0m));
            Assert.That(noOpening.Problem, Is.EqualTo("NoOpeningEntry"));
            Assert.That(noOpening.HasOpeningEntry, Is.False);
        });
    }

    [Test]
    public async Task L_U15_MoreThan500Differences_AreTruncated()
    {
        for (var id = 1; id <= 501; id++)
            AddBalance(id, opening: 1m, accrued: 0m, used: 0m, carry: 0m);

        var report = await CreateSut().CheckConsistencyAsync(OrganizationId);

        Assert.Multiple(() =>
        {
            Assert.That(report.BalancesWithDifference, Is.EqualTo(501));
            Assert.That(report.ItemsTruncated, Is.True);
            Assert.That(report.Items, Has.Count.EqualTo(500));
        });
    }

    [Test]
    public void L_U15_AnInvalidOrganisationId_Is400()
    {
        var ex = Assert.ThrowsAsync<BusinessRuleException>(() => CreateSut().CheckConsistencyAsync(0));

        Assert.That(ex!.Message, Is.EqualTo(LeaveLedgerMessages.InvalidOrganizationId));
    }

    // ---------- L-U16: the backfill's exception mapping ----------

    [Test]
    public void L_U16_BackfillSave_ConcurrencyClash_IsBackfillConflict()
    {
        AddBalance(1, opening: 0m, accrued: 3m, used: 0m, carry: 0m);
        _balanceRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateConcurrencyException("Row version mismatch."));

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() =>
            CreateSut().BackfillAsync(new LeaveLedgerBackfillRequestModel { DryRun = false }));

        Assert.That(ex!.Message, Is.EqualTo(LeaveLedgerMessages.BackfillConflict));
        Assert.That(LeaveLedgerMessages.IsConflict(ex.Message), Is.True);
    }

    [Test]
    public void L_U16_BackfillSave_OpeningIndexViolation_IsBackfillConflict()
    {
        AddBalance(1, opening: 0m, accrued: 3m, used: 0m, carry: 0m);
        _balanceRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DbUpdateException(
                "An error occurred while saving the entity changes.",
                new InvalidOperationException(
                    "Cannot insert duplicate key row in object 'org.LeaveLedgerEntries' with unique index 'UX_LeaveLedgerEntries_Opening'.")));

        var ex = Assert.ThrowsAsync<BusinessRuleException>(() =>
            CreateSut().BackfillAsync(new LeaveLedgerBackfillRequestModel { DryRun = false }));

        Assert.That(ex!.Message, Is.EqualTo(LeaveLedgerMessages.BackfillConflict));
    }

    [Test]
    public void L_U16_BackfillSave_UnknownDbUpdateException_IsNotMapped()
    {
        AddBalance(1, opening: 0m, accrued: 3m, used: 0m, carry: 0m);
        var original = new DbUpdateException(
            "An error occurred while saving the entity changes.",
            new InvalidOperationException("The INSERT statement conflicted with the CHECK constraint \"CK_LeaveLedgerEntries_Cause\"."));
        _balanceRepository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(original);

        var ex = Assert.ThrowsAsync<DbUpdateException>(() =>
            CreateSut().BackfillAsync(new LeaveLedgerBackfillRequestModel { DryRun = false }));

        Assert.That(ex, Is.SameAs(original));
    }

    // ---------- Helpers ----------

    private static DateTime Utc(int year, int month, int day) => new(year, month, day, 0, 0, 0, DateTimeKind.Utc);

    private static JsonElement Inputs(LeaveLedgerEntry entry)
    {
        using var document = JsonDocument.Parse(entry.InputsJson!);
        return document.RootElement.Clone();
    }

    private LeaveBalance AddBalance(
        int id, decimal opening, decimal accrued, decimal used, decimal carry, int organizationId = OrganizationId)
    {
        var employeeId = 100 + id;
        var balance = new LeaveBalance
        {
            Id = id,
            OrganizationId = organizationId,
            EmployeeId = employeeId,
            LeaveTypeId = 3,
            OpeningBalance = opening,
            AccruedAmount = accrued,
            UsedAmount = used,
            CarryForwardAmount = carry,
            BalanceAsOfUtc = Utc(2026, 11, 30),
            Employee = new Employee
            {
                Id = employeeId,
                OrganizationId = organizationId,
                EmployeeNumber = $"EMP-{employeeId}",
                FirstName = "Pat",
                LastName = "Person",
            },
            LeaveType = new LeaveType { Id = 3, OrganizationId = organizationId, Name = "Annual" },
        };
        _balances.Add(balance);
        return balance;
    }

    private void AddEntry(int balanceId, LeaveLedgerEntryType type, decimal amount, DateTime effectiveDate)
    {
        var balance = _balances.Single(x => x.Id == balanceId);
        _ledger.Entries.Add(new LeaveLedgerEntry
        {
            Id = _ledger.Entries.Count + 1,
            OrganizationId = balance.OrganizationId,
            LeaveBalanceId = balanceId,
            EmployeeId = balance.EmployeeId,
            LeaveTypeId = balance.LeaveTypeId,
            EntryType = type,
            Amount = amount,
            EffectiveDate = effectiveDate,
            Source = type == LeaveLedgerEntryType.Opening ? LeaveLedgerSource.Backfill : LeaveLedgerSource.Approval,
        });
    }
}
