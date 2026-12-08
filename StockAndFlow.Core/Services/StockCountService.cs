using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using StockAndFlow.Models;
using StockAndFlow.Platform;

namespace StockAndFlow.Services
{
    /// <summary>One item's entry in a stock count.</summary>
    public class StockCountLine
    {
        public Guid ItemId { get; set; }

        /// <summary>What the user found on the shelf.</summary>
        public decimal Counted { get; set; }

        /// <summary>
        /// What the app held for the item when it was counted. The correction is the gap
        /// between the two, so a sale recorded after the item was counted is not undone
        /// when the count is applied.
        /// </summary>
        public decimal ExpectedAtCount { get; set; }

        public DateTime CountedAt { get; set; }
    }

    /// <summary>A stock count in progress. Kept on disk so it survives closing the app.</summary>
    public class StockCountSession
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public DateTime StartedAt { get; set; }
        public List<StockCountLine> Lines { get; set; } = new();
    }

    /// <summary>An item as it stands in the count: counted or not, and by how much it is off.</summary>
    public class StockCountRow
    {
        public StockCountRow(InventoryItem item, StockCountLine? line)
        {
            Item = item;
            Line = line;
        }

        public InventoryItem Item { get; }
        public StockCountLine? Line { get; }

        public bool IsCounted => Line != null;
        public decimal Expected => Line?.ExpectedAtCount ?? Item.QuantityOnHand;
        public decimal? Counted => Line?.Counted;
        public decimal Difference => Line == null ? 0 : Line.Counted - Line.ExpectedAtCount;
        public bool HasDifference => Difference != 0;

        /// <summary>The difference at the item's cost: negative for missing stock.</summary>
        public decimal ValueDifference => Math.Round(Difference * Item.CostPerUnit, 2, MidpointRounding.AwayFromZero);

        public string DifferenceDisplay => StockCountService.Signed(Difference, Item);
    }

    /// <summary>The whole count: every item, and what applying it would change.</summary>
    public class StockCountReview
    {
        public DateTime? StartedAt { get; set; }
        public List<StockCountRow> Rows { get; set; } = new();

        public int TotalItems => Rows.Count;
        public int CountedItems => Rows.Count(r => r.IsCounted);
        public int MatchingItems => Rows.Count(r => r.IsCounted && !r.HasDifference);
        public List<StockCountRow> Differences => Rows.Where(r => r.HasDifference).ToList();
        public bool InProgress => CountedItems > 0;

        /// <summary>Cost of the stock that was expected but not found, as a positive figure.</summary>
        public decimal ShortageValue => -Rows.Where(r => r.Difference < 0).Sum(r => r.ValueDifference);

        /// <summary>Cost of the stock found beyond what was expected.</summary>
        public decimal SurplusValue => Rows.Where(r => r.Difference > 0).Sum(r => r.ValueDifference);
    }

    /// <summary>What applying a count did.</summary>
    public class StockCountResult
    {
        public int ItemsCounted { get; set; }
        public int ItemsAdjusted { get; set; }
        public decimal ShortageValue { get; set; }
        public decimal SurplusValue { get; set; }
    }

    /// <summary>
    /// Stock count mode: walk the shelves, enter what is really there, then bring the app's
    /// quantities in line in one step. Each difference is saved as an inventory correction,
    /// so the count leaves a record and shortages show up as stock losses.
    /// </summary>
    public class StockCountService
    {
        public const string SessionFileName = "stock-count.json";

        private readonly IDataService _dataService;
        private readonly InventoryService _inventoryService;
        private readonly InventoryAdjustmentService _adjustmentService;
        private readonly string _sessionPath;
        private readonly SemaphoreSlim _fileLock = new(1, 1);
        private readonly object _sync = new();

        private StockCountSession? _session;
        private bool _loaded;

        public StockCountService(IDataService dataService, InventoryService inventoryService,
            InventoryAdjustmentService adjustmentService, IPathProvider pathProvider)
        {
            _dataService = dataService;
            _inventoryService = inventoryService;
            _adjustmentService = adjustmentService;
            _sessionPath = Path.Combine(pathProvider.DataDirectory, SessionFileName);
        }

        /// <summary>
        /// Drops a count in progress after the data was replaced wholesale (a backup restore):
        /// its expected quantities describe stock that is no longer the app's.
        /// </summary>
        public Task NotifyDataReplacedAsync() => DiscardAsync();

        /// <summary>Every item with its place in the count, ordered by category then name.</summary>
        public async Task<StockCountReview> BuildAsync()
        {
            var session = await LoadAsync();
            var items = await _inventoryService.GetAllItemsAsync();

            Dictionary<Guid, StockCountLine> lines;
            lock (_sync)
            {
                lines = session?.Lines
                    .GroupBy(l => l.ItemId)
                    .ToDictionary(g => g.Key, g => g.Last()) ?? new Dictionary<Guid, StockCountLine>();
            }

            return new StockCountReview
            {
                StartedAt = lines.Count > 0 ? session?.StartedAt : null,
                Rows = items
                    .Where(i => !i.IsDeleted)
                    .OrderBy(i => string.IsNullOrWhiteSpace(i.Category) ? 1 : 0)
                    .ThenBy(i => i.Category, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Select(i => new StockCountRow(i, lines.TryGetValue(i.Id, out var line) ? line : null))
                    .ToList()
            };
        }

        /// <summary>
        /// Records what was found for an item, replacing any earlier entry. The expected
        /// quantity is taken afresh from the item, since a recount describes the shelf now.
        /// </summary>
        public async Task SetCountAsync(InventoryItem item, decimal counted, DateTime now)
        {
            if (counted < 0)
                throw new ArgumentOutOfRangeException(nameof(counted), "A count can't be below zero.");

            // Completes at once after the first load, so entries land in the order they were made.
            await LoadAsync();
            lock (_sync)
            {
                var session = EnsureSession(now);
                session.Lines.RemoveAll(l => l.ItemId == item.Id);
                session.Lines.Add(new StockCountLine
                {
                    ItemId = item.Id,
                    Counted = counted,
                    ExpectedAtCount = item.QuantityOnHand,
                    CountedAt = now
                });
            }
            await SaveAsync();
        }

        /// <summary>
        /// Adds to an item's running tally, for counting by scanning one unit at a time.
        /// Returns the new tally.
        /// </summary>
        public async Task<decimal> AddToCountAsync(InventoryItem item, decimal amount, DateTime now)
        {
            if (amount <= 0)
                throw new ArgumentOutOfRangeException(nameof(amount), "Add an amount above zero.");

            await LoadAsync();
            decimal total;
            lock (_sync)
            {
                var session = EnsureSession(now);
                var line = session.Lines.LastOrDefault(l => l.ItemId == item.Id);
                if (line == null)
                {
                    line = new StockCountLine { ItemId = item.Id, ExpectedAtCount = item.QuantityOnHand };
                    session.Lines.Add(line);
                }
                line.Counted += amount;
                line.CountedAt = now;
                total = line.Counted;
            }
            await SaveAsync();
            return total;
        }

        /// <summary>Marks an item as not counted, so applying the count leaves it alone.</summary>
        public async Task ClearCountAsync(Guid itemId)
        {
            await LoadAsync();
            lock (_sync)
            {
                if (_session == null || _session.Lines.RemoveAll(l => l.ItemId == itemId) == 0)
                    return;
            }
            await SaveAsync();
        }

        /// <summary>Throws the count away without changing any stock.</summary>
        public async Task DiscardAsync()
        {
            await LoadAsync();
            lock (_sync)
            {
                _session = null;
            }
            await SaveAsync();
        }

        /// <summary>
        /// Brings each counted item in line with its count and ends the count. Items that
        /// were not counted are left as they are. Each difference becomes an inventory
        /// correction dated <paramref name="now"/>, all saved together or not at all.
        /// </summary>
        public async Task<StockCountResult> ApplyAsync(DateTime now)
        {
            var review = await BuildAsync();
            var adjustments = review.Differences
                .Select(row => new InventoryAdjustment
                {
                    InventoryItemId = row.Item.Id,
                    InventoryItemName = row.Item.Name,
                    Reason = AdjustmentReason.Correction,
                    QuantityChange = row.Difference,
                    CostPerUnit = row.Item.CostPerUnit,
                    SalePricePerUnit = row.Item.SalePrice,
                    AdjustmentDate = now,
                    CreatedDate = now,
                    Notes = $"Stock count: counted {Quantity(row.Line!.Counted, row.Item)}, expected {Quantity(row.Expected, row.Item)}."
                })
                .ToList();

            if (adjustments.Count > 0)
                await _adjustmentService.RecordAdjustmentsAsync(adjustments);

            var result = new StockCountResult
            {
                ItemsCounted = review.CountedItems,
                ItemsAdjusted = adjustments.Count,
                ShortageValue = review.ShortageValue,
                SurplusValue = review.SurplusValue
            };

            await DiscardAsync();
            return result;
        }

        /// <summary>The item a scanned or typed code belongs to, matched on its SKU.</summary>
        public static InventoryItem? FindByCode(IEnumerable<InventoryItem> items, string? code)
        {
            var wanted = code?.Trim();
            if (string.IsNullOrEmpty(wanted))
                return null;
            return items.FirstOrDefault(i =>
                string.Equals(i.Sku?.Trim(), wanted, StringComparison.OrdinalIgnoreCase));
        }

        public static string Quantity(decimal value, InventoryItem item) =>
            item.IsMeasured ? $"{value:0.###} {item.UnitOfMeasure}" : value.ToString("0.###");

        public static string Signed(decimal value, InventoryItem item) =>
            (value > 0 ? "+" : string.Empty) + Quantity(value, item);

        /// <summary>A plain-text list of what the count found, for sharing or keeping.</summary>
        public static string ToShareText(StockCountReview review, string? businessName, DateTime now)
        {
            var lines = new List<string>
            {
                string.IsNullOrWhiteSpace(businessName) ? "Stock count" : $"Stock count - {businessName}",
                now.ToString("d"),
                $"{review.CountedItems} of {review.TotalItems} items counted, {review.Differences.Count} with a difference",
                string.Empty
            };

            foreach (var row in review.Differences)
            {
                lines.Add($"{row.Item.Name}: expected {Quantity(row.Expected, row.Item)}, counted {Quantity(row.Line!.Counted, row.Item)} ({row.DifferenceDisplay}, {row.ValueDifference:C2})");
            }

            if (review.Differences.Count == 0)
                lines.Add("Everything counted matches.");
            else
            {
                lines.Add(string.Empty);
                lines.Add($"Missing stock at cost: {review.ShortageValue:C2}");
                lines.Add($"Extra stock at cost: {review.SurplusValue:C2}");
            }

            return string.Join(Environment.NewLine, lines);
        }

        private StockCountSession EnsureSession(DateTime now)
        {
            // Callers hold _sync and have loaded any count kept on disk.
            if (_session == null || _session.Lines.Count == 0)
                _session = new StockCountSession { StartedAt = now };
            return _session;
        }

        private async Task<StockCountSession?> LoadAsync()
        {
            if (_loaded)
                return _session;

            await _fileLock.WaitAsync();
            try
            {
                if (_loaded)
                    return _session;

                StockCountSession? stored = null;
                try
                {
                    if (File.Exists(_sessionPath))
                        stored = JsonSerializer.Deserialize<StockCountSession>(await File.ReadAllTextAsync(_sessionPath));
                }
                catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
                {
                    // An unreadable file costs the count in progress, never the stock itself.
                    stored = null;
                }

                lock (_sync)
                {
                    // Entries made before the load finished win over what was on disk.
                    _session ??= stored;
                    _loaded = true;
                }
                return _session;
            }
            finally
            {
                _fileLock.Release();
            }
        }

        private async Task SaveAsync()
        {
            await _fileLock.WaitAsync();
            try
            {
                string? json;
                lock (_sync)
                {
                    _loaded = true;
                    json = _session == null || _session.Lines.Count == 0
                        ? null
                        : JsonSerializer.Serialize(_session);
                }

                if (json == null)
                {
                    if (File.Exists(_sessionPath))
                        File.Delete(_sessionPath);
                    return;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(_sessionPath)!);
                var temp = _sessionPath + ".tmp";
                await File.WriteAllTextAsync(temp, json);
                File.Move(temp, _sessionPath, overwrite: true);
            }
            finally
            {
                _fileLock.Release();
            }
        }
    }
}
