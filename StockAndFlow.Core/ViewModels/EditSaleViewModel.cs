using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using StockAndFlow.Commands;
using StockAndFlow.Models;
using StockAndFlow.Platform;
using StockAndFlow.Services;

namespace StockAndFlow.ViewModels
{
    /// <summary>
    /// Wraps a single Sale line-item with editable quantity and price for the edit form.
    /// </summary>
    public class EditableSaleItem : ViewModelBase
    {
        private decimal _quantity;
        private decimal _salePricePerUnit;

        public Sale OriginalSale { get; }
        public string ItemName => OriginalSale.ItemName;

        public decimal Quantity
        {
            get => _quantity;
            set => SetProperty(ref _quantity, value);
        }

        public decimal SalePricePerUnit
        {
            get => _salePricePerUnit;
            set => SetProperty(ref _salePricePerUnit, value);
        }

        public EditableSaleItem(Sale sale)
        {
            OriginalSale = sale;
            _quantity = sale.Quantity;
            _salePricePerUnit = sale.SalePricePerUnit;
        }
    }

    public class EditSaleViewModel : ViewModelBase
    {
        private readonly SalesService _salesService;
        private readonly InventoryService _inventoryService;
        private readonly BomService _bomService;
        private readonly SaleTransaction _transaction;
        private readonly IDialogService _dialogService;

        private DateTime _saleDate;
        private string? _customerName;
        private string? _customerEmail;
        private string? _notes;
        private decimal _discountAmount;
        private decimal _platformFee;
        private decimal _shippingCost;
        private string _selectedSalesChannel;
        private string _selectedPaymentMethod;

        public event EventHandler<bool>? CloseRequested;

        public string DialogTitle => "Edit Sale";

        public System.Collections.Generic.List<string> SalesChannels { get; }
        public System.Collections.Generic.List<string> PaymentMethods { get; }

        public string SelectedSalesChannel
        {
            get => _selectedSalesChannel;
            set => SetProperty(ref _selectedSalesChannel, value ?? SaleOptions.NotSpecified);
        }

        public string SelectedPaymentMethod
        {
            get => _selectedPaymentMethod;
            set => SetProperty(ref _selectedPaymentMethod, value ?? SaleOptions.NotSpecified);
        }

        /// <summary>Discount for the whole sale; re-split across the lines on save.</summary>
        public decimal DiscountAmount
        {
            get => _discountAmount;
            set => SetProperty(ref _discountAmount, value);
        }

        /// <summary>
        /// Fees for the whole sale. Marketplaces often only show the final fee after the
        /// order settles, so this is expected to be filled in after the fact.
        /// </summary>
        public decimal PlatformFee
        {
            get => _platformFee;
            set => SetProperty(ref _platformFee, value);
        }

        public decimal ShippingCost
        {
            get => _shippingCost;
            set => SetProperty(ref _shippingCost, value);
        }

        public ObservableCollection<EditableSaleItem> Items { get; }

        public DateTime SaleDate
        {
            get => _saleDate;
            set => SetProperty(ref _saleDate, value);
        }

        public string? CustomerName
        {
            get => _customerName;
            set => SetProperty(ref _customerName, value);
        }

        public string? CustomerEmail
        {
            get => _customerEmail;
            set => SetProperty(ref _customerEmail, value);
        }

        public string? Notes
        {
            get => _notes;
            set => SetProperty(ref _notes, value);
        }

        public ICommand SaveCommand { get; }
        public ICommand CancelCommand { get; }

        public EditSaleViewModel(SalesService salesService, InventoryService inventoryService,
            BomService bomService, SaleTransaction transaction, IDialogService dialogService)
        {
            _salesService = salesService;
            _inventoryService = inventoryService;
            _bomService = bomService;
            _transaction = transaction;
            _dialogService = dialogService;

            _saleDate = transaction.SaleDate;
            _customerName = transaction.CustomerName;
            _customerEmail = transaction.CustomerEmail;
            _notes = transaction.Notes;
            _discountAmount = transaction.DiscountAmount;
            _platformFee = transaction.PlatformFee;
            _shippingCost = transaction.ShippingCost;
            SalesChannels = SaleOptions.WithCurrent(SaleOptions.SalesChannels, transaction.SalesChannel);
            PaymentMethods = SaleOptions.WithCurrent(SaleOptions.PaymentMethods, transaction.PaymentMethod);
            _selectedSalesChannel = SaleOptions.ToPicked(transaction.SalesChannel);
            _selectedPaymentMethod = SaleOptions.ToPicked(transaction.PaymentMethod);

            Items = new ObservableCollection<EditableSaleItem>(
                transaction.Items.Select(s => new EditableSaleItem(s)));

            SaveCommand = new RelayCommand(async () => await SaveAsync());
            CancelCommand = new RelayCommand(Cancel);
        }

        private async Task SaveAsync()
        {
            if (DiscountAmount < 0 || PlatformFee < 0 || ShippingCost < 0)
            {
                await _dialogService.ShowAlertAsync("Check the amounts",
                    "Discount, fees and shipping cost cannot be negative.");
                return;
            }

            var newSubtotal = Items.Sum(i => i.Quantity * i.SalePricePerUnit);
            if (DiscountAmount > newSubtotal)
            {
                await _dialogService.ShowAlertAsync("Check the discount",
                    $"The discount ({DiscountAmount:C2}) is more than the items total ({newSubtotal:C2}).");
                return;
            }

            try
            {
                // Re-split the sale-wide amounts across the lines using the edited totals.
                var weights = Items.Select(i => i.Quantity * i.SalePricePerUnit).ToList();
                var discountShares = SaleOptions.Allocate(DiscountAmount, weights);
                var feeShares = SaleOptions.Allocate(PlatformFee, weights);
                var shippingShares = SaleOptions.Allocate(ShippingCost, weights);
                var paymentMethod = SaleOptions.ToStored(SelectedPaymentMethod);
                var salesChannel = SaleOptions.ToStored(SelectedSalesChannel);

                for (int index = 0; index < Items.Count; index++)
                {
                    var editableItem = Items[index];
                    var sale = editableItem.OriginalSale;
                    decimal quantityDelta = editableItem.Quantity - sale.Quantity;

                    // Tax follows the taxable amount. Only recalculated when that amount
                    // actually changed, and only for sales taxed by rate — an imported sale
                    // can carry a tax amount with no rate, which must be left alone.
                    bool taxableChanged = sale.Quantity != editableItem.Quantity
                        || sale.SalePricePerUnit != editableItem.SalePricePerUnit
                        || sale.DiscountAmount != discountShares[index];

                    sale.SaleDate = SaleDate;
                    sale.CustomerName = CustomerName;
                    sale.CustomerEmail = CustomerEmail;
                    sale.Notes = Notes;
                    sale.Quantity = editableItem.Quantity;
                    sale.SalePricePerUnit = editableItem.SalePricePerUnit;
                    sale.DiscountAmount = discountShares[index];
                    sale.PlatformFee = feeShares[index];
                    sale.ShippingCost = shippingShares[index];
                    sale.PaymentMethod = paymentMethod;
                    sale.SalesChannel = salesChannel;

                    if (taxableChanged && sale.TaxRate > 0)
                        sale.TaxAmount = Math.Max(0, sale.Subtotal - sale.DiscountAmount) * (sale.TaxRate / 100);

                    // Positive delta = sold more → deduct more from inventory.
                    // Negative delta = sold less → restore the difference.
                    // Forced: the sale record is changing regardless, so stock must follow it
                    // even below zero — same rule as BOM deductions when the sale was recorded.
                    if (quantityDelta != 0)
                    {
                        await _inventoryService.AdjustQuantityAsync(sale.InventoryItemId, -quantityDelta, forceAllowNegative: true);

                        var components = await _bomService.GetComponentsForItemAsync(sale.InventoryItemId);
                        foreach (var comp in components)
                        {
                            var change = comp.QuantityPerUnit * quantityDelta;
                            if (change != 0)
                                await _inventoryService.AdjustQuantityAsync(comp.ComponentItemId, -change, forceAllowNegative: true);
                        }
                    }

                    await _salesService.UpdateSaleAsync(sale);
                }

                // Keep the in-memory transaction object in sync so the details page refreshes.
                _transaction.SaleDate = SaleDate;
                _transaction.CustomerName = CustomerName;
                _transaction.CustomerEmail = CustomerEmail;
                _transaction.Notes = Notes;

                CloseRequested?.Invoke(this, true);
            }
            catch (Exception ex)
            {
                LogError(ex, "Failed to save sale edit");
                await _dialogService.ShowAlertAsync("Save failed", $"Could not save the sale:\n\n{ex.Message}");
            }
        }

        private void Cancel() => CloseRequested?.Invoke(this, false);
    }
}
