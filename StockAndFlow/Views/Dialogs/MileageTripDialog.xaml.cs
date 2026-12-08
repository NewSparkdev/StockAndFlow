using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using StockAndFlow.Models;
using StockAndFlow.Services;

namespace StockAndFlow.Views.Dialogs
{
    /// <summary>
    /// Adds or edits one trip. The rate starts at the US standard business rate for the trip's
    /// date and follows the date until the user types their own.
    /// </summary>
    public partial class MileageTripDialog : Window
    {
        private readonly MileageService _mileage;
        private readonly MileageTrip? _existing;

        private DateTime _lastDate;
        private string _lastUnit = MileageService.Miles;
        private bool _ready;

        /// <summary>The trip as saved; null until the user saves.</summary>
        public MileageTrip? SavedTrip { get; private set; }

        public MileageTripDialog(MileageService mileage, MileageTrip? existing)
        {
            InitializeComponent();
            _mileage = mileage;
            _existing = existing;

            Title = existing == null ? "Add trip" : "Edit trip";
            RoundTripInput.Visibility = existing == null ? Visibility.Visible : Visibility.Collapsed;
            DateInput.DisplayDateEnd = DateTime.Today.AddDays(1);

            Loaded += async (_, _) => await InitializeAsync();
        }

        private async Task InitializeAsync()
        {
            try
            {
                if (_existing != null)
                {
                    DateInput.SelectedDate = _existing.TripDate;
                    DistanceInput.Text = Format(_existing.Distance);
                    SetUnit(_existing.DistanceUnit);
                    RateInput.Text = Format(_existing.RatePerUnit);
                    PurposeInput.Text = _existing.Purpose;
                    DestinationInput.Text = _existing.Destination;
                    NotesInput.Text = _existing.Notes;
                }
                else
                {
                    DateInput.SelectedDate = DateTime.Today;
                    var (unit, rate) = await _mileage.SuggestDefaultsAsync(DateTime.Today);
                    SetUnit(unit);
                    RateInput.Text = rate > 0 ? Format(rate) : string.Empty;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Couldn't load the trip", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            _lastDate = SelectedDate;
            _lastUnit = SelectedUnit;
            _ready = true;
            UpdateRateHint();
            UpdateDeduction();
            DistanceInput.Focus();
        }

        private DateTime SelectedDate => (DateInput.SelectedDate ?? DateTime.Today).Date;

        private string SelectedUnit => UnitInput.SelectedIndex == 1 ? MileageService.Kilometers : MileageService.Miles;

        private void SetUnit(string unit) => UnitInput.SelectedIndex = unit == MileageService.Kilometers ? 1 : 0;

        private static string Format(decimal value) => value.ToString("0.###", CultureInfo.CurrentCulture);

        private static bool TryParse(string? text, out decimal value) =>
            decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out value);

        private void OnDateOrUnitChanged(object? sender, SelectionChangedEventArgs e)
        {
            if (!_ready)
                return;

            // Keep following the standard rate only while the rate box still holds it (or is
            // empty); a rate the user typed is theirs and must survive a change of date.
            var previousStandard = MileageService.StandardRateFor(_lastDate, _lastUnit);
            var hasRate = TryParse(RateInput.Text, out var current) && current > 0;
            var onStandard = hasRate && previousStandard.HasValue && current == previousStandard.Value;

            if (onStandard || !hasRate)
            {
                var standard = MileageService.StandardRateFor(SelectedDate, SelectedUnit);
                RateInput.Text = standard.HasValue ? Format(standard.Value) : string.Empty;
            }

            _lastDate = SelectedDate;
            _lastUnit = SelectedUnit;
            UpdateRateHint();
            UpdateDeduction();
        }

        private void OnAmountChanged(object sender, TextChangedEventArgs e) => UpdateDeduction();

        private void OnRoundTripChanged(object sender, RoutedEventArgs e) => UpdateDeduction();

        private void UpdateRateHint()
        {
            var unit = SelectedUnit;
            var standard = MileageService.StandardRateFor(SelectedDate, unit);
            if (unit == MileageService.Kilometers)
            {
                RateHint.Text = "Per kilometre. Enter the rate your tax authority allows.";
            }
            else if (standard.HasValue)
            {
                RateHint.Text = $"Per mile. The US standard business rate on this date is {standard.Value.ToString("C3", CultureInfo.CurrentCulture)}."
                    + (MileageService.IsRateCarriedOver(SelectedDate)
                        ? " That is the latest rate the app knows; check whether a newer one has been announced."
                        : string.Empty);
            }
            else
            {
                RateHint.Text = "Per mile. Enter the rate that applied on this date.";
            }
        }

        private decimal EffectiveDistance =>
            TryParse(DistanceInput.Text, out var distance)
                ? distance * (_existing == null && RoundTripInput.IsChecked == true ? 2 : 1)
                : 0m;

        private void UpdateDeduction()
        {
            if (!_ready)
                return;

            TryParse(RateInput.Text, out var rate);
            var distance = EffectiveDistance;
            var worth = Math.Round(distance * rate, 2, MidpointRounding.AwayFromZero);
            DeductionText.Text = distance > 0
                ? $"Deduction: {worth:C2} for {distance:0.#} {SelectedUnit}"
                : "Deduction: —";
        }

        private async void OnSaveClick(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrWhiteSpace(DistanceInput.Text) && !TryParse(DistanceInput.Text, out _))
            {
                MessageBox.Show(this, "Enter the distance as a number.", "Check the trip", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!string.IsNullOrWhiteSpace(RateInput.Text) && !TryParse(RateInput.Text, out _))
            {
                MessageBox.Show(this, "Enter the rate as a number.", "Check the trip", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            TryParse(RateInput.Text, out var rate);
            var trip = _existing ?? new MileageTrip();
            var candidate = new MileageTrip
            {
                Id = trip.Id,
                CreatedDate = trip.CreatedDate,
                TripDate = SelectedDate,
                Distance = EffectiveDistance,
                DistanceUnit = SelectedUnit,
                RatePerUnit = rate,
                Purpose = PurposeInput.Text,
                Destination = DestinationInput.Text,
                Notes = NotesInput.Text
            };

            var problem = MileageService.Validate(candidate);
            if (problem != null)
            {
                MessageBox.Show(this, problem, "Check the trip", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (rate <= 0 && MessageBox.Show(this,
                    "Without a rate this trip is worth nothing as a deduction. Save it anyway?", "No rate entered",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                return;
            }

            try
            {
                SavedTrip = await _mileage.SaveTripAsync(candidate);
                DialogResult = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Couldn't save the trip", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
