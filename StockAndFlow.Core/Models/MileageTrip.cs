using System;

namespace StockAndFlow.Models
{
    /// <summary>
    /// One business trip in the mileage log. The rate is stored on the trip so that a later
    /// change in the standard rate never rewrites what an old trip was worth.
    /// </summary>
    public class MileageTrip
    {
        public Guid Id { get; set; }
        public DateTime TripDate { get; set; }

        /// <summary>Distance driven, in <see cref="DistanceUnit"/>.</summary>
        public decimal Distance { get; set; }

        /// <summary>"mi" or "km".</summary>
        public string DistanceUnit { get; set; } = "mi";

        /// <summary>Deduction per mile or kilometre, in the user's currency.</summary>
        public decimal RatePerUnit { get; set; }

        public string? Purpose { get; set; }
        public string? Destination { get; set; }
        public string? Notes { get; set; }
        public DateTime CreatedDate { get; set; }

        // Calculated, not stored
        public decimal Deduction => Math.Round(Distance * RatePerUnit, 2, MidpointRounding.AwayFromZero);
        public string DistanceDisplay => $"{Distance:0.#} {DistanceUnit}";
        public bool HasPurpose => !string.IsNullOrWhiteSpace(Purpose);

        public MileageTrip()
        {
            Id = Guid.NewGuid();
            TripDate = DateTime.Today;
            CreatedDate = DateTime.Now;
        }
    }
}
