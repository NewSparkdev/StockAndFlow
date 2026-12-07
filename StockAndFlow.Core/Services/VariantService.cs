using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using StockAndFlow.Models;

namespace StockAndFlow.Services
{
    /// <summary>A product and the variants it comes in, with their combined stock.</summary>
    public class VariantGroup
    {
        public Guid Id { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public List<InventoryItem> Variants { get; set; } = new();

        public decimal TotalQuantity => Variants.Sum(v => v.QuantityOnHand);
        public decimal TotalValue => Variants.Sum(v => v.TotalValue);
        public int OutOfStockCount => Variants.Count(v => v.IsOutOfStock);

        /// <summary>"12" or "12 lb", using the unit only when every variant shares it.</summary>
        public string TotalQuantityDisplay
        {
            get
            {
                var units = Variants.Select(v => v.UnitOfMeasure).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                return units.Count == 1 && Variants[0].IsMeasured
                    ? $"{TotalQuantity:0.###} {units[0]}"
                    : TotalQuantity.ToString("0.###");
            }
        }
    }

    /// <summary>
    /// Variants: one product sold in several sizes, colours or scents. Each variant is an
    /// ordinary inventory item with its own stock, code, cost and price, so sales, recipes,
    /// stock counts and the reorder list treat it like any other item. What ties variants
    /// together is a shared group id and product name; the item's own name is always
    /// "product - variant" so it reads properly wherever an item name is shown.
    /// </summary>
    public class VariantService
    {
        public const string Separator = " - ";

        private readonly InventoryService _inventoryService;
        private readonly BomService _bomService;

        public VariantService(InventoryService inventoryService, BomService bomService)
        {
            _inventoryService = inventoryService;
            _bomService = bomService;
        }

        public static string ComposeName(string? productName, string? variantName)
        {
            var product = productName?.Trim() ?? string.Empty;
            var variant = variantName?.Trim() ?? string.Empty;
            if (variant.Length == 0)
                return product;
            return product.Length == 0 ? variant : product + Separator + variant;
        }

        /// <summary>
        /// Splits "Small, Medium, Large" (commas, semicolons or new lines) into names,
        /// dropping blanks and repeats while keeping the order they were typed in.
        /// </summary>
        public static List<string> ParseNames(string? text)
        {
            var names = new List<string>();
            if (string.IsNullOrWhiteSpace(text))
                return names;

            foreach (var part in text.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var name = part.Trim();
                if (name.Length > 0 && !names.Contains(name, StringComparer.CurrentCultureIgnoreCase))
                    names.Add(name);
            }
            return names;
        }

        /// <summary>The group an item belongs to, or null for an item without variants.</summary>
        public async Task<VariantGroup?> GetGroupAsync(InventoryItem item)
        {
            if (!item.IsVariant)
                return null;
            var all = await _inventoryService.GetAllItemsAsync();
            return BuildGroups(all).FirstOrDefault(g => g.Id == item.VariantGroupId);
        }

        /// <summary>Every product that has variants, by product name.</summary>
        public async Task<List<VariantGroup>> GetGroupsAsync() =>
            BuildGroups(await _inventoryService.GetAllItemsAsync());

        public static List<VariantGroup> BuildGroups(IEnumerable<InventoryItem> items) =>
            items
                .Where(i => !i.IsDeleted && i.IsVariant)
                .GroupBy(i => i.VariantGroupId!.Value)
                .Select(g =>
                {
                    // Variants stay in the order they were added (Small, Medium, Large),
                    // which an alphabetical sort would scramble.
                    var variants = g.OrderBy(i => i.CreatedDate).ThenBy(i => i.VariantName, StringComparer.CurrentCultureIgnoreCase).ToList();
                    return new VariantGroup
                    {
                        Id = g.Key,
                        ProductName = variants
                            .Select(v => v.ProductName)
                            .FirstOrDefault(n => !string.IsNullOrWhiteSpace(n)) ?? variants[0].Name,
                        Variants = variants
                    };
                })
                .OrderBy(g => g.ProductName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

        /// <summary>
        /// Adds variants to a product, copying everything from <paramref name="source"/>
        /// except its stock, code and Shopify link, which belong to one variant only.
        /// An item that has no variants yet becomes the first one and needs a variant
        /// name of its own (<paramref name="sourceVariantName"/>).
        /// </summary>
        public async Task<List<InventoryItem>> AddVariantsAsync(InventoryItem source, string? sourceVariantName,
            IEnumerable<string> variantNames, DateTime now)
        {
            var names = ParseNames(string.Join(",", variantNames));
            if (names.Count == 0)
                throw new ArgumentException("Enter at least one variant.");

            var existing = (await GetGroupAsync(source))?.Variants ?? new List<InventoryItem>();
            var taken = existing.Select(v => v.VariantName?.Trim() ?? string.Empty).ToList();

            if (!source.IsVariant)
            {
                var own = sourceVariantName?.Trim();
                if (string.IsNullOrEmpty(own))
                    throw new ArgumentException("Say which variant this item is, such as Small.");
                taken.Add(own);
            }

            var clash = names.FirstOrDefault(n => taken.Contains(n, StringComparer.CurrentCultureIgnoreCase));
            if (clash != null)
                throw new ArgumentException($"There is already a variant called \"{clash}\".");

            if (!source.IsVariant)
            {
                source.VariantGroupId = Guid.NewGuid();
                source.ProductName = source.Name.Trim();
                source.VariantName = sourceVariantName!.Trim();
                source.Name = ComposeName(source.ProductName, source.VariantName);
                await _inventoryService.CreateOrUpdateItemAsync(source);
            }

            // New variants go after the ones already there, whatever the clock says.
            var latest = existing.Select(v => v.CreatedDate).Append(source.CreatedDate).Max();
            var start = now > latest ? now : latest;

            var recipe = await _bomService.GetComponentsForItemAsync(source.Id);
            var added = new List<InventoryItem>();

            foreach (var name in names)
            {
                var variant = new InventoryItem
                {
                    VariantGroupId = source.VariantGroupId,
                    ProductName = source.ProductName,
                    VariantName = name,
                    Name = ComposeName(source.ProductName, name),
                    Category = source.Category,
                    CostPerUnit = source.CostPerUnit,
                    ExtraCostPerUnit = source.ExtraCostPerUnit,
                    SalePrice = source.SalePrice,
                    MinimumStockLevel = source.MinimumStockLevel,
                    UnitOfMeasure = source.UnitOfMeasure,
                    Supplier = source.Supplier,
                    Notes = source.Notes,
                    IsSellable = source.IsSellable,
                    ImagePath = source.ImagePath,
                    QuantityOnHand = 0,
                    // Spaced out so the order they were typed in survives sorting by date.
                    CreatedDate = start.AddMilliseconds(added.Count + 1)
                };
                await _inventoryService.CreateOrUpdateItemAsync(variant);

                if (recipe.Count > 0)
                {
                    await _bomService.SaveComponentsForItemAsync(variant.Id, recipe.Select(c => new BomComponent
                    {
                        ComponentItemId = c.ComponentItemId,
                        QuantityPerUnit = c.QuantityPerUnit
                    }));
                }

                added.Add(variant);
            }

            return added;
        }

        /// <summary>
        /// Turns a variant back into an item on its own. Its name, stock and history are
        /// untouched; it just stops being listed with the others.
        /// </summary>
        public async Task RemoveFromGroupAsync(InventoryItem item)
        {
            if (!item.IsVariant)
                return;

            item.VariantGroupId = null;
            item.ProductName = null;
            item.VariantName = null;
            await _inventoryService.CreateOrUpdateItemAsync(item);
        }

        /// <summary>
        /// Renames a product, and with it every variant ("Tee - Small" becomes
        /// "T-shirt - Small"). Names already saved on past sales are left as they were.
        /// </summary>
        public static async Task RenameProductAsync(InventoryService inventoryService, Guid groupId,
            string newProductName, Guid? exceptItemId = null)
        {
            var product = newProductName.Trim();
            if (product.Length == 0)
                throw new ArgumentException("The product needs a name.");

            var all = await inventoryService.GetAllItemsAsync();
            foreach (var variant in all.Where(i => i.VariantGroupId == groupId && i.Id != exceptItemId))
            {
                if (variant.ProductName == product && variant.Name == ComposeName(product, variant.VariantName))
                    continue;
                variant.ProductName = product;
                variant.Name = ComposeName(product, variant.VariantName);
                await inventoryService.CreateOrUpdateItemAsync(variant);
            }
        }
    }
}
