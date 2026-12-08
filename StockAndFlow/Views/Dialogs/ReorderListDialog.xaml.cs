using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using StockAndFlow.Models;
using StockAndFlow.Platform;
using StockAndFlow.Services;

namespace StockAndFlow.Views.Dialogs
{
    /// <summary>
    /// What to restock, grouped into the orders the user will actually place: one block per
    /// supplier, plus the things they make themselves.
    /// </summary>
    public partial class ReorderListDialog : Window
    {
        private readonly ReorderService _reorder;
        private readonly BusinessSettingsService _business;
        private readonly IEditorPresenter _presenter;
        private ReorderList? _list;

        public ReorderListDialog(IServiceProvider services)
        {
            InitializeComponent();
            _reorder = services.GetRequiredService<ReorderService>();
            _business = services.GetRequiredService<BusinessSettingsService>();
            _presenter = services.GetRequiredService<IEditorPresenter>();
            Loaded += async (_, _) => await LoadAsync();
        }

        private async Task LoadAsync()
        {
            try
            {
                _list = await _reorder.BuildAsync(DateTime.Now);
                Render(_list);
            }
            catch (Exception ex)
            {
                Body.Children.Clear();
                Body.Children.Add(Ui.Text($"Couldn't build the reorder list: {ex.Message}"));
            }
        }

        private void Render(ReorderList list)
        {
            Body.Children.Clear();
            CopyButton.IsEnabled = !list.IsEmpty;
            SaveButton.IsEnabled = !list.IsEmpty;

            if (list.IsEmpty)
            {
                SummaryText.Text = "Nothing needs restocking";
                Body.Children.Add(Ui.Card(
                    Ui.Title("Nothing needs restocking"),
                    Ui.Caption("Items appear here once they reach the low stock alert set on them. Edit an item and set its alert level to have it watched.")));
            }
            else
            {
                var summary = list.Count == 1 ? "1 item to restock" : $"{list.Count} items to restock";
                if (list.EstimatedCost > 0)
                    summary += $" · about {list.EstimatedCost:C2}";
                SummaryText.Text = summary;
            }

            foreach (var group in list.Groups)
                Body.Children.Add(BuildGroup(group));

            if (list.SoldOutWithoutAlert.Count > 0)
            {
                var card = Ui.Card(
                    Ui.Title("Sold out, no alert set"),
                    Ui.Caption("These have run out but have no low stock alert, so they are left off the list."));
                foreach (var item in list.SoldOutWithoutAlert)
                    Ui.Body(card).Children.Add(Clickable(Ui.Text(item.Name), item));
                Body.Children.Add(card);
            }

            if (!list.IsEmpty)
            {
                Body.Children.Add(Ui.Caption(
                    $"Suggested amounts bring you back to twice the alert level, or cover the last {ReorderService.LookBackDays} days of sales if that is more. Costs use each item's cost per unit. Double-click an item to open it."));
            }
        }

        private UIElement BuildGroup(ReorderGroup group)
        {
            var header = Ui.Row(group.Title, group.EstimatedCost > 0 ? $"{group.EstimatedCost:C2}" : string.Empty, bold: true);
            ((TextBlock)header.Children[0]).FontSize = 16;
            header.Margin = new Thickness(0, 0, 0, 8);

            var card = Ui.Card(header);
            foreach (var line in group.Lines)
            {
                var action = line.SuggestedQuantity > 0
                    ? $"{(group.IsMade ? "Make" : "Buy")} {line.SuggestedDisplay}"
                    : "Check stock";

                var row = new StackPanel { Margin = new Thickness(0, 5, 0, 5) };
                row.Children.Add(Ui.Row(line.Name, action, bold: true));

                var stock = Ui.Row(
                    line.IsOutOfStock ? $"Out of stock · alert at {line.Item.MinimumStockDisplay}" : line.StockDisplay,
                    line.EstimatedCost > 0 ? $"{line.EstimatedCost:C2}" : string.Empty);
                var caption = (Style)Application.Current.FindResource("Caption");
                ((TextBlock)stock.Children[0]).Style = caption;
                ((TextBlock)stock.Children[0]).Foreground = Ui.FromHex(line.StatusColor);
                ((TextBlock)stock.Children[1]).Style = caption;
                stock.Margin = new Thickness(0);
                row.Children.Add(stock);
                row.Children.Add(Ui.Caption(line.UsageDisplay));

                Ui.Body(card).Children.Add(Clickable(row, line.Item));
            }
            return card;
        }

        private FrameworkElement Clickable(FrameworkElement element, InventoryItem item)
        {
            // A transparent background makes the whole row hit-testable, not just its text.
            var host = new Border { Background = System.Windows.Media.Brushes.Transparent, Child = element, Cursor = Cursors.Hand };
            host.MouseLeftButtonDown += async (_, e) =>
            {
                if (e.ClickCount != 2)
                    return;
                e.Handled = true;
                await _presenter.ShowInventoryDetailsAsync(item);
                // The user may have restocked or changed the alert level from there.
                await LoadAsync();
            };
            return host;
        }

        private async Task<string> ShareTextAsync()
        {
            var list = _list ?? await _reorder.BuildAsync(DateTime.Now);
            var business = await _business.GetSettingsAsync();
            return ReorderService.ToShareText(list, business.BusinessName);
        }

        private async void OnCopyClick(object sender, RoutedEventArgs e)
        {
            try
            {
                Clipboard.SetText(await ShareTextAsync());
                MessageBox.Show(this, "The reorder list is on the clipboard. Paste it into an email or message to your supplier.",
                    "Copied", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Couldn't copy the list", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private async void OnSaveClick(object sender, RoutedEventArgs e)
        {
            try
            {
                var dialog = new SaveFileDialog
                {
                    Filter = "Text file (*.txt)|*.txt",
                    FileName = $"Reorder_list_{DateTime.Now:yyyy-MM-dd}.txt",
                    DefaultExt = ".txt",
                    InitialDirectory = Ui.DownloadsFolder()
                };
                if (dialog.ShowDialog(this) != true)
                    return;

                await File.WriteAllTextAsync(dialog.FileName, await ShareTextAsync());
                if (MessageBox.Show(this, $"Saved to:\n{dialog.FileName}\n\nOpen it now?", "Reorder list saved",
                        MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                    Ui.OpenFile(dialog.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Couldn't save the list", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
