using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using StockAndFlow.Mobile.Behaviors;
using StockAndFlow.Models;
using StockAndFlow.Services;
using AndroidWindow = Microsoft.Maui.Controls.PlatformConfiguration.AndroidSpecific.Application;
using SoftInputAdjust = Microsoft.Maui.Controls.PlatformConfiguration.AndroidSpecific.WindowSoftInputModeAdjust;

namespace StockAndFlow.Mobile.Pages;

/// <summary>
/// Stock count mode: every item with a box for what is really on the shelf. Entries are
/// kept as they are typed, so the count can be left and picked up again; nothing changes
/// in stock until the count is reviewed and applied. Free on every plan.
/// </summary>
public class StockCountPage : ContentPage
{
	private const string AllCategories = "All categories";

	private readonly IServiceProvider _services;
	private readonly StockCountService _counts;

	private readonly Label _progressLabel = new() { FontAttributes = FontAttributes.Bold };
	private readonly Label _startedLabel = PageParts.Caption(string.Empty);
	private readonly ProgressBar _progress = new();
	private readonly SearchBar _search = new() { Placeholder = "Search name, SKU or category" };
	private readonly Picker _category = new() { Title = "Category" };
	private readonly Switch _leftOnly = new() { VerticalOptions = LayoutOptions.Center };
	private readonly CollectionView _list = new() { SelectionMode = SelectionMode.None };
	private readonly Button _review = new() { Text = "Review and apply" };
	private readonly Button _discard = new() { Text = "Discard count", Style = PageParts.Style("SecondaryButton") };

	private List<StockCountRowModel> _rows = new();
	private string? _pendingCode;
	private bool _loading;

	public StockCountPage(IServiceProvider services)
	{
		_services = services;
		_counts = services.GetRequiredService<StockCountService>();

		Title = "Stock count";
		ToolbarItems.Add(new ToolbarItem("Scan", null, async () => await ScanAsync()));
		ToolbarItems.Add(new ToolbarItem("Close", null, async () => await Navigation.PopModalAsync()));

		_search.TextChanged += (_, _) => ApplyFilter();
		_category.SelectedIndexChanged += (_, _) => ApplyFilter();
		_leftOnly.Toggled += (_, _) => ApplyFilter();
		_review.Clicked += async (_, _) => await Navigation.PushAsync(new StockCountReviewPage(_services));
		_discard.Clicked += async (_, _) => await DiscardAsync();

		_list.ItemTemplate = new DataTemplate(BuildRow);
		_list.EmptyView = new Label
		{
			Text = "No items match.",
			HorizontalTextAlignment = TextAlignment.Center,
			Margin = new Thickness(0, 24),
			Style = PageParts.Style("Caption")
		};

		var filterRow = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Auto),
				new ColumnDefinition(GridLength.Auto)
			},
			ColumnSpacing = 10
		};
		filterRow.Add(_category);
		filterRow.Add(new Label { Text = "Left to count", VerticalOptions = LayoutOptions.Center }, 1);
		filterRow.Add(_leftOnly, 2);

		var header = new VerticalStackLayout
		{
			Spacing = 6,
			Padding = new Thickness(16, 12, 16, 4),
			Children =
			{
				_progressLabel,
				_progress,
				_startedLabel,
				_search,
				filterRow
			}
		};

		// Scrolls away with the list, leaving more rows in view while the keyboard is up.
		var hint = PageParts.Caption("Enter what is on the shelf. Leave a box empty for anything you haven't counted; it stays as it is.");
		hint.Margin = new Thickness(16, 4, 16, 4);
		_list.Header = hint;

		var footer = new Grid
		{
			ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
			ColumnSpacing = 12,
			Padding = new Thickness(16, 8, 16, 12)
		};
		footer.Add(_discard);
		footer.Add(_review, 1);

		var layout = new Grid
		{
			RowDefinitions =
			{
				new RowDefinition(GridLength.Auto),
				new RowDefinition(GridLength.Star),
				new RowDefinition(GridLength.Auto)
			},
			MaximumWidthRequest = 860
		};
		layout.Add(header);
		layout.Add(_list, 0, 1);
		layout.Add(footer, 0, 2);
		Content = layout;
	}

	/// <summary>Opens the count over whatever is on screen.</summary>
	public static Task OpenAsync()
	{
		var services = IPlatformApplication.Current!.Services;
		return MainThread.InvokeOnMainThreadAsync(() =>
		{
			var nav = Shell.Current?.Navigation ?? Application.Current?.Windows[0].Page?.Navigation;
			return nav?.PushModalAsync(new NavigationPage(new StockCountPage(services))) ?? Task.CompletedTask;
		});
	}

	private SoftInputAdjust? _previousAdjust;

	protected override void OnDisappearing()
	{
		base.OnDisappearing();
		if (_previousAdjust.HasValue && Application.Current != null)
			AndroidWindow.SetWindowSoftInputModeAdjust(Application.Current, _previousAdjust.Value);
		_previousAdjust = null;
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		// On Android the keyboard would otherwise cover the bottom rows and the buttons;
		// shrinking the window keeps the whole list reachable while typing.
		if (Application.Current != null)
		{
			_previousAdjust = AndroidWindow.GetWindowSoftInputModeAdjust(Application.Current);
			AndroidWindow.SetWindowSoftInputModeAdjust(Application.Current, SoftInputAdjust.Resize);
		}

		// Rebuilt every time: stock may have moved, or the count been applied, while away.
		await LoadAsync();

		var code = _pendingCode;
		_pendingCode = null;
		if (code != null)
			await CountScannedAsync(code);
	}

	private async Task LoadAsync()
	{
		try
		{
			var review = await _counts.BuildAsync();
			_rows = review.Rows.Select(r => new StockCountRowModel(r, OnRowChanged)).ToList();

			var chosen = _category.SelectedItem as string;
			var categories = new List<string> { AllCategories };
			categories.AddRange(_rows
				.Select(r => r.Item.Category?.Trim())
				.Where(c => !string.IsNullOrEmpty(c))
				.Distinct(StringComparer.CurrentCultureIgnoreCase)
				.OrderBy(c => c, StringComparer.CurrentCultureIgnoreCase)!);

			_loading = true;
			_category.ItemsSource = categories;
			_category.SelectedIndex = Math.Max(0, chosen == null ? 0 : categories.IndexOf(chosen));
			_category.IsVisible = categories.Count > 2;
			_loading = false;

			_startedLabel.Text = review.StartedAt.HasValue ? $"Count started {review.StartedAt.Value:g}" : string.Empty;
			_startedLabel.IsVisible = review.StartedAt.HasValue;

			ApplyFilter();
			UpdateProgress();
		}
		catch (Exception ex)
		{
			_loading = false;
			await DisplayAlert("Couldn't load the count", ex.Message, "OK");
		}
	}

	private void ApplyFilter()
	{
		if (_loading)
			return;

		var term = _search.Text?.Trim();
		var category = _category.SelectedItem as string;
		IEnumerable<StockCountRowModel> rows = _rows;

		if (!string.IsNullOrEmpty(category) && category != AllCategories)
			rows = rows.Where(r => string.Equals(r.Item.Category?.Trim(), category, StringComparison.CurrentCultureIgnoreCase));
		if (_leftOnly.IsToggled)
			rows = rows.Where(r => !r.IsCounted);
		if (!string.IsNullOrEmpty(term))
		{
			rows = rows.Where(r =>
				r.Item.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
				(r.Item.Sku?.Contains(term, StringComparison.CurrentCultureIgnoreCase) ?? false) ||
				(r.Item.Category?.Contains(term, StringComparison.CurrentCultureIgnoreCase) ?? false));
		}

		_list.ItemsSource = rows.ToList();
	}

	private void UpdateProgress()
	{
		var counted = _rows.Count(r => r.IsCounted);
		var different = _rows.Count(r => r.HasDifference);
		_progressLabel.Text = _rows.Count == 0
			? "No items to count yet"
			: $"{counted} of {_rows.Count} counted" + (different > 0 ? $" · {different} with a difference" : string.Empty);
		_progress.Progress = _rows.Count == 0 ? 0 : (double)counted / _rows.Count;
		_review.IsEnabled = counted > 0;
		_discard.IsEnabled = counted > 0;
	}

	private async void OnRowChanged(StockCountRowModel row)
	{
		UpdateProgress();
		try
		{
			if (row.Counted.HasValue)
				await _counts.SetCountAsync(row.Item, row.Counted.Value, DateTime.Now);
			else
				await _counts.ClearCountAsync(row.Item.Id);
		}
		catch (Exception ex)
		{
			await DisplayAlert("Couldn't keep that count", ex.Message, "OK");
		}
	}

	private static View BuildRow()
	{
		var name = new Label { FontAttributes = FontAttributes.Bold, LineBreakMode = LineBreakMode.TailTruncation };
		name.SetBinding(Label.TextProperty, static (StockCountRowModel r) => r.Name);

		var detail = PageParts.Caption(string.Empty);
		detail.LineBreakMode = LineBreakMode.TailTruncation;
		detail.SetBinding(Label.TextProperty, static (StockCountRowModel r) => r.Detail);

		var difference = new Label { FontSize = 12, FontAttributes = FontAttributes.Bold };
		difference.SetBinding(Label.TextProperty, static (StockCountRowModel r) => r.DifferenceText);
		difference.SetBinding(Label.TextColorProperty, static (StockCountRowModel r) => r.DifferenceColor);

		var same = new Button
		{
			Text = "Same",
			Style = PageParts.Style("SecondaryButton"),
			Padding = new Thickness(10, 0),
			HeightRequest = 40,
			VerticalOptions = LayoutOptions.Center
		};
		same.SetBinding(Button.CommandProperty, static (StockCountRowModel r) => r.SameCommand);
		SemanticProperties.SetDescription(same, "Counted the same as expected");

		var entry = new Entry
		{
			Keyboard = Keyboard.Numeric,
			Placeholder = "—",
			HorizontalTextAlignment = TextAlignment.End,
			VerticalOptions = LayoutOptions.Center,
			ReturnType = ReturnType.Done
		};
		entry.Behaviors.Add(new NumericEntryBehavior { AllowDecimal = true, AllowNegative = false });
		entry.SetBinding(Entry.TextProperty, static (StockCountRowModel r) => r.CountText, BindingMode.TwoWay);
		SemanticProperties.SetHint(entry, "Quantity counted");

		var grid = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition(GridLength.Star),
				new ColumnDefinition(GridLength.Auto),
				new ColumnDefinition(new GridLength(92))
			},
			RowDefinitions =
			{
				new RowDefinition(GridLength.Auto),
				new RowDefinition(GridLength.Auto),
				new RowDefinition(GridLength.Auto)
			},
			ColumnSpacing = 10,
			RowSpacing = 1,
			Padding = new Thickness(16, 8)
		};
		grid.Add(name);
		grid.Add(detail, 0, 1);
		grid.Add(difference, 0, 2);
		grid.Add(same, 1);
		Grid.SetRowSpan(same, 3);
		grid.Add(entry, 2);
		Grid.SetRowSpan(entry, 3);
		return grid;
	}

	private async Task ScanAsync()
	{
		var scanPage = new BarcodeScanPage();
		// Handled once this page is back on screen; a prompt can't open mid-navigation.
		scanPage.BarcodeDetected += (_, barcode) => _pendingCode = barcode;
		await Navigation.PushAsync(scanPage);
	}

	private async Task CountScannedAsync(string code)
	{
		var row = _rows.FirstOrDefault(r => r.Item.Id == StockCountService.FindByCode(_rows.Select(x => x.Item), code)?.Id);
		if (row == null)
		{
			await DisplayAlert("No item with that code", $"Nothing in your inventory has the SKU \"{code}\".", "OK");
			return;
		}

		var already = row.Counted ?? 0;
		var message = $"Expected {StockCountService.Quantity(row.Item.QuantityOnHand, row.Item)}."
			+ (row.IsCounted
				? $" This adds to the {StockCountService.Quantity(already, row.Item)} already counted."
				: " How many did you find?");
		var answer = await DisplayPromptAsync(row.Item.Name, message, "Add", "Cancel",
			placeholder: "Quantity", keyboard: Keyboard.Numeric);
		if (answer == null)
			return;

		if (!decimal.TryParse(answer, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount) || amount <= 0)
		{
			await DisplayAlert("Check the amount", "Enter a number above zero.", "OK");
			return;
		}

		try
		{
			await _counts.AddToCountAsync(row.Item, amount, DateTime.Now);
			await LoadAsync();
		}
		catch (Exception ex)
		{
			await DisplayAlert("Couldn't keep that count", ex.Message, "OK");
		}
	}

	private async Task DiscardAsync()
	{
		if (!await DisplayAlert("Discard this count?",
			"Everything entered so far is thrown away. Your stock is not changed.", "Discard", "Keep counting"))
			return;

		try
		{
			await _counts.DiscardAsync();
			await LoadAsync();
		}
		catch (Exception ex)
		{
			await DisplayAlert("Couldn't discard the count", ex.Message, "OK");
		}
	}

}

/// <summary>One item in the stock count list, with the text in its count box.</summary>
internal sealed class StockCountRowModel : INotifyPropertyChanged
{
	private static readonly Color Short = Color.FromArgb("#E74C3C");
	private static readonly Color Over = Color.FromArgb("#F39C12");
	private static readonly Color Match = Color.FromArgb("#27AE60");

	private readonly Action<StockCountRowModel> _changed;
	private readonly decimal _expected;
	private string _countText;

	public StockCountRowModel(StockCountRow row, Action<StockCountRowModel> changed)
	{
		Item = row.Item;
		_changed = changed;
		_expected = row.Expected;
		Counted = row.Counted;
		_countText = row.Counted.HasValue ? Format(row.Counted.Value) : string.Empty;
		SameCommand = new Command(() => CountText = Format(Item.QuantityOnHand));
	}

	public event PropertyChangedEventHandler? PropertyChanged;

	public InventoryItem Item { get; }
	public Command SameCommand { get; }
	public decimal? Counted { get; private set; }
	public bool IsCounted => Counted.HasValue;
	public bool HasDifference => Counted.HasValue && Counted.Value != _expectedNow;

	public string Name => Item.Name;

	public string Detail
	{
		get
		{
			var text = $"Expected {StockCountService.Quantity(_expectedNow, Item)}";
			if (!string.IsNullOrWhiteSpace(Item.Sku))
				text += $" · {Item.Sku}";
			else if (!string.IsNullOrWhiteSpace(Item.Category))
				text += $" · {Item.Category}";
			return text;
		}
	}

	public string DifferenceText
	{
		get
		{
			if (!Counted.HasValue)
				return string.Empty;
			var difference = Counted.Value - _expectedNow;
			if (difference == 0)
				return "Matches";
			return $"{StockCountService.Quantity(Math.Abs(difference), Item)} {(difference < 0 ? "short" : "over")}";
		}
	}

	public Color DifferenceColor
	{
		get
		{
			if (!Counted.HasValue || Counted.Value == _expectedNow)
				return Match;
			return Counted.Value < _expectedNow ? Short : Over;
		}
	}

	public string CountText
	{
		get => _countText;
		set
		{
			value ??= string.Empty;
			if (_countText == value)
				return;
			_countText = value;

			decimal? counted = null;
			if (!string.IsNullOrWhiteSpace(value))
			{
				// Text that isn't a number yet (a lone separator) leaves the last count standing.
				if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.CurrentCulture, out var parsed) || parsed < 0)
				{
					Raise(nameof(CountText));
					return;
				}
				counted = parsed;
			}

			// A fresh entry is measured against the stock held now, as the service does.
			_edited = true;
			if (counted != Counted)
			{
				Counted = counted;
				_changed(this);
			}

			Raise(nameof(CountText));
			Raise(nameof(Detail));
			Raise(nameof(DifferenceText));
			Raise(nameof(DifferenceColor));
		}
	}

	private bool _edited;

	/// <summary>What the count is compared with: the saved snapshot until the row is edited.</summary>
	private decimal _expectedNow => _edited ? Item.QuantityOnHand : _expected;

	private static string Format(decimal value) => value.ToString("0.###", CultureInfo.CurrentCulture);

	private void Raise(string property) =>
		PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
