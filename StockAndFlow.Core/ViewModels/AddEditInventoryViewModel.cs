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
    public class AddEditInventoryViewModel : ViewModelBase
    {
        private readonly InventoryService _inventoryService;
        private readonly BomService _bomService;
        private readonly IFilePickerService _filePicker;
        private readonly IDialogService _dialogService;
        private readonly InventoryItem _originalItem;
        private readonly bool _isEditMode;
        private bool _initialized;

        private string _name = string.Empty;
        private string? _sku;
        private string? _category;
        private decimal _costPerUnit;
        private decimal _extraCost;
        private decimal _salePrice;
        private decimal _quantityOnHand;
        private decimal _minimumStockLevel;
        private UnitOption _selectedUnit = UnitOption.Each;
        private string? _supplier;
        private string? _notes;
        private string _imagePath = string.Empty;

        private InventoryItem? _pendingComponent;
        private decimal _pendingQty = 1m;

        public event EventHandler<bool>? CloseRequested;

        public string DialogTitle => _isEditMode ? "Edit Inventory Item" : "Add New Inventory Item";

        public ObservableCollection<BomComponentEntry> BomComponents { get; } = new();
        public ObservableCollection<InventoryItem> AvailableComponents { get; } = new();

        public InventoryItem? PendingComponent
        {
            get => _pendingComponent;
            set
            {
                if (SetProperty(ref _pendingComponent, value))
                    OnPropertyChanged(nameof(CanAddComponent));
            }
        }

        public decimal PendingQty
        {
            get => _pendingQty;
            set
            {
                if (SetProperty(ref _pendingQty, value))
                    OnPropertyChanged(nameof(CanAddComponent));
            }
        }

        public bool CanAddComponent => PendingComponent != null && PendingQty > 0;

        /// <summary>
        /// Codes already used by other items, so a generated barcode can avoid clashing.
        /// Populated by <see cref="InitializeAsync"/>.
        /// </summary>
        public List<string?> ExistingSkus { get; } = new();

        public bool HasBom => BomComponents.Count > 0;

        /// <summary>What one unit of this item costs in raw materials: Σ(component cost × amount used).</summary>
        public decimal MaterialsCost => BomComponents.Sum(e => e.Item.CostPerUnit * e.QuantityPerUnit);

        /// <summary>
        /// The user's own costs on top of materials (labor, packaging). Never touched by the
        /// app, so refreshing material prices can't overwrite it.
        /// </summary>
        public decimal ExtraCost
        {
            get => _extraCost;
            set
            {
                if (SetProperty(ref _extraCost, value))
                {
                    OnPropertyChanged(nameof(CostBreakdownHint));
                    if (HasBom)
                        CostPerUnit = MaterialsCost + ExtraCost;
                }
            }
        }

        public string CostBreakdownHint =>
            $"Calculated for you: materials {MaterialsCost:C2} + your extras {ExtraCost:C2}";

        public string ExtraCostHelpText =>
            "Anything else that goes into making ONE of this item besides the materials listed here — your time, packaging, labels, shipping supplies.\n\n" +
            "Example: materials come to $0.90 and you value your labor at $0.35 per candle — enter 0.35 and Your cost becomes $1.25.\n\n" +
            "This number is yours: updating material prices never changes it. Leave it at 0 if materials are the whole cost.";

        /// <summary>
        /// Keeps "Your cost" in sync while a Bill of Materials exists:
        /// total = materials (calculated) + extras (user-owned).
        /// </summary>
        private void OnBomChanged()
        {
            OnPropertyChanged(nameof(HasBom));
            OnPropertyChanged(nameof(MaterialsCost));
            OnPropertyChanged(nameof(CostBreakdownHint));
            if (BomComponents.Count > 0)
                CostPerUnit = MaterialsCost + ExtraCost;
        }

        public string Name
        {
            get => _name;
            set
            {
                if (SetProperty(ref _name, value))
                    OnPropertyChanged(nameof(IsValid));
            }
        }

        private string? _variantName;

        /// <summary>
        /// True when the item is one variant of a product. Name then holds the product's
        /// name, shared by all its variants, and VariantName what sets this one apart.
        /// </summary>
        public bool IsVariant => _originalItem.IsVariant;

        public string NameLabel => IsVariant ? "Product name" : "Name";

        public string VariantHint => IsVariant
            ? "Changing the product name renames every variant of it."
            : string.Empty;

        public string? VariantName
        {
            get => _variantName;
            set
            {
                if (SetProperty(ref _variantName, value))
                    OnPropertyChanged(nameof(IsValid));
            }
        }

        public string? Sku
        {
            get => _sku;
            set => SetProperty(ref _sku, value);
        }

        public string? Category
        {
            get => _category;
            set => SetProperty(ref _category, value);
        }

        public decimal CostPerUnit
        {
            get => _costPerUnit;
            set
            {
                if (SetProperty(ref _costPerUnit, value))
                {
                    OnPropertyChanged(nameof(ProfitMarginPerUnit));
                    OnPropertyChanged(nameof(ProfitMarginPercentage));
                    OnPropertyChanged(nameof(ProfitSummary));
                    OnPropertyChanged(nameof(IsValid));
                    OnPricingChanged();
                }
            }
        }

        public decimal SalePrice
        {
            get => _salePrice;
            set
            {
                if (SetProperty(ref _salePrice, value))
                {
                    OnPropertyChanged(nameof(ProfitMarginPerUnit));
                    OnPropertyChanged(nameof(ProfitMarginPercentage));
                    OnPropertyChanged(nameof(ProfitSummary));
                    OnPropertyChanged(nameof(IsValid));
                    OnPricingChanged();
                }
            }
        }

        public decimal QuantityOnHand
        {
            get => _quantityOnHand;
            set
            {
                if (SetProperty(ref _quantityOnHand, value))
                    OnPropertyChanged(nameof(IsValid));
            }
        }

        public decimal MinimumStockLevel
        {
            get => _minimumStockLevel;
            set => SetProperty(ref _minimumStockLevel, value);
        }

        public System.Collections.Generic.List<UnitOption> UnitOptions { get; } = UnitOption.All;

        public UnitOption SelectedUnit
        {
            get => _selectedUnit;
            set
            {
                if (value != null && SetProperty(ref _selectedUnit, value))
                {
                    OnPropertyChanged(nameof(IsMeasured));
                    OnPropertyChanged(nameof(QuantityLabel));
                    OnPropertyChanged(nameof(MinStockLabel));
                    OnPropertyChanged(nameof(CostLabel));
                    OnPropertyChanged(nameof(PriceLabel));
                    OnPropertyChanged(nameof(QuantityHelpText));
                    OnPropertyChanged(nameof(MinStockHelpText));
                    OnPropertyChanged(nameof(CostHelpText));
                    OnPropertyChanged(nameof(PriceHelpText));
                    OnPropertyChanged(nameof(ProfitSummary));
                    OnPricingChanged();
                }
            }
        }

        private bool _isSellable = true;
        private bool _isUsedAsComponent;

        /// <summary>
        /// Off for supplies that only exist to build other products. They stay in inventory and
        /// still feed cost of goods, but are hidden when choosing what a customer is buying.
        /// </summary>
        public bool IsSellable
        {
            get => _isSellable;
            set
            {
                if (SetProperty(ref _isSellable, value))
                {
                    OnPropertyChanged(nameof(SellableHint));
                    OnPropertyChanged(nameof(ShowPricingHelp));
                }
            }
        }

        /// <summary>True when some other item's Bill of Materials consumes this one.</summary>
        public bool IsUsedAsComponent
        {
            get => _isUsedAsComponent;
            private set
            {
                if (SetProperty(ref _isUsedAsComponent, value))
                {
                    OnPropertyChanged(nameof(ShowSellableSuggestion));
                    OnPropertyChanged(nameof(SellableHint));
                }
            }
        }

        /// <summary>
        /// Only nudge when the item is used as an ingredient *and* is still marked sellable —
        /// plenty of makers legitimately sell an ingredient on its own (wax by the ounce), so
        /// this suggests rather than decides.
        /// </summary>
        public bool ShowSellableSuggestion => IsUsedAsComponent && IsSellable;

        public string SellableHint => IsSellable
            ? (IsUsedAsComponent
                ? "This item is used to make other products. If you don't sell it on its own, turn this off to keep it out of your sales list."
                : "Shown when you record a sale.")
            : "Hidden when recording a sale. Still tracked in inventory and still counted in your costs.";

        public string SellableHelpText =>
            "Leave this ON for anything a customer buys.\n\n" +
            "Turn it OFF for supplies you only use to make other things — candle wicks, jars, " +
            "wax, labels. They stay in your inventory, you keep tracking how many you have, and " +
            "they still count towards what your products cost you. They just stop cluttering the " +
            "list when you're recording a sale.\n\n" +
            "Sell something both ways? Wax by the ounce as well as inside your candles? Leave it " +
            "ON — it can be an ingredient and still be sold on its own.";

        public bool IsMeasured => SelectedUnit.Value != "each";

        private string Unit => SelectedUnit.Value;

        // Unit-aware field labels
        public string QuantityLabel => IsMeasured ? $"How much in stock ({Unit})" : "How many in stock";
        public string MinStockLabel => "Low stock alert";
        public string CostLabel => IsMeasured ? $"Your cost (per {Unit})" : "Your cost (each)";
        public string PriceLabel => IsMeasured ? $"Selling price (per {Unit})" : "Selling price (each)";

        // Unit-aware help text for the tappable "?" icons
        /// <summary>Plain-language walkthrough shown on the label-printing screen.</summary>
        public static string BarcodeHowToText =>
            "HOW BARCODES WORK HERE\n\n" +
            "1. Give each product a code.\n" +
            "   Tap \"Create barcode label\" when adding or editing an item and we'll make one " +
            "for you, or type in your own.\n\n" +
            "2. Print the labels.\n" +
            "   Use \"Print labels\" to get a sheet of every product at once, then stick them on " +
            "your jars, boxes or price tags. Print at 100% — if your printer offers \"fit to " +
            "page\", turn it off, or the bars shrink and stop scanning.\n\n" +
            "3. Scan when you sell.\n" +
            "   On Record Sale, tap Scan and photograph the label. The item drops straight into " +
            "the sale, so there's no hunting through a list at a busy market stall.\n\n" +
            "4. Scan to find things too.\n" +
            "   Scanning on the Add/Edit screen fills in the code, so you can point at an " +
            "existing product to pull up its record.\n\n" +
            "TIPS\n" +
            "• Every product needs its own code. If two share one, a scan can't tell them " +
            "apart — the app will warn you.\n" +
            "• Keep labels flat and unwrinkled; a bent barcode is a barcode that won't scan.\n" +
            "• Already sell through a shop or Amazon with official UPC/EAN barcodes? Just scan " +
            "or type those in instead — the app reads them all.";

        public string BarcodeHelpText =>
            "There are two kinds of barcode, and most small sellers only need the first.\n\n" +
            "YOUR OWN (what this button makes)\n" +
            "Free, unlimited, and instantly usable. It scans with this app and with ordinary " +
            "barcode scanners, so it's all you need for craft fairs, markets, your own shop or " +
            "your own website. We'll create a short code for the item if it doesn't have one.\n\n" +
            "OFFICIAL RETAIL BARCODES (UPC / EAN)\n" +
            "The numbers on supermarket products. Required if you want to sell through a " +
            "retailer, a distributor or Amazon, because they have to be unique worldwide. They " +
            "are issued by GS1 for a fee — no app can make one for you, and inventing one would " +
            "clash with a real product.\n\n" +
            "ALREADY HAVE OFFICIAL BARCODES?\n" +
            "Use them here. Tap Scan and photograph the barcode, or just type the number into " +
            "the SKU / Barcode box. The app reads every common format and will store whatever " +
            "you give it.";

        public string MeasureHelpText =>
            "Most items are counted — 12 candles, 5 mugs — so leave this on \"By count\".\n\n" +
            "Pick a weight or volume unit for supplies you track in bulk, like candle wax. " +
            "Example: choose ounces (oz), and instead of \"90 waxes\" you'll have \"90 oz of wax\" — " +
            "amounts, prices, and low-stock alerts all become per ounce, and you can use partial amounts like 2.5 oz.";

        public string CostHelpText => IsMeasured
            ? $"What YOU pay for one {Unit} of this item.\n\nExample: a 90 oz bag of wax costs you $27 — that's $0.30 per oz, so you'd enter 0.30.\n\nThe app compares this with your selling price to show your profit."
            : "What YOU pay to buy or make one of this item.\n\nExample: you buy mugs from your supplier for $4 each, so you'd enter 4.\n\nIf you add a Bill of Materials below, this is calculated for you: materials cost + your extra costs (labor, packaging).\n\nThe app compares this with your selling price to show how much profit you make on every sale.";

        public string PriceHelpText => IsMeasured
            ? $"What your CUSTOMER pays for one {Unit} of this item, if you sell it directly.\n\nIf you only use this item as an ingredient in other products (like wax in candles), you can leave this at 0."
            : "What your CUSTOMER pays for one of this item.\n\nExample: you sell each mug for $10, so you'd enter 10.\n\nSelling price minus your cost = your profit on each one sold.";

        public string QuantityHelpText => IsMeasured
            ? $"How much of this item you have right now, in {Unit}. Weigh or measure what you have and enter that amount — partial amounts like 90.5 are fine.\n\nThe app lowers this automatically when sales use it up."
            : "The number of this item you have right now. Count what's on your shelf and enter that number.\n\nYou only set this when adding the item or fixing a count — the app lowers it automatically every time you record a sale.";

        public string MinStockHelpText => IsMeasured
            ? $"When your stock drops to this many {Unit}, the app flags the item so you know it's time to restock.\n\nExample: enter 10 and you'll see a 'Low stock' warning once only 10 {Unit} are left.\n\nEnter 0 if you don't want a restock reminder."
            : "When your stock drops to this number, the app flags the item so you know it's time to restock.\n\nExample: enter 5 and this item shows a 'Low stock' warning once only 5 are left.\n\nEnter 0 if you don't want a restock reminder for this item.";

        public string ProfitSummary => IsMeasured
            ? $"Profit per {Unit} sold: {ProfitMarginPerUnit:C2}"
            : $"Profit on each one sold: {ProfitMarginPerUnit:C2}";

        // ---- Pricing help ---------------------------------------------------------------
        // Shows what the selling price leaves once a marketplace or card processor has taken
        // its share, and what price would reach the margin the seller is aiming for. Nothing
        // here is saved with the item; the page remembers the choices between visits.

        private FeePreset _selectedFeePreset = PricingAdvisor.NoFees;
        private decimal _feePercent;
        private decimal _feeFixed;
        private decimal _targetMarginPercent = PricingAdvisor.DefaultTargetMargin;
        private bool _applyingPreset;

        public IReadOnlyList<FeePreset> FeePresets => PricingAdvisor.Presets;

        /// <summary>Supplies that are never sold have no price to advise on.</summary>
        public bool ShowPricingHelp => IsSellable;

        /// <summary>Choosing a preset fills in its rates; "My own rates" leaves them alone.</summary>
        public FeePreset SelectedFeePreset
        {
            get => _selectedFeePreset;
            set
            {
                if (value == null || !SetProperty(ref _selectedFeePreset, value))
                    return;
                if (value == PricingAdvisor.Custom)
                    return;

                _applyingPreset = true;
                FeePercent = value.Percent;
                FeeFixed = value.Fixed;
                _applyingPreset = false;
            }
        }

        public decimal FeePercent
        {
            get => _feePercent;
            set
            {
                if (SetProperty(ref _feePercent, value))
                    OnFeeEdited();
            }
        }

        public decimal FeeFixed
        {
            get => _feeFixed;
            set
            {
                if (SetProperty(ref _feeFixed, value))
                    OnFeeEdited();
            }
        }

        public decimal TargetMarginPercent
        {
            get => _targetMarginPercent;
            set
            {
                if (SetProperty(ref _targetMarginPercent, value))
                    OnPricingChanged();
            }
        }

        /// <summary>Typing a rate that no longer matches the chosen preset makes it the seller's own.</summary>
        private void OnFeeEdited()
        {
            if (!_applyingPreset)
                SelectedFeePreset = PricingAdvisor.PresetMatching(FeePercent, FeeFixed);
            OnPricingChanged();
        }

        private void OnPricingChanged()
        {
            OnPropertyChanged(nameof(FeesAtPrice));
            OnPropertyChanged(nameof(KeepAfterFees));
            OnPropertyChanged(nameof(MarginAfterFees));
            OnPropertyChanged(nameof(PricingSummary));
            OnPropertyChanged(nameof(PricingWarning));
            OnPropertyChanged(nameof(HasPricingWarning));
            OnPropertyChanged(nameof(SuggestedPrice));
            OnPropertyChanged(nameof(SuggestionText));
            OnPropertyChanged(nameof(CanApplySuggestedPrice));
        }

        private bool HasFees => FeePercent > 0 || FeeFixed > 0;
        private string PerUnitWords => IsMeasured ? $"per {Unit}" : "on each one sold";

        public decimal FeesAtPrice => PricingAdvisor.Fees(SalePrice, FeePercent, FeeFixed);
        public decimal KeepAfterFees => PricingAdvisor.Keep(SalePrice, CostPerUnit, FeePercent, FeeFixed);
        public decimal MarginAfterFees => PricingAdvisor.MarginPercent(SalePrice, CostPerUnit, FeePercent, FeeFixed);

        public string PricingSummary
        {
            get
            {
                if (SalePrice <= 0)
                    return "Enter a selling price to see what you keep.";

                return HasFees
                    ? $"At {SalePrice:C2}: fees {FeesAtPrice:C2}, cost {CostPerUnit:C2}. You keep {KeepAfterFees:C2} {PerUnitWords} ({MarginAfterFees:0.#}% margin)."
                    : $"At {SalePrice:C2}: cost {CostPerUnit:C2}. You keep {KeepAfterFees:C2} {PerUnitWords} ({MarginAfterFees:0.#}% margin).";
            }
        }

        public string PricingWarning
        {
            get
            {
                if (SalePrice <= 0)
                    return string.Empty;
                if (CostPerUnit <= 0)
                    return "No cost is entered, so the margin looks better than it is.";
                if (SalePrice < CostPerUnit)
                    return "This price is below your cost.";
                if (KeepAfterFees < 0)
                {
                    var breakEven = PricingAdvisor.BreakEvenPrice(CostPerUnit, FeePercent, FeeFixed);
                    return breakEven.HasValue
                        ? $"After fees you lose money at this price. You break even at {breakEven.Value:C2}."
                        : "After fees you lose money at this price.";
                }
                return string.Empty;
            }
        }

        public bool HasPricingWarning => PricingWarning.Length > 0;

        /// <summary>The price that reaches the target margin, or null when none can or there is no cost to work from.</summary>
        public decimal? SuggestedPrice => CostPerUnit > 0
            ? PricingAdvisor.PriceForMargin(CostPerUnit, FeePercent, FeeFixed, TargetMarginPercent)
            : null;

        public string SuggestionText
        {
            get
            {
                if (CostPerUnit <= 0)
                    return "Enter your cost to get a suggested price.";
                if (TargetMarginPercent < 0)
                    return "Enter a target margin of 0 or more.";

                var price = SuggestedPrice;
                if (!price.HasValue)
                    return $"No price can keep {TargetMarginPercent:0.#}% once fees of {FeePercent:0.##}% are taken. Try a lower target.";

                var keep = PricingAdvisor.Keep(price.Value, CostPerUnit, FeePercent, FeeFixed);
                return $"To keep {TargetMarginPercent:0.#}%, charge {price.Value:C2}. You would keep {keep:C2} {PerUnitWords}.";
            }
        }

        public bool CanApplySuggestedPrice => SuggestedPrice.HasValue && SuggestedPrice.Value != SalePrice;

        public string PricingHelpText =>
            "This works out what a sale really leaves you.\n\n" +
            "WHERE YOU SELL IT\n" +
            "Marketplaces and card readers take a share of each sale. Pick one to fill in typical US rates, " +
            "then change the two numbers to match your own account — rates differ by plan, category and country.\n\n" +
            "The flat fee is charged once per order, so this assumes a customer buys one. " +
            "Offsite ads, currency conversion and postage are not included.\n\n" +
            "MARGIN\n" +
            "The share of the selling price you keep after fees and your cost. " +
            "Sell for $20, pay $2 in fees and $8 in cost: you keep $10, a 50% margin.\n\n" +
            "TARGET MARGIN\n" +
            "Enter the margin you want and the app works out the price that gets you there. " +
            "Tap \"Use this price\" to put it in the Selling price box.\n\n" +
            "None of this is saved with the item. It only helps you choose the price.";

        private void ApplySuggestedPrice()
        {
            if (SuggestedPrice.HasValue)
                SalePrice = SuggestedPrice.Value;
        }

        public string? Supplier
        {
            get => _supplier;
            set => SetProperty(ref _supplier, value);
        }

        public string? Notes
        {
            get => _notes;
            set => SetProperty(ref _notes, value);
        }

        public string ImagePath
        {
            get => _imagePath;
            set
            {
                if (SetProperty(ref _imagePath, value ?? string.Empty))
                    OnPropertyChanged(nameof(HasImage));
            }
        }

        public bool HasImage => !string.IsNullOrWhiteSpace(ImagePath);

        public decimal ProfitMarginPerUnit => SalePrice - CostPerUnit;

        public decimal ProfitMarginPercentage => SalePrice > 0
            ? (ProfitMarginPerUnit / SalePrice) * 100
            : 0;

        public bool IsValid =>
            !string.IsNullOrWhiteSpace(Name) &&
            (!IsVariant || !string.IsNullOrWhiteSpace(VariantName)) &&
            CostPerUnit >= 0 &&
            SalePrice >= 0 &&
            QuantityOnHand >= 0;

        public ICommand SaveCommand { get; }
        public ICommand CancelCommand { get; }
        public ICommand BrowseImageCommand { get; }
        public ICommand AddBomComponentCommand { get; }
        public ICommand ApplySuggestedPriceCommand { get; private set; } = null!;

        // Constructor for adding a new item
        public AddEditInventoryViewModel(
            InventoryService inventoryService,
            BomService bomService,
            IFilePickerService filePicker,
            IDialogService dialogService)
        {
            _inventoryService = inventoryService;
            _bomService = bomService;
            _filePicker = filePicker;
            _dialogService = dialogService;
            _originalItem = new InventoryItem();
            _isEditMode = false;

            BomComponents.CollectionChanged += (_, _) => OnBomChanged();
            SaveCommand = new RelayCommand(async () => await SaveAsync(), () => IsValid);
            CancelCommand = new RelayCommand(Cancel);
            BrowseImageCommand = new RelayCommand(async () => await BrowseImageAsync());
            AddBomComponentCommand = new RelayCommand(AddBomComponent, () => CanAddComponent);
            ApplySuggestedPriceCommand = new RelayCommand(ApplySuggestedPrice, () => CanApplySuggestedPrice);
        }

        // Constructor for editing an existing item
        public AddEditInventoryViewModel(
            InventoryService inventoryService,
            BomService bomService,
            InventoryItem item,
            IFilePickerService filePicker,
            IDialogService dialogService)
        {
            _inventoryService = inventoryService;
            _bomService = bomService;
            _filePicker = filePicker;
            _dialogService = dialogService;
            _originalItem = item;
            _isEditMode = true;

            Name = item.IsVariant && !string.IsNullOrWhiteSpace(item.ProductName) ? item.ProductName! : item.Name;
            VariantName = item.VariantName;
            Sku = item.Sku;
            Category = item.Category;
            CostPerUnit = item.CostPerUnit;
            ExtraCost = item.ExtraCostPerUnit;
            SalePrice = item.SalePrice;
            QuantityOnHand = item.QuantityOnHand;
            MinimumStockLevel = item.MinimumStockLevel;
            SelectedUnit = UnitOption.FromValue(item.UnitOfMeasure);
            IsSellable = item.IsSellable;
            Supplier = item.Supplier;
            Notes = item.Notes;
            ImagePath = item.ImagePath;

            BomComponents.CollectionChanged += (_, _) => OnBomChanged();
            SaveCommand = new RelayCommand(async () => await SaveAsync(), () => IsValid);
            CancelCommand = new RelayCommand(Cancel);
            BrowseImageCommand = new RelayCommand(async () => await BrowseImageAsync());
            AddBomComponentCommand = new RelayCommand(AddBomComponent, () => CanAddComponent);
            ApplySuggestedPriceCommand = new RelayCommand(ApplySuggestedPrice, () => CanApplySuggestedPrice);
        }

        public async Task InitializeAsync()
        {
            if (_initialized) return;
            _initialized = true;

            var all = await _inventoryService.GetAllItemsAsync();

            var filtered = all.Where(i => i.Id != _originalItem.Id).OrderBy(i => i.Name).ToList();
            UiDispatcher.Run(() =>
            {
                AvailableComponents.Clear();
                foreach (var item in filtered)
                    AvailableComponents.Add(item);
            });

            ExistingSkus.Clear();
            ExistingSkus.AddRange(all.Where(i => i.Id != _originalItem.Id).Select(i => i.Sku));

            // Drives the "this is used to make other products" nudge.
            var usedAsComponent = await _inventoryService.GetItemIdsUsedAsComponentsAsync();
            UiDispatcher.Run(() => IsUsedAsComponent = usedAsComponent.Contains(_originalItem.Id));

            if (_isEditMode)
            {
                var existing = await _bomService.GetComponentsForItemAsync(_originalItem.Id);
                var entries = existing
                    .Select(comp =>
                    {
                        var compItem = all.FirstOrDefault(i => i.Id == comp.ComponentItemId);
                        if (compItem == null) return null;
                        return new BomComponentEntry(compItem, comp.QuantityPerUnit, RemoveBomComponent)
                        {
                            ExistingId = comp.Id
                        };
                    })
                    .Where(e => e != null)
                    .ToList();
                UiDispatcher.Run(() =>
                {
                    foreach (var entry in entries)
                        BomComponents.Add(entry!);
                });
            }
        }

        public void AddBomComponent()
        {
            if (PendingComponent == null || PendingQty <= 0) return;
            if (BomComponents.Any(e => e.Item.Id == PendingComponent.Id)) return;

            BomComponents.Add(new BomComponentEntry(PendingComponent, PendingQty, RemoveBomComponent));
            PendingComponent = null;
            PendingQty = 1m;
        }

        private void RemoveBomComponent(BomComponentEntry entry)
        {
            BomComponents.Remove(entry);
        }

        private async System.Threading.Tasks.Task SaveAsync()
        {
            try
            {
                // Two items sharing a code makes scanning ambiguous: the lookup takes the
                // first match, so the wrong product gets added to the sale with no warning.
                if (!string.IsNullOrWhiteSpace(Sku))
                {
                    var all = await _inventoryService.GetAllItemsAsync();
                    var clash = all.FirstOrDefault(i =>
                        i.Id != _originalItem.Id &&
                        !string.IsNullOrWhiteSpace(i.Sku) &&
                        string.Equals(i.Sku!.Trim(), Sku!.Trim(), StringComparison.OrdinalIgnoreCase));

                    if (clash != null)
                    {
                        var proceed = await _dialogService.ShowConfirmAsync(
                            "Code already used",
                            $"\"{clash.Name}\" already uses the code {clash.Sku}.\n\n" +
                            "Scanning it won't know which item you mean, and may pick the wrong one. " +
                            "Give this item its own code instead?",
                            "Let me change it",
                            "Save anyway");

                        if (proceed)
                            return;
                    }
                }

                if (IsVariant)
                {
                    var sameVariant = (await _inventoryService.GetAllItemsAsync()).FirstOrDefault(i =>
                        i.VariantGroupId == _originalItem.VariantGroupId &&
                        i.Id != _originalItem.Id &&
                        string.Equals(i.VariantName?.Trim(), VariantName?.Trim(), StringComparison.CurrentCultureIgnoreCase));
                    if (sameVariant != null)
                    {
                        await _dialogService.ShowAlertAsync("Variant already exists",
                            $"This product already has a variant called \"{sameVariant.VariantName}\". Give this one a different name.");
                        return;
                    }

                    var productRenamed = !string.Equals(_originalItem.ProductName, Name.Trim(), StringComparison.Ordinal);
                    _originalItem.ProductName = Name.Trim();
                    _originalItem.VariantName = VariantName!.Trim();
                    _originalItem.Name = VariantService.ComposeName(_originalItem.ProductName, _originalItem.VariantName);
                    if (productRenamed)
                    {
                        await VariantService.RenameProductAsync(_inventoryService,
                            _originalItem.VariantGroupId!.Value, _originalItem.ProductName, _originalItem.Id);
                    }
                }
                else
                {
                    _originalItem.Name = Name;
                }
                _originalItem.Sku = Sku;
                _originalItem.Category = Category;
                _originalItem.CostPerUnit = CostPerUnit;
                _originalItem.ExtraCostPerUnit = ExtraCost;
                _originalItem.SalePrice = SalePrice;
                _originalItem.QuantityOnHand = QuantityOnHand;
                _originalItem.MinimumStockLevel = MinimumStockLevel;
                _originalItem.UnitOfMeasure = SelectedUnit.Value;
                _originalItem.IsSellable = IsSellable;
                _originalItem.Supplier = Supplier;
                _originalItem.Notes = Notes;
                _originalItem.ImagePath = ImagePath;

                await _inventoryService.CreateOrUpdateItemAsync(_originalItem);

                var components = BomComponents.Select(e => new BomComponent
                {
                    Id = e.ExistingId ?? Guid.NewGuid(),
                    ParentItemId = _originalItem.Id,
                    ComponentItemId = e.Item.Id,
                    QuantityPerUnit = e.QuantityPerUnit
                });
                await _bomService.SaveComponentsForItemAsync(_originalItem.Id, components);

                CloseRequested?.Invoke(this, true);
            }
            catch (Exception ex)
            {
                LogError(ex, "Failed to save inventory item: {ItemName}", Name);
                await _dialogService.ShowAlertAsync("Save failed", $"Could not save the item:\n\n{ex.Message}");
            }
        }

        private void Cancel()
        {
            CloseRequested?.Invoke(this, false);
        }

        private async Task BrowseImageAsync()
        {
            var stored = await _filePicker.PickAndStoreImageAsync("Select Product Image");
            if (stored != null)
                ImagePath = stored;
        }
    }

    /// <summary>
    /// A choice in the "How do you measure this item?" picker: the stored unit value
    /// plus the friendly text shown to the user.
    /// </summary>
    public sealed class UnitOption
    {
        public string Value { get; }
        public string Display { get; }

        private UnitOption(string value, string display)
        {
            Value = value;
            Display = display;
        }

        public override string ToString() => Display;

        public static readonly UnitOption Each = new("each", "By count (each)");

        public static readonly System.Collections.Generic.List<UnitOption> All = new()
        {
            Each,
            new("oz", "By weight — ounces (oz)"),
            new("lb", "By weight — pounds (lb)"),
            new("g", "By weight — grams (g)"),
            new("kg", "By weight — kilograms (kg)"),
            new("fl oz", "By volume — fluid ounces (fl oz)"),
            new("ml", "By volume — milliliters (ml)"),
            new("L", "By volume — liters (L)"),
        };

        public static UnitOption FromValue(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return Each;
            return All.Find(u => string.Equals(u.Value, value, StringComparison.OrdinalIgnoreCase)) ?? Each;
        }
    }

    public sealed class BomComponentEntry
    {
        public InventoryItem Item { get; }
        public decimal QuantityPerUnit { get; }
        public Guid? ExistingId { get; set; }
        public ICommand RemoveCommand { get; }

        public string QuantityDisplay => Item.IsMeasured
            ? $"× {QuantityPerUnit:0.###} {Item.UnitOfMeasure}"
            : $"× {QuantityPerUnit:0.###}";

        /// <summary>What this component contributes to the cost of one finished item.</summary>
        public decimal LineCost => Item.CostPerUnit * QuantityPerUnit;
        public string LineCostDisplay => $"{LineCost:C2}";

        public BomComponentEntry(InventoryItem item, decimal quantityPerUnit, Action<BomComponentEntry> onRemove)
        {
            Item = item;
            QuantityPerUnit = quantityPerUnit;
            RemoveCommand = new RelayCommand(() => onRemove(this));
        }
    }
}
