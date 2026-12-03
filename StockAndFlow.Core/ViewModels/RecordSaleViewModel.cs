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
    public class RecordSaleViewModel : ViewModelBase
    {
        private readonly SalesService _salesService;
        private readonly InventoryService _inventoryService;
        private readonly BusinessSettingsService _businessSettingsService;
        private readonly InvoiceService _invoiceService;

        private string? _customerName;
        private string? _customerEmail;
        private string? _notes;
        private ObservableCollection<CartItem> _allItems = new();
        private SaleTransaction? _lastTransaction;
        private StateTaxInfo? _selectedState;
        private ObservableCollection<StateTaxInfo> _states = new();
        private decimal _discountAmount;
        private decimal _platformFee;
        private decimal _shippingCost;
        private string _selectedSalesChannel = SaleOptions.NotSpecified;
        private string _selectedPaymentMethod = SaleOptions.NotSpecified;

        public event EventHandler<bool>? CloseRequested;
        public event EventHandler<SaleTransaction>? SaleCompleted;
        public event EventHandler<string>? SaleFailed;

        public ObservableCollection<CartItem> AllItems
        {
            get => _allItems;
            set => SetProperty(ref _allItems, value);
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

        public ObservableCollection<StateTaxInfo> States
        {
            get => _states;
            set => SetProperty(ref _states, value);
        }

        public StateTaxInfo? SelectedState
        {
            get => _selectedState;
            set
            {
                if (SetProperty(ref _selectedState, value))
                {
                    UpdateCartProperties();
                }
            }
        }

        public System.Collections.Generic.IReadOnlyList<string> SalesChannels => SaleOptions.SalesChannels;
        public System.Collections.Generic.IReadOnlyList<string> PaymentMethods => SaleOptions.PaymentMethods;

        /// <summary>Where the sale happened; drives the profit-by-channel report.</summary>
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

        /// <summary>Money taken off the whole sale for the customer.</summary>
        public decimal DiscountAmount
        {
            get => _discountAmount;
            set
            {
                if (SetProperty(ref _discountAmount, value))
                    UpdateCartProperties();
            }
        }

        /// <summary>Marketplace and payment-processing fees the seller pays on this sale.</summary>
        public decimal PlatformFee
        {
            get => _platformFee;
            set
            {
                if (SetProperty(ref _platformFee, value))
                    UpdateCartProperties();
            }
        }

        /// <summary>What the seller pays to ship this sale.</summary>
        public decimal ShippingCost
        {
            get => _shippingCost;
            set
            {
                if (SetProperty(ref _shippingCost, value))
                    UpdateCartProperties();
            }
        }

        // Cart calculated properties
        public decimal CartSubtotal => AllItems.Where(i => i.IsSelected).Sum(item => item.Subtotal);
        public bool HasDiscount => DiscountAmount > 0;
        public decimal TaxRate => SelectedState?.TaxRate ?? 0;
        // Tax is charged on what the customer actually pays for the goods, after the discount.
        public decimal TaxAmount => Math.Max(0, CartSubtotal - DiscountAmount) * (TaxRate / 100);
        public decimal CartTotal => CartSubtotal - DiscountAmount + TaxAmount;
        public decimal CartTotalProfit =>
            AllItems.Where(i => i.IsSelected).Sum(item => item.ItemProfit) - DiscountAmount - PlatformFee - ShippingCost;
        public int SelectedItemCount => AllItems.Count(i => i.IsSelected);
        public bool HasSelectedItems => SelectedItemCount > 0;

        public ICommand SaveCommand { get; }
        public ICommand CancelCommand { get; }

        public RecordSaleViewModel(SalesService salesService, InventoryService inventoryService,
            BusinessSettingsService businessSettingsService, InvoiceService invoiceService)
        {
            _salesService = salesService;
            _inventoryService = inventoryService;
            _businessSettingsService = businessSettingsService;
            _invoiceService = invoiceService;

            // Load states
            States = new ObservableCollection<StateTaxInfo>(StateTaxInfo.GetAllStates());
            SelectedState = States.FirstOrDefault(s => s.StateCode == "NONE"); // Default to No Tax

            SaveCommand = new RelayCommand(async () => await SaveAsync(), () => HasSelectedItems);
            CancelCommand = new RelayCommand(Cancel);

            _ = InitializeAsync();
        }

        private async Task InitializeAsync()
        {
            await LoadItemsAsync();
            await LoadDefaultTaxStateAsync();
        }

        private async Task LoadDefaultTaxStateAsync()
        {
            try
            {
                var settings = await _businessSettingsService.GetSettingsAsync();
                if (!string.IsNullOrWhiteSpace(settings.DefaultTaxStateCode))
                {
                    var defaultState = States.FirstOrDefault(s => s.StateCode == settings.DefaultTaxStateCode);
                    if (defaultState != null)
                        UiDispatcher.Run(() => SelectedState = defaultState);
                }
            }
            catch (Exception ex)
            {
                LogError(ex, "Failed to load default tax state");
            }
        }

        private async Task LoadItemsAsync()
        {
            try
            {
                // Sellable only: supplies like wicks and jars would otherwise clutter the list
                // of things a customer is buying.
                var items = await _inventoryService.GetSellableItemsAsync();

                var cartItems = new System.Collections.Generic.List<CartItem>();
                foreach (var item in items.OrderBy(i => i.Name))
                {
                    var cartItem = new CartItem
                    {
                        InventoryItemId = item.Id,
                        ItemName = item.Name,
                        Sku = item.Sku,
                        SalePricePerUnit = item.SalePrice,
                        CostPerUnit = item.CostPerUnit,
                        AvailableQuantity = item.QuantityOnHand,
                        UnitOfMeasure = item.UnitOfMeasure,
                        Quantity = 1,
                        IsSelected = false
                    };

                    // Subscribe to property changes to update cart totals
                    cartItem.PropertyChanged += (s, e) => UpdateCartProperties();

                    cartItems.Add(cartItem);
                }

                // Assign the bound collection on the UI thread.
                UiDispatcher.Run(() => AllItems = new ObservableCollection<CartItem>(cartItems));
            }
            catch (Exception ex)
            {
                LogError(ex, "Failed to load inventory items for sale recording");
            }
        }

        private void UpdateCartProperties()
        {
            OnPropertyChanged(nameof(CartSubtotal));
            OnPropertyChanged(nameof(HasDiscount));
            OnPropertyChanged(nameof(TaxRate));
            OnPropertyChanged(nameof(TaxAmount));
            OnPropertyChanged(nameof(CartTotal));
            OnPropertyChanged(nameof(CartTotalProfit));
            OnPropertyChanged(nameof(SelectedItemCount));
            OnPropertyChanged(nameof(HasSelectedItems));
        }

        private async Task SaveAsync()
        {
            if (!HasSelectedItems)
                return;

            // Pre-validate quantities against available stock so we never partially commit a
            // multi-item sale and then fail mid-loop.
            var problem = AllItems
                .Where(i => i.IsSelected)
                .FirstOrDefault(i => i.Quantity <= 0 || i.Quantity > i.AvailableQuantity);
            if (problem != null)
            {
                SaleFailed?.Invoke(this,
                    $"Not enough stock for \"{problem.ItemName}\".\nAvailable: {problem.AvailableDisplay}, requested: {problem.Quantity:0.###}.");
                return;
            }

            if (DiscountAmount < 0 || PlatformFee < 0 || ShippingCost < 0)
            {
                SaleFailed?.Invoke(this, "Discount, fees and shipping cost cannot be negative.");
                return;
            }

            if (DiscountAmount > CartSubtotal)
            {
                SaleFailed?.Invoke(this,
                    $"The discount ({DiscountAmount:C2}) is more than the items total ({CartSubtotal:C2}).");
                return;
            }

            try
            {
                // Generate a transaction ID and timestamp for this multi-item sale
                var transactionId = Guid.NewGuid();
                var saleDate = DateTime.Now;
                var allSalesSucceeded = true;

                // Calculate tax for each item proportionally
                var selectedItems = AllItems.Where(i => i.IsSelected).ToList();
                var totalSubtotal = selectedItems.Sum(i => i.Subtotal);

                // Discount, fees and shipping are entered once for the whole sale; each line
                // stores its share so per-item profit still adds up.
                var weights = selectedItems.Select(i => i.Subtotal).ToList();
                var discountShares = SaleOptions.Allocate(DiscountAmount, weights);
                var feeShares = SaleOptions.Allocate(PlatformFee, weights);
                var shippingShares = SaleOptions.Allocate(ShippingCost, weights);
                var paymentMethod = SaleOptions.ToStored(SelectedPaymentMethod);
                var salesChannel = SaleOptions.ToStored(SelectedSalesChannel);
                var recordedSales = new System.Collections.Generic.List<Sale>();

                // Record each selected item as a separate sale with the same transaction ID
                for (int index = 0; index < selectedItems.Count; index++)
                {
                    var item = selectedItems[index];

                    // Calculate proportional tax for this item
                    var itemSubtotal = item.Subtotal;
                    var itemTaxAmount = totalSubtotal > 0 ? (itemSubtotal / totalSubtotal) * TaxAmount : 0;

                    var sale = await _salesService.RecordSaleAsync(
                        item.InventoryItemId,
                        item.Quantity,
                        item.SalePricePerUnit,
                        CustomerName,
                        CustomerEmail,
                        Notes,
                        transactionId,
                        saleDate,
                        SelectedState?.StateCode,
                        TaxRate,
                        itemTaxAmount,
                        discountShares[index],
                        feeShares[index],
                        shippingShares[index],
                        paymentMethod,
                        salesChannel);

                    if (sale == null)
                    {
                        allSalesSucceeded = false;
                        break;
                    }

                    recordedSales.Add(sale);
                }

                if (allSalesSucceeded)
                {
                    // Create the transaction object
                    var transaction = new SaleTransaction
                    {
                        TransactionId = transactionId,
                        SaleDate = saleDate,
                        CustomerName = CustomerName,
                        CustomerEmail = CustomerEmail,
                        Notes = Notes,
                        // The sales exactly as stored, so an invoice printed now matches one
                        // reprinted later from the sales list.
                        Items = recordedSales
                    };

                    _lastTransaction = transaction;

                    // Fire SaleCompleted event before closing
                    SaleCompleted?.Invoke(this, transaction);

                    // All sales recorded successfully - close will be handled by dialog
                }
                else
                {
                    // Sale failed (probably due to insufficient inventory)
                    var firstItem = AllItems.Where(i => i.IsSelected).FirstOrDefault();
                    LogWarning("Sale recording failed - insufficient inventory or item not found. Item: {ItemName}, Quantity: {Quantity}",
                        firstItem?.ItemName ?? "Unknown", firstItem?.Quantity);
                    SaleFailed?.Invoke(this, "The sale could not be completed. Inventory may have changed — please review and try again.");
                }
            }
            catch (Exception ex)
            {
                var firstItem = AllItems.Where(i => i.IsSelected).FirstOrDefault();
                LogError(ex, "Failed to record sale for item: {ItemName}", firstItem?.ItemName ?? "Unknown");
                SaleFailed?.Invoke(this, $"The sale could not be completed:\n\n{ex.Message}");
            }
        }

        // Called by the barcode scan button — finds the item whose SKU matches and selects it.
        public async void SelectItemBySku(string barcode)
        {
            var match = AllItems.FirstOrDefault(i =>
                !string.IsNullOrWhiteSpace(i.Sku) &&
                string.Equals(i.Sku, barcode, StringComparison.OrdinalIgnoreCase));

            if (match != null)
            {
                UiDispatcher.Run(() =>
                {
                    match.IsSelected = true;
                    UpdateCartProperties();
                });
                return;
            }

            // Scanning a supply item here is an easy mistake to make; "no item found" would
            // be baffling when the label is right there in your hand.
            string message = $"No item found with barcode: {barcode}";
            try
            {
                var supply = (await _inventoryService.GetAllItemsAsync()).FirstOrDefault(i =>
                    !i.IsSellable &&
                    !string.IsNullOrWhiteSpace(i.Sku) &&
                    string.Equals(i.Sku, barcode, StringComparison.OrdinalIgnoreCase));

                if (supply != null)
                {
                    message = $"\"{supply.Name}\" is marked as a supply, so it isn't sold to customers.\n\n" +
                              "If you do sell it, edit the item and turn on \"I sell this to customers\".";
                }
            }
            catch (Exception ex)
            {
                LogWarning("Could not check whether {Barcode} belongs to a supply item: {Error}", barcode, ex.Message);
            }

            UiDispatcher.Run(() => SaleFailed?.Invoke(this, message));
        }

        private void Cancel()
        {
            CloseRequested?.Invoke(this, false);
        }

        public async Task<string?> GenerateInvoiceAsync(SaleTransaction transaction, string? outputPath = null)
        {
            try
            {
                // Check if business settings are configured
                var isConfigured = await _businessSettingsService.IsConfiguredAsync();
                if (!isConfigured)
                {
                    return null; // Caller should prompt for business settings
                }

                // Generate the invoice (outputPath lets mobile target a sandbox-writable location;
                // desktop passes null and the service uses the user's Downloads folder).
                var invoicePath = await _invoiceService.GenerateInvoiceAsync(transaction, outputPath);
                return invoicePath;
            }
            catch (Exception ex)
            {
                LogError(ex, "Failed to generate invoice for transaction");
                return null;
            }
        }

        public async Task<bool> IsBusinessConfiguredAsync()
        {
            return await _businessSettingsService.IsConfiguredAsync();
        }
    }
}
