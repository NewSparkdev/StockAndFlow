using System;
using System.Collections.Generic;
using System.Linq;

namespace StockAndFlow.Models
{
    public class SaleTransaction
    {
        public Guid TransactionId { get; set; }
        public DateTime SaleDate { get; set; }
        public string? CustomerName { get; set; }
        public string? CustomerEmail { get; set; }
        public string? Notes { get; set; }
        public List<Sale> Items { get; set; } = new();

        // Calculated properties
        public int ItemCount => Items?.Count ?? 0;
        public decimal TotalQuantity => Items?.Sum(i => i.Quantity) ?? 0;
        public decimal Revenue => Items?.Sum(i => i.Revenue) ?? 0;
        public decimal COGS => Items?.Sum(i => i.COGS) ?? 0;
        public decimal Profit => Items?.Sum(i => i.Profit) ?? 0;
        public decimal ProfitMargin => Revenue > 0 ? (Profit / Revenue) * 100 : 0;

        // Transaction-level view of the amounts each line carries a share of.
        public decimal Subtotal => Items?.Sum(i => i.Subtotal) ?? 0;
        public decimal DiscountAmount => Items?.Sum(i => i.DiscountAmount) ?? 0;
        public decimal TaxAmount => Items?.Sum(i => i.TaxAmount) ?? 0;
        public decimal PlatformFee => Items?.Sum(i => i.PlatformFee) ?? 0;
        public decimal ShippingCost => Items?.Sum(i => i.ShippingCost) ?? 0;
        public string? PaymentMethod => Items?.Select(i => i.PaymentMethod).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
        public string? SalesChannel => Items?.Select(i => i.SalesChannel).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

        public bool HasDiscount => DiscountAmount > 0;
        public bool HasPlatformFee => PlatformFee > 0;
        public bool HasShippingCost => ShippingCost > 0;
        public bool HasPaymentMethod => !string.IsNullOrWhiteSpace(PaymentMethod);
        public bool HasSalesChannel => !string.IsNullOrWhiteSpace(SalesChannel);

        // Display property for item names
        public string ItemNames
        {
            get
            {
                if (Items == null || Items.Count == 0) return "";
                if (Items.Count == 1) return Items[0].ItemName ?? "";
                if (Items.Count == 2) return $"{Items[0].ItemName}, {Items[1].ItemName}";
                return $"{Items[0].ItemName}, {Items[1].ItemName}, +{Items.Count - 2} more";
            }
        }

        public string ItemSummary
        {
            get
            {
                if (Items == null || Items.Count == 0) return "No items";
                if (Items.Count == 1) return $"{Items[0].Quantity}x {Items[0].ItemName}";
                return $"{Items.Count} items ({TotalQuantity} total units)";
            }
        }
    }
}
