using Microsoft.Extensions.DependencyInjection;
using StockAndFlow.Services;

namespace StockAndFlow.Mobile.Pages;

/// <summary>
/// A year of the business laid out the way a tax return asks for it, with a PDF and a
/// spreadsheet to hand to an accountant. Part of advanced reports, so it sits behind Pro;
/// the raw data stays free through the Excel export.
/// </summary>
public class TaxReportPage : ContentPage
{
	private const string PdfMimeType = "application/pdf";
	private const string XlsxMimeType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

	private readonly TaxReportService _service;
	private readonly Picker _yearPicker = new() { Title = "Tax year" };
	private readonly VerticalStackLayout _body = new() { Spacing = 14 };
	private readonly Button _pdfButton = new() { Text = "Save as PDF" };
	private readonly Button _excelButton = new() { Text = "Save as spreadsheet" };
	private readonly ActivityIndicator _busy = new() { IsRunning = false, IsVisible = false };
	private TaxYearReport? _report;

	public TaxReportPage(IServiceProvider services)
	{
		_service = services.GetRequiredService<TaxReportService>();

		Title = "Tax-year summary";
		ToolbarItems.Add(new ToolbarItem("Close", null, async () => await Navigation.PopModalAsync()));

		_excelButton.Style = PageParts.Style("SecondaryButton");
		_yearPicker.SelectedIndexChanged += async (_, _) => await LoadSelectedYearAsync();
		_pdfButton.Clicked += async (_, _) => await ExportAsync(pdf: true);
		_excelButton.Clicked += async (_, _) => await ExportAsync(pdf: false);

		var yearRow = new Grid
		{
			ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) },
			ColumnSpacing = 12
		};
		yearRow.Add(new Label { Text = "Year", VerticalOptions = LayoutOptions.Center });
		yearRow.Add(_yearPicker, 1);

		Content = new ScrollView
		{
			Content = new VerticalStackLayout
			{
				Padding = 16,
				Spacing = 14,
				MaximumWidthRequest = 860,
				Children = { yearRow, _busy, _body, _pdfButton, _excelButton, PageParts.Caption(TaxReportService.Disclaimer) }
			}
		};
	}

	/// <summary>Opens the summary over whatever is on screen.</summary>
	public static Task OpenAsync()
	{
		var services = IPlatformApplication.Current!.Services;
		return MainThread.InvokeOnMainThreadAsync(() =>
		{
			var nav = Shell.Current?.Navigation ?? Application.Current?.Windows[0].Page?.Navigation;
			return nav?.PushModalAsync(new NavigationPage(new TaxReportPage(services))) ?? Task.CompletedTask;
		});
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		if (_yearPicker.ItemsSource != null)
			return;

		try
		{
			var now = DateTime.Now;
			var years = await _service.GetAvailableYearsAsync(now);
			_yearPicker.ItemsSource = years.Select(y => y.ToString()).ToList();

			// Early in the year people are filing for the one just ended.
			var preferred = now.Month <= 4 && years.Contains(now.Year - 1) ? now.Year - 1 : now.Year;
			_yearPicker.SelectedIndex = Math.Max(0, years.IndexOf(preferred));
		}
		catch (Exception ex)
		{
			await DisplayAlert("Couldn't load the summary", ex.Message, "OK");
		}
	}

	private async Task LoadSelectedYearAsync()
	{
		if (_yearPicker.SelectedItem is not string text || !int.TryParse(text, out var year))
			return;

		try
		{
			SetBusy(true);
			_report = await _service.BuildAsync(year, DateTime.Now);
			Render(_report);
		}
		catch (Exception ex)
		{
			await DisplayAlert("Couldn't build the summary", ex.Message, "OK");
		}
		finally
		{
			SetBusy(false);
		}
	}

	private void SetBusy(bool busy)
	{
		_busy.IsRunning = busy;
		_busy.IsVisible = busy;
		_pdfButton.IsEnabled = !busy && _report != null;
		_excelButton.IsEnabled = !busy && _report != null;
	}

	private void Render(TaxYearReport report)
	{
		_body.Clear();

		if (report.IsEmpty)
		{
			_body.Add(PageParts.Card(
				PageParts.Title($"Nothing recorded in {report.Year}"),
				PageParts.Caption("There are no sales or expenses dated in this year.")));
			return;
		}

		_body.Add(PageParts.Card(
			PageParts.Title("Income"),
			PageParts.Row("Gross sales", $"{report.GrossSales:C2}"),
			PageParts.Row("Discounts given", $"{-report.Discounts:C2}"),
			PageParts.Row("Net sales", $"{report.NetSales:C2}", bold: true),
			PageParts.Caption($"{report.SalesCount} sale(s). Sales tax is not included.")));

		_body.Add(PageParts.Card(
			PageParts.Title("Cost of sales"),
			PageParts.Row("Cost of goods sold", $"{report.CostOfGoodsSold:C2}"),
			PageParts.Row("Marketplace and payment fees", $"{report.PlatformFees:C2}"),
			PageParts.Row("Shipping paid", $"{report.ShippingCosts:C2}"),
			PageParts.Row("Stock lost, damaged or expired", $"{report.InventoryLosses:C2}"),
			PageParts.Row("Gross profit", $"{report.GrossProfit:C2}", bold: true)));

		var expenses = PageParts.Card(PageParts.Title("Expenses"));
		var expenseStack = (VerticalStackLayout)expenses.Content!;
		if (report.Expenses.Count == 0)
			expenseStack.Add(PageParts.Caption("No expenses recorded."));
		foreach (var line in report.Expenses)
			expenseStack.Add(PageParts.Row($"{line.Label} ({line.Count})", $"{line.Amount:C2}"));
		expenseStack.Add(PageParts.Row("Total expenses", $"{report.TotalExpenses:C2}", bold: true));
		if (report.HasMileage)
			expenseStack.Add(PageParts.Caption($"{TaxReportService.MileageLabel} is {report.MileageDistance} from the mileage log, at the rate saved on each trip."));
		_body.Add(expenses);

		var profitColor = report.NetProfit < 0 ? Color.FromArgb("#E5484D") : null;
		_body.Add(PageParts.Card(
			PageParts.Row("Net profit", $"{report.NetProfit:C2}", bold: true, valueColor: profitColor),
			PageParts.Row("Sales tax collected", $"{report.SalesTaxCollected:C2}"),
			PageParts.Caption("Sales tax is money held for the tax authority. It is shown here so you can check it against what you paid over; it is not part of profit.")));

		var quarters = PageParts.Card(PageParts.Title("By quarter"));
		var quarterStack = (VerticalStackLayout)quarters.Content!;
		foreach (var quarter in report.Quarters)
		{
			quarterStack.Add(PageParts.Row(quarter.Label, $"{quarter.NetProfit:C2}"));
			quarterStack.Add(PageParts.Caption($"Net sales {quarter.NetSales:C2} · costs {quarter.Costs:C2} · sales tax {quarter.SalesTax:C2}"));
		}
		_body.Add(quarters);

		if (report.HasPaymentBreakdown)
		{
			var paid = PageParts.Card(
				PageParts.Title("How you were paid"),
				PageParts.Caption("Amounts received, sales tax included — for checking against what a payment processor reports."));
			var paidStack = (VerticalStackLayout)paid.Content!;
			foreach (var line in report.PaymentMethods)
				paidStack.Add(PageParts.Row($"{line.Label} ({line.Count})", $"{line.Amount:C2}"));
			_body.Add(paid);
		}

		if (report.HasChannelBreakdown)
		{
			var channels = PageParts.Card(PageParts.Title("Where you sold"));
			var channelStack = (VerticalStackLayout)channels.Content!;
			foreach (var line in report.Channels)
			{
				channelStack.Add(PageParts.Row($"{line.Label} ({line.Count})", $"{line.Amount:C2}"));
				if (line.Secondary > 0)
					channelStack.Add(PageParts.Caption($"Fees paid {line.Secondary:C2}"));
			}
			_body.Add(channels);
		}

		var notes = PageParts.Card(PageParts.Title("Worth knowing"));
		var noteStack = (VerticalStackLayout)notes.Content!;
		foreach (var note in report.Notes)
			noteStack.Add(new Label { Text = note, FontSize = 13, LineBreakMode = LineBreakMode.WordWrap });
		_body.Add(notes);
	}

	private async Task ExportAsync(bool pdf)
	{
		if (_report == null)
			return;

		try
		{
			SetBusy(true);
			var fileName = TaxReportService.SuggestedFileName(_report, pdf ? "pdf" : "xlsx");
			var cachePath = Path.Combine(FileSystem.CacheDirectory, fileName);
			if (pdf)
				await _service.ExportToPdfAsync(_report, cachePath);
			else
				await _service.ExportToExcelAsync(_report, cachePath);

			var title = $"{_report.Year} tax-year summary";
			var saved = ExportImportPage.TrySaveToDownloads(cachePath, fileName, pdf ? PdfMimeType : XlsxMimeType);
			if (saved != null)
			{
				if (await DisplayAlert("Summary saved", $"Saved to {saved}", "Share", "Done"))
					await ExportImportPage.ShareFileAsync(cachePath, title);
			}
			else
			{
				// No public Downloads folder (iOS) — the share sheet is how it leaves the app.
				await ExportImportPage.ShareFileAsync(cachePath, title);
			}
		}
		catch (Exception ex)
		{
			await DisplayAlert("Couldn't save the summary", ex.Message, "OK");
		}
		finally
		{
			SetBusy(false);
		}
	}
}
