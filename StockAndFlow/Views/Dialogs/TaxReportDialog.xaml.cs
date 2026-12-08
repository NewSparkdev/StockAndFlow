using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using StockAndFlow.Services;

namespace StockAndFlow.Views.Dialogs
{
    /// <summary>
    /// A year of the business laid out the way a tax return asks for it, with a PDF and a
    /// spreadsheet to hand to an accountant.
    /// </summary>
    public partial class TaxReportDialog : Window
    {
        private readonly TaxReportService _service;
        private TaxYearReport? _report;
        private bool _loading;

        public TaxReportDialog(IServiceProvider services)
        {
            InitializeComponent();
            _service = services.GetRequiredService<TaxReportService>();
            DisclaimerText.Text = TaxReportService.Disclaimer;
            Loaded += async (_, _) => await InitializeAsync();
        }

        private async Task InitializeAsync()
        {
            try
            {
                var now = DateTime.Now;
                var years = await _service.GetAvailableYearsAsync(now);

                // Early in the year people are filing for the one just ended.
                var preferred = now.Month <= 4 && years.Contains(now.Year - 1) ? now.Year - 1 : now.Year;

                _loading = true;
                YearPicker.ItemsSource = years;
                YearPicker.SelectedIndex = Math.Max(0, years.IndexOf(preferred));
                _loading = false;

                await LoadSelectedYearAsync();
            }
            catch (Exception ex)
            {
                _loading = false;
                MessageBox.Show(this, ex.Message, "Couldn't load the summary", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private async void OnYearChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_loading && IsLoaded)
                await LoadSelectedYearAsync();
        }

        private async Task LoadSelectedYearAsync()
        {
            if (YearPicker.SelectedItem is not int year)
                return;

            try
            {
                SetBusy(true);
                _report = await _service.BuildAsync(year, DateTime.Now);
                Render(_report);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Couldn't build the summary", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void SetBusy(bool busy)
        {
            Mouse.OverrideCursor = busy ? Cursors.Wait : null;
            var canExport = !busy && _report is { IsEmpty: false };
            PdfButton.IsEnabled = canExport;
            ExcelButton.IsEnabled = canExport;
        }

        private void Render(TaxYearReport report)
        {
            Body.Children.Clear();

            if (report.IsEmpty)
            {
                Body.Children.Add(Ui.Card(
                    Ui.Title($"Nothing recorded in {report.Year}"),
                    Ui.Caption("There are no sales or expenses dated in this year.")));
                return;
            }

            Body.Children.Add(Ui.Card(
                Ui.Title("Income"),
                Ui.Row("Gross sales", $"{report.GrossSales:C2}"),
                Ui.Row("Discounts given", $"{-report.Discounts:C2}"),
                Ui.Row("Net sales", $"{report.NetSales:C2}", bold: true),
                Ui.Caption($"{report.SalesCount} sale(s). Sales tax is not included.")));

            Body.Children.Add(Ui.Card(
                Ui.Title("Cost of sales"),
                Ui.Row("Cost of goods sold", $"{report.CostOfGoodsSold:C2}"),
                Ui.Row("Marketplace and payment fees", $"{report.PlatformFees:C2}"),
                Ui.Row("Shipping paid", $"{report.ShippingCosts:C2}"),
                Ui.Row("Stock lost, damaged or expired", $"{report.InventoryLosses:C2}"),
                Ui.Row("Gross profit", $"{report.GrossProfit:C2}", bold: true)));

            var expenses = Ui.Card(Ui.Title("Expenses"));
            if (report.Expenses.Count == 0)
                Ui.Body(expenses).Children.Add(Ui.Caption("No expenses recorded."));
            foreach (var line in report.Expenses)
                Ui.Body(expenses).Children.Add(Ui.Row($"{line.Label} ({line.Count})", $"{line.Amount:C2}"));
            Ui.Body(expenses).Children.Add(Ui.Row("Total expenses", $"{report.TotalExpenses:C2}", bold: true));
            if (report.HasMileage)
            {
                Ui.Body(expenses).Children.Add(Ui.Caption(
                    $"{TaxReportService.MileageLabel} is {report.MileageDistance} from the mileage log, at the rate saved on each trip."));
            }
            Body.Children.Add(expenses);

            Body.Children.Add(Ui.Card(
                Ui.Row("Net profit", $"{report.NetProfit:C2}", bold: true,
                    valueBrush: report.NetProfit < 0 ? Ui.Brush("Danger") : null),
                Ui.Row("Sales tax collected", $"{report.SalesTaxCollected:C2}"),
                Ui.Caption("Sales tax is money held for the tax authority. It is shown here so you can check it against what you paid over; it is not part of profit.")));

            var quarters = Ui.Card(Ui.Title("By quarter"));
            foreach (var quarter in report.Quarters)
            {
                Ui.Body(quarters).Children.Add(Ui.Row(quarter.Label, $"{quarter.NetProfit:C2}"));
                Ui.Body(quarters).Children.Add(Ui.Caption(
                    $"Net sales {quarter.NetSales:C2} · costs {quarter.Costs:C2} · sales tax {quarter.SalesTax:C2}"));
            }
            Body.Children.Add(quarters);

            if (report.HasPaymentBreakdown)
            {
                var paid = Ui.Card(
                    Ui.Title("How you were paid"),
                    Ui.Caption("Amounts received, sales tax included — for checking against what a payment processor reports."));
                foreach (var line in report.PaymentMethods)
                    Ui.Body(paid).Children.Add(Ui.Row($"{line.Label} ({line.Count})", $"{line.Amount:C2}"));
                Body.Children.Add(paid);
            }

            if (report.HasChannelBreakdown)
            {
                var channels = Ui.Card(Ui.Title("Where you sold"));
                foreach (var line in report.Channels)
                {
                    Ui.Body(channels).Children.Add(Ui.Row($"{line.Label} ({line.Count})", $"{line.Amount:C2}"));
                    if (line.Secondary > 0)
                        Ui.Body(channels).Children.Add(Ui.Caption($"Fees paid {line.Secondary:C2}"));
                }
                Body.Children.Add(channels);
            }

            if (report.Notes.Count > 0)
            {
                var notes = Ui.Card(Ui.Title("Worth knowing"));
                foreach (var note in report.Notes)
                {
                    var text = Ui.Text(note);
                    text.Margin = new Thickness(0, 0, 0, 6);
                    Ui.Body(notes).Children.Add(text);
                }
                Body.Children.Add(notes);
            }
        }

        private async void OnPdfClick(object sender, RoutedEventArgs e) => await ExportAsync(pdf: true);

        private async void OnExcelClick(object sender, RoutedEventArgs e) => await ExportAsync(pdf: false);

        private async Task ExportAsync(bool pdf)
        {
            if (_report == null)
                return;

            var extension = pdf ? "pdf" : "xlsx";
            var dialog = new SaveFileDialog
            {
                Filter = pdf ? "PDF (*.pdf)|*.pdf" : "Excel workbook (*.xlsx)|*.xlsx",
                FileName = TaxReportService.SuggestedFileName(_report, extension),
                DefaultExt = "." + extension,
                InitialDirectory = Ui.DownloadsFolder()
            };
            if (dialog.ShowDialog(this) != true)
                return;

            try
            {
                SetBusy(true);
                if (pdf)
                    await _service.ExportToPdfAsync(_report, dialog.FileName);
                else
                    await _service.ExportToExcelAsync(_report, dialog.FileName);
                SetBusy(false);

                if (MessageBox.Show(this, $"Saved to:\n{dialog.FileName}\n\nOpen it now?", "Summary saved",
                        MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                    Ui.OpenFile(dialog.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Couldn't save the summary", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                SetBusy(false);
            }
        }
    }
}
