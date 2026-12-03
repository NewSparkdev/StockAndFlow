using Microsoft.Extensions.DependencyInjection;
using StockAndFlow.Models;
using StockAndFlow.Services;

namespace StockAndFlow.Mobile.Pages;

/// <summary>
/// The mileage log: business trips for a year and what they add up to as a deduction.
/// Free on every plan, like all record keeping; the year's total feeds the tax-year summary.
/// </summary>
public class MileagePage : ContentPage
{
	private readonly IServiceProvider _services;
	private readonly MileageService _mileage;
	private readonly Picker _yearPicker = new() { Title = "Year" };
	private readonly VerticalStackLayout _body = new() { Spacing = 12 };
	private bool _loading;

	public MileagePage(IServiceProvider services)
	{
		_services = services;
		_mileage = services.GetRequiredService<MileageService>();

		Title = "Mileage log";
		ToolbarItems.Add(new ToolbarItem("Add trip", null, async () => await OpenTripAsync(null)));
		ToolbarItems.Add(new ToolbarItem("Close", null, async () => await Navigation.PopModalAsync()));

		_yearPicker.SelectedIndexChanged += async (_, _) =>
		{
			if (!_loading)
				await LoadAsync();
		};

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
				Children = { yearRow, _body }
			}
		};
	}

	/// <summary>Opens the log over whatever is on screen.</summary>
	public static Task OpenAsync()
	{
		var services = IPlatformApplication.Current!.Services;
		return MainThread.InvokeOnMainThreadAsync(() =>
		{
			var nav = Shell.Current?.Navigation ?? Application.Current?.Windows[0].Page?.Navigation;
			return nav?.PushModalAsync(new NavigationPage(new MileagePage(services))) ?? Task.CompletedTask;
		});
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		// Rebuilt every time: the user may be coming back from adding or editing a trip.
		await LoadAsync();
	}

	private Task OpenTripAsync(MileageTrip? trip) =>
		Navigation.PushAsync(new MileageTripPage(_services, trip));

	private async Task LoadAsync()
	{
		try
		{
			var now = DateTime.Now;
			var years = await _mileage.GetYearsAsync(now);
			var selected = _yearPicker.SelectedItem is string text && int.TryParse(text, out var chosen) && years.Contains(chosen)
				? chosen
				: now.Year;

			_loading = true;
			_yearPicker.ItemsSource = years.Select(y => y.ToString()).ToList();
			_yearPicker.SelectedIndex = years.IndexOf(selected);
			_loading = false;

			Render(selected, await _mileage.GetTripsForYearAsync(selected));
		}
		catch (Exception ex)
		{
			_loading = false;
			_body.Clear();
			_body.Add(new Label { Text = $"Couldn't load the mileage log: {ex.Message}" });
		}
	}

	private void Render(int year, List<MileageTrip> trips)
	{
		_body.Clear();

		var summary = MileageService.Summarize(trips);
		_body.Add(PageParts.Card(
			PageParts.Title(year == DateTime.Now.Year ? $"{year} so far" : year.ToString()),
			PageParts.Row("Trips", summary.TripCount.ToString()),
			PageParts.Row("Distance", summary.DistanceDisplay),
			PageParts.Row("Deduction", $"{summary.Deduction:C2}", bold: true)));

		var add = new Button { Text = "Add a trip" };
		add.Clicked += async (_, _) => await OpenTripAsync(null);
		_body.Add(add);

		if (trips.Count == 0)
		{
			_body.Add(PageParts.Card(
				PageParts.Title("No trips logged"),
				PageParts.Caption("Log each drive you make for the business: markets and fairs, supply runs, the post office, meeting a customer. Driving between home and a regular place of work usually doesn't count.")));
		}

		foreach (var trip in trips)
			_body.Add(BuildTripRow(trip));

		if (summary.TripsWithoutPurpose > 0)
		{
			_body.Add(PageParts.Caption(
				$"{summary.TripsWithoutPurpose} trip(s) have no purpose recorded. Tax authorities expect the date, distance, destination and purpose of each trip."));
		}

		_body.Add(PageParts.Caption(
			"Each trip is worth its distance times the rate saved on it. The total appears in the tax-year summary as \"Vehicle mileage\". If you claim mileage at a per-mile rate, don't also claim fuel, repairs or insurance for the same vehicle. Not tax advice."));
	}

	private View BuildTripRow(MileageTrip trip)
	{
		var grid = new Grid
		{
			ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
			RowDefinitions = { new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto) },
			ColumnSpacing = 12,
			RowSpacing = 2
		};

		grid.Add(new Label
		{
			Text = trip.HasPurpose ? trip.Purpose : "No purpose recorded",
			FontAttributes = FontAttributes.Bold,
			LineBreakMode = LineBreakMode.TailTruncation
		});
		grid.Add(new Label
		{
			Text = $"{trip.Deduction:C2}",
			FontAttributes = FontAttributes.Bold,
			HorizontalTextAlignment = TextAlignment.End
		}, 1);

		var where = string.IsNullOrWhiteSpace(trip.Destination) ? string.Empty : $" · {trip.Destination}";
		var details = PageParts.Caption($"{trip.TripDate:d}{where}");
		details.LineBreakMode = LineBreakMode.TailTruncation;
		grid.Add(details, 0, 1);

		var distance = PageParts.Caption(trip.DistanceDisplay);
		distance.HorizontalTextAlignment = TextAlignment.End;
		grid.Add(distance, 1, 1);

		var card = new Border { Style = PageParts.Style("Card"), Content = grid };
		var tap = new TapGestureRecognizer();
		tap.Tapped += async (_, _) => await OpenTripAsync(trip);
		card.GestureRecognizers.Add(tap);
		return card;
	}
}
