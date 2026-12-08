using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Extensions.DependencyInjection;
using StockAndFlow.Models;
using StockAndFlow.Services;

namespace StockAndFlow.Views.Dialogs
{
    /// <summary>
    /// Business trips by year, each worth its distance times the rate saved on it. The year's
    /// total feeds the tax-year summary.
    /// </summary>
    public partial class MileageDialog : Window
    {
        private readonly MileageService _mileage;
        private bool _loading;

        public MileageDialog(IServiceProvider services)
        {
            InitializeComponent();
            _mileage = services.GetRequiredService<MileageService>();
            Loaded += async (_, _) => await LoadAsync();
        }

        private sealed class TripRow
        {
            public TripRow(MileageTrip trip) => Trip = trip;

            public MileageTrip Trip { get; }
            public DateTime TripDate => Trip.TripDate;
            public string PurposeDisplay => Trip.HasPurpose ? Trip.Purpose! : "No purpose recorded";
            public string RateDisplay => Trip.RatePerUnit > 0
                ? Trip.RatePerUnit.ToString("C3", CultureInfo.CurrentCulture)
                : "None";
        }

        private async Task LoadAsync()
        {
            try
            {
                var now = DateTime.Now;
                var years = await _mileage.GetYearsAsync(now);
                var selected = YearPicker.SelectedItem is int chosen && years.Contains(chosen) ? chosen : now.Year;

                _loading = true;
                YearPicker.ItemsSource = years;
                YearPicker.SelectedItem = selected;
                _loading = false;

                Render(selected, await _mileage.GetTripsForYearAsync(selected));
            }
            catch (Exception ex)
            {
                _loading = false;
                MessageBox.Show(this, ex.Message, "Couldn't load the mileage log", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void Render(int year, List<MileageTrip> trips)
        {
            var summary = MileageService.Summarize(trips);
            SummaryTitle.Text = year == DateTime.Now.Year ? $"Trips in {year} so far" : $"Trips in {year}";
            TripCountText.Text = summary.TripCount.ToString();
            DistanceText.Text = summary.DistanceDisplay;
            DeductionText.Text = summary.Deduction.ToString("C2");

            TripGrid.ItemsSource = trips.Select(t => new TripRow(t)).ToList();
            TripGrid.Visibility = trips.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            EmptyCard.Visibility = trips.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            PurposeWarning.Visibility = summary.TripsWithoutPurpose > 0 ? Visibility.Visible : Visibility.Collapsed;
            PurposeWarning.Text =
                (summary.TripsWithoutPurpose == 1 ? "1 trip has" : $"{summary.TripsWithoutPurpose} trips have") +
                " no purpose recorded. Tax authorities expect the date, distance, destination and purpose of each trip.";

            OnSelectionChanged(this, null);
        }

        private MileageTrip? SelectedTrip => (TripGrid.SelectedItem as TripRow)?.Trip;

        private async void OnYearChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_loading && IsLoaded)
                await LoadAsync();
        }

        private void OnSelectionChanged(object sender, SelectionChangedEventArgs? e)
        {
            var has = SelectedTrip != null;
            EditButton.IsEnabled = has;
            DeleteButton.IsEnabled = has;
        }

        private async void OnAddClick(object sender, RoutedEventArgs e) => await OpenTripAsync(null);

        private async void OnEditClick(object sender, RoutedEventArgs e)
        {
            if (SelectedTrip != null)
                await OpenTripAsync(SelectedTrip);
        }

        private async void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (SelectedTrip != null)
                await OpenTripAsync(SelectedTrip);
        }

        private async Task OpenTripAsync(MileageTrip? trip)
        {
            var dialog = new MileageTripDialog(_mileage, trip) { Owner = this };
            if (dialog.ShowDialog() == true)
            {
                // A trip dated in another year should be seen where it landed.
                if (dialog.SavedTrip != null)
                {
                    _loading = true;
                    var years = await _mileage.GetYearsAsync(DateTime.Now);
                    YearPicker.ItemsSource = years;
                    YearPicker.SelectedItem = dialog.SavedTrip.TripDate.Year;
                    _loading = false;
                }
                await LoadAsync();
            }
        }

        private async void OnDeleteClick(object sender, RoutedEventArgs e)
        {
            var trip = SelectedTrip;
            if (trip == null)
                return;

            if (MessageBox.Show(this, "It will be removed from the mileage log.", "Delete this trip?",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            try
            {
                await _mileage.DeleteTripAsync(trip.Id);
                await LoadAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Couldn't delete the trip", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
