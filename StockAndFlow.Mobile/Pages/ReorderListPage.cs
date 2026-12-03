using Microsoft.Extensions.DependencyInjection;
using StockAndFlow.Mobile.Services;
using StockAndFlow.Models;
using StockAndFlow.Platform;
using StockAndFlow.Services;

namespace StockAndFlow.Mobile.Pages;

/// <summary>
/// What to restock, grouped into the orders the user will actually place: one block per
/// supplier, plus the things they make themselves. Free on every plan — knowing you are
/// about to run out is not a premium feature.
/// </summary>
public class ReorderListPage : ContentPage
{
	private readonly ReorderService _reorder;
	private readonly RestockReminderService _reminders;
	private readonly BusinessSettingsService _business;
	private readonly IEditorPresenter _presenter;

	private readonly VerticalStackLayout _body = new() { Spacing = 14 };
	private readonly Switch _reminderSwitch = new() { VerticalOptions = LayoutOptions.Center };
	private bool _settingSwitch;
	private ReorderList? _list;

	public ReorderListPage(IServiceProvider services)
	{
		_reorder = services.GetRequiredService<ReorderService>();
		_reminders = services.GetRequiredService<RestockReminderService>();
		_business = services.GetRequiredService<BusinessSettingsService>();
		_presenter = services.GetRequiredService<IEditorPresenter>();

		Title = "Reorder list";
		ToolbarItems.Add(new ToolbarItem("Share", null, async () => await ShareAsync()));
		ToolbarItems.Add(new ToolbarItem("Close", null, async () => await Navigation.PopModalAsync()));

		_reminderSwitch.Toggled += OnReminderToggled;

		Content = new ScrollView
		{
			Content = new VerticalStackLayout
			{
				Padding = 16,
				Spacing = 14,
				MaximumWidthRequest = 860,
				Children = { _body }
			}
		};
	}

	/// <summary>Opens the list over whatever is on screen.</summary>
	public static Task OpenAsync()
	{
		var services = IPlatformApplication.Current!.Services;
		return MainThread.InvokeOnMainThreadAsync(() =>
		{
			var nav = Shell.Current?.Navigation ?? Application.Current?.Windows[0].Page?.Navigation;
			return nav?.PushModalAsync(new NavigationPage(new ReorderListPage(services))) ?? Task.CompletedTask;
		});
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		// Rebuilt every time: the user may be coming back from restocking an item.
		await LoadAsync();
	}

	private async Task LoadAsync()
	{
		try
		{
			_list = await _reorder.BuildAsync(DateTime.Now);
			Render(_list);
		}
		catch (Exception ex)
		{
			_body.Clear();
			_body.Add(new Label { Text = $"Couldn't build the reorder list: {ex.Message}" });
		}
	}

	private void Render(ReorderList list)
	{
		_body.Clear();

		if (list.IsEmpty)
		{
			_body.Add(PageParts.Card(
				PageParts.Title("Nothing needs restocking"),
				PageParts.Caption("Items appear here once they reach the low stock alert set on them. Open an item and set its alert level to have it watched.")));
		}
		else
		{
			var summary = list.Count == 1 ? "1 item to restock" : $"{list.Count} items to restock";
			if (list.EstimatedCost > 0)
				summary += $" · about {list.EstimatedCost:C2}";
			_body.Add(new Label { Text = summary, Style = PageParts.Style("SectionTitle") });
		}

		foreach (var group in list.Groups)
			_body.Add(BuildGroup(group));

		_body.Add(BuildReminderCard());

		if (list.SoldOutWithoutAlert.Count > 0)
		{
			var card = PageParts.Card(
				PageParts.Title("Sold out, no alert set"),
				PageParts.Caption("These have run out but have no low stock alert, so they are left off the list and out of reminders."));
			var stack = (VerticalStackLayout)card.Content!;
			foreach (var item in list.SoldOutWithoutAlert)
				stack.Add(Tappable(new Label { Text = item.Name }, item));
			_body.Add(card);
		}

		if (!list.IsEmpty)
		{
			_body.Add(PageParts.Caption(
				$"Suggested amounts bring you back to twice the alert level, or cover the last {ReorderService.LookBackDays} days of sales if that is more. Costs use each item's cost per unit. Tap an item to open it."));
		}
	}

	private View BuildGroup(ReorderGroup group)
	{
		var header = PageParts.Row(group.Title, group.EstimatedCost > 0 ? $"{group.EstimatedCost:C2}" : string.Empty, bold: true);
		((Label)header.Children[0]).Style = PageParts.Style("SectionTitle");

		var card = PageParts.Card(header);
		var stack = (VerticalStackLayout)card.Content!;

		foreach (var line in group.Lines)
		{
			var action = line.SuggestedQuantity > 0
				? $"{(group.IsMade ? "Make" : "Buy")} {line.SuggestedDisplay}"
				: "Check stock";

			var row = new Grid
			{
				ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
				RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto) },
				ColumnSpacing = 12,
				Padding = new Thickness(0, 4)
			};
			row.Add(new Label { Text = line.Name, FontAttributes = FontAttributes.Bold, LineBreakMode = LineBreakMode.WordWrap });
			row.Add(new Label { Text = action, FontAttributes = FontAttributes.Bold, HorizontalTextAlignment = TextAlignment.End }, 1);

			var stock = PageParts.Caption(line.IsOutOfStock ? $"Out of stock · alert at {line.Item.MinimumStockDisplay}" : line.StockDisplay);
			stock.TextColor = Color.FromArgb(line.StatusColor);
			row.Add(stock, 0, 1);
			if (line.EstimatedCost > 0)
			{
				var cost = PageParts.Caption($"{line.EstimatedCost:C2}");
				cost.HorizontalTextAlignment = TextAlignment.End;
				row.Add(cost, 1, 1);
			}

			var usage = PageParts.Caption(line.UsageDisplay);
			row.Add(usage, 0, 2);
			Grid.SetColumnSpan(usage, 2);

			stack.Add(Tappable(row, line.Item));
		}

		return card;
	}

	private View BuildReminderCard()
	{
		_settingSwitch = true;
		_reminderSwitch.IsToggled = _reminders.IsEnabled;
		_settingSwitch = false;

		// A view can have only one parent; the switch moves to the freshly built card.
		(_reminderSwitch.Parent as Layout)?.Remove(_reminderSwitch);

		var header = new Grid
		{
			ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
			ColumnSpacing = 12
		};
		header.Add(PageParts.Title("Morning reminder"));
		header.Add(_reminderSwitch, 1);

		return PageParts.Card(
			header,
			PageParts.Caption("A notification at 9 am when something new reaches its alert level. It won't repeat for the same items more than once a week."));
	}

	private View Tappable(View view, InventoryItem item)
	{
		view.GestureRecognizers.Add(new TapGestureRecognizer
		{
			Command = new Command(async () => await _presenter.ShowInventoryDetailsAsync(item))
		});
		return view;
	}

	private async void OnReminderToggled(object? sender, ToggledEventArgs e)
	{
		if (_settingSwitch)
			return;

		if (!e.Value)
		{
			_reminders.Disable();
			return;
		}

		if (await _reminders.EnableAsync())
			return;

		_settingSwitch = true;
		_reminderSwitch.IsToggled = false;
		_settingSwitch = false;
		await DisplayAlert("Notifications are off",
			"Stock & Flow isn't allowed to send notifications. Turn them on for the app in your phone's settings, then try again.",
			"OK");
	}

	private async Task ShareAsync()
	{
		try
		{
			var list = _list ?? await _reorder.BuildAsync(DateTime.Now);
			var business = await _business.GetSettingsAsync();
			await Share.Default.RequestAsync(new ShareTextRequest
			{
				Title = "Reorder list",
				Text = ReorderService.ToShareText(list, business.BusinessName)
			});
		}
		catch (Exception ex)
		{
			await DisplayAlert("Couldn't share the list", ex.Message, "OK");
		}
	}
}
