using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ClosedXML.Excel;
using SkiaSharp;
using StockAndFlow.Models;

namespace StockAndFlow.Services
{
    public class TaxAmountLine
    {
        public string Label { get; set; } = string.Empty;
        public int Count { get; set; }
        public decimal Amount { get; set; }

        /// <summary>A second figure where one is useful (fees paid on a channel).</summary>
        public decimal Secondary { get; set; }
    }

    public class TaxPeriodLine
    {
        public string Label { get; set; } = string.Empty;
        public decimal NetSales { get; set; }
        public decimal SalesTax { get; set; }
        public decimal Costs { get; set; }
        public decimal NetProfit => NetSales - Costs;
    }

    /// <summary>
    /// One calendar year of the business, laid out the way a tax return asks for it:
    /// income, cost of what was sold, then expenses by category.
    /// </summary>
    public class TaxYearReport
    {
        public int Year { get; set; }
        public DateTime GeneratedAt { get; set; }
        public string? BusinessName { get; set; }
        public string? TaxId { get; set; }

        // Income
        public decimal GrossSales { get; set; }
        public decimal Discounts { get; set; }
        public decimal NetSales => GrossSales - Discounts;
        public int SalesCount { get; set; }

        /// <summary>
        /// Collected from customers on behalf of the tax authority. It is owed onward, so it is
        /// reported on its own and is not part of income or profit here.
        /// </summary>
        public decimal SalesTaxCollected { get; set; }

        // Cost of sales
        public decimal CostOfGoodsSold { get; set; }
        public decimal PlatformFees { get; set; }
        public decimal ShippingCosts { get; set; }
        public decimal InventoryLosses { get; set; }
        public decimal TotalCostOfSales => CostOfGoodsSold + PlatformFees + ShippingCosts + InventoryLosses;
        public decimal GrossProfit => NetSales - TotalCostOfSales;

        // Expenses
        public List<TaxAmountLine> Expenses { get; set; } = new();
        public decimal TotalExpenses => Expenses.Sum(e => e.Amount);
        public int ExpenseCount => Expenses.Sum(e => e.Count);

        public decimal NetProfit => GrossProfit - TotalExpenses;

        /// <summary>
        /// Expenses filed under "Inventory Purchase". If the same stock also carries a cost per
        /// unit, its cost is in both cost of goods sold and expenses.
        /// </summary>
        public decimal InventoryPurchaseExpenses { get; set; }
        public bool MayDoubleCountInventory => InventoryPurchaseExpenses > 0 && CostOfGoodsSold > 0;
        public decimal NetProfitWithoutInventoryPurchases => NetProfit + InventoryPurchaseExpenses;

        public List<TaxPeriodLine> Quarters { get; set; } = new();
        public List<TaxPeriodLine> Months { get; set; } = new();

        /// <summary>Money received by payment method, sales tax included — what a processor reports.</summary>
        public List<TaxAmountLine> PaymentMethods { get; set; } = new();

        /// <summary>Net sales by channel, with the fees paid on each.</summary>
        public List<TaxAmountLine> Channels { get; set; } = new();

        /// <summary>False when no sale says how it was paid — the breakdown would be one unhelpful row.</summary>
        public bool HasPaymentBreakdown => PaymentMethods.Any(p => p.Label != SaleOptions.NotSpecified);
        public bool HasChannelBreakdown => Channels.Any(c => c.Label != SaleOptions.NotSpecified);

        public decimal InventoryValueNow { get; set; }

        /// <summary>
        /// Business trips from the mileage log. Their deduction is already one of the
        /// <see cref="Expenses"/> lines, under <see cref="TaxReportService.MileageLabel"/>.
        /// </summary>
        public List<MileageTrip> MileageTrips { get; set; } = new();
        public decimal MileageDeduction { get; set; }
        public string MileageDistance { get; set; } = string.Empty;
        public bool HasMileage => MileageTrips.Count > 0;

        public List<string> Notes { get; set; } = new();

        public bool IsEmpty => SalesCount == 0 && ExpenseCount == 0 && InventoryLosses == 0;
        public bool IsCurrentYear => Year == GeneratedAt.Year;

        public string Title => $"{Year} tax-year summary";

        // The detail behind the totals, for the spreadsheet.
        public List<Sale> Sales { get; set; } = new();
        public List<Expense> ExpenseRecords { get; set; } = new();
        public List<InventoryAdjustment> LossRecords { get; set; } = new();
    }

    /// <summary>
    /// Builds the year-end summary a seller hands to an accountant or copies into a return,
    /// and writes it out as a PDF or a spreadsheet.
    /// </summary>
    public class TaxReportService
    {
        public const string InventoryPurchaseCategory = "Inventory Purchase";
        public const string MileageLabel = "Vehicle mileage";
        public const string Disclaimer =
            "This summary is built from the records in Stock & Flow. It is not tax advice — check it with an accountant or your tax authority's guidance before filing.";

        private readonly IDataService _dataService;

        public TaxReportService(IDataService dataService)
        {
            _dataService = dataService;
        }

        /// <summary>Years that have any sales or expenses, newest first; always includes this year.</summary>
        public async Task<List<int>> GetAvailableYearsAsync(DateTime now)
        {
            var years = new HashSet<int> { now.Year };
            foreach (var sale in await _dataService.GetAllAsync<Sale>())
                years.Add(sale.SaleDate.Year);
            foreach (var expense in await _dataService.GetAllAsync<Expense>())
                years.Add(expense.ExpenseDate.Year);
            foreach (var trip in await _dataService.GetAllAsync<MileageTrip>())
                years.Add(trip.TripDate.Year);
            return years.OrderByDescending(y => y).ToList();
        }

        public async Task<TaxYearReport> BuildAsync(int year, DateTime now)
        {
            var start = new DateTime(year, 1, 1);
            var end = start.AddYears(1);

            var sales = (await _dataService.GetAllAsync<Sale>())
                .Where(s => s.SaleDate >= start && s.SaleDate < end)
                .OrderBy(s => s.SaleDate)
                .ToList();
            var expenses = (await _dataService.GetAllAsync<Expense>())
                .Where(e => e.ExpenseDate >= start && e.ExpenseDate < end)
                .OrderBy(e => e.ExpenseDate)
                .ToList();
            var losses = (await _dataService.GetAllAsync<InventoryAdjustment>())
                .Where(a => a.IsLoss && a.AdjustmentDate >= start && a.AdjustmentDate < end)
                .OrderBy(a => a.AdjustmentDate)
                .ToList();
            var trips = (await _dataService.GetAllAsync<MileageTrip>())
                .Where(t => t.TripDate >= start && t.TripDate < end)
                .OrderBy(t => t.TripDate)
                .ToList();
            var mileage = MileageService.Summarize(trips);
            var business = (await _dataService.GetAllAsync<BusinessSettings>()).FirstOrDefault();
            var inventory = (await _dataService.GetAllAsync<InventoryItem>()).Where(i => !i.IsDeleted);

            var report = new TaxYearReport
            {
                Year = year,
                GeneratedAt = now,
                BusinessName = string.IsNullOrWhiteSpace(business?.BusinessName) ? null : business!.BusinessName!.Trim(),
                TaxId = string.IsNullOrWhiteSpace(business?.TaxId) ? null : business!.TaxId!.Trim(),
                Sales = sales,
                ExpenseRecords = expenses,
                LossRecords = losses,
                MileageTrips = trips,
                MileageDeduction = mileage.Deduction,
                MileageDistance = mileage.DistanceDisplay,

                GrossSales = sales.Sum(s => s.Subtotal),
                Discounts = sales.Sum(s => s.DiscountAmount),
                SalesTaxCollected = sales.Sum(s => s.TaxAmount),
                SalesCount = sales.Select(s => s.TransactionId).Distinct().Count(),
                CostOfGoodsSold = sales.Sum(s => s.COGS),
                PlatformFees = sales.Sum(s => s.PlatformFee),
                ShippingCosts = sales.Sum(s => s.ShippingCost),
                InventoryLosses = losses.Sum(a => a.TotalCost),
                InventoryValueNow = inventory.Sum(i => i.TotalValue),
            };

            report.Expenses = expenses
                .GroupBy(e => string.IsNullOrWhiteSpace(e.Category) ? "Uncategorized" : e.Category.Trim(),
                    StringComparer.OrdinalIgnoreCase)
                .Select(g => new TaxAmountLine { Label = g.Key, Count = g.Count(), Amount = g.Sum(e => e.Amount) })
                // The mileage deduction is not a cash expense, but it is claimed alongside them.
                .Concat(trips.Count == 0
                    ? Enumerable.Empty<TaxAmountLine>()
                    : new[] { new TaxAmountLine { Label = MileageLabel, Count = trips.Count, Amount = mileage.Deduction } })
                .OrderByDescending(l => l.Amount)
                .ThenBy(l => l.Label, StringComparer.OrdinalIgnoreCase)
                .ToList();

            report.InventoryPurchaseExpenses = expenses
                .Where(e => string.Equals(e.Category?.Trim(), InventoryPurchaseCategory, StringComparison.OrdinalIgnoreCase))
                .Sum(e => e.Amount);

            report.Months = Enumerable.Range(1, 12)
                .Select(month => BuildPeriod(
                    CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedMonthName(month),
                    sales.Where(s => s.SaleDate.Month == month),
                    expenses.Where(e => e.ExpenseDate.Month == month),
                    losses.Where(a => a.AdjustmentDate.Month == month),
                    trips.Where(t => t.TripDate.Month == month)))
                .ToList();

            report.Quarters = Enumerable.Range(1, 4)
                .Select(quarter => BuildPeriod(
                    $"Q{quarter}",
                    sales.Where(s => QuarterOf(s.SaleDate) == quarter),
                    expenses.Where(e => QuarterOf(e.ExpenseDate) == quarter),
                    losses.Where(a => QuarterOf(a.AdjustmentDate) == quarter),
                    trips.Where(t => QuarterOf(t.TripDate) == quarter)))
                .ToList();

            report.PaymentMethods = sales
                .GroupBy(s => SaleOptions.ToPicked(s.PaymentMethod))
                .Select(g => new TaxAmountLine
                {
                    Label = g.Key,
                    Count = g.Select(s => s.TransactionId).Distinct().Count(),
                    Amount = g.Sum(s => s.Revenue)
                })
                .OrderByDescending(l => l.Amount)
                .ToList();

            report.Channels = sales
                .GroupBy(s => SaleOptions.ToPicked(s.SalesChannel))
                .Select(g => new TaxAmountLine
                {
                    Label = g.Key,
                    Count = g.Select(s => s.TransactionId).Distinct().Count(),
                    Amount = g.Sum(s => s.Subtotal - s.DiscountAmount),
                    Secondary = g.Sum(s => s.PlatformFee)
                })
                .OrderByDescending(l => l.Amount)
                .ToList();

            AddNotes(report, sales, mileage);
            return report;
        }

        private static int QuarterOf(DateTime date) => (date.Month - 1) / 3 + 1;

        private static TaxPeriodLine BuildPeriod(string label, IEnumerable<Sale> sales, IEnumerable<Expense> expenses,
            IEnumerable<InventoryAdjustment> losses, IEnumerable<MileageTrip> trips)
        {
            var line = new TaxPeriodLine { Label = label };
            foreach (var sale in sales)
            {
                line.NetSales += sale.Subtotal - sale.DiscountAmount;
                line.SalesTax += sale.TaxAmount;
                line.Costs += sale.COGS + sale.SellingCosts;
            }
            line.Costs += expenses.Sum(e => e.Amount) + losses.Sum(a => a.TotalCost) + trips.Sum(t => t.Deduction);
            return line;
        }

        private static void AddNotes(TaxYearReport report, List<Sale> sales, MileageSummary mileage)
        {
            if (report.SalesTaxCollected > 0)
            {
                report.Notes.Add(
                    $"Sales tax of {report.SalesTaxCollected:C2} was collected from customers. It is not income and is left out of the profit figures here. The Reports screen in the app counts it as revenue, so its totals are higher by that amount.");
            }

            if (report.MayDoubleCountInventory)
            {
                report.Notes.Add(
                    $"{report.InventoryPurchaseExpenses:C2} of expenses are filed under \"{TaxReportService.InventoryPurchaseCategory}\", and the items sold also carry a cost of {report.CostOfGoodsSold:C2}. If those expenses paid for the same stock, that cost is counted twice. Without them, net profit is {report.NetProfitWithoutInventoryPurchases:C2}.");
            }

            if (report.HasMileage)
            {
                var note =
                    $"{mileage.TripCount} business trip(s) covering {mileage.DistanceDisplay} are included under expenses as \"{MileageLabel}\", worth {mileage.Deduction:C2} at the rate recorded on each trip. It is a deduction, not money spent, so the Reports screen in the app leaves it out. If you claim mileage at a per-mile rate, don't also claim fuel, repairs or insurance for the same vehicle.";
                if (mileage.TripsWithoutPurpose > 0)
                    note += $" {mileage.TripsWithoutPurpose} trip(s) have no purpose recorded.";
                report.Notes.Add(note);
            }

            var withoutCost = sales.Count(s => s.CostPerUnit <= 0);
            if (withoutCost > 0)
            {
                report.Notes.Add(
                    $"{withoutCost} sold line(s) have no cost recorded, so cost of goods sold may be understated.");
            }

            if (report.IsCurrentYear)
                report.Notes.Add($"{report.Year} is still in progress: figures run to {report.GeneratedAt:d MMM yyyy}.");

            report.Notes.Add(
                $"Stock on hand is worth {report.InventoryValueNow:C2} at cost as of {report.GeneratedAt:d MMM yyyy}. The app does not keep past stock levels, so this is today's figure, not the year-end one.");
        }

        public static string SuggestedFileName(TaxYearReport report, string extension) =>
            $"StockAndFlow_Tax_Summary_{report.Year}.{extension.TrimStart('.')}";

        // ---- Spreadsheet ----------------------------------------------------------------

        public Task ExportToExcelAsync(TaxYearReport report, string path) => Task.Run(() =>
        {
            using var workbook = new XLWorkbook();

            var summary = workbook.Worksheets.Add("Summary");
            var row = 1;
            summary.Cell(row, 1).Value = report.Title;
            summary.Cell(row, 1).Style.Font.Bold = true;
            summary.Cell(row, 1).Style.Font.FontSize = 14;
            row++;
            if (report.BusinessName != null)
                summary.Cell(row++, 1).Value = report.BusinessName;
            if (report.TaxId != null)
                summary.Cell(row++, 1).Value = $"Tax ID: {report.TaxId}";
            summary.Cell(row++, 1).Value = $"Prepared {report.GeneratedAt:d MMM yyyy}";
            row++;

            void Heading(string text)
            {
                summary.Cell(row, 1).Value = text;
                summary.Cell(row, 1).Style.Font.Bold = true;
                row++;
            }

            void Amount(string label, decimal amount, bool bold = false)
            {
                summary.Cell(row, 1).Value = label;
                summary.Cell(row, 2).Value = amount;
                summary.Cell(row, 2).Style.NumberFormat.Format = "#,##0.00";
                if (bold)
                    summary.Range(row, 1, row, 2).Style.Font.Bold = true;
                row++;
            }

            Heading("Income");
            Amount("Gross sales", report.GrossSales);
            Amount("Discounts given", -report.Discounts);
            Amount("Net sales", report.NetSales, bold: true);
            row++;

            Heading("Cost of sales");
            Amount("Cost of goods sold", report.CostOfGoodsSold);
            Amount("Marketplace and payment fees", report.PlatformFees);
            Amount("Shipping paid", report.ShippingCosts);
            Amount("Stock lost, damaged or expired", report.InventoryLosses);
            Amount("Gross profit", report.GrossProfit, bold: true);
            row++;

            Heading("Expenses");
            foreach (var expense in report.Expenses)
                Amount(expense.Label, expense.Amount);
            Amount("Total expenses", report.TotalExpenses, bold: true);
            row++;

            Amount("Net profit", report.NetProfit, bold: true);
            row++;
            Amount("Sales tax collected (not income)", report.SalesTaxCollected);
            row++;

            Heading("Notes");
            foreach (var note in report.Notes)
                summary.Cell(row++, 1).Value = note;
            summary.Cell(row, 1).Value = Disclaimer;

            summary.Column(1).Width = 44;
            summary.Column(2).Width = 16;

            var periods = workbook.Worksheets.Add("By period");
            WriteHeader(periods, "Period", "Net sales", "Sales tax collected", "Costs and expenses", "Net profit");
            var periodRow = 2;
            foreach (var line in report.Quarters.Concat(report.Months))
            {
                periods.Cell(periodRow, 1).Value = line.Label;
                periods.Cell(periodRow, 2).Value = line.NetSales;
                periods.Cell(periodRow, 3).Value = line.SalesTax;
                periods.Cell(periodRow, 4).Value = line.Costs;
                periods.Cell(periodRow, 5).Value = line.NetProfit;
                periodRow++;
            }
            FormatMoney(periods, 2, 5);

            var paid = workbook.Worksheets.Add("Payments and channels");
            WriteHeader(paid, "Payment method", "Sales", "Amount received (incl. sales tax)");
            var paidRow = 2;
            foreach (var line in report.PaymentMethods)
            {
                paid.Cell(paidRow, 1).Value = line.Label;
                paid.Cell(paidRow, 2).Value = line.Count;
                paid.Cell(paidRow, 3).Value = line.Amount;
                paidRow++;
            }
            paidRow++;
            paid.Cell(paidRow, 1).Value = "Sales channel";
            paid.Cell(paidRow, 2).Value = "Sales";
            paid.Cell(paidRow, 3).Value = "Net sales";
            paid.Cell(paidRow, 4).Value = "Fees paid";
            paid.Range(paidRow, 1, paidRow, 4).Style.Font.Bold = true;
            paidRow++;
            foreach (var line in report.Channels)
            {
                paid.Cell(paidRow, 1).Value = line.Label;
                paid.Cell(paidRow, 2).Value = line.Count;
                paid.Cell(paidRow, 3).Value = line.Amount;
                paid.Cell(paidRow, 4).Value = line.Secondary;
                paidRow++;
            }
            FormatMoney(paid, 3, 4);

            var expenseSheet = workbook.Worksheets.Add("Expenses");
            WriteHeader(expenseSheet, "Date", "Category", "Description", "Amount", "Receipt on file");
            var expenseRow = 2;
            foreach (var expense in report.ExpenseRecords)
            {
                expenseSheet.Cell(expenseRow, 1).Value = expense.ExpenseDate.Date;
                expenseSheet.Cell(expenseRow, 2).Value = expense.Category;
                expenseSheet.Cell(expenseRow, 3).Value = expense.Description ?? string.Empty;
                expenseSheet.Cell(expenseRow, 4).Value = expense.Amount;
                expenseSheet.Cell(expenseRow, 5).Value = expense.HasReceipt ? "Yes" : "No";
                expenseRow++;
            }
            FormatMoney(expenseSheet, 4, 4);
            expenseSheet.Column(1).Style.DateFormat.Format = "yyyy-mm-dd";

            var salesSheet = workbook.Worksheets.Add("Sales");
            WriteHeader(salesSheet, "Date", "Item", "Quantity", "Gross", "Discount", "Sales tax", "Cost of goods",
                "Fees", "Shipping", "Payment method", "Sales channel", "Customer");
            var saleRow = 2;
            foreach (var sale in report.Sales)
            {
                salesSheet.Cell(saleRow, 1).Value = sale.SaleDate.Date;
                salesSheet.Cell(saleRow, 2).Value = sale.ItemName;
                salesSheet.Cell(saleRow, 3).Value = sale.Quantity;
                salesSheet.Cell(saleRow, 4).Value = sale.Subtotal;
                salesSheet.Cell(saleRow, 5).Value = sale.DiscountAmount;
                salesSheet.Cell(saleRow, 6).Value = sale.TaxAmount;
                salesSheet.Cell(saleRow, 7).Value = sale.COGS;
                salesSheet.Cell(saleRow, 8).Value = sale.PlatformFee;
                salesSheet.Cell(saleRow, 9).Value = sale.ShippingCost;
                salesSheet.Cell(saleRow, 10).Value = sale.PaymentMethod ?? string.Empty;
                salesSheet.Cell(saleRow, 11).Value = sale.SalesChannel ?? string.Empty;
                salesSheet.Cell(saleRow, 12).Value = sale.CustomerName ?? string.Empty;
                saleRow++;
            }
            FormatMoney(salesSheet, 4, 9);
            salesSheet.Column(1).Style.DateFormat.Format = "yyyy-mm-dd";

            if (report.HasMileage)
            {
                var mileageSheet = workbook.Worksheets.Add("Mileage");
                WriteHeader(mileageSheet, "Date", "Purpose", "Destination", "Distance", "Unit", "Rate", "Deduction", "Notes");
                var tripRow = 2;
                foreach (var trip in report.MileageTrips)
                {
                    mileageSheet.Cell(tripRow, 1).Value = trip.TripDate.Date;
                    mileageSheet.Cell(tripRow, 2).Value = trip.Purpose ?? string.Empty;
                    mileageSheet.Cell(tripRow, 3).Value = trip.Destination ?? string.Empty;
                    mileageSheet.Cell(tripRow, 4).Value = trip.Distance;
                    mileageSheet.Cell(tripRow, 5).Value = trip.DistanceUnit;
                    mileageSheet.Cell(tripRow, 6).Value = trip.RatePerUnit;
                    mileageSheet.Cell(tripRow, 7).Value = trip.Deduction;
                    mileageSheet.Cell(tripRow, 8).Value = trip.Notes ?? string.Empty;
                    tripRow++;
                }
                mileageSheet.Column(6).Style.NumberFormat.Format = "0.000";
                FormatMoney(mileageSheet, 7, 7);
                mileageSheet.Column(1).Style.DateFormat.Format = "yyyy-mm-dd";
            }

            if (report.LossRecords.Count > 0)
            {
                var lossSheet = workbook.Worksheets.Add("Stock losses");
                WriteHeader(lossSheet, "Date", "Item", "Reason", "Quantity", "Cost");
                var lossRow = 2;
                foreach (var loss in report.LossRecords)
                {
                    lossSheet.Cell(lossRow, 1).Value = loss.AdjustmentDate.Date;
                    lossSheet.Cell(lossRow, 2).Value = loss.InventoryItemName;
                    lossSheet.Cell(lossRow, 3).Value = loss.ReasonDisplay;
                    lossSheet.Cell(lossRow, 4).Value = Math.Abs(loss.QuantityChange);
                    lossSheet.Cell(lossRow, 5).Value = loss.TotalCost;
                    lossRow++;
                }
                FormatMoney(lossSheet, 5, 5);
                lossSheet.Column(1).Style.DateFormat.Format = "yyyy-mm-dd";
            }

            workbook.SaveAs(path);
        });

        private static void WriteHeader(IXLWorksheet sheet, params string[] headers)
        {
            for (var i = 0; i < headers.Length; i++)
            {
                sheet.Cell(1, i + 1).Value = headers[i];
                sheet.Column(i + 1).Width = Math.Max(14, headers[i].Length + 4);
            }
            sheet.Range(1, 1, 1, headers.Length).Style.Font.Bold = true;
            sheet.SheetView.FreezeRows(1);
        }

        private static void FormatMoney(IXLWorksheet sheet, int firstColumn, int lastColumn)
        {
            for (var column = firstColumn; column <= lastColumn; column++)
                sheet.Column(column).Style.NumberFormat.Format = "#,##0.00";
        }

        // ---- PDF ------------------------------------------------------------------------

        // US Letter at 72 dpi, matching the invoices.
        private const float PageWidth = 612f;
        private const float PageHeight = 792f;
        private const float Margin = 48f;
        private const float Right = PageWidth - Margin;
        private const float LineHeight = 18f;

        private static readonly SKColor Brand = new(0x51, 0x2B, 0xD4);
        private static readonly SKColor Ink = new(0x21, 0x21, 0x21);
        private static readonly SKColor Grey = new(0x75, 0x75, 0x75);
        private static readonly SKColor Rule = new(0xDD, 0xDD, 0xDD);

        /// <summary>
        /// Rendered with SkiaSharp for the same reason as the invoices: it is the one PDF
        /// backend that loads on Windows, Android and iOS alike.
        /// </summary>
        public Task ExportToPdfAsync(TaxYearReport report, string path) => Task.Run(() =>
        {
            using var regular = SKTypeface.FromFamilyName(null, SKFontStyleWeight.Normal, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)
                                ?? SKTypeface.Default;
            using var bold = SKTypeface.FromFamilyName(null, SKFontStyleWeight.Bold, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright)
                             ?? regular;

            using var stream = new SKFileWStream(path);
            using var document = SKDocument.CreatePdf(stream);
            var pdf = new PdfWriter(document, regular, bold, report);

            pdf.Text(report.Title, Margin, 20f, bold, Brand);
            pdf.Y += 26f;
            var identity = new List<string>();
            if (report.BusinessName != null) identity.Add(report.BusinessName);
            if (report.TaxId != null) identity.Add($"Tax ID {report.TaxId}");
            identity.Add($"1 Jan – 31 Dec {report.Year}");
            pdf.Text(string.Join("   ·   ", identity), Margin, 10.5f, regular, Grey);
            pdf.Y += 22f;

            pdf.Heading("Income");
            pdf.Amount("Gross sales", report.GrossSales);
            pdf.Amount("Discounts given", -report.Discounts);
            pdf.Amount("Net sales", report.NetSales, total: true);

            pdf.Heading("Cost of sales");
            pdf.Amount("Cost of goods sold", report.CostOfGoodsSold);
            pdf.Amount("Marketplace and payment fees", report.PlatformFees);
            pdf.Amount("Shipping paid", report.ShippingCosts);
            pdf.Amount("Stock lost, damaged or expired", report.InventoryLosses);
            pdf.Amount("Gross profit", report.GrossProfit, total: true);

            pdf.Heading("Expenses");
            if (report.Expenses.Count == 0)
                pdf.Note("No expenses recorded.");
            foreach (var expense in report.Expenses)
                pdf.Amount($"{expense.Label} ({expense.Count})", expense.Amount);
            pdf.Amount("Total expenses", report.TotalExpenses, total: true);

            pdf.Y += 6f;
            pdf.Amount("Net profit", report.NetProfit, total: true, emphasis: true);
            pdf.Amount("Sales tax collected (not income)", report.SalesTaxCollected);

            pdf.Heading("By quarter", rows: 5);
            pdf.Table(new[] { "Period", "Net sales", "Sales tax", "Costs", "Net profit" },
                report.Quarters.Select(q => new[]
                {
                    q.Label, Money(q.NetSales), Money(q.SalesTax), Money(q.Costs), Money(q.NetProfit)
                }));

            pdf.Heading("By month", rows: 13);
            pdf.Table(new[] { "Period", "Net sales", "Sales tax", "Costs", "Net profit" },
                report.Months.Select(m => new[]
                {
                    m.Label, Money(m.NetSales), Money(m.SalesTax), Money(m.Costs), Money(m.NetProfit)
                }));

            if (report.HasPaymentBreakdown)
            {
                pdf.Heading("How you were paid (amount received, sales tax included)", report.PaymentMethods.Count);
                foreach (var line in report.PaymentMethods)
                    pdf.Amount($"{line.Label} ({line.Count})", line.Amount);
            }

            if (report.HasChannelBreakdown)
            {
                pdf.Heading("Where you sold (net sales)", report.Channels.Count);
                foreach (var line in report.Channels)
                {
                    var label = line.Secondary > 0
                        ? $"{line.Label} ({line.Count}) — fees {Money(line.Secondary)}"
                        : $"{line.Label} ({line.Count})";
                    pdf.Amount(label, line.Amount);
                }
            }

            pdf.Heading("Notes");
            foreach (var note in report.Notes)
                pdf.Note(note);
            pdf.Note(Disclaimer);

            pdf.Finish();
            document.Close();
        });

        private static string Money(decimal amount) => amount.ToString("C2", CultureInfo.CurrentCulture);

        private sealed class PdfWriter
        {
            private readonly SKDocument _document;
            private readonly SKTypeface _regular;
            private readonly SKTypeface _bold;
            private readonly TaxYearReport _report;
            private SKCanvas _canvas = null!;
            private int _page;

            public float Y { get; set; }

            public PdfWriter(SKDocument document, SKTypeface regular, SKTypeface bold, TaxYearReport report)
            {
                _document = document;
                _regular = regular;
                _bold = bold;
                _report = report;
                BeginPage();
            }

            private void BeginPage()
            {
                _canvas = _document.BeginPage(PageWidth, PageHeight);
                _page++;
                Y = Margin + 12f;
            }

            private void EndPage()
            {
                Draw($"{_report.Title} — prepared {_report.GeneratedAt:d MMM yyyy} with Stock & Flow — page {_page}",
                    Margin, PageHeight - 28f, 8.5f, _regular, Grey, SKTextAlign.Left);
                _document.EndPage();
            }

            public void Finish() => EndPage();

            private void Ensure(float needed)
            {
                if (Y + needed <= PageHeight - Margin)
                    return;
                EndPage();
                BeginPage();
            }

            private void Draw(string text, float x, float baseline, float size, SKTypeface typeface, SKColor color, SKTextAlign align)
            {
                using var paint = new SKPaint
                {
                    Typeface = typeface,
                    TextSize = size,
                    Color = color,
                    IsAntialias = true,
                    TextAlign = align
                };
                _canvas.DrawText(text, x, baseline, paint);
            }

            private float Measure(string text, float size, SKTypeface typeface)
            {
                using var paint = new SKPaint { Typeface = typeface, TextSize = size };
                return paint.MeasureText(text);
            }

            public void Text(string text, float x, float size, SKTypeface typeface, SKColor color) =>
                Draw(text, x, Y, size, typeface, color, SKTextAlign.Left);

            /// <param name="rows">Rows that must fit on the page with the heading, so short tables are not split.</param>
            public void Heading(string text, int rows = 2)
            {
                Ensure(14f + LineHeight + LineHeight * Math.Min(rows, 20));
                Y += 14f;
                Draw(text.ToUpperInvariant(), Margin, Y, 9f, _bold, Brand, SKTextAlign.Left);
                Y += 6f;
                using var paint = new SKPaint { Color = Rule, StrokeWidth = 1f, Style = SKPaintStyle.Stroke };
                _canvas.DrawLine(Margin, Y, Right, Y, paint);
                Y += LineHeight - 3f;
            }

            public void Amount(string label, decimal amount, bool total = false, bool emphasis = false)
            {
                Ensure(LineHeight);
                var face = total ? _bold : _regular;
                var size = emphasis ? 12.5f : 10.5f;
                Draw(label, Margin, Y, size, face, Ink, SKTextAlign.Left);
                Draw(Money(amount), Right, Y, size, face, Ink, SKTextAlign.Right);
                Y += emphasis ? LineHeight + 4f : LineHeight;
            }

            public void Table(string[] headers, IEnumerable<string[]> rows)
            {
                var columnWidth = (Right - Margin - 70f) / (headers.Length - 1);

                void Row(string[] cells, SKTypeface face, SKColor color)
                {
                    Ensure(LineHeight);
                    Draw(cells[0], Margin, Y, 10f, face, color, SKTextAlign.Left);
                    for (var i = 1; i < cells.Length; i++)
                        Draw(cells[i], Margin + 70f + columnWidth * i, Y, 10f, face, color, SKTextAlign.Right);
                    Y += LineHeight - 2f;
                }

                Row(headers, _bold, Grey);
                foreach (var row in rows)
                    Row(row, _regular, Ink);
            }

            public void Note(string text)
            {
                const float size = 9.5f;
                foreach (var line in Wrap(text, size, Right - Margin))
                {
                    Ensure(14f);
                    Draw(line, Margin, Y, size, _regular, Grey, SKTextAlign.Left);
                    Y += 14f;
                }
                Y += 4f;
            }

            private IEnumerable<string> Wrap(string text, float size, float maxWidth)
            {
                var line = string.Empty;
                foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    var candidate = line.Length == 0 ? word : $"{line} {word}";
                    if (line.Length > 0 && Measure(candidate, size, _regular) > maxWidth)
                    {
                        yield return line;
                        line = word;
                    }
                    else
                    {
                        line = candidate;
                    }
                }
                if (line.Length > 0)
                    yield return line;
            }
        }
    }
}
