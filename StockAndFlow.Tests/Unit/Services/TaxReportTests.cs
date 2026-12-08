using ClosedXML.Excel;
using StockAndFlow.Tests.TestUtilities;

namespace StockAndFlow.Tests.Unit.Services;

/// <summary>
/// The tax-year summary: the figures a seller copies into a return must be the right ones,
/// cover exactly the year asked for, and keep sales tax out of income.
/// </summary>
public class TaxReportTests : IDisposable
{
    private static readonly DateTime Now = new(2027, 2, 10, 10, 0, 0);

    private readonly InMemoryDataService _data;
    private readonly TaxReportService _service;
    private readonly List<string> _tempFiles = new();

    public TaxReportTests()
    {
        _data = new InMemoryDataService();
        _data.InitializeAsync().Wait();
        _service = new TaxReportService(_data);
    }

    public void Dispose()
    {
        foreach (var file in _tempFiles)
        {
            try { if (File.Exists(file)) File.Delete(file); } catch { /* best effort */ }
        }
    }

    private string TempFile(string extension)
    {
        var path = Path.Combine(Path.GetTempPath(), $"sf-tax-{Guid.NewGuid():N}.{extension}");
        _tempFiles.Add(path);
        return path;
    }

    private async Task<Sale> SaleAsync(DateTime date, decimal quantity = 1, decimal price = 20m, decimal cost = 8m,
        decimal tax = 0, decimal discount = 0, decimal fee = 0, decimal shipping = 0,
        string? payment = null, string? channel = null, Guid? transactionId = null)
    {
        var sale = TestDataBuilder.CreateSale(quantity: quantity, salePrice: price, cost: cost, saleDate: date,
            transactionId: transactionId);
        sale.TaxAmount = tax;
        sale.DiscountAmount = discount;
        sale.PlatformFee = fee;
        sale.ShippingCost = shipping;
        sale.PaymentMethod = payment;
        sale.SalesChannel = channel;
        await _data.SaveAsync(sale);
        return sale;
    }

    private Task ExpenseAsync(DateTime date, decimal amount, string category) =>
        _data.SaveAsync(TestDataBuilder.CreateExpense(amount, category, expenseDate: date));

    [Fact]
    public async Task Report_AddsUpIncomeCostsAndProfit()
    {
        await SaleAsync(new DateTime(2026, 3, 5), quantity: 2, price: 25m, cost: 8m,
            tax: 3.15m, discount: 5m, fee: 4.50m, shipping: 6m);
        await SaleAsync(new DateTime(2026, 8, 20), quantity: 1, price: 40m, cost: 15m, tax: 2.80m);
        await ExpenseAsync(new DateTime(2026, 4, 1), 30m, "Marketing & Advertising");
        await ExpenseAsync(new DateTime(2026, 9, 1), 12m, "Office Supplies");

        var report = await _service.BuildAsync(2026, Now);

        report.GrossSales.Should().Be(90m);
        report.Discounts.Should().Be(5m);
        report.NetSales.Should().Be(85m);
        report.SalesTaxCollected.Should().Be(5.95m);
        report.CostOfGoodsSold.Should().Be(31m);
        report.PlatformFees.Should().Be(4.50m);
        report.ShippingCosts.Should().Be(6m);
        report.GrossProfit.Should().Be(43.50m);     // 85 - 31 - 4.50 - 6
        report.TotalExpenses.Should().Be(42m);
        report.NetProfit.Should().Be(1.50m);
    }

    [Fact]
    public async Task Report_LeavesSalesTaxOutOfIncome_AndSaysSo()
    {
        await SaleAsync(new DateTime(2026, 5, 5), price: 100m, cost: 40m, tax: 8m);

        var report = await _service.BuildAsync(2026, Now);

        report.NetSales.Should().Be(100m);
        report.NetProfit.Should().Be(60m);
        report.Notes.Should().Contain(n => n.Contains("Sales tax") && n.Contains("not income"));
    }

    [Fact]
    public async Task Report_CoversExactlyTheCalendarYear()
    {
        await SaleAsync(new DateTime(2025, 12, 31, 23, 59, 0), price: 1000m);
        await SaleAsync(new DateTime(2026, 1, 1, 0, 0, 0), price: 10m);
        await SaleAsync(new DateTime(2026, 12, 31, 23, 59, 59), price: 20m);
        await SaleAsync(new DateTime(2027, 1, 1, 0, 0, 0), price: 2000m);
        await ExpenseAsync(new DateTime(2025, 12, 31), 500m, "Insurance");
        await ExpenseAsync(new DateTime(2026, 12, 31), 7m, "Insurance");

        var report = await _service.BuildAsync(2026, Now);

        report.GrossSales.Should().Be(30m);
        report.TotalExpenses.Should().Be(7m);
    }

    [Fact]
    public async Task Report_GroupsExpensesByCategory_LargestFirst()
    {
        await ExpenseAsync(new DateTime(2026, 2, 1), 20m, "Insurance");
        await ExpenseAsync(new DateTime(2026, 3, 1), 15m, "Office Supplies");
        await ExpenseAsync(new DateTime(2026, 4, 1), 30m, "office supplies");

        var report = await _service.BuildAsync(2026, Now);

        report.Expenses.Select(e => (e.Label, e.Count, e.Amount))
            .Should().Equal(("Office Supplies", 2, 45m), ("Insurance", 1, 20m));
    }

    [Fact]
    public async Task Report_CountsLostAndDamagedStockAsACost_ButNotStockFound()
    {
        await SaleAsync(new DateTime(2026, 5, 5), price: 100m, cost: 40m);
        await _data.SaveAsync(new InventoryAdjustment
        {
            Id = Guid.NewGuid(), InventoryItemName = "Mug", Reason = AdjustmentReason.Damaged,
            QuantityChange = -3, CostPerUnit = 4m, AdjustmentDate = new DateTime(2026, 6, 1)
        });
        await _data.SaveAsync(new InventoryAdjustment
        {
            Id = Guid.NewGuid(), InventoryItemName = "Mug", Reason = AdjustmentReason.Found,
            QuantityChange = 5, CostPerUnit = 4m, AdjustmentDate = new DateTime(2026, 6, 2)
        });

        var report = await _service.BuildAsync(2026, Now);

        report.InventoryLosses.Should().Be(12m);
        report.GrossProfit.Should().Be(48m);
    }

    [Fact]
    public async Task Report_QuartersAndMonthsAddUpToTheYear()
    {
        await SaleAsync(new DateTime(2026, 1, 15), price: 50m, cost: 20m, tax: 4m);
        await SaleAsync(new DateTime(2026, 4, 15), price: 70m, cost: 30m, fee: 5m);
        await SaleAsync(new DateTime(2026, 12, 15), price: 90m, cost: 35m);
        await ExpenseAsync(new DateTime(2026, 4, 20), 10m, "Insurance");

        var report = await _service.BuildAsync(2026, Now);

        report.Quarters.Should().HaveCount(4);
        report.Months.Should().HaveCount(12);
        report.Quarters.Select(q => q.NetSales).Should().Equal(50m, 70m, 0m, 90m);
        report.Quarters[1].Costs.Should().Be(45m);          // 30 cost + 5 fee + 10 expense
        report.Quarters[0].SalesTax.Should().Be(4m);
        report.Quarters.Sum(q => q.NetProfit).Should().Be(report.NetProfit);
        report.Months.Sum(m => m.NetProfit).Should().Be(report.NetProfit);
        report.Months.Sum(m => m.NetSales).Should().Be(report.NetSales);
    }

    [Fact]
    public async Task Report_PaymentMethods_ShowMoneyReceivedIncludingTax_CountedPerSale()
    {
        // Two lines of one card sale, and one cash sale.
        var cardSale = Guid.NewGuid();
        await SaleAsync(new DateTime(2026, 3, 1), price: 30m, tax: 2.40m, payment: "Card", transactionId: cardSale);
        await SaleAsync(new DateTime(2026, 3, 1), price: 20m, tax: 1.60m, payment: "Card", transactionId: cardSale);
        await SaleAsync(new DateTime(2026, 3, 2), price: 15m, payment: "Cash");
        await SaleAsync(new DateTime(2026, 3, 3), price: 5m);

        var report = await _service.BuildAsync(2026, Now);

        report.SalesCount.Should().Be(3);
        var card = report.PaymentMethods.Single(p => p.Label == "Card");
        card.Count.Should().Be(1);
        card.Amount.Should().Be(54m);
        report.PaymentMethods.Should().Contain(p => p.Label == SaleOptions.NotSpecified && p.Amount == 5m);
    }

    [Fact]
    public async Task Report_Channels_ShowNetSalesAndFeesPaid()
    {
        await SaleAsync(new DateTime(2026, 3, 1), price: 50m, discount: 5m, fee: 4m, channel: "Etsy");
        await SaleAsync(new DateTime(2026, 3, 2), price: 30m, fee: 2.50m, channel: "Etsy");
        await SaleAsync(new DateTime(2026, 3, 3), price: 20m, channel: "In person");

        var report = await _service.BuildAsync(2026, Now);

        var etsy = report.Channels.First();
        etsy.Label.Should().Be("Etsy");
        etsy.Amount.Should().Be(75m);
        etsy.Secondary.Should().Be(6.50m);
    }

    [Fact]
    public async Task Report_HidesBreakdownsWhenNoSaleSaysHowOrWhereItWasSold()
    {
        await SaleAsync(new DateTime(2026, 3, 1), price: 50m);

        var blank = await _service.BuildAsync(2026, Now);
        blank.HasPaymentBreakdown.Should().BeFalse();
        blank.HasChannelBreakdown.Should().BeFalse();

        await SaleAsync(new DateTime(2026, 3, 2), price: 50m, payment: "Cash", channel: "Etsy");

        var mixed = await _service.BuildAsync(2026, Now);
        mixed.HasPaymentBreakdown.Should().BeTrue();
        mixed.HasChannelBreakdown.Should().BeTrue();
    }

    [Fact]
    public async Task Report_WarnsWhenInventoryPurchasesMayBeCountedTwice()
    {
        await SaleAsync(new DateTime(2026, 3, 1), price: 100m, cost: 40m);
        await ExpenseAsync(new DateTime(2026, 2, 1), 300m, TaxReportService.InventoryPurchaseCategory);
        await ExpenseAsync(new DateTime(2026, 2, 2), 25m, "Insurance");

        var report = await _service.BuildAsync(2026, Now);

        report.MayDoubleCountInventory.Should().BeTrue();
        report.NetProfit.Should().Be(-265m);                          // matches the app's own totals
        report.NetProfitWithoutInventoryPurchases.Should().Be(35m);   // the figure without the overlap
        report.Notes.Should().Contain(n => n.Contains("counted twice"));
    }

    [Fact]
    public async Task Report_DoesNotWarnAboutInventoryPurchasesWhenNoCostIsTracked()
    {
        await SaleAsync(new DateTime(2026, 3, 1), price: 100m, cost: 0m);
        await ExpenseAsync(new DateTime(2026, 2, 1), 300m, TaxReportService.InventoryPurchaseCategory);

        var report = await _service.BuildAsync(2026, Now);

        report.MayDoubleCountInventory.Should().BeFalse();
        report.Notes.Should().Contain(n => n.Contains("no cost recorded"));
    }

    [Fact]
    public async Task Report_FlagsAYearStillInProgress()
    {
        await SaleAsync(new DateTime(2027, 1, 15), price: 10m);

        var current = await _service.BuildAsync(2027, Now);
        var past = await _service.BuildAsync(2026, Now);

        current.Notes.Should().Contain(n => n.Contains("still in progress"));
        past.Notes.Should().NotContain(n => n.Contains("still in progress"));
        past.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task AvailableYears_AreNewestFirst_AndAlwaysIncludeThisYear()
    {
        await SaleAsync(new DateTime(2025, 6, 1));
        await ExpenseAsync(new DateTime(2024, 6, 1), 5m, "Insurance");

        var years = await _service.GetAvailableYearsAsync(Now);

        years.Should().Equal(2027, 2025, 2024);
    }

    [Fact]
    public async Task Excel_HasTheSummaryFiguresAndTheDetailBehindThem()
    {
        await SaleAsync(new DateTime(2026, 3, 5), quantity: 2, price: 25m, cost: 8m, tax: 3m, discount: 5m,
            fee: 4.50m, payment: "Card", channel: "Etsy");
        await ExpenseAsync(new DateTime(2026, 4, 1), 30m, "Insurance");
        var report = await _service.BuildAsync(2026, Now);
        var path = TempFile("xlsx");

        await _service.ExportToExcelAsync(report, path);

        using var workbook = new XLWorkbook(path);
        workbook.Worksheets.Select(w => w.Name)
            .Should().Contain(new[] { "Summary", "By period", "Payments and channels", "Expenses", "Sales" });

        var summary = workbook.Worksheet("Summary");
        decimal Figure(string label) => summary.RowsUsed()
            .First(r => r.Cell(1).GetString() == label).Cell(2).GetValue<decimal>();
        Figure("Net sales").Should().Be(45m);
        Figure("Net profit").Should().Be(report.NetProfit);
        Figure("Sales tax collected (not income)").Should().Be(3m);
        Figure("Insurance").Should().Be(30m);

        workbook.Worksheet("Sales").RowsUsed().Count().Should().Be(2);     // header + one line
        workbook.Worksheet("Expenses").Cell(2, 4).GetValue<decimal>().Should().Be(30m);
        workbook.Worksheet("By period").RowsUsed().Count().Should().Be(17); // header + 4 quarters + 12 months
    }

    [Fact]
    public async Task Pdf_IsWritten_EvenForALongReport()
    {
        for (var i = 0; i < 12; i++)
            await ExpenseAsync(new DateTime(2026, i + 1, 3), 10m + i, $"Category {i}");
        await SaleAsync(new DateTime(2026, 3, 5), price: 25m, tax: 2m, payment: "Card", channel: "Etsy");
        var report = await _service.BuildAsync(2026, Now);
        var path = TempFile("pdf");

        await _service.ExportToPdfAsync(report, path);

        var bytes = await File.ReadAllBytesAsync(path);
        bytes.Length.Should().BeGreaterThan(1000);
        System.Text.Encoding.ASCII.GetString(bytes, 0, 5).Should().Be("%PDF-");
    }

    [Fact]
    public async Task Pdf_IsWrittenForAnEmptyYear()
    {
        var report = await _service.BuildAsync(2020, Now);
        var path = TempFile("pdf");

        await _service.ExportToPdfAsync(report, path);

        new FileInfo(path).Length.Should().BeGreaterThan(500);
    }
}
