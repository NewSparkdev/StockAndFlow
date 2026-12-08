using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using StockAndFlow.Models;
using StockAndFlow.Platform;
using StockAndFlow.Services;

namespace StockAndFlow.Views.Dialogs
{
    public partial class InventoryDetailsDialog : Window
    {
        private readonly BomService? _bomService;
        private readonly InventoryService? _inventoryService;
        private readonly VariantService? _variants;
        private readonly IEditorPresenter? _presenter;

        public InventoryDetailsDialog()
        {
            InitializeComponent();
        }

        public InventoryDetailsDialog(InventoryItem item, BomService bomService, InventoryService inventoryService,
            VariantService variants, IEditorPresenter presenter)
            : this()
        {
            DataContext = item;
            _bomService = bomService;
            _inventoryService = inventoryService;
            _variants = variants;
            _presenter = presenter;
            Loaded += OnLoaded;
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            await LoadVariantsAsync();

            if (_bomService == null || _inventoryService == null || DataContext is not InventoryItem item)
                return;

            var components = await _bomService.GetComponentsForItemAsync(item.Id);
            if (components.Count == 0) return;

            var all = await _inventoryService.GetAllItemsAsync();
            var rows = components
                .Select(c => new BomDisplayRow(
                    all.FirstOrDefault(i => i.Id == c.ComponentItemId)?.Name ?? "Unknown",
                    $"× {c.QuantityPerUnit:G}"))
                .Where(r => r.Name != "Unknown")
                .ToList();

            if (rows.Count > 0)
            {
                BomItemsList.ItemsSource = rows;
                BomSection.Visibility = Visibility.Visible;
            }
        }

        // ---- Variants -------------------------------------------------------------------
        // One product in several sizes, colours or scents. Each variant is an item of its
        // own; this section lists the others and lets the user add more.

        private InventoryItem? Item => DataContext as InventoryItem;

        /// <summary>The item's own fields are plain properties, so re-attach to redraw them.</summary>
        private void RedrawItem()
        {
            var item = Item;
            DataContext = null;
            DataContext = item;
        }

        private async Task LoadVariantsAsync()
        {
            if (_variants == null || Item is not { } item)
                return;

            try
            {
                var group = await _variants.GetGroupAsync(item);
                SeparateVariantButton.Visibility = group != null ? Visibility.Visible : Visibility.Collapsed;

                if (group == null)
                {
                    VariantTitle.Text = "Variants";
                    VariantCaption.Text = "Sold in more than one size, colour or scent? Add them as variants. Each keeps its own stock, code and price.";
                    AddVariantsButton.Content = "Add variants";
                    VariantList.ItemsSource = null;
                    return;
                }

                VariantTitle.Text = $"Variants of {group.ProductName}";
                VariantCaption.Text = $"{group.Variants.Count} variant(s) · {group.TotalQuantityDisplay} in stock in all"
                    + (group.OutOfStockCount > 0 ? $" · {group.OutOfStockCount} out of stock" : string.Empty)
                    + ". Click another variant to open it.";
                AddVariantsButton.Content = "Add more variants";
                VariantList.ItemsSource = group.Variants
                    .Select(v => new VariantRow(v, v.Id == item.Id))
                    .ToList();
            }
            catch (Exception ex)
            {
                VariantCaption.Text = $"Couldn't load the variants: {ex.Message}";
            }
        }

        private async void OnVariantRowClick(object sender, MouseButtonEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not VariantRow { IsThis: false } row || _presenter == null)
                return;

            await _presenter.ShowInventoryDetailsAsync(row.Variant);
            // Stock or names may have changed while the other variant was open.
            await LoadVariantsAsync();
        }

        private async void OnAddVariantsClick(object sender, RoutedEventArgs e)
        {
            if (_variants == null || Item is not { } item)
                return;

            string? own = null;
            if (!item.IsVariant)
            {
                own = TextPromptDialog.Ask(this, "Which variant is this?",
                    $"\"{item.Name}\" becomes the first variant. What sets it apart?", "Next", example: "Small, or Lavender");
                if (own == null)
                    return;
                if (string.IsNullOrWhiteSpace(own))
                {
                    MessageBox.Show(this, "Enter what sets this item apart from the others.", "Name this variant",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
            }

            var typed = TextPromptDialog.Ask(this, "Add variants",
                "Type the other variants, separated by commas. Each one starts with no stock and copies this item's price, cost and other details.",
                "Add", example: "Medium, Large");
            if (typed == null)
                return;

            var names = VariantService.ParseNames(typed);
            if (names.Count == 0)
            {
                MessageBox.Show(this, "Enter at least one variant.", "Nothing to add", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                var added = await _variants.AddVariantsAsync(item, own, names, DateTime.Now);

                // The item was renamed in place when it became a variant.
                RedrawItem();
                await LoadVariantsAsync();
                MessageBox.Show(this,
                    $"{added.Count} variant(s) added with no stock. Open each one to set its stock, code or price.",
                    "Variants added", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (ArgumentException ex)
            {
                MessageBox.Show(this, ex.Message, "Check the variants", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Couldn't add the variants", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private async void OnSeparateVariantClick(object sender, RoutedEventArgs e)
        {
            if (_variants == null || Item is not { } item)
                return;

            if (MessageBox.Show(this,
                    $"\"{item.Name}\" will stop being listed with the other variants. Its name, stock and sales stay as they are.",
                    "Separate this item?", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            try
            {
                await _variants.RemoveFromGroupAsync(item);
                RedrawItem();
                await LoadVariantsAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Couldn't separate the item", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        internal sealed record BomDisplayRow(string Name, string QuantityDisplay);

        internal sealed class VariantRow
        {
            public VariantRow(InventoryItem variant, bool isThis)
            {
                Variant = variant;
                IsThis = isThis;
            }

            public InventoryItem Variant { get; }
            public bool IsThis { get; }
            public string Label => (Variant.VariantName ?? Variant.Name) + (IsThis ? " (this one)" : string.Empty);
            public FontWeight Weight => IsThis ? FontWeights.Bold : FontWeights.Normal;
            public string Stock => Variant.QuantityDisplay;
            public Brush StockBrush => Ui.FromHex(Variant.StockStatusColor);
            public string Price => Variant.SalePrice.ToString("C2");
            public Cursor Cursor => IsThis ? Cursors.Arrow : Cursors.Hand;
            public string? Hint => IsThis ? null : "Open this variant";
        }
    }
}
