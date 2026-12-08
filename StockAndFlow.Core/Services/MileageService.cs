using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using StockAndFlow.Models;

namespace StockAndFlow.Services
{
    /// <summary>Totals for a set of trips. Distances are kept per unit, never added across units.</summary>
    public class MileageSummary
    {
        public int TripCount { get; set; }
        public decimal Deduction { get; set; }
        public int TripsWithoutPurpose { get; set; }
        public List<(string Unit, decimal Distance)> Distances { get; set; } = new();

        /// <summary>"412 mi", or "412 mi + 80 km" when both units were used.</summary>
        public string DistanceDisplay => Distances.Count == 0
            ? "0"
            : string.Join(" + ", Distances.Select(d => $"{d.Distance:0.#} {d.Unit}"));
    }

    /// <summary>
    /// The mileage log: business trips, each worth distance × a per-mile rate as a deduction.
    /// </summary>
    public class MileageService
    {
        public const string Miles = "mi";
        public const string Kilometers = "km";
        public static readonly IReadOnlyList<string> Units = new[] { Miles, Kilometers };

        /// <summary>
        /// US IRS standard mileage rates for business use, in dollars per mile, by the date
        /// each took effect. 2022 and 2026 both had a mid-year increase.
        /// </summary>
        private static readonly (DateTime From, decimal Rate)[] UsBusinessRates =
        {
            (new DateTime(2022, 1, 1), 0.585m),
            (new DateTime(2022, 7, 1), 0.625m),
            (new DateTime(2023, 1, 1), 0.655m),
            (new DateTime(2024, 1, 1), 0.67m),
            (new DateTime(2025, 1, 1), 0.70m),
            (new DateTime(2026, 1, 1), 0.725m),
            (new DateTime(2026, 7, 1), 0.76m),
        };

        /// <summary>The last day the table above is known to cover.</summary>
        public static readonly DateTime RatesKnownThrough = new(2026, 12, 31);

        private readonly IDataService _dataService;

        public event EventHandler? MileageChanged;

        public MileageService(IDataService dataService)
        {
            _dataService = dataService;
        }

        /// <summary>Tells listeners to reload after a backup restore replaced the data.</summary>
        public void NotifyDataReplaced() => MileageChanged?.Invoke(this, EventArgs.Empty);

        /// <summary>
        /// The US standard business rate for a trip on this date, or null when there is none
        /// to offer: kilometres, or a date before the table starts. Dates after
        /// <see cref="RatesKnownThrough"/> get the latest known rate.
        /// </summary>
        public static decimal? StandardRateFor(DateTime date, string? unit)
        {
            if (!string.Equals(unit, Miles, StringComparison.OrdinalIgnoreCase))
                return null;

            decimal? rate = null;
            foreach (var entry in UsBusinessRates)
            {
                if (date.Date >= entry.From)
                    rate = entry.Rate;
            }
            return rate;
        }

        /// <summary>True when the date is past what the built-in rates cover, so the rate is a carry-over.</summary>
        public static bool IsRateCarriedOver(DateTime date) => date.Date > RatesKnownThrough;

        public async Task<List<MileageTrip>> GetAllTripsAsync() =>
            (await _dataService.GetAllAsync<MileageTrip>())
                .OrderByDescending(t => t.TripDate)
                .ThenByDescending(t => t.CreatedDate)
                .ToList();

        public async Task<List<MileageTrip>> GetTripsForYearAsync(int year) =>
            (await GetAllTripsAsync()).Where(t => t.TripDate.Year == year).ToList();

        /// <summary>Years with trips, newest first; always includes the current year.</summary>
        public async Task<List<int>> GetYearsAsync(DateTime now)
        {
            var years = new HashSet<int> { now.Year };
            foreach (var trip in await _dataService.GetAllAsync<MileageTrip>())
                years.Add(trip.TripDate.Year);
            return years.OrderByDescending(y => y).ToList();
        }

        /// <summary>Null when the trip can be saved, otherwise what is wrong with it.</summary>
        public static string? Validate(MileageTrip trip)
        {
            if (trip.Distance <= 0)
                return "Enter the distance driven.";
            if (trip.RatePerUnit < 0)
                return "The rate can't be negative.";
            if (!Units.Contains(trip.DistanceUnit))
                return "Choose miles or kilometres.";
            return null;
        }

        public async Task<MileageTrip> SaveTripAsync(MileageTrip trip)
        {
            var problem = Validate(trip);
            if (problem != null)
                throw new InvalidOperationException(problem);

            trip.TripDate = trip.TripDate.Date;
            trip.Purpose = Clean(trip.Purpose);
            trip.Destination = Clean(trip.Destination);
            trip.Notes = Clean(trip.Notes);

            await _dataService.SaveAsync(trip);
            MileageChanged?.Invoke(this, EventArgs.Empty);
            return trip;
        }

        public async Task DeleteTripAsync(Guid id)
        {
            await _dataService.DeleteAsync<MileageTrip>(id);
            MileageChanged?.Invoke(this, EventArgs.Empty);
        }

        private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

        /// <summary>
        /// The unit and rate to start a new trip with. Follows the most recently entered trip:
        /// its unit, and its rate too when that was the user's own figure rather than the
        /// standard one. With no history, miles at the standard rate, or kilometres with a
        /// blank rate where the device's region is metric.
        /// </summary>
        public async Task<(string Unit, decimal Rate)> SuggestDefaultsAsync(DateTime tripDate)
        {
            var last = (await _dataService.GetAllAsync<MileageTrip>())
                .OrderByDescending(t => t.CreatedDate)
                .FirstOrDefault();

            if (last == null)
            {
                var unit = RegionInfo.CurrentRegion.IsMetric ? Kilometers : Miles;
                return (unit, StandardRateFor(tripDate, unit) ?? 0m);
            }

            var lastStandard = StandardRateFor(last.TripDate, last.DistanceUnit);
            var usedOwnRate = lastStandard == null || lastStandard.Value != last.RatePerUnit;
            var rate = usedOwnRate
                ? last.RatePerUnit
                : StandardRateFor(tripDate, last.DistanceUnit) ?? last.RatePerUnit;
            return (last.DistanceUnit, rate);
        }

        public static MileageSummary Summarize(IEnumerable<MileageTrip> trips)
        {
            var list = trips.ToList();
            return new MileageSummary
            {
                TripCount = list.Count,
                Deduction = list.Sum(t => t.Deduction),
                TripsWithoutPurpose = list.Count(t => !t.HasPurpose),
                Distances = list
                    .GroupBy(t => t.DistanceUnit)
                    .OrderBy(g => g.Key == Miles ? 0 : 1)
                    .Select(g => (g.Key, g.Sum(t => t.Distance)))
                    .ToList()
            };
        }
    }
}
