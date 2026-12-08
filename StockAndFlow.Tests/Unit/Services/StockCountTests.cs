using StockAndFlow.Platform;
using StockAndFlow.Tests.TestUtilities;

namespace StockAndFlow.Tests.Unit.Services;

/// <summary>
/// Stock count mode: entries are kept until the count is applied, applying corrects only
/// what was counted and leaves a record, and a count survives closing the app.
/// </summary>
public class StockCountTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 3, 9, 0, 0);

    private readonly string _directory;
    private readonly IPathProvider _paths;
    private readonly InMemoryDataService _data;
    private readonly InventoryService _inventory;
    private readonly InventoryAdjustmentService _adjustments;
    private readonly StockCountService _counts;

    public StockCountTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"sf-count-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
        _paths = Substitute.For<IPathProvider>();
        _paths.DataDirectory.Returns(_directory);

        _data = new InMemoryDataService();
        _data.InitializeAsync().Wait();
        _inventory = new InventoryService(_data);
        _adjustments = new InventoryAdjustmentService(_data, _inventory);
        _counts = NewService();
    }

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); }
        catch { /* best effort */ }
    }

    /// <summary>A second service over the same folder, as after restarting the app.</summary>
    private StockCountService NewService() => new(_data, _inventory, _adjustments, _paths);

    private string SessionFile => Path.Combine(_directory, StockCountService.SessionFileName);

    private async Task<InventoryItem> ItemAsync(string name, decimal quantity, decimal cost = 4m,
        string? category = "Candles", string? sku = null, string unit = "each")
    {
        var item = TestDataBuilder.CreateInventoryItem(name: name, cost: cost, quantity: quantity,
            category: category, sku: sku, unitOfMeasure: unit);
        await _data.SaveAsync(item);
        return item;
    }

    private async Task<decimal> QuantityAsync(InventoryItem item) =>
        (await _data.GetByIdAsync<InventoryItem>(item.Id))!.QuantityOnHand;

    // ---- Building the count ----

    [Fact]
    public async Task Build_WithNothingCounted_ListsEveryItemAsUncounted()
    {
        await ItemAsync("Lavender candle", 12);
        await ItemAsync("Vanilla candle", 3);

        var review = await _counts.BuildAsync();

        review.TotalItems.Should().Be(2);
        review.CountedItems.Should().Be(0);
        review.InProgress.Should().BeFalse();
        review.StartedAt.Should().BeNull();
        review.Differences.Should().BeEmpty();
    }

    [Fact]
    public async Task Build_OrdersByCategoryThenName_WithUncategorisedLast()
    {
        await ItemAsync("Wick", 50, category: "Supplies");
        await ItemAsync("Mystery box", 1, category: "");
        await ItemAsync("Vanilla candle", 3, category: "Candles");
        await ItemAsync("Lavender candle", 12, category: "Candles");

        var review = await _counts.BuildAsync();

        review.Rows.Select(r => r.Item.Name).Should()
            .ContainInOrder("Lavender candle", "Vanilla candle", "Wick", "Mystery box");
    }

    [Fact]
    public async Task Build_LeavesOutDeletedItems()
    {
        var gone = await ItemAsync("Discontinued", 5);
        await ItemAsync("Lavender candle", 12);
        await _inventory.DeleteItemAsync(gone.Id);

        var review = await _counts.BuildAsync();

        review.Rows.Should().ContainSingle().Which.Item.Name.Should().Be("Lavender candle");
    }

    // ---- Entering counts ----

    [Fact]
    public async Task SetCount_RecordsTheDifferenceAndItsValueAtCost()
    {
        var item = await ItemAsync("Lavender candle", 12, cost: 4m);

        await _counts.SetCountAsync(item, 10, Now);
        var row = (await _counts.BuildAsync()).Rows.Single();

        row.IsCounted.Should().BeTrue();
        row.Expected.Should().Be(12);
        row.Counted.Should().Be(10);
        row.Difference.Should().Be(-2);
        row.ValueDifference.Should().Be(-8m);
        row.DifferenceDisplay.Should().Be("-2");
    }

    [Fact]
    public async Task SetCount_DoesNotTouchStockUntilApplied()
    {
        var item = await ItemAsync("Lavender candle", 12);

        await _counts.SetCountAsync(item, 10, Now);

        (await QuantityAsync(item)).Should().Be(12);
        (await _adjustments.GetAllAdjustmentsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task SetCount_Twice_KeepsOnlyTheLatestEntry()
    {
        var item = await ItemAsync("Lavender candle", 12);

        await _counts.SetCountAsync(item, 10, Now);
        await _counts.SetCountAsync(item, 11, Now.AddMinutes(5));
        var review = await _counts.BuildAsync();

        review.CountedItems.Should().Be(1);
        review.Rows.Single().Counted.Should().Be(11);
        review.StartedAt.Should().Be(Now);
    }

    [Fact]
    public async Task SetCount_BelowZero_IsRefused()
    {
        var item = await ItemAsync("Lavender candle", 12);

        var act = () => _counts.SetCountAsync(item, -1, Now);

        await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    [Fact]
    public async Task SetCount_ToZero_CountsAsAnEntryNotAsUncounted()
    {
        var item = await ItemAsync("Lavender candle", 12);

        await _counts.SetCountAsync(item, 0, Now);
        var row = (await _counts.BuildAsync()).Rows.Single();

        row.IsCounted.Should().BeTrue();
        row.Difference.Should().Be(-12);
    }

    [Fact]
    public async Task AddToCount_BuildsARunningTally()
    {
        var item = await ItemAsync("Lavender candle", 12);

        (await _counts.AddToCountAsync(item, 4, Now)).Should().Be(4);
        (await _counts.AddToCountAsync(item, 6, Now)).Should().Be(10);

        var row = (await _counts.BuildAsync()).Rows.Single();
        row.Counted.Should().Be(10);
        row.Expected.Should().Be(12);
    }

    [Fact]
    public async Task AddToCount_ZeroOrLess_IsRefused()
    {
        var item = await ItemAsync("Lavender candle", 12);

        var act = () => _counts.AddToCountAsync(item, 0, Now);

        await act.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    [Fact]
    public async Task ClearCount_MakesTheItemUncountedAgain()
    {
        var item = await ItemAsync("Lavender candle", 12);
        await _counts.SetCountAsync(item, 10, Now);

        await _counts.ClearCountAsync(item.Id);

        (await _counts.BuildAsync()).CountedItems.Should().Be(0);
        File.Exists(SessionFile).Should().BeFalse("an empty count leaves nothing behind");
    }

    [Fact]
    public async Task Review_TotalsShortagesAndSurplusesSeparately()
    {
        var shortA = await ItemAsync("Lavender candle", 12, cost: 4m);
        var shortB = await ItemAsync("Vanilla candle", 5, cost: 3m);
        var over = await ItemAsync("Wick", 50, cost: 0.10m);
        var same = await ItemAsync("Jar", 20, cost: 1m);
        await ItemAsync("Label", 100, cost: 0.05m);

        await _counts.SetCountAsync(shortA, 10, Now);
        await _counts.SetCountAsync(shortB, 4, Now);
        await _counts.SetCountAsync(over, 60, Now);
        await _counts.SetCountAsync(same, 20, Now);
        var review = await _counts.BuildAsync();

        review.TotalItems.Should().Be(5);
        review.CountedItems.Should().Be(4);
        review.MatchingItems.Should().Be(1);
        review.Differences.Should().HaveCount(3);
        review.ShortageValue.Should().Be(11m);
        review.SurplusValue.Should().Be(1m);
    }

    // ---- Applying ----

    [Fact]
    public async Task Apply_SetsCountedItemsAndLeavesTheRestAlone()
    {
        var counted = await ItemAsync("Lavender candle", 12);
        var uncounted = await ItemAsync("Vanilla candle", 5);
        await _counts.SetCountAsync(counted, 10, Now);

        var result = await _counts.ApplyAsync(Now.AddHours(1));

        (await QuantityAsync(counted)).Should().Be(10);
        (await QuantityAsync(uncounted)).Should().Be(5);
        result.ItemsCounted.Should().Be(1);
        result.ItemsAdjusted.Should().Be(1);
    }

    [Fact]
    public async Task Apply_SavesEachDifferenceAsACorrection()
    {
        var item = await ItemAsync("Lavender candle", 12, cost: 4m);
        await _counts.SetCountAsync(item, 10, Now);

        await _counts.ApplyAsync(Now.AddHours(1));

        var adjustment = (await _adjustments.GetAllAdjustmentsAsync()).Should().ContainSingle().Subject;
        adjustment.InventoryItemId.Should().Be(item.Id);
        adjustment.InventoryItemName.Should().Be("Lavender candle");
        adjustment.Reason.Should().Be(AdjustmentReason.Correction);
        adjustment.QuantityChange.Should().Be(-2);
        adjustment.CostPerUnit.Should().Be(4m);
        adjustment.AdjustmentDate.Should().Be(Now.AddHours(1));
        adjustment.IsLoss.Should().BeTrue();
        adjustment.TotalCost.Should().Be(8m);
        adjustment.Notes.Should().Be("Stock count: counted 10, expected 12.");
    }

    [Fact]
    public async Task Apply_WhenEverythingMatches_SavesNoAdjustments()
    {
        var item = await ItemAsync("Lavender candle", 12);
        await _counts.SetCountAsync(item, 12, Now);

        var result = await _counts.ApplyAsync(Now);

        result.ItemsCounted.Should().Be(1);
        result.ItemsAdjusted.Should().Be(0);
        (await _adjustments.GetAllAdjustmentsAsync()).Should().BeEmpty();
        (await QuantityAsync(item)).Should().Be(12);
    }

    [Fact]
    public async Task Apply_KeepsASaleRecordedAfterTheItemWasCounted()
    {
        var item = await ItemAsync("Lavender candle", 12);
        await _counts.SetCountAsync(item, 10, Now);

        // Three sell between counting and applying.
        await _inventory.AdjustQuantityAsync(item.Id, -3);
        await _counts.ApplyAsync(Now.AddHours(2));

        (await QuantityAsync(item)).Should().Be(7, "the count found 2 missing; the 3 sold afterwards still left the shelf");
    }

    [Fact]
    public async Task Apply_EndsTheCount()
    {
        var item = await ItemAsync("Lavender candle", 12);
        await _counts.SetCountAsync(item, 10, Now);

        await _counts.ApplyAsync(Now);

        (await _counts.BuildAsync()).InProgress.Should().BeFalse();
        File.Exists(SessionFile).Should().BeFalse();

        // Applying again must not correct the item a second time.
        await _counts.ApplyAsync(Now);
        (await QuantityAsync(item)).Should().Be(10);
    }

    [Fact]
    public async Task Apply_SkipsAnItemDeletedDuringTheCount()
    {
        var kept = await ItemAsync("Lavender candle", 12);
        var gone = await ItemAsync("Discontinued", 5);
        await _counts.SetCountAsync(kept, 10, Now);
        await _counts.SetCountAsync(gone, 1, Now);
        await _inventory.DeleteItemAsync(gone.Id);

        var result = await _counts.ApplyAsync(Now);

        result.ItemsAdjusted.Should().Be(1);
        (await _adjustments.GetAllAdjustmentsAsync()).Should().ContainSingle()
            .Which.InventoryItemId.Should().Be(kept.Id);
    }

    [Fact]
    public async Task Apply_TellsListenersOnce()
    {
        var a = await ItemAsync("Lavender candle", 12);
        var b = await ItemAsync("Vanilla candle", 5);
        await _counts.SetCountAsync(a, 10, Now);
        await _counts.SetCountAsync(b, 6, Now);
        var recorded = 0;
        var inventoryChanged = 0;
        _adjustments.AdjustmentRecorded += (_, _) => recorded++;
        _inventory.InventoryChanged += (_, _) => inventoryChanged++;

        await _counts.ApplyAsync(Now);

        recorded.Should().Be(1);
        inventoryChanged.Should().Be(1);
    }

    [Fact]
    public async Task Apply_UsesTheUnitInTheNoteForMeasuredItems()
    {
        var wax = await ItemAsync("Soy wax", 10.5m, unit: "lb");
        await _counts.SetCountAsync(wax, 9.25m, Now);

        await _counts.ApplyAsync(Now);

        (await _adjustments.GetAllAdjustmentsAsync()).Single().Notes
            .Should().Be("Stock count: counted 9.25 lb, expected 10.5 lb.");
        (await QuantityAsync(wax)).Should().Be(9.25m);
    }

    [Fact]
    public async Task RecordAdjustments_WhenOneFails_ChangesNothing()
    {
        var item = await ItemAsync("Lavender candle", 12);
        var good = TestDataBuilder.CreateAdjustment(itemId: item.Id, quantityChange: -2);
        var data = Substitute.For<IDataService>();
        var transaction = Substitute.For<IDataTransaction>();
        data.BeginTransactionAsync().Returns(transaction);
        data.GetByIdAsync<InventoryItem>(item.Id).Returns(item);
        data.SaveAsync(Arg.Any<InventoryItem>()).Returns<Task>(_ => throw new InvalidOperationException("disk full"));
        var service = new InventoryAdjustmentService(data, new InventoryService(data));

        var act = () => service.RecordAdjustmentsAsync(new[] { good });

        await act.Should().ThrowAsync<InvalidOperationException>();
        await transaction.Received(1).RollbackAsync();
        await transaction.DidNotReceive().CommitAsync();
    }

    // ---- Keeping the count between sessions ----

    [Fact]
    public async Task Count_SurvivesRestartingTheApp()
    {
        var item = await ItemAsync("Lavender candle", 12);
        await _counts.SetCountAsync(item, 10, Now);

        var review = await NewService().BuildAsync();

        review.CountedItems.Should().Be(1);
        review.StartedAt.Should().Be(Now);
        review.Rows.Single().Difference.Should().Be(-2);
    }

    [Fact]
    public async Task Count_AfterRestart_KeepsEarlierEntriesWhenMoreAreAdded()
    {
        var first = await ItemAsync("Lavender candle", 12);
        var second = await ItemAsync("Vanilla candle", 5);
        await _counts.SetCountAsync(first, 10, Now);

        // No BuildAsync first: the entry itself must pick up what is on disk.
        var restarted = NewService();
        await restarted.SetCountAsync(second, 5, Now.AddHours(1));

        (await restarted.BuildAsync()).CountedItems.Should().Be(2);
    }

    [Fact]
    public async Task Discard_ThrowsTheCountAwayWithoutChangingStock()
    {
        var item = await ItemAsync("Lavender candle", 12);
        await _counts.SetCountAsync(item, 10, Now);

        await _counts.DiscardAsync();

        (await _counts.BuildAsync()).InProgress.Should().BeFalse();
        (await NewService().BuildAsync()).InProgress.Should().BeFalse();
        (await QuantityAsync(item)).Should().Be(12);
    }

    [Fact]
    public async Task DataReplaced_DropsACountNeverOpenedThisSession()
    {
        var item = await ItemAsync("Lavender candle", 12);
        await _counts.SetCountAsync(item, 10, Now);

        await NewService().NotifyDataReplacedAsync();

        File.Exists(SessionFile).Should().BeFalse();
    }

    [Fact]
    public async Task UnreadableSessionFile_IsTreatedAsNoCount()
    {
        await ItemAsync("Lavender candle", 12);
        await File.WriteAllTextAsync(SessionFile, "{ not json");

        var review = await NewService().BuildAsync();

        review.InProgress.Should().BeFalse();
    }

    // ---- Scanning and sharing ----

    [Fact]
    public async Task FindByCode_MatchesTheSkuIgnoringCaseAndSpaces()
    {
        var item = await ItemAsync("Lavender candle", 12, sku: "LAV-001");
        var items = new[] { item, await ItemAsync("Vanilla candle", 5, sku: "VAN-001") };

        StockCountService.FindByCode(items, " lav-001 ").Should().BeSameAs(item);
        StockCountService.FindByCode(items, "nope").Should().BeNull();
        StockCountService.FindByCode(items, "  ").Should().BeNull();
        StockCountService.FindByCode(items, null).Should().BeNull();
    }

    [Fact]
    public async Task ShareText_ListsDifferencesAndTotals()
    {
        var item = await ItemAsync("Lavender candle", 12, cost: 4m);
        await ItemAsync("Vanilla candle", 5);
        await _counts.SetCountAsync(item, 10, Now);

        var text = StockCountService.ToShareText(await _counts.BuildAsync(), "Glow Co", Now);

        text.Should().Contain("Stock count - Glow Co");
        text.Should().Contain("1 of 2 items counted, 1 with a difference");
        text.Should().Contain("Lavender candle: expected 12, counted 10 (-2,");
        text.Should().Contain("Missing stock at cost:");
    }

    [Fact]
    public async Task ShareText_WithNoDifferences_SaysSo()
    {
        var item = await ItemAsync("Lavender candle", 12);
        await _counts.SetCountAsync(item, 12, Now);

        var text = StockCountService.ToShareText(await _counts.BuildAsync(), null, Now);

        text.Should().StartWith("Stock count");
        text.Should().Contain("Everything counted matches.");
    }
}
