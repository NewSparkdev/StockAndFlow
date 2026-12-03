using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using StockAndFlow.Models;

namespace StockAndFlow.Services
{
    /// <summary>One item that has reached its alert level, with what to buy (or make).</summary>
    public class ReorderLine
    {
        public InventoryItem Item { get; set; } = new();

        /// <summary>
        /// Units that left stock in the look-back window: direct sales plus what was consumed
        /// as a component of finished goods that sold.
        /// </summary>
        public decimal UsedRecently { get; set; }

        public decimal SuggestedQuantity { get; set; }

        /// <summary>True when the item has a Bill of Materials: it is made, not bought.</summary>
        public bool IsMade { get; set; }

        public decimal EstimatedCost => SuggestedQuantity * Item.CostPerUnit;

        public string Name => Item.Name;
        public bool IsOutOfStock => Item.IsOutOfStock;
        public string StatusColor => Item.StockStatusColor;

        public string SuggestedDisplay => ReorderService.FormatQuantity(SuggestedQuantity, Item);

        public string StockDisplay => $"Have {Item.QuantityDisplay} · alert at {Item.MinimumStockDisplay}";

        // Supplies are used up in what gets made; everything else is sold.
        private string UsageVerb => Item.IsSellable ? "sold" : "used";

        public string UsageDisplay => UsedRecently > 0
            ? $"{ReorderService.FormatQuantity(UsedRecently, Item)} {UsageVerb} in the last {ReorderService.LookBackDays} days"
            : $"None {UsageVerb} in the last {ReorderService.LookBackDays} days";
    }

    /// <summary>Lines that are ordered together: one supplier, or the things the user makes.</summary>
    public class ReorderGroup
    {
        public string Title { get; set; } = string.Empty;
        public bool IsMade { get; set; }
        public List<ReorderLine> Lines { get; set; } = new();
        public decimal EstimatedCost => Lines.Sum(l => l.EstimatedCost);
    }

    public class ReorderList
    {
        public DateTime GeneratedAt { get; set; }
        public List<ReorderGroup> Groups { get; set; } = new();

        /// <summary>
        /// Sold out, but the alert level is 0 — the user said not to be reminded about these
        /// (one-off pieces, discontinued lines). Shown apart, and never notified.
        /// </summary>
        public List<InventoryItem> SoldOutWithoutAlert { get; set; } = new();

        public IEnumerable<ReorderLine> Lines => Groups.SelectMany(g => g.Lines);
        public int Count => Groups.Sum(g => g.Lines.Count);
        public bool IsEmpty => Count == 0;
        public decimal EstimatedCost => Groups.Sum(g => g.EstimatedCost);
    }

    /// <summary>
    /// Turns "these items are low" into something the user can act on: what to buy, roughly how
    /// much, from whom, and what it will cost.
    /// </summary>
    public class ReorderService
    {
        public const int LookBackDays = 30;
        public const string NoSupplier = "No supplier set";
        public const string MadeGroup = "To make";

        private readonly IDataService _dataService;

        public ReorderService(IDataService dataService)
        {
            _dataService = dataService;
        }

        /// <summary>An item is on the list once it is at or below an alert level the user set.</summary>
        public static bool NeedsRestock(InventoryItem item) =>
            !item.IsDeleted && item.MinimumStockLevel > 0 && item.QuantityOnHand <= item.MinimumStockLevel;

        /// <summary>
        /// Enough to get back to twice the alert level, or to cover what went out in the
        /// look-back window if that is more. Counted items round up to whole units.
        /// </summary>
        public static decimal SuggestQuantity(InventoryItem item, decimal usedRecently)
        {
            var target = Math.Max(item.MinimumStockLevel * 2, usedRecently);
            var needed = target - item.QuantityOnHand;
            if (needed <= 0)
                return 0;
            return item.IsMeasured ? Math.Round(needed, 2) : Math.Ceiling(needed);
        }

        public static string FormatQuantity(decimal quantity, InventoryItem item) =>
            item.IsMeasured ? $"{quantity:0.##} {item.UnitOfMeasure}" : quantity.ToString("0.##");

        public async Task<ReorderList> BuildAsync(DateTime now)
        {
            var items = (await _dataService.GetAllAsync<InventoryItem>()).Where(i => !i.IsDeleted).ToList();
            var boms = await _dataService.GetAllAsync<BomComponent>();
            var since = now.AddDays(-LookBackDays);
            var recentSales = (await _dataService.GetAllAsync<Sale>())
                .Where(s => s.SaleDate >= since && s.SaleDate <= now)
                .ToList();

            var componentsByParent = boms
                .GroupBy(b => b.ParentItemId)
                .ToDictionary(g => g.Key, g => g.ToList());

            // What left stock: the item itself selling, and its use inside finished goods.
            var used = new Dictionary<Guid, decimal>();
            void Add(Guid id, decimal quantity) =>
                used[id] = used.TryGetValue(id, out var current) ? current + quantity : quantity;

            foreach (var sale in recentSales)
            {
                Add(sale.InventoryItemId, sale.Quantity);
                if (componentsByParent.TryGetValue(sale.InventoryItemId, out var components))
                {
                    foreach (var component in components)
                        Add(component.ComponentItemId, sale.Quantity * component.QuantityPerUnit);
                }
            }

            var lines = items
                .Where(NeedsRestock)
                .Select(item =>
                {
                    var usedRecently = used.TryGetValue(item.Id, out var u) ? u : 0m;
                    return new ReorderLine
                    {
                        Item = item,
                        UsedRecently = usedRecently,
                        SuggestedQuantity = SuggestQuantity(item, usedRecently),
                        IsMade = componentsByParent.ContainsKey(item.Id)
                    };
                })
                .ToList();

            var groups = new List<ReorderGroup>();

            // Bought-in items first, one group per supplier, so each group is one order to place.
            var bought = lines.Where(l => !l.IsMade)
                .GroupBy(l => string.IsNullOrWhiteSpace(l.Item.Supplier) ? string.Empty : l.Item.Supplier!.Trim(),
                    StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key.Length == 0)
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

            foreach (var group in bought)
            {
                groups.Add(new ReorderGroup
                {
                    Title = group.Key.Length == 0 ? NoSupplier : group.Key,
                    Lines = Sort(group)
                });
            }

            var made = lines.Where(l => l.IsMade).ToList();
            if (made.Count > 0)
                groups.Add(new ReorderGroup { Title = MadeGroup, IsMade = true, Lines = Sort(made) });

            return new ReorderList
            {
                GeneratedAt = now,
                Groups = groups,
                SoldOutWithoutAlert = items
                    .Where(i => i.MinimumStockLevel <= 0 && i.QuantityOnHand <= 0)
                    .OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList()
            };
        }

        private static List<ReorderLine> Sort(IEnumerable<ReorderLine> lines) =>
            lines.OrderByDescending(l => l.IsOutOfStock)
                .ThenBy(l => l.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

        /// <summary>Plain text for a message to a supplier, or a note to take shopping.</summary>
        public static string ToShareText(ReorderList list, string? businessName = null)
        {
            var text = new StringBuilder();
            text.Append("Reorder list");
            if (!string.IsNullOrWhiteSpace(businessName))
                text.Append(" — ").Append(businessName!.Trim());
            text.Append(" — ").AppendLine(list.GeneratedAt.ToString("d MMM yyyy", CultureInfo.CurrentCulture));

            foreach (var group in list.Groups)
            {
                text.AppendLine();
                text.AppendLine(group.Title);
                foreach (var line in group.Lines)
                {
                    text.Append("• ").Append(line.Name);
                    if (line.Item.HasSku)
                        text.Append(" (").Append(line.Item.Sku).Append(')');
                    text.Append(": ");
                    text.Append(line.SuggestedQuantity > 0 ? line.SuggestedDisplay : "check stock");
                    text.Append(" — have ").AppendLine(line.Item.QuantityDisplay);
                }
            }

            if (list.IsEmpty)
            {
                text.AppendLine();
                text.AppendLine("Nothing needs restocking.");
            }
            else if (list.EstimatedCost > 0)
            {
                text.AppendLine();
                text.AppendLine($"Estimated cost: {list.EstimatedCost:C2}");
            }

            return text.ToString().TrimEnd();
        }
    }
}
