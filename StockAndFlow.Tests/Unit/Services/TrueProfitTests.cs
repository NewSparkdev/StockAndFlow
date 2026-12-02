using ClosedXML.Excel;
using StockAndFlow.Platform;
using StockAndFlow.Tests.TestUtilities;
using StockAndFlow.ViewModels;

namespace StockAndFlow.Tests.Unit.Services;

/// <summary>
/// "True profit": a sale's profit must reflect the discount given and the fees and shipping
/// the seller paid, otherwise anyone selling online sees a number that was never real.
/// </summary>
public class TrueProfitTests : IDisposable
{
    private readonly InMemoryDataService _dataService;
    private readonly InventoryService _inventoryService;
    private readonly SalesService _salesService;
    private readonly List<string> _tempFiles = new();

    public TrueProfitTests()
    {
        _dataService = new InMemoryDataService();
        _dataService.InitializeAsync().Wait();
        _inventoryService = new InventoryService(_dataService);
        _salesService = new SalesService(_dataService, _inventoryService, new BomService(_dataService));
    }

    public void Dispose()
    {
        foreach (var f in _tempFiles)
        {
            try { if (File.Exists(f)) File.Delete(f); } catch { /* best effort */ }
        }
    }

    private async Task<InventoryItem> SeedAsync(string name, decimal cost, decimal price, decimal quantity = 100)
    {
        var item = TestDataBuilder.CreateInventoryItem(name, cost: cost, salePrice: price, quantity: quantity);
        return await _inventoryService.CreateOrUpdateItemAsync(item);
    }

    // ---- The Sale model -------------------------------------------------------------

    [Fact]
    public void Sale_Profit_SubtractsDiscountFeesAndShipping()
    {
        var sale = new Sale
        {
            Quantity = 2,
            SalePricePerUnit = 25m,
            CostPerUnit = 8m,
            DiscountAmount = 5m,
            PlatformFee = 4.50m,
            ShippingCost = 6m
        };

        sale.Subtotal.Should().Be(50m);
        sale.Revenue.Should().Be(45m);          // 50 - 5 discount
        sale.COGS.Should().Be(16m);
        sale.SellingCosts.Should().Be(10.50m);
        sale.Profit.Should().Be(18.50m);        // 45 - 16 - 10.50
    }

    [Fact]
    public void Sale_WithNoExtras_KeepsItsOriginalNumbers()
    {
        // Every sale recorded before this feature has zeros here; its figures must not move.
        var sale = new Sale { Quantity = 3, SalePricePerUnit = 10m, CostPerUnit = 4m, TaxAmount = 2.10m };

        sale.Revenue.Should().Be(32.10m);
        sale.Profit.Should().Be(20.10m);
    }

    // ---- Splitting a sale-wide amount across lines ----------------------------------

    [Fact]
    public void Allocate_SharesAlwaysAddUpToTheTotal()
    {
        // 10.00 across three equal lines can't divide evenly; the remainder must not vanish.
        var shares = SaleOptions.Allocate(10m, new[] { 20m, 20m, 20m });

        shares.Sum().Should().Be(10m);
        shares.Should().Equal(3.33m, 3.33m, 3.34m);
    }

    [Fact]
    public void Allocate_IsProportionalToLineValue()
    {
        var shares = SaleOptions.Allocate(12m, new[] { 75m, 25m });

        shares.Should().Equal(9m, 3m);
    }

    [Fact]
    public void Allocate_WithOnlyFreeLines_PutsTheWholeAmountOnTheFirst()
    {
        // Shipping still costs money on an order of free samples.
        var shares = SaleOptions.Allocate(7.25m, new[] { 0m, 0m });

        shares.Should().Equal(7.25m, 0m);
    }

    [Fact]
    public void ToStored_TreatsNotSpecifiedAsBlank()
    {
        SaleOptions.ToStored(SaleOptions.NotSpecified).Should().BeNull();
        SaleOptions.ToStored("  ").Should().BeNull();
        SaleOptions.ToStored("Etsy").Should().Be("Etsy");
        SaleOptions.ToPicked(null).Should().Be(SaleOptions.NotSpecified);
    }

    // ---- Recording --------------------------------------------------------------------

    [Fact]
    public async Task RecordSale_StoresTheTrueProfitFields()
    {
        var item = await SeedAsync("Candle", cost: 6m, price: 24m);

        var sale = await _salesService.RecordSaleAsync(item.Id, 1,
            discountAmount: 4m, platformFee: 2.15m, shippingCost: 5.40m,
            paymentMethod: "Card", salesChannel: "Etsy");

        var stored = await _salesService.GetSaleByIdAsync(sale!.Id);
        stored!.DiscountAmount.Should().Be(4m);
        stored.PlatformFee.Should().Be(2.15m);
        stored.ShippingCost.Should().Be(5.40m);
        stored.PaymentMethod.Should().Be("Card");
        stored.SalesChannel.Should().Be("Etsy");
        stored.Profit.Should().Be(24m - 4m - 6m - 2.15m - 5.40m);
    }

    [Theory]
    [InlineData(-1, 0, 0)]
    [InlineData(0, -1, 0)]
    [InlineData(0, 0, -1)]
    public async Task RecordSale_RejectsNegativeAmounts(decimal discount, decimal fee, decimal shipping)
    {
        var item = await SeedAsync("Candle", cost: 6m, price: 24m);

        var action = async () => await _salesService.RecordSaleAsync(item.Id, 1,
            discountAmount: discount, platformFee: fee, shippingCost: shipping);

        await action.Should().ThrowAsync<ArgumentException>();
        (await _inventoryService.GetItemByIdAsync(item.Id))!.QuantityOnHand.Should().Be(100);
    }

    [Fact]
    public async Task RecordSale_RejectsDiscountLargerThanTheSale()
    {
        var item = await SeedAsync("Candle", cost: 6m, price: 24m);

        var action = async () => await _salesService.RecordSaleAsync(item.Id, 1, discountAmount: 30m);

        await action.Should().ThrowAsync<ArgumentException>().WithMessage("*Discount*");
        (await _salesService.GetAllSalesAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task RecordSaleViewModel_SplitsSaleWideAmountsAcrossLines_AndTaxesTheDiscountedTotal()
    {
        var candle = await SeedAsync("Candle", cost: 6m, price: 30m);
        var soap = await SeedAsync("Soap", cost: 2m, price: 10m);
        var settings = new BusinessSettingsService(_dataService);
        var vm = new RecordSaleViewModel(_salesService, _inventoryService, settings, new InvoiceService(settings));
        await WaitForAsync(() => vm.AllItems.Count == 2);

        vm.AllItems.Single(i => i.InventoryItemId == candle.Id).IsSelected = true;
        vm.AllItems.Single(i => i.InventoryItemId == soap.Id).IsSelected = true;
        vm.SelectedState = vm.States.First(s => s.TaxRate > 0);
        vm.DiscountAmount = 8m;
        vm.PlatformFee = 3m;
        vm.ShippingCost = 5m;
        vm.SelectedSalesChannel = "Etsy";
        vm.SelectedPaymentMethod = "Card";

        var rate = vm.SelectedState!.TaxRate;
        vm.CartSubtotal.Should().Be(40m);
        vm.TaxAmount.Should().Be(32m * rate / 100);       // taxed after the discount
        vm.CartTotal.Should().Be(32m + 32m * rate / 100);

        SaleTransaction? completed = null;
        vm.SaleCompleted += (_, t) => completed = t;
        vm.SaveCommand.Execute(null);
        await WaitForAsync(() => completed != null);

        var sales = await _salesService.GetAllSalesAsync();
        sales.Should().HaveCount(2);
        sales.Sum(s => s.DiscountAmount).Should().Be(8m);
        sales.Sum(s => s.PlatformFee).Should().Be(3m);
        sales.Sum(s => s.ShippingCost).Should().Be(5m);
        sales.Single(s => s.InventoryItemId == candle.Id).DiscountAmount.Should().Be(6m); // 30/40 of 8
        sales.Should().OnlyContain(s => s.SalesChannel == "Etsy" && s.PaymentMethod == "Card");

        // The transaction handed to the invoice is the stored sales, not a re-typed copy.
        completed!.Items.Select(i => i.Id).Should().BeEquivalentTo(sales.Select(s => s.Id));
        completed.DiscountAmount.Should().Be(8m);
        completed.Profit.Should().Be(sales.Sum(s => s.Profit));
    }

    [Fact]
    public async Task RecordSaleViewModel_RefusesADiscountLargerThanTheCart()
    {
        var candle = await SeedAsync("Candle", cost: 6m, price: 30m);
        var settings = new BusinessSettingsService(_dataService);
        var vm = new RecordSaleViewModel(_salesService, _inventoryService, settings, new InvoiceService(settings));
        await WaitForAsync(() => vm.AllItems.Count == 1);

        vm.AllItems.Single().IsSelected = true;
        vm.DiscountAmount = 31m;

        string? failure = null;
        vm.SaleFailed += (_, message) => failure = message;
        vm.SaveCommand.Execute(null);
        await WaitForAsync(() => failure != null);

        failure.Should().Contain("discount");
        (await _salesService.GetAllSalesAsync()).Should().BeEmpty();
        (await _inventoryService.GetItemByIdAsync(candle.Id))!.QuantityOnHand.Should().Be(100);
    }

    // ---- Editing ----------------------------------------------------------------------

    [Fact]
    public async Task EditSale_AddingFeesAfterTheFact_LowersProfit_AndLeavesTaxAlone()
    {
        // The usual marketplace flow: record the sale, learn the real fee when it settles.
        var item = await SeedAsync("Candle", cost: 6m, price: 24m);
        var sale = await _salesService.RecordSaleAsync(item.Id, 1, taxRate: 0, taxAmount: 1.75m);
        var transaction = new SaleTransaction
        {
            TransactionId = sale!.TransactionId,
            SaleDate = sale.SaleDate,
            Items = new List<Sale> { sale }
        };

        var vm = new EditSaleViewModel(_salesService, _inventoryService, new BomService(_dataService),
            transaction, Substitute.For<IDialogService>());
        vm.PlatformFee = 2.40m;
        vm.ShippingCost = 4m;
        vm.SelectedSalesChannel = "eBay";

        var closed = false;
        vm.CloseRequested += (_, saved) => closed = saved;
        vm.SaveCommand.Execute(null);
        await WaitForAsync(() => closed);

        var stored = await _salesService.GetSaleByIdAsync(sale.Id);
        stored!.PlatformFee.Should().Be(2.40m);
        stored.ShippingCost.Should().Be(4m);
        stored.SalesChannel.Should().Be("eBay");
        stored.TaxAmount.Should().Be(1.75m, "a tax amount with no rate was imported, not calculated");
        stored.Profit.Should().Be(24m + 1.75m - 6m - 6.40m);
        (await _inventoryService.GetItemByIdAsync(item.Id))!.QuantityOnHand.Should().Be(99);
    }

    [Fact]
    public async Task EditSale_AddingADiscount_RecalculatesRateBasedTax()
    {
        var item = await SeedAsync("Candle", cost: 6m, price: 20m);
        var sale = await _salesService.RecordSaleAsync(item.Id, 1, taxStateCode: "XX", taxRate: 10m, taxAmount: 2m);
        var transaction = new SaleTransaction
        {
            TransactionId = sale!.TransactionId,
            SaleDate = sale.SaleDate,
            Items = new List<Sale> { sale }
        };

        var vm = new EditSaleViewModel(_salesService, _inventoryService, new BomService(_dataService),
            transaction, Substitute.For<IDialogService>());
        vm.DiscountAmount = 5m;

        var closed = false;
        vm.CloseRequested += (_, saved) => closed = saved;
        vm.SaveCommand.Execute(null);
        await WaitForAsync(() => closed);

        var stored = await _salesService.GetSaleByIdAsync(sale.Id);
        stored!.DiscountAmount.Should().Be(5m);
        stored.TaxAmount.Should().Be(1.50m);     // 10% of the discounted 15.00
        stored.Revenue.Should().Be(16.50m);
    }

    // ---- Totals and reports -----------------------------------------------------------

    [Fact]
    public async Task Metrics_GrossProfit_IsNetOfSellingCosts()
    {
        var item = await SeedAsync("Candle", cost: 6m, price: 24m);
        await _salesService.RecordSaleAsync(item.Id, 2, platformFee: 3m, shippingCost: 5m);

        using var calc = new CalculationService(_dataService, _inventoryService, _salesService,
            new ExpenseService(_dataService), new InventoryAdjustmentService(_dataService, _inventoryService));
        var metrics = await calc.RecalculateMetricsAsync();

        metrics.TotalRevenue.Should().Be(48m);
        metrics.TotalCOGS.Should().Be(12m);
        metrics.TotalSellingCosts.Should().Be(8m);
        metrics.GrossProfit.Should().Be(28m);
        metrics.NetProfit.Should().Be(28m);
    }

    [Fact]
    public async Task Reports_BreakProfitDownByChannel()
    {
        var item = await SeedAsync("Candle", cost: 6m, price: 24m);
        await _salesService.RecordSaleAsync(item.Id, 1, salesChannel: "Market / fair");
        await _salesService.RecordSaleAsync(item.Id, 1, salesChannel: "Market / fair");
        await _salesService.RecordSaleAsync(item.Id, 1, platformFee: 2.50m, shippingCost: 5m, salesChannel: "Etsy");
        await _salesService.RecordSaleAsync(item.Id, 1); // channel never recorded

        var expenses = new ExpenseService(_dataService);
        var reports = new ReportsViewModel(_salesService, _inventoryService, expenses,
            new InventoryAdjustmentService(_dataService, _inventoryService),
            new ExportImportService(_dataService, _inventoryService, _salesService, expenses),
            Substitute.For<IEditorPresenter>());
        reports.RefreshCommand.Execute(null);
        await WaitForAsync(() => reports.SalesByChannel.Count == 3 && !reports.IsLoading);

        reports.HasSalesByChannel.Should().BeTrue();
        reports.TotalSellingCosts.Should().Be(7.50m);
        reports.TotalSalesProfit.Should().Be(4 * 18m - 7.50m);
        reports.NetProfit.Should().Be(4 * 18m - 7.50m);

        // Best channel first: the market made more than Etsy once Etsy's costs come off.
        reports.SalesByChannel.Select(c => c.Channel)
            .Should().Equal("Market / fair", SaleOptions.NotSpecified, "Etsy");
        var market = reports.SalesByChannel[0];
        market.SalesCount.Should().Be(2);
        market.Profit.Should().Be(36m);
        var etsy = reports.SalesByChannel[2];
        etsy.Revenue.Should().Be(24m);
        etsy.SellingCosts.Should().Be(7.50m);
        etsy.Profit.Should().Be(10.50m);
    }

    // ---- Excel ------------------------------------------------------------------------

    [Fact]
    public async Task ExcelRoundTrip_PreservesTheTrueProfitFields()
    {
        var item = await SeedAsync("Candle", cost: 6m, price: 24m);
        var original = await _salesService.RecordSaleAsync(item.Id, 1,
            discountAmount: 4m, platformFee: 2.15m, shippingCost: 5.40m,
            paymentMethod: "Card", salesChannel: "Etsy");

        var exportImport = new ExportImportService(_dataService, _inventoryService, _salesService,
            new ExpenseService(_dataService));
        var path = Path.Combine(Path.GetTempPath(), $"sf-trueprofit-{Guid.NewGuid():N}.xlsx");
        _tempFiles.Add(path);
        await exportImport.ExportToExcelAsync(path);

        await _dataService.DeleteAsync<Sale>(original!.Id);
        var result = await exportImport.ImportFromExcelAsync(path);

        result.Success.Should().BeTrue(result.ErrorMessage);
        var restored = (await _salesService.GetAllSalesAsync()).Single();
        restored.DiscountAmount.Should().Be(4m);
        restored.PlatformFee.Should().Be(2.15m);
        restored.ShippingCost.Should().Be(5.40m);
        restored.PaymentMethod.Should().Be("Card");
        restored.SalesChannel.Should().Be("Etsy");
    }

    [Fact]
    public async Task ExcelImport_OfASpreadsheetWithoutTheNewColumns_DefaultsThemToNone()
    {
        var item = await SeedAsync("Candle", cost: 6m, price: 24m);
        var original = await _salesService.RecordSaleAsync(item.Id, 1, platformFee: 2m, salesChannel: "Etsy");

        var exportImport = new ExportImportService(_dataService, _inventoryService, _salesService,
            new ExpenseService(_dataService));
        var path = Path.Combine(Path.GetTempPath(), $"sf-trueprofit-old-{Guid.NewGuid():N}.xlsx");
        _tempFiles.Add(path);
        await exportImport.ExportToExcelAsync(path);

        // Make it look like an export from before this feature: drop the appended columns.
        using (var workbook = new XLWorkbook(path))
        {
            workbook.Worksheet("Sales").Columns(15, 19).Delete();
            workbook.Save();
        }

        await _dataService.DeleteAsync<Sale>(original!.Id);
        var result = await exportImport.ImportFromExcelAsync(path);

        result.Success.Should().BeTrue(result.ErrorMessage);
        var restored = (await _salesService.GetAllSalesAsync()).Single();
        restored.PlatformFee.Should().Be(0m);
        restored.SalesChannel.Should().BeNull();
        restored.SalePricePerUnit.Should().Be(24m);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++)
            await Task.Delay(25);
        condition().Should().BeTrue("the view model should finish its async work within 5 seconds");
    }
}
