using StockAndFlow.Tests.TestUtilities;

namespace StockAndFlow.Tests.Unit.Services;

/// <summary>
/// The reorder list and the restock reminder: which items are on it, how much to buy, how
/// they are grouped into orders, and when a notification is worth sending.
/// </summary>
public class ReorderTests
{
    private static readonly DateTime Now = new(2026, 12, 1, 14, 30, 0);

    private readonly InMemoryDataService _data;
    private readonly ReorderService _reorder;

    public ReorderTests()
    {
        _data = new InMemoryDataService();
        _data.InitializeAsync().Wait();
        _reorder = new ReorderService(_data);
    }

    private async Task<InventoryItem> SeedAsync(string name, decimal quantity, decimal alert,
        string? supplier = "Acme", decimal cost = 2m, string unit = "each", bool sellable = true)
    {
        var item = TestDataBuilder.CreateInventoryItem(name, cost: cost, quantity: quantity,
            minimumStockLevel: alert, unitOfMeasure: unit);
        item.Supplier = supplier;
        item.IsSellable = sellable;
        await _data.SaveAsync(item);
        return item;
    }

    private Task SellAsync(InventoryItem item, decimal quantity, int daysAgo) =>
        _data.SaveAsync(TestDataBuilder.CreateSale(item.Id, item.Name, quantity, saleDate: Now.AddDays(-daysAgo)));

    // ---- What is on the list --------------------------------------------------------

    [Fact]
    public async Task List_IncludesItemsAtOrBelowTheirAlertLevel_AndNothingElse()
    {
        await SeedAsync("Plenty", quantity: 20, alert: 5);
        await SeedAsync("At level", quantity: 5, alert: 5);
        await SeedAsync("Below", quantity: 2, alert: 5);
        await SeedAsync("Sold out", quantity: 0, alert: 5);

        var list = await _reorder.BuildAsync(Now);

        list.Lines.Select(l => l.Name).Should().BeEquivalentTo("At level", "Below", "Sold out");
    }

    [Fact]
    public async Task List_KeepsSoldOutItemsWithNoAlertLevelApart()
    {
        // An alert level of 0 is the user saying "don't remind me" — a one-off piece that
        // sold must not sit on the shopping list forever.
        await SeedAsync("One-off vase", quantity: 0, alert: 0);
        await SeedAsync("Candle", quantity: 1, alert: 4);

        var list = await _reorder.BuildAsync(Now);

        list.Lines.Select(l => l.Name).Should().Equal("Candle");
        list.SoldOutWithoutAlert.Select(i => i.Name).Should().Equal("One-off vase");
    }

    [Fact]
    public async Task List_IgnoresDeletedItems()
    {
        var item = await SeedAsync("Gone", quantity: 0, alert: 5);
        item.IsDeleted = true;
        await _data.SaveAsync(item);

        (await _reorder.BuildAsync(Now)).IsEmpty.Should().BeTrue();
    }

    // ---- How much to buy ------------------------------------------------------------

    [Fact]
    public void Suggestion_BringsStockBackToTwiceTheAlertLevel()
    {
        var item = TestDataBuilder.CreateInventoryItem(quantity: 3, minimumStockLevel: 5);

        ReorderService.SuggestQuantity(item, usedRecently: 0).Should().Be(7); // 10 - 3
    }

    [Fact]
    public void Suggestion_CoversRecentSalesWhenTheyOutrunTheAlertLevel()
    {
        var item = TestDataBuilder.CreateInventoryItem(quantity: 3, minimumStockLevel: 5);

        ReorderService.SuggestQuantity(item, usedRecently: 40).Should().Be(37);
    }

    [Fact]
    public void Suggestion_RoundsCountedItemsUp_ButNotMeasuredOnes()
    {
        var counted = TestDataBuilder.CreateInventoryItem(quantity: 0.5m, minimumStockLevel: 2);
        var measured = TestDataBuilder.CreateInventoryItem(quantity: 0.5m, minimumStockLevel: 2, unitOfMeasure: "lb");

        ReorderService.SuggestQuantity(counted, 0).Should().Be(4);      // 3.5 → 4 whole units
        ReorderService.SuggestQuantity(measured, 0).Should().Be(3.5m);
    }

    [Fact]
    public void Suggestion_MakesUpANegativeCount()
    {
        var item = TestDataBuilder.CreateInventoryItem(quantity: -2, minimumStockLevel: 5);

        ReorderService.SuggestQuantity(item, 0).Should().Be(12);
    }

    [Fact]
    public async Task Usage_CountsOnlySalesInsideTheLookBackWindow()
    {
        var item = await SeedAsync("Mug", quantity: 1, alert: 3);
        await SellAsync(item, 4, daysAgo: 5);
        await SellAsync(item, 6, daysAgo: 29);
        await SellAsync(item, 50, daysAgo: 45);

        var line = (await _reorder.BuildAsync(Now)).Lines.Single();

        line.UsedRecently.Should().Be(10);
        line.SuggestedQuantity.Should().Be(9); // max(6, 10) - 1
    }

    [Fact]
    public async Task Usage_IncludesMaterialsConsumedByFinishedGoodsThatSold()
    {
        // A maker reorders wax, not candles: the wax never appears on a sale itself.
        var candle = await SeedAsync("Candle", quantity: 50, alert: 5);
        var wax = await SeedAsync("Wax", quantity: 10, alert: 16, unit: "oz", sellable: false);
        await _data.SaveAsync(new BomComponent { ParentItemId = candle.Id, ComponentItemId = wax.Id, QuantityPerUnit = 8 });
        await SellAsync(candle, 6, daysAgo: 3);

        var line = (await _reorder.BuildAsync(Now)).Lines.Single();

        line.Name.Should().Be("Wax");
        line.UsedRecently.Should().Be(48);       // 6 candles × 8 oz
        line.SuggestedQuantity.Should().Be(38);  // max(32, 48) - 10
        line.UsageDisplay.Should().Contain("used");
    }

    // ---- Grouping into orders -------------------------------------------------------

    [Fact]
    public async Task Groups_AreOnePerSupplier_WithUnsetSuppliersLast()
    {
        await SeedAsync("Wick", 0, 5, supplier: "candle supply co");
        await SeedAsync("Jar", 1, 5, supplier: "Candle Supply Co ");
        await SeedAsync("Label", 1, 5, supplier: "Avery");
        await SeedAsync("Ribbon", 1, 5, supplier: null);

        var list = await _reorder.BuildAsync(Now);

        list.Groups.Select(g => g.Title).Should().Equal("Avery", "candle supply co", ReorderService.NoSupplier);
        list.Groups[1].Lines.Select(l => l.Name).Should().Equal("Wick", "Jar"); // sold out first
    }

    [Fact]
    public async Task Groups_PutThingsTheUserMakesInTheirOwnGroup()
    {
        var candle = await SeedAsync("Candle", quantity: 1, alert: 5, supplier: "Acme");
        var wax = await SeedAsync("Wax", quantity: 500, alert: 16);
        await _data.SaveAsync(new BomComponent { ParentItemId = candle.Id, ComponentItemId = wax.Id, QuantityPerUnit = 8 });

        var list = await _reorder.BuildAsync(Now);

        var group = list.Groups.Single();
        group.Title.Should().Be(ReorderService.MadeGroup);
        group.IsMade.Should().BeTrue();
    }

    [Fact]
    public async Task EstimatedCost_IsSuggestedQuantityAtCost()
    {
        await SeedAsync("Jar", quantity: 2, alert: 6, cost: 1.25m);   // buy 10
        await SeedAsync("Lid", quantity: 0, alert: 3, cost: 0.40m);   // buy 6

        var list = await _reorder.BuildAsync(Now);

        list.EstimatedCost.Should().Be(12.50m + 2.40m);
    }

    [Fact]
    public async Task ShareText_ListsEachSupplierWithQuantities()
    {
        await SeedAsync("Jar", quantity: 2, alert: 6, supplier: "Glassworks", cost: 1m);

        var text = ReorderService.ToShareText(await _reorder.BuildAsync(Now), "Wick & Wax");

        text.Should().Contain("Reorder list — Wick & Wax");
        text.Should().Contain("Glassworks");
        text.Should().Contain("Jar");
        text.Should().Contain(": 10 — have 2");
        text.Should().Contain("Estimated cost");
    }

    [Fact]
    public async Task ShareText_SaysSoWhenNothingIsLow()
    {
        var text = ReorderService.ToShareText(await _reorder.BuildAsync(Now));

        text.Should().Contain("Nothing needs restocking");
    }

    // ---- The in-app alert -----------------------------------------------------------

    [Fact]
    public async Task LowStockAlert_FiresOnceWhenTheLevelIsCrossed_NotOnEveryLaterSale()
    {
        var inventory = new InventoryService(_data);
        var item = await SeedAsync("Soap", quantity: 7, alert: 5);
        var alerts = 0;
        inventory.LowStockDetected += (_, _) => alerts++;

        await inventory.AdjustQuantityAsync(item.Id, -2); // 7 → 5: crosses
        await inventory.AdjustQuantityAsync(item.Id, -1); // 5 → 4: already low
        await inventory.AdjustQuantityAsync(item.Id, -1); // 4 → 3: already low

        alerts.Should().Be(1);
    }

    [Fact]
    public async Task LowStockAlert_FiresAgainAfterARestock()
    {
        var inventory = new InventoryService(_data);
        var item = await SeedAsync("Soap", quantity: 6, alert: 5);
        var alerts = 0;
        inventory.LowStockDetected += (_, _) => alerts++;

        await inventory.AdjustQuantityAsync(item.Id, -2);  // 6 → 4
        await inventory.AdjustQuantityAsync(item.Id, 20);  // restocked
        await inventory.AdjustQuantityAsync(item.Id, -20); // 24 → 4

        alerts.Should().Be(2);
    }

    // ---- When to notify -------------------------------------------------------------

    private static InventoryItem Low(string name, decimal quantity = 1) =>
        TestDataBuilder.CreateInventoryItem(name, quantity: quantity, minimumStockLevel: 5);

    [Fact]
    public void Reminder_IsSetForTheNextNineInTheMorning()
    {
        RestockReminderPlanner.NextReminderTime(new DateTime(2026, 12, 1, 14, 30, 0))
            .Should().Be(new DateTime(2026, 12, 2, 9, 0, 0));
        RestockReminderPlanner.NextReminderTime(new DateTime(2026, 12, 1, 6, 0, 0))
            .Should().Be(new DateTime(2026, 12, 1, 9, 0, 0));
        RestockReminderPlanner.NextReminderTime(new DateTime(2026, 12, 31, 9, 0, 0))
            .Should().Be(new DateTime(2027, 1, 1, 9, 0, 0));
    }

    [Fact]
    public void Reminder_NothingLow_SchedulesNothing()
    {
        var state = new RestockReminderState();

        RestockReminderPlanner.Plan(state, Array.Empty<InventoryItem>(), Now).Should().BeNull();
        state.ScheduledFor.Should().BeNull();
    }

    [Fact]
    public void Reminder_NamesTheItems_SoldOutFirst()
    {
        var items = new[] { Low("Wick"), Low("Jar", quantity: 0), Low("Label"), Low("Ribbon") };

        var reminder = RestockReminderPlanner.Plan(new RestockReminderState(), items, Now)!;

        reminder.Title.Should().Be("4 items need restocking");
        reminder.Body.Should().Be("Jar, Label and 2 more are at or below their alert levels.");
        reminder.When.Should().Be(new DateTime(2026, 12, 2, 9, 0, 0));
    }

    [Fact]
    public void Reminder_ForOneItem_ReadsNaturally()
    {
        var reminder = RestockReminderPlanner.Plan(new RestockReminderState(), new[] { Low("Wick") }, Now)!;

        reminder.Title.Should().Be("1 item needs restocking");
        reminder.Body.Should().Be("Wick is at or below its alert level.");
    }

    [Fact]
    public void Reminder_IsNotRepeatedTheNextDayForTheSameItems()
    {
        var items = new[] { Low("Wick") };
        var state = new RestockReminderState();
        RestockReminderPlanner.Plan(state, items, Now).Should().NotBeNull();

        // The app is opened the day after the notification was shown; nothing has changed.
        var nextDay = Now.AddDays(1).AddHours(2);
        RestockReminderPlanner.Plan(state, items, nextDay).Should().BeNull();
        state.NotifiedIds.Should().Equal(items[0].Id);
    }

    [Fact]
    public void Reminder_StaysScheduledWhenTheAppIsReopenedBeforeItFires()
    {
        var items = new[] { Low("Wick") };
        var state = new RestockReminderState();
        var first = RestockReminderPlanner.Plan(state, items, Now)!;

        var again = RestockReminderPlanner.Plan(state, items, Now.AddHours(3))!;

        again.When.Should().Be(first.When);
    }

    [Fact]
    public void Reminder_SpeaksUpAgainWhenAnotherItemRunsLow()
    {
        var wick = Low("Wick");
        var state = new RestockReminderState();
        RestockReminderPlanner.Plan(state, new[] { wick }, Now);

        var reminder = RestockReminderPlanner.Plan(state, new[] { wick, Low("Jar") }, Now.AddDays(1).AddHours(2));

        reminder.Should().NotBeNull();
        reminder!.Title.Should().Be("2 items need restocking");
    }

    [Fact]
    public void Reminder_RepeatsAfterAWeekIfStillLow()
    {
        var items = new[] { Low("Wick") };
        var state = new RestockReminderState();
        RestockReminderPlanner.Plan(state, items, Now);

        RestockReminderPlanner.Plan(state, items, Now.AddDays(5)).Should().BeNull();
        RestockReminderPlanner.Plan(state, items, Now.AddDays(9)).Should().NotBeNull();
    }

    [Fact]
    public void Reminder_TreatsARestockedItemRunningLowAgainAsNews()
    {
        var wick = Low("Wick");
        var state = new RestockReminderState();
        RestockReminderPlanner.Plan(state, new[] { wick }, Now);
        RestockReminderPlanner.Plan(state, Array.Empty<InventoryItem>(), Now.AddDays(1).AddHours(2)); // restocked

        RestockReminderPlanner.Plan(state, new[] { wick }, Now.AddDays(2)).Should().NotBeNull();
    }
}
