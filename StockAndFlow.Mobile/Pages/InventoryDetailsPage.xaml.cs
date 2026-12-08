using StockAndFlow.Mobile.Services;
using StockAndFlow.Models;
using StockAndFlow.Platform;
using StockAndFlow.Services;

namespace StockAndFlow.Mobile.Pages;

public partial class InventoryDetailsPage : ContentPage
{
	private readonly InventoryItem _item;
	private readonly IEditorPresenter _editorPresenter;
	private readonly BomService _bomService;
	private readonly InventoryService _inventoryService;
	private readonly VariantService _variants;
	private readonly EntitlementService _entitlements;
	private bool _bomLoaded;

	public InventoryDetailsPage(
		InventoryItem item,
		IEditorPresenter editorPresenter,
		BomService bomService,
		InventoryService inventoryService,
		VariantService variants,
		EntitlementService entitlements)
	{
		InitializeComponent();
		_item = item;
		_editorPresenter = editorPresenter;
		_bomService = bomService;
		_inventoryService = inventoryService;
		_variants = variants;
		_entitlements = entitlements;
		BindingContext = item;
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();

		// Every time: this item may just have been edited, or renamed along with its
		// product from another variant, and stock on the other variants may have moved.
		await RefreshItemAsync();
		await LoadVariantsAsync();

		if (_bomLoaded) return;
		_bomLoaded = true;

		var components = await _bomService.GetComponentsForItemAsync(_item.Id);
		if (components.Count == 0) return;

		var all = await _inventoryService.GetAllItemsAsync();

		// Build rows on background thread, then marshal all UI mutations to main thread.
		bool isDark = Application.Current?.PlatformAppTheme == AppTheme.Dark;
		var qtyColor = Color.FromArgb(isDark ? "#9FA8DA" : "#3949AB");

		var rows = components
			.Select(c => (name: all.FirstOrDefault(i => i.Id == c.ComponentItemId)?.Name,
			              qty: $"× {c.QuantityPerUnit:G}"))
			.Where(r => r.name != null)
			.ToList();

		if (rows.Count == 0) return;

		MainThread.BeginInvokeOnMainThread(() =>
		{
			foreach (var (name, qty) in rows)
			{
				var row = new Grid
				{
					ColumnDefinitions =
					{
						new ColumnDefinition(GridLength.Star),
						new ColumnDefinition(GridLength.Auto)
					},
					Padding = new Thickness(4, 6)
				};
				row.Add(new Label { Text = name, VerticalOptions = LayoutOptions.Center }, 0, 0);
				row.Add(new Label
				{
					Text = qty,
					TextColor = qtyColor,
					FontAttributes = FontAttributes.Bold,
					VerticalOptions = LayoutOptions.Center
				}, 1, 0);
				BomList.Add(row);
			}
			BomSection.IsVisible = true;
		});
	}

	private async Task RefreshItemAsync()
	{
		try
		{
			var stored = await _inventoryService.GetItemByIdAsync(_item.Id);
			if (stored != null && !ReferenceEquals(stored, _item))
			{
				_item.Name = stored.Name;
				_item.ProductName = stored.ProductName;
				_item.VariantName = stored.VariantName;
				_item.VariantGroupId = stored.VariantGroupId;
				_item.QuantityOnHand = stored.QuantityOnHand;
			}
		}
		catch (Exception)
		{
			// The page still shows the item it was opened with.
		}

		BindingContext = null;
		BindingContext = _item;
	}

	private async Task LoadVariantsAsync()
	{
		try
		{
			var group = await _variants.GetGroupAsync(_item);
			VariantList.Clear();
			SeparateVariantButton.IsVisible = group != null;

			if (group == null)
			{
				VariantTitle.Text = "Variants";
				VariantCaption.Text = "Sold in more than one size, colour or scent? Add them as variants. Each keeps its own stock, code and price.";
				AddVariantsButton.Text = "Add variants";
				return;
			}

			VariantTitle.Text = $"Variants of {group.ProductName}";
			VariantCaption.Text = $"{group.Variants.Count} variant(s) · {group.TotalQuantityDisplay} in stock in all"
				+ (group.OutOfStockCount > 0 ? $" · {group.OutOfStockCount} out of stock" : string.Empty);
			AddVariantsButton.Text = "Add more variants";

			foreach (var variant in group.Variants)
			{
				var isThis = variant.Id == _item.Id;
				var row = new Grid
				{
					ColumnDefinitions =
					{
						new ColumnDefinition(GridLength.Star),
						new ColumnDefinition(GridLength.Auto),
						new ColumnDefinition(GridLength.Auto)
					},
					ColumnSpacing = 12,
					Padding = new Thickness(4, 8)
				};
				row.Add(new Label
				{
					Text = (variant.VariantName ?? variant.Name) + (isThis ? " (this one)" : string.Empty),
					FontAttributes = isThis ? FontAttributes.Bold : FontAttributes.None,
					VerticalOptions = LayoutOptions.Center,
					LineBreakMode = LineBreakMode.TailTruncation
				});
				row.Add(new Label
				{
					Text = variant.QuantityDisplay,
					TextColor = Color.FromArgb(variant.StockStatusColor),
					FontAttributes = FontAttributes.Bold,
					VerticalOptions = LayoutOptions.Center
				}, 1);
				row.Add(new Label
				{
					Text = $"{variant.SalePrice:C2}",
					VerticalOptions = LayoutOptions.Center
				}, 2);

				if (!isThis)
				{
					var target = variant;
					row.GestureRecognizers.Add(new TapGestureRecognizer
					{
						Command = new Command(async () => await _editorPresenter.ShowInventoryDetailsAsync(target))
					});
				}
				VariantList.Add(row);
			}
		}
		catch (Exception ex)
		{
			VariantCaption.Text = $"Couldn't load the variants: {ex.Message}";
		}
	}

	private async void OnAddVariantsClicked(object? sender, EventArgs e)
	{
		string? own = null;
		if (!_item.IsVariant)
		{
			own = await DisplayPromptAsync("Which variant is this?",
				$"\"{_item.Name}\" becomes the first variant. What sets it apart? For example Small, or Lavender.",
				"Next", "Cancel", placeholder: "Small");
			if (own == null)
				return;
			if (string.IsNullOrWhiteSpace(own))
			{
				await DisplayAlert("Name this variant", "Enter what sets this item apart from the others.", "OK");
				return;
			}
		}

		var typed = await DisplayPromptAsync("Add variants",
			"Type the other variants, separated by commas. Each one starts with no stock and copies this item's price, cost and other details.",
			"Add", "Cancel", placeholder: "Medium, Large");
		if (typed == null)
			return;

		var names = VariantService.ParseNames(typed);
		if (names.Count == 0)
		{
			await DisplayAlert("Nothing to add", "Enter at least one variant.", "OK");
			return;
		}

		try
		{
			// Each variant is an item, so the free plan's item limit applies to them too.
			if (!await _entitlements.IsProAsync())
			{
				var count = (await _inventoryService.GetAllItemsAsync()).Count;
				if (count + names.Count > EntitlementService.FreeMaxInventoryItems
					&& !await _entitlements.EnsureProAsync(
						$"The free plan includes {EntitlementService.FreeMaxInventoryItems} inventory items, and each variant counts as one. Pro removes the cap."))
					return;
			}

			var added = await _variants.AddVariantsAsync(_item, own, names, DateTime.Now);

			// The item was renamed in place when it became a variant; refresh the labels.
			BindingContext = null;
			BindingContext = _item;
			await LoadVariantsAsync();
			await DisplayAlert("Variants added",
				$"{added.Count} variant(s) added with no stock. Open each one to set its stock, code or price.", "OK");
		}
		catch (ArgumentException ex)
		{
			await DisplayAlert("Check the variants", ex.Message, "OK");
		}
		catch (Exception ex)
		{
			await DisplayAlert("Couldn't add the variants", ex.Message, "OK");
		}
	}

	private async void OnSeparateVariantClicked(object? sender, EventArgs e)
	{
		if (!await DisplayAlert("Separate this item?",
			$"\"{_item.Name}\" will stop being listed with the other variants. Its name, stock and sales stay as they are.",
			"Separate", "Cancel"))
			return;

		try
		{
			await _variants.RemoveFromGroupAsync(_item);
			await LoadVariantsAsync();
		}
		catch (Exception ex)
		{
			await DisplayAlert("Couldn't separate the item", ex.Message, "OK");
		}
	}

	private async void OnCloseClicked(object? sender, EventArgs e)
	{
		await Navigation.PopModalAsync();
	}

	private async void OnEditClicked(object? sender, EventArgs e)
	{
		await _editorPresenter.ShowEditInventoryAsync(_item);
		// Item was mutated in-place by the edit form; reset binding to refresh all labels.
		BindingContext = null;
		BindingContext = _item;
		_bomLoaded = false;
	}

}
