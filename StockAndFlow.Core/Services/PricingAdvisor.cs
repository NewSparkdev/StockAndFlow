using System;
using System.Collections.Generic;
using System.Linq;

namespace StockAndFlow.Services
{
    /// <summary>
    /// What a marketplace or card processor takes from one sale: a share of the price plus
    /// a flat amount per order.
    /// </summary>
    public sealed class FeePreset
    {
        public string Name { get; }
        public decimal Percent { get; }
        public decimal Fixed { get; }

        public FeePreset(string name, decimal percent, decimal fixedFee)
        {
            Name = name;
            Percent = percent;
            Fixed = fixedFee;
        }

        public override string ToString() => Name;
    }

    /// <summary>
    /// The arithmetic behind the pricing helper on the item screen: what a price leaves after
    /// selling fees and cost, and what price reaches a margin the seller is aiming for.
    /// Margin here is always a share of the selling price, after fees.
    /// </summary>
    public static class PricingAdvisor
    {
        public const decimal DefaultTargetMargin = 50m;

        /// <summary>Picker entry for rates the seller typed in themselves.</summary>
        public static readonly FeePreset Custom = new("My own rates", 0m, 0m);

        public static readonly FeePreset NoFees = new("No fees (cash, in person)", 0m, 0m);

        /// <summary>
        /// Typical US rates in late 2026, for a one-item order. They are starting points the
        /// seller can overwrite: plans, categories and countries all change the real figure.
        /// Etsy = 6.5% transaction + 3% and $0.25 payment processing + $0.20 listing.
        /// eBay = most categories, orders over $10.
        /// </summary>
        public static readonly IReadOnlyList<FeePreset> Presets = new[]
        {
            NoFees,
            new FeePreset("Card reader (in person)", 2.6m, 0.15m),
            new FeePreset("Etsy", 9.5m, 0.45m),
            new FeePreset("eBay", 13.6m, 0.40m),
            new FeePreset("Shopify / own website", 2.9m, 0.30m),
            new FeePreset("PayPal", 3.49m, 0.49m),
            Custom
        };

        public static FeePreset PresetByName(string? name) =>
            Presets.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) ?? NoFees;

        /// <summary>The preset whose rates match exactly, or <see cref="Custom"/>.</summary>
        public static FeePreset PresetMatching(decimal percent, decimal fixedFee) =>
            Presets.FirstOrDefault(p => p != Custom && p.Percent == percent && p.Fixed == fixedFee) ?? Custom;

        /// <summary>Fees on one sale at this price. Nothing is charged on a free item.</summary>
        public static decimal Fees(decimal price, decimal feePercent, decimal feeFixed)
        {
            if (price <= 0)
                return 0m;
            return Math.Round(price * feePercent / 100m + feeFixed, 2, MidpointRounding.AwayFromZero);
        }

        /// <summary>What is left from one sale after fees and the item's cost.</summary>
        public static decimal Keep(decimal price, decimal cost, decimal feePercent, decimal feeFixed) =>
            price - Fees(price, feePercent, feeFixed) - cost;

        /// <summary>What is kept as a percentage of the selling price; 0 when there is no price.</summary>
        public static decimal MarginPercent(decimal price, decimal cost, decimal feePercent, decimal feeFixed) =>
            price > 0 ? Keep(price, cost, feePercent, feeFixed) / price * 100m : 0m;

        /// <summary>
        /// The lowest price, to the cent, that keeps <paramref name="targetMarginPercent"/> of
        /// the price after fees and cost. Null when no price can do it: the fee percentage and
        /// the target together take the whole price or more.
        /// </summary>
        public static decimal? PriceForMargin(decimal cost, decimal feePercent, decimal feeFixed, decimal targetMarginPercent)
        {
            if (cost < 0 || feePercent < 0 || feeFixed < 0 || targetMarginPercent < 0)
                return null;

            var remaining = 1m - feePercent / 100m - targetMarginPercent / 100m;
            if (remaining <= 0)
                return null;

            var raw = (cost + feeFixed) / remaining;
            if (raw <= 0)
                return 0m;

            // Fees are rounded to the cent, which can move the answer a cent either way from
            // the exact formula. Settle on the lowest price that really meets the target.
            bool Meets(decimal p) => p > 0 && MarginPercent(p, cost, feePercent, feeFixed) >= targetMarginPercent;

            var price = Math.Ceiling(raw * 100m) / 100m;
            for (var i = 0; i < 5 && !Meets(price); i++)
                price += 0.01m;
            for (var i = 0; i < 5 && Meets(price - 0.01m); i++)
                price -= 0.01m;
            return price;
        }

        /// <summary>The price at which a sale neither makes nor loses money.</summary>
        public static decimal? BreakEvenPrice(decimal cost, decimal feePercent, decimal feeFixed) =>
            PriceForMargin(cost, feePercent, feeFixed, 0m);
    }
}
