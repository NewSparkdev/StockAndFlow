using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using StockAndFlow.Mobile.Behaviors;
using StockAndFlow.Models;
using StockAndFlow.Services;

namespace StockAndFlow.Mobile.Pages;

/// <summary>
/// Adds or edits one trip in the mileage log. The rate starts at the standard one for the
/// trip's date and follows the date while the user leaves it alone; once they type their
/// own, it stays theirs.
/// </summary>
public class MileageTripPage : ContentPage
{
	private readonly MileageService _mileage;
	private readonly MileageTrip? _existing;

	private readonly DatePicker _date = new() { MaximumDate = DateTime.Today.AddDays(1) };
	private readonly Entry _distance = new() { Keyboard = Keyboard.Numeric, Placeholder = "0" };
	private readonly Picker _unit = new() { ItemsSource = new List<string> { "Miles", "Kilometres" } };
	private readonly Switch _roundTrip = new() { VerticalOptions = LayoutOptions.Center };
	private readonly Entry _purpose = new() { Placeholder = "Craft fair, supplies run, post office…" };
	private readonly Entry _destination = new() { Placeholder = "Optional" };
	private readonly Entry _rate = new() { Keyboard = Keyboard.Numeric, Placeholder = "0" };
	private readonly Label _rateHint = PageParts.Caption(string.Empty);
	private readonly Label _deduction = new() { FontAttributes = FontAttributes.Bold, FontSize = 16 };
	private readonly Editor _notes = new() { HeightRequest = 70, Placeholder = "Optional" };

	private DateTime _lastDate;
	private string _lastUnit = MileageService.Miles;
	private bool _ready;

	public MileageTripPage(IServiceProvider services, MileageTrip? existing)
	{
		_mileage = services.GetRequiredService<MileageService>();
		_existing = existing;

		Title = existing == null ? "Add trip" : "Edit trip";

		_distance.Behaviors.Add(new NumericEntryBehavior { AllowDecimal = true, AllowNegative = false });
		_rate.Behaviors.Add(new NumericEntryBehavior { AllowDecimal = true, AllowNegative = false });

		_date.DateSelected += (_, _) => OnDateOrUnitChanged();
		_unit.SelectedIndexChanged += (_, _) => OnDateOrUnitChanged();
		_distance.TextChanged += (_, _) => UpdateDeduction();
		_rate.TextChanged += (_, _) => UpdateDeduction();
		_roundTrip.Toggled += (_, _) => UpdateDeduction();

		var distanceRow = new Grid
		{
			ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star) },
			ColumnSpacing = 12
		};
		distanceRow.Add(_distance);
		distanceRow.Add(_unit, 1);

		var roundTripRow = new Grid
		{
			ColumnDefinitions = { new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto) },
			IsVisible = existing == null
		};
		roundTripRow.Add(new Label { Text = "There and back (doubles the distance)", VerticalOptions = LayoutOptions.Center });
		roundTripRow.Add(_roundTrip, 1);

		var save = new Button { Text = "Save" };
		save.Clicked += async (_, _) => await SaveAsync();

		var stack = new VerticalStackLayout
		{
			Padding = 16,
			Spacing = 10,
			MaximumWidthRequest = 720,
			Children =
			{
				new Label { Text = "Date" },
				_date,
				new Label { Text = "Distance driven" },
				distanceRow,
				roundTripRow,
				new Label { Text = "Purpose" },
				_purpose,
				new Label { Text = "Where to" },
				_destination,
				new Label { Text = "Rate" },
				_rate,
				_rateHint,
				_deduction,
				new Label { Text = "Notes" },
				_notes,
				save
			}
		};

		if (existing != null)
		{
			var delete = new Button { Text = "Delete trip", Style = PageParts.Style("DangerButton") };
			delete.Clicked += async (_, _) => await DeleteAsync();
			stack.Add(delete);
		}

		Content = new ScrollView { Content = stack };
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		if (_ready)
			return;

		try
		{
			if (_existing != null)
			{
				_date.Date = _existing.TripDate;
				_distance.Text = Format(_existing.Distance);
				SetUnit(_existing.DistanceUnit);
				_rate.Text = Format(_existing.RatePerUnit);
				_purpose.Text = _existing.Purpose;
				_destination.Text = _existing.Destination;
				_notes.Text = _existing.Notes;
			}
			else
			{
				_date.Date = DateTime.Today;
				var (unit, rate) = await _mileage.SuggestDefaultsAsync(DateTime.Today);
				SetUnit(unit);
				_rate.Text = rate > 0 ? Format(rate) : string.Empty;
			}
		}
		catch (Exception ex)
		{
			await DisplayAlert("Couldn't load the trip", ex.Message, "OK");
		}

		_lastDate = SelectedDate;
		_lastUnit = SelectedUnit;
		_ready = true;
		UpdateRateHint();
		UpdateDeduction();
	}

	// DatePicker.Date is nullable on newer MAUI versions; the cast keeps this compiling on both.
	private DateTime SelectedDate => ((DateTime?)_date.Date ?? DateTime.Today).Date;

	private string SelectedUnit => _unit.SelectedIndex == 1 ? MileageService.Kilometers : MileageService.Miles;

	private void SetUnit(string unit) => _unit.SelectedIndex = unit == MileageService.Kilometers ? 1 : 0;

	private static string Format(decimal value) => value.ToString("0.###", CultureInfo.CurrentCulture);

	private static bool TryParse(string? text, out decimal value) =>
		decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out value);

	/// <summary>
	/// While the rate is still the standard one for the previous date and unit, keep it in
	/// step with the new ones. A rate the user typed is never replaced.
	/// </summary>
	private void OnDateOrUnitChanged()
	{
		if (!_ready)
			return;

		var previousStandard = MileageService.StandardRateFor(_lastDate, _lastUnit);
		var hasRate = TryParse(_rate.Text, out var current) && current > 0;
		var onStandard = hasRate && previousStandard.HasValue && current == previousStandard.Value;

		if (onStandard || !hasRate)
		{
			var standard = MileageService.StandardRateFor(SelectedDate, SelectedUnit);
			_rate.Text = standard.HasValue ? Format(standard.Value) : string.Empty;
		}

		_lastDate = SelectedDate;
		_lastUnit = SelectedUnit;
		UpdateRateHint();
		UpdateDeduction();
	}

	private void UpdateRateHint()
	{
		var unit = SelectedUnit;
		var standard = MileageService.StandardRateFor(SelectedDate, unit);
		if (unit == MileageService.Kilometers)
		{
			_rateHint.Text = "Per kilometre. Enter the rate your tax authority allows.";
		}
		else if (standard.HasValue)
		{
			_rateHint.Text = $"Per mile. The US standard business rate on this date is {standard.Value.ToString("C3", CultureInfo.CurrentCulture)}."
				+ (MileageService.IsRateCarriedOver(SelectedDate)
					? " That is the latest rate the app knows; check whether a newer one has been announced."
					: string.Empty);
		}
		else
		{
			_rateHint.Text = "Per mile. Enter the rate that applied on this date.";
		}
	}

	private decimal EffectiveDistance =>
		TryParse(_distance.Text, out var distance)
			? distance * (_existing == null && _roundTrip.IsToggled ? 2 : 1)
			: 0m;

	private void UpdateDeduction()
	{
		if (!_ready)
			return;

		TryParse(_rate.Text, out var rate);
		var distance = EffectiveDistance;
		var worth = Math.Round(distance * rate, 2, MidpointRounding.AwayFromZero);
		_deduction.Text = distance > 0
			? $"Deduction: {worth:C2} for {distance:0.#} {SelectedUnit}"
			: "Deduction: —";
	}

	private async Task SaveAsync()
	{
		TryParse(_rate.Text, out var rate);
		var trip = _existing ?? new MileageTrip();
		var candidate = new MileageTrip
		{
			Id = trip.Id,
			CreatedDate = trip.CreatedDate,
			TripDate = SelectedDate,
			Distance = EffectiveDistance,
			DistanceUnit = SelectedUnit,
			RatePerUnit = rate,
			Purpose = _purpose.Text,
			Destination = _destination.Text,
			Notes = _notes.Text
		};

		var problem = MileageService.Validate(candidate);
		if (problem != null)
		{
			await DisplayAlert("Check the trip", problem, "OK");
			return;
		}

		if (rate <= 0 && !await DisplayAlert("No rate entered",
			"Without a rate this trip is worth nothing as a deduction. Save it anyway?", "Save", "Go back"))
		{
			return;
		}

		try
		{
			await _mileage.SaveTripAsync(candidate);
			await Navigation.PopAsync();
		}
		catch (Exception ex)
		{
			await DisplayAlert("Couldn't save the trip", ex.Message, "OK");
		}
	}

	private async Task DeleteAsync()
	{
		if (_existing == null)
			return;
		if (!await DisplayAlert("Delete this trip?", "It will be removed from the mileage log.", "Delete", "Cancel"))
			return;

		try
		{
			await _mileage.DeleteTripAsync(_existing.Id);
			await Navigation.PopAsync();
		}
		catch (Exception ex)
		{
			await DisplayAlert("Couldn't delete the trip", ex.Message, "OK");
		}
	}
}
