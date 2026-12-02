using System;
using System.Collections.Generic;
using System.Linq;

namespace StockAndFlow.Models
{
    /// <summary>
    /// The choices offered for where a sale happened and how it was paid, plus the helper
    /// that splits a transaction-level amount (discount, fees, shipping) across its lines.
    /// </summary>
    public static class SaleOptions
    {
        /// <summary>Picker entry meaning "leave it blank"; stored as null.</summary>
        public const string NotSpecified = "Not specified";

        public static readonly IReadOnlyList<string> SalesChannels = new[]
        {
            NotSpecified,
            "In person",
            "Market / fair",
            "Etsy",
            "eBay",
            "Shopify",
            "Facebook Marketplace",
            "Instagram",
            "Website",
            "Other"
        };

        public static readonly IReadOnlyList<string> PaymentMethods = new[]
        {
            NotSpecified,
            "Cash",
            "Card",
            "Venmo",
            "PayPal",
            "Cash App",
            "Zelle",
            "Check",
            "Other"
        };

        /// <summary>Picker value → stored value: blank and "Not specified" become null.</summary>
        public static string? ToStored(string? picked) =>
            string.IsNullOrWhiteSpace(picked) || picked == NotSpecified ? null : picked.Trim();

        /// <summary>Stored value → picker value.</summary>
        public static string ToPicked(string? stored) =>
            string.IsNullOrWhiteSpace(stored) ? NotSpecified : stored;

        /// <summary>
        /// The picker list for a stored value. Imported or hand-edited data can carry a value
        /// that isn't one of the built-in choices; it is appended so editing the sale doesn't
        /// silently drop it.
        /// </summary>
        public static List<string> WithCurrent(IReadOnlyList<string> options, string? stored)
        {
            var list = options.ToList();
            if (!string.IsNullOrWhiteSpace(stored) && !list.Contains(stored))
                list.Add(stored);
            return list;
        }

        /// <summary>
        /// Splits <paramref name="total"/> across lines in proportion to <paramref name="weights"/>,
        /// rounded to cents. The last line takes the rounding remainder so the shares always
        /// add back up to exactly the total. With no weight to go on (every line is free),
        /// the whole amount lands on the first line.
        /// </summary>
        public static decimal[] Allocate(decimal total, IReadOnlyList<decimal> weights)
        {
            var shares = new decimal[weights.Count];
            if (weights.Count == 0 || total == 0)
                return shares;

            var weightSum = weights.Sum();
            if (weightSum <= 0)
            {
                shares[0] = total;
                return shares;
            }

            decimal allocated = 0;
            for (int i = 0; i < weights.Count - 1; i++)
            {
                shares[i] = Math.Round(total * weights[i] / weightSum, 2, MidpointRounding.AwayFromZero);
                allocated += shares[i];
            }
            shares[^1] = total - allocated;
            return shares;
        }
    }
}
