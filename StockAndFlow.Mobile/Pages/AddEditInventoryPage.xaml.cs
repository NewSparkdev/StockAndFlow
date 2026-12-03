using StockAndFlow.ViewModels;

namespace StockAndFlow.Mobile.Pages;

public partial class AddEditInventoryPage : ContentPage
{
	private readonly AddEditInventoryViewModel _viewModel;

	public AddEditInventoryPage(AddEditInventoryViewModel viewModel)
	{
		InitializeComponent();
		_viewModel = viewModel;
		BindingContext = viewModel;
		viewModel.CloseRequested += async (_, _) => await Navigation.PopModalAsync();
		ScanSkuButton.Clicked += OnScanSkuClicked;
		MakeBarcodeButton.Clicked += OnMakeBarcodeClicked;
		RestorePricingChoices();
		viewModel.PropertyChanged += (_, e) => RememberPricingChoice(e.PropertyName);
	}

	private const string FeePercentKey = "pricing_fee_percent";
	private const string FeeFixedKey = "pricing_fee_fixed";
	private const string TargetMarginKey = "pricing_target_margin";

	/// <summary>
	/// The fee rates and target margin describe how the seller trades, not one item, so the
	/// last ones used carry over to the next item instead of being typed in again.
	/// </summary>
	private void RestorePricingChoices()
	{
		try
		{
			if (Preferences.ContainsKey(FeePercentKey))
				_viewModel.FeePercent = (decimal)Preferences.Get(FeePercentKey, 0d);
			if (Preferences.ContainsKey(FeeFixedKey))
				_viewModel.FeeFixed = (decimal)Preferences.Get(FeeFixedKey, 0d);
			if (Preferences.ContainsKey(TargetMarginKey))
				_viewModel.TargetMarginPercent = (decimal)Preferences.Get(TargetMarginKey, 0d);
		}
		catch (Exception)
		{
			// A bad stored value only costs the convenience; the defaults stand.
		}
	}

	private void RememberPricingChoice(string? property)
	{
		switch (property)
		{
			case nameof(AddEditInventoryViewModel.FeePercent):
				Preferences.Set(FeePercentKey, (double)_viewModel.FeePercent);
				break;
			case nameof(AddEditInventoryViewModel.FeeFixed):
				Preferences.Set(FeeFixedKey, (double)_viewModel.FeeFixed);
				break;
			case nameof(AddEditInventoryViewModel.TargetMarginPercent):
				Preferences.Set(TargetMarginKey, (double)_viewModel.TargetMarginPercent);
				break;
		}
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		await _viewModel.InitializeAsync();
	}

	// Picker.SelectedItem two-way binding is unreliable on iOS when ItemsSource loads
	// asynchronously. Drive PendingComponent directly from the index instead.
	private void OnComponentPickerChanged(object? sender, EventArgs e)
	{
		var idx = ComponentPicker.SelectedIndex;
		_viewModel.PendingComponent = idx >= 0 ? _viewModel.AvailableComponents[idx] : null;
	}

	private void OnAddBomComponentClicked(object? sender, EventArgs e)
	{
		if (decimal.TryParse(PendingQtyEntry.Text, out var qty) && qty > 0)
			_viewModel.PendingQty = qty;
		_viewModel.AddBomComponent();
		ComponentPicker.SelectedIndex = -1;
		PendingQtyEntry.Text = "1";
	}

	private async void OnScanSkuClicked(object? sender, EventArgs e)
	{
		var scanPage = new BarcodeScanPage();
		scanPage.BarcodeDetected += (_, barcode) => _viewModel.Sku = barcode;
		await Navigation.PushAsync(scanPage);
	}

	private async void OnMakeBarcodeClicked(object? sender, EventArgs e)
	{
		try
		{
			var barcode = new StockAndFlow.Services.BarcodeService();

			// No SKU yet? Make one and put it in the field so the label and the item agree.
			if (string.IsNullOrWhiteSpace(_viewModel.Sku))
			{
				// Pass the codes already in use so the new one can't collide.
				_viewModel.Sku = barcode.GenerateSku(_viewModel.ExistingSkus);
				await DisplayAlert("Barcode created",
					$"This item had no code, so we made one: {_viewModel.Sku}\n\n" +
					"Remember to save the item so the code sticks.",
					"OK");
			}

			var code = _viewModel.Sku!.Trim();

			// CODE_128 is the scanner-friendly default; fall back to QR for anything with
			// characters it can't carry (accents, symbols).
			var symbology = barcode.CanEncode(code, StockAndFlow.Services.BarcodeSymbology.Code128)
				? StockAndFlow.Services.BarcodeSymbology.Code128
				: StockAndFlow.Services.BarcodeSymbology.QrCode;

			var png = barcode.CreateLabelPng(code, symbology,
				caption: string.IsNullOrWhiteSpace(_viewModel.Name) ? null : _viewModel.Name,
				scale: 6);

			var safeName = string.Join("_", code.Split(Path.GetInvalidFileNameChars()));
			var file = Path.Combine(FileSystem.CacheDirectory, $"barcode_{safeName}.png");
			await File.WriteAllBytesAsync(file, png);

			await Share.Default.RequestAsync(new ShareFileRequest
			{
				Title = "Barcode label",
				File = new ShareFile(file)
			});
		}
		catch (Exception ex)
		{
			await DisplayAlert("Couldn't create barcode", ex.Message, "OK");
		}
	}
}
