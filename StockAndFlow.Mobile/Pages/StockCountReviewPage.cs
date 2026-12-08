using Microsoft.Extensions.DependencyInjection;
using StockAndFlow.Services;

namespace StockAndFlow.Mobile.Pages;

/// <summary>
/// The last step of a stock count: what was counted, where it differs from the app's
/// figures, and the button that brings the stock in line.
/// </summary>
public class StockCountReviewPage : ContentPage
{
	private static readonly Color Short = Color.FromArgb("#E74C3C");
	private static readonly Color Over = Color.FromArgb("#F39C12");

	private readonly StockCountService _counts;
	private readonly BusinessSettingsService _business;
	private readonly VerticalStackLayout _body = new() { Spacing = 14 };
	private StockCountReview? _review;
	private bool _applying;

	public StockCountReviewPage(IServiceProvider services)
	{
		_counts = services.GetRequiredService<StockCountService>();
		_business = services.GetRequiredService<BusinessSettingsService>();

		Title = "Review count";
		ToolbarItems.Add(new ToolbarItem("Share", null, async () => await ShareAsync()));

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

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		try
		{
			_review = await _counts.BuildAsync();
			Render(_review);
		}
		catch (Exception ex)
		{
			_body.Clear();
			_body.Add(new Label { Text = $"Couldn't load the count: {ex.Message}" });
		}
	}

	private void Render(StockCountReview review)
	{
		_body.Clear();

		var differences = review.Differences;
		var summary = PageParts.Card(
			PageParts.Title("This count"),
			PageParts.Row("Items counted", $"{review.CountedItems} of {review.TotalItems}"),
			PageParts.Row("Match", review.MatchingItems.ToString()),
			PageParts.Row("Differ", differences.Count.ToString(), bold: true));
		var summaryStack = (VerticalStackLayout)summary.Content!;
		if (review.ShortageValue > 0)
			summaryStack.Add(PageParts.Row("Missing stock, at cost", $"{review.ShortageValue:C2}", valueColor: Short));
		if (review.SurplusValue > 0)
			summaryStack.Add(PageParts.Row("Extra stock, at cost", $"{review.SurplusValue:C2}", valueColor: Over));
		_body.Add(summary);

		if (differences.Count == 0)
		{
			_body.Add(PageParts.Card(
				PageParts.Title("Everything counted matches"),
				PageParts.Caption("Applying the count changes no quantities. It just closes the count.")));
		}
		else
		{
			var card = PageParts.Card(PageParts.Title("Differences"));
			var stack = (VerticalStackLayout)card.Content!;
			foreach (var row in differences)
			{
				var line = new Grid
				{
					ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
					RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto) },
					ColumnSpacing = 12,
					Padding = new Thickness(0, 4)
				};
				line.Add(new Label { Text = row.Item.Name, FontAttributes = FontAttributes.Bold, LineBreakMode = LineBreakMode.WordWrap });
				line.Add(new Label
				{
					Text = row.DifferenceDisplay,
					FontAttributes = FontAttributes.Bold,
					TextColor = row.Difference < 0 ? Short : Over,
					HorizontalTextAlignment = TextAlignment.End
				}, 1);
				line.Add(PageParts.Caption(
					$"Expected {StockCountService.Quantity(row.Expected, row.Item)} · counted {StockCountService.Quantity(row.Line!.Counted, row.Item)}"), 0, 1);
				var value = PageParts.Caption($"{row.ValueDifference:C2}");
				value.HorizontalTextAlignment = TextAlignment.End;
				line.Add(value, 1, 1);
				stack.Add(line);
			}
			_body.Add(card);
		}

		var apply = new Button { Text = "Apply count", IsEnabled = review.InProgress };
		apply.Clicked += async (_, _) => await ApplyAsync();
		_body.Add(apply);

		var uncounted = review.TotalItems - review.CountedItems;
		_body.Add(PageParts.Caption(
			"Applying sets each counted item to what you found and saves every difference as an inventory correction, so there is a record of it. "
			+ "Missing stock counts as a stock loss in Reports and the tax-year summary. "
			+ (uncounted > 0 ? $"The {uncounted} item(s) you didn't count stay as they are. " : string.Empty)
			+ "Sales recorded after an item was counted are kept."));
	}

	private async Task ApplyAsync()
	{
		if (_applying || _review == null)
			return;

		var changes = _review.Differences.Count;
		var question = changes == 0
			? "No quantities will change. Close this count?"
			: $"{changes} item(s) will be set to what you counted. You can undo one later by deleting its correction under Adjustments.";
		if (!await DisplayAlert("Apply this count?", question, "Apply", "Go back"))
			return;

		_applying = true;
		try
		{
			var result = await _counts.ApplyAsync(DateTime.Now);
			await DisplayAlert("Count applied",
				result.ItemsAdjusted == 0
					? $"{result.ItemsCounted} item(s) counted, all matching."
					: $"{result.ItemsCounted} item(s) counted, {result.ItemsAdjusted} corrected.",
				"OK");
			// The count is over, so leave the whole count screen, not just this step.
			var count = Navigation.NavigationStack.FirstOrDefault();
			await Navigation.PopToRootAsync(false);
			if (count != null)
				await count.Navigation.PopModalAsync();
		}
		catch (Exception ex)
		{
			await DisplayAlert("Couldn't apply the count", $"Nothing was changed. {ex.Message}", "OK");
		}
		finally
		{
			_applying = false;
		}
	}

	private async Task ShareAsync()
	{
		try
		{
			var review = _review ?? await _counts.BuildAsync();
			var business = await _business.GetSettingsAsync();
			await Share.Default.RequestAsync(new ShareTextRequest
			{
				Title = "Stock count",
				Text = StockCountService.ToShareText(review, business.BusinessName, DateTime.Now)
			});
		}
		catch (Exception ex)
		{
			await DisplayAlert("Couldn't share the count", ex.Message, "OK");
		}
	}
}
