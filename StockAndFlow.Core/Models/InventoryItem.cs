using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace StockAndFlow.Models
{
    public class InventoryItem : ISoftDeletable
    {
        public Guid Id { get; set; }

        [Required(ErrorMessage = "Item name is required")]
        [StringLength(200, MinimumLength = 1, ErrorMessage = "Name must be between 1 and 200 characters")]
        public string Name { get; set; } = string.Empty;

        [StringLength(100, ErrorMessage = "SKU cannot exceed 100 characters")]
        public string? Sku { get; set; }

        [StringLength(100, ErrorMessage = "Category cannot exceed 100 characters")]
        public string? Category { get; set; }

        [Range(0, double.MaxValue, ErrorMessage = "Cost per unit must be 0 or greater")]
        public decimal CostPerUnit { get; set; }

        [Range(0, double.MaxValue, ErrorMessage = "Sale price must be 0 or greater")]
        public decimal SalePrice { get; set; }

        /// <summary>
        /// Costs beyond raw materials for one unit (labor, packaging, labels). Only meaningful
        /// for items with a Bill of Materials: CostPerUnit = materials cost + this.
        /// Kept separate so recalculating material prices never overwrites the user's number.
        /// </summary>
        [Range(0, double.MaxValue, ErrorMessage = "Extra cost must be 0 or greater")]
        public decimal ExtraCostPerUnit { get; set; }

        public decimal QuantityOnHand { get; set; }

        [Range(0, double.MaxValue, ErrorMessage = "Minimum stock level must be 0 or greater")]
        public decimal MinimumStockLevel { get; set; } = 0;

        /// <summary>
        /// How the item is measured: "each" (counted, the default) or a weight/volume
        /// unit such as "oz", "lb", "g", "kg", "fl oz", "ml", "L".
        /// </summary>
        public string UnitOfMeasure { get; set; } = "each";
        public string? Supplier { get; set; }
        public string? Notes { get; set; }

        /// <summary>
        /// Whether this item is something customers buy. False for supplies that only exist to
        /// build other products (wicks, jars, wax) — they stay in inventory and still feed cost
        /// of goods, but are hidden when choosing what a customer is buying.
        /// Defaults to true so existing items keep appearing.
        /// </summary>
        public bool IsSellable { get; set; } = true;
        public string ImagePath { get; set; } = string.Empty;

        /// <summary>
        /// Shared by every variant of one product (the sizes of a shirt, the scents of a
        /// candle). Null for an item that has no variants. Each variant is a full item
        /// with its own stock, code, cost and price.
        /// </summary>
        public Guid? VariantGroupId { get; set; }

        /// <summary>The name the variants share, such as "Soy candle". Null without variants.</summary>
        public string? ProductName { get; set; }

        /// <summary>
        /// What sets this variant apart, such as "Large" or "Lavender". Name is kept as
        /// "product - variant" so the item reads properly wherever its name is shown.
        /// </summary>
        public string? VariantName { get; set; }

        public DateTime CreatedDate { get; set; }
        public DateTime LastModifiedDate { get; set; }

        // Soft delete support
        public bool IsDeleted { get; set; } = false;
        public DateTime? DeletedDate { get; set; }

        // Optional Shopify integration
        public string? ShopifyProductId { get; set; }
        public string? ShopifyVariantId { get; set; }
        public DateTime? LastSyncedAt { get; set; }

        // Calculated properties (not persisted, calculated on load)
        public decimal TotalValue => CostPerUnit * QuantityOnHand;
        public decimal ProfitPerUnit => SalePrice - CostPerUnit;
        public decimal ProfitMarginPerUnit => SalePrice - CostPerUnit; // Alias for backward compatibility
        public decimal ProfitMarginPercentage => SalePrice > 0
            ? (ProfitPerUnit / SalePrice) * 100
            : 0;

        // UI Helper properties
        public bool IsMeasured => !string.IsNullOrEmpty(UnitOfMeasure) &&
            !string.Equals(UnitOfMeasure, "each", StringComparison.OrdinalIgnoreCase);
        public string QuantityDisplay => IsMeasured
            ? $"{QuantityOnHand:0.###} {UnitOfMeasure}"
            : QuantityOnHand.ToString("0.###");
        public string MinimumStockDisplay => IsMeasured
            ? $"{MinimumStockLevel:0.###} {UnitOfMeasure}"
            : MinimumStockLevel.ToString("0.###");
        public string CostPerUnitDisplay => IsMeasured
            ? $"{CostPerUnit:C2} / {UnitOfMeasure}"
            : $"{CostPerUnit:C2} each";
        public string SalePriceDisplay => IsMeasured
            ? $"{SalePrice:C2} / {UnitOfMeasure}"
            : $"{SalePrice:C2} each";
        public string ProfitPerUnitDisplay => IsMeasured
            ? $"{ProfitPerUnit:C2} / {UnitOfMeasure}"
            : $"{ProfitPerUnit:C2} each";
        public bool HasImage => !string.IsNullOrEmpty(ImagePath);
        public bool HasSku => !string.IsNullOrWhiteSpace(Sku);
        public bool IsVariant => VariantGroupId.HasValue;
        public bool IsSyncedWithShopify => !string.IsNullOrEmpty(ShopifyProductId);
        public string Description => Notes ?? string.Empty;

        // Stock level helper properties
        public bool IsOutOfStock => QuantityOnHand <= 0;
        public bool IsLowStock => QuantityOnHand > 0 && QuantityOnHand <= MinimumStockLevel;
        public bool IsInStock => QuantityOnHand > MinimumStockLevel;
        public string StockStatus
        {
            get
            {
                if (IsOutOfStock) return "Out of Stock";
                if (IsLowStock) return "Low Stock";
                return "In Stock";
            }
        }
        public string StockStatusColor
        {
            get
            {
                if (IsOutOfStock) return "#E74C3C"; // Red
                if (IsLowStock) return "#F39C12"; // Orange
                return "#27AE60"; // Green
            }
        }

        public InventoryItem()
        {
            Id = Guid.NewGuid();
            CreatedDate = DateTime.Now;
            LastModifiedDate = DateTime.Now;
        }
    }
}
