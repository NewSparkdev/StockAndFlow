using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using StockAndFlow.Models;
using StockAndFlow.Services;

namespace StockAndFlow.Views.Dialogs
{
    /// <summary>
    /// Counting the shelves: every item with a box for what is really there. The count is kept
    /// between sessions and nothing changes in stock until it is applied, when each
    /// difference is saved as a correction under Adjustments.
    /// </summary>
    public partial class StockCountDialog : Window
    {
        private const string AllCategories = "All categories";

        private readonly StockCountService _counts;
        private readonly BusinessSettingsService _business;
        private readonly ObservableCollection<CountRow> _rows = new();
        private ICollectionView? _view;
        private StockCountReview? _review;
        private Task _pendingStore = Task.CompletedTask;
        private bool _ready;
        private bool _busy;

        public StockCountDialog(IServiceProvider services)
        {
            InitializeComponent();
            _counts = services.GetRequiredService<StockCountService>();
            _business = services.GetRequiredService<BusinessSettingsService>();
            Loaded += async (_, _) => await LoadAsync();
        }

        /// <summary>One line of the grid. Holds what the user typed until it is stored.</summary>
        private sealed class CountRow : INotifyPropertyChanged
        {
            private readonly StockCountDialog _owner;
            private string _countedText = string.Empty;

            public CountRow(StockCountDialog owner, StockCountRow row)
            {
                _owner = owner;
                Row = row;
                _countedText = Format(row);
            }

            public StockCountRow Row { get; private set; }
            public InventoryItem Item => Row.Item;
            public string Name => Item.Name;
            public string? Category => Item.Category;
            public string? Sku => Item.Sku;
            public string ExpectedDisplay => StockCountService.Quantity(Row.Expected, Item);
            public string DifferenceDisplay => !Row.IsCounted ? string.Empty : Row.HasDifference ? Row.DifferenceDisplay : "Matches";
            public string ValueDisplay => Row.HasDifference ? Row.ValueDifference.ToString("C2") : string.Empty;

            public Brush DifferenceBrush => !Row.HasDifference
                ? Ui.Brush("Success")
                : Row.Difference < 0 ? Ui.Brush("Danger") : Ui.Brush("Warning");

            public string CountedText
            {
                get => _countedText;
                set
                {
                    var text = value?.Trim() ?? string.Empty;
                    if (text == _countedText)
                        return;
                    _countedText = text;
                    Raise(nameof(CountedText));
                    _owner._pendingStore = _owner.StoreTypedCountAsync(this, text);
                }
            }

            /// <summary>Takes the stored state for this item after a change.</summary>
            public void Update(StockCountRow row)
            {
                Row = row;
                _countedText = Format(row);
                Raise(null);
            }

            /// <summary>Takes the fresh state without touching the box, which may be mid-edit.</summary>
            public void Keep(StockCountRow row) => Row = row;

            /// <summary>Puts the stored count back in the box, dropping text that was not a count.</summary>
            public void Reset() => Update(Row);

            private static string Format(StockCountRow row) =>
                row.Counted.HasValue ? row.Counted.Value.ToString("0.###", CultureInfo.CurrentCulture) : string.Empty;

            public event PropertyChangedEventHandler? PropertyChanged;
            private void Raise(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        private async Task LoadAsync()
        {
            try
            {
                _review = await _counts.BuildAsync();
                _rows.Clear();
                foreach (var row in _review.Rows)
                    _rows.Add(new CountRow(this, row));

                var categories = _review.Rows
                    .Select(r => r.Item.Category)
                    .Where(c => !string.IsNullOrWhiteSpace(c))
                    .Distinct(StringComparer.CurrentCultureIgnoreCase)
                    .OrderBy(c => c, StringComparer.CurrentCultureIgnoreCase)
                    .Cast<string>()
                    .ToList();
                CategoryPicker.ItemsSource = new[] { AllCategories }.Concat(categories).ToList();
                CategoryPicker.SelectedIndex = 0;
                CategoryPanel.Visibility = categories.Count > 1 ? Visibility.Visible : Visibility.Collapsed;

                _view = CollectionViewSource.GetDefaultView(_rows);
                _view.Filter = Matches;
                CountGrid.ItemsSource = _view;

                _ready = true;
                UpdateProgress();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Couldn't load the count", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private bool Matches(object candidate)
        {
            if (candidate is not CountRow row)
                return false;

            if (LeftToCountBox.IsChecked == true && row.Row.IsCounted)
                return false;
            if (DifferencesBox.IsChecked == true && !row.Row.HasDifference)
                return false;

            if (CategoryPicker.SelectedItem is string category && category != AllCategories
                && !string.Equals(row.Category, category, StringComparison.CurrentCultureIgnoreCase))
                return false;

            var search = SearchBox.Text.Trim();
            if (search.Length == 0)
                return true;
            return row.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                   || (row.Sku?.Contains(search, StringComparison.CurrentCultureIgnoreCase) ?? false)
                   || (row.Category?.Contains(search, StringComparison.CurrentCultureIgnoreCase) ?? false);
        }

        private void OnFilterChanged(object sender, RoutedEventArgs e)
        {
            if (_ready)
                _view?.Refresh();
        }

        /// <summary>
        /// Re-reads the stored count and refreshes each row in place. The list is not
        /// re-filtered here, so a row just counted stays put under "Left to count" until the
        /// filter is next changed, rather than vanishing from under the cursor. Rows whose
        /// stored count did not change are left alone: one of them may hold a number that is
        /// still being typed.
        /// </summary>
        private async Task RefreshRowsAsync()
        {
            _review = await _counts.BuildAsync();
            var byId = _review.Rows.ToDictionary(r => r.Item.Id);
            foreach (var row in _rows)
            {
                if (!byId.TryGetValue(row.Item.Id, out var fresh))
                    continue;
                if (fresh.Counted != row.Row.Counted || fresh.Expected != row.Row.Expected)
                    row.Update(fresh);
                else
                    row.Keep(fresh);
            }
            UpdateProgress();
        }

        private void UpdateProgress()
        {
            if (_review == null)
                return;

            var differences = _review.Differences.Count;
            ProgressText.Text = _review.TotalItems == 0
                ? "There are no items to count yet."
                : $"{_review.CountedItems} of {_review.TotalItems} items counted · {_review.MatchingItems} match · {differences} with a difference";

            var parts = new List<string>();
            if (_review.ShortageValue > 0)
                parts.Add($"Short by {_review.ShortageValue:C2} at cost");
            if (_review.SurplusValue > 0)
                parts.Add($"Over by {_review.SurplusValue:C2} at cost");
            if (_review.StartedAt.HasValue)
                parts.Add($"Count started {_review.StartedAt.Value:g}");
            TotalsText.Text = string.Join(" · ", parts);
            TotalsText.Visibility = parts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            DiscardButton.IsEnabled = _review.InProgress;
            ApplyButton.IsEnabled = _review.InProgress;
            CopyButton.IsEnabled = _review.InProgress;
        }

        private async Task StoreTypedCountAsync(CountRow row, string text)
        {
            try
            {
                if (text.Length == 0)
                {
                    await _counts.ClearCountAsync(row.Item.Id);
                }
                else if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.CurrentCulture, out var counted) || counted < 0)
                {
                    MessageBox.Show(this, $"\"{text}\" isn't a count. Enter a number of zero or more, or leave the box empty.",
                        "Check the count", MessageBoxButton.OK, MessageBoxImage.Warning);
                    row.Reset();
                }
                else
                {
                    await _counts.SetCountAsync(row.Item, counted, DateTime.Now);
                }
                await RefreshRowsAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Couldn't keep that count", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private async void OnSameClick(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not CountRow row)
                return;

            try
            {
                await _counts.SetCountAsync(row.Item, row.Item.QuantityOnHand, DateTime.Now);
                await RefreshRowsAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Couldn't keep that count", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void OnCountGotFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (sender is TextBox box)
            {
                box.SelectAll();
                if (box.DataContext is CountRow row)
                    CountGrid.SelectedItem = row;
            }
        }

        /// <summary>Enter stores the count and moves to the next row's box, like a spreadsheet.</summary>
        private void OnCountKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter && e.Key != Key.Down && e.Key != Key.Up)
                return;
            if (sender is not TextBox box)
                return;

            e.Handled = true;
            if (box.DataContext is not CountRow row || _view == null)
                return;

            var visible = _view.Cast<CountRow>().ToList();
            var index = visible.IndexOf(row) + (e.Key == Key.Up ? -1 : 1);
            if (index < 0 || index >= visible.Count)
            {
                // First or last row: still store what was typed.
                box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                return;
            }
            FocusCountBox(visible[index]);
        }

        /// <summary>Puts the cursor in the Counted box of a row, scrolling it into view first.</summary>
        private void FocusCountBox(CountRow row)
        {
            CountGrid.ScrollIntoView(row);
            CountGrid.UpdateLayout();
            if (CountGrid.ItemContainerGenerator.ContainerFromItem(row) is DependencyObject container
                && FindChild<TextBox>(container) is { } next)
            {
                next.Focus();
            }
        }

        private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match)
                    return match;
                if (FindChild<T>(child) is { } nested)
                    return nested;
            }
            return null;
        }

        private async void OnScanKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter)
                return;
            e.Handled = true;

            var code = ScanBox.Text.Trim();
            ScanBox.Clear();
            if (code.Length == 0)
                return;

            var match = StockCountService.FindByCode(_rows.Select(r => r.Item), code);
            var row = match == null ? null : _rows.FirstOrDefault(r => r.Item.Id == match.Id);
            if (row == null)
            {
                MessageBox.Show(this, $"Nothing in your inventory has the SKU \"{code}\".", "No item with that code",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                ScanBox.Focus();
                return;
            }

            var message = row.Row.IsCounted
                ? $"Counted so far: {StockCountService.Quantity(row.Row.Counted ?? 0, row.Item)}. How many more did you find?"
                : $"The app has {StockCountService.Quantity(row.Row.Expected, row.Item)}. How many did you find?";
            var answer = TextPromptDialog.Ask(this, row.Name, message, "Add", initial: "1");
            if (answer == null)
            {
                ScanBox.Focus();
                return;
            }

            if (!decimal.TryParse(answer, NumberStyles.Number, CultureInfo.CurrentCulture, out var amount) || amount <= 0)
            {
                MessageBox.Show(this, "Enter a number above zero.", "Check the amount", MessageBoxButton.OK, MessageBoxImage.Warning);
                ScanBox.Focus();
                return;
            }

            try
            {
                await _counts.AddToCountAsync(row.Item, amount, DateTime.Now);
                await RefreshRowsAsync();
                CountGrid.SelectedItem = row;
                CountGrid.ScrollIntoView(row);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Couldn't keep that count", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            ScanBox.Focus();
        }

        private async void OnDiscardClick(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show(this, "Everything counted so far will be forgotten. Your stock is not changed.",
                    "Discard this count?", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            try
            {
                await _counts.DiscardAsync();
                await RefreshRowsAsync();
                _view?.Refresh();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Couldn't discard the count", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private async void OnCopyClick(object sender, RoutedEventArgs e)
        {
            try
            {
                var review = await _counts.BuildAsync();
                var business = await _business.GetSettingsAsync();
                Clipboard.SetText(StockCountService.ToShareText(review, business.BusinessName, DateTime.Now));
                MessageBox.Show(this, "The count's differences are on the clipboard.", "Copied",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Couldn't copy the count", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private async void OnApplyClick(object sender, RoutedEventArgs e)
        {
            if (_busy)
                return;

            // A count typed into the box that still has the cursor is stored when it loses
            // focus; move focus first so the review includes it.
            ApplyButton.Focus();
            await _pendingStore;

            _busy = true;
            try
            {
                var review = await _counts.BuildAsync();
                _review = review;
                UpdateProgress();
                if (!review.InProgress)
                    return;

                var changes = review.Differences;
                var uncounted = review.TotalItems - review.CountedItems;

                var lines = new List<string>();
                if (changes.Count == 0)
                {
                    lines.Add($"{review.CountedItems} item(s) counted, all matching. No quantities will change.");
                }
                else
                {
                    lines.Add($"{changes.Count} item(s) will be set to what you counted:");
                    lines.Add(string.Empty);
                    foreach (var row in changes.Take(12))
                    {
                        lines.Add($"  {row.Item.Name}: {StockCountService.Quantity(row.Expected, row.Item)} → " +
                                  $"{StockCountService.Quantity(row.Counted ?? 0, row.Item)} ({row.DifferenceDisplay}, {row.ValueDifference:C2})");
                    }
                    if (changes.Count > 12)
                        lines.Add($"  …and {changes.Count - 12} more. Tick \"Differences only\" to see them all.");
                    lines.Add(string.Empty);
                    if (review.ShortageValue > 0)
                        lines.Add($"Short by {review.ShortageValue:C2} at cost. Shortages count as stock losses in Reports.");
                    if (review.SurplusValue > 0)
                        lines.Add($"Over by {review.SurplusValue:C2} at cost.");
                    lines.Add("You can undo one later by deleting its correction under Adjustments.");
                }
                if (uncounted > 0)
                    lines.Add($"The {uncounted} item(s) you didn't count stay as they are.");
                lines.Add("Sales recorded after an item was counted are kept.");

                if (MessageBox.Show(this, string.Join(Environment.NewLine, lines), "Apply this count?",
                        MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK)
                    return;

                var result = await _counts.ApplyAsync(DateTime.Now);
                MessageBox.Show(this,
                    result.ItemsAdjusted == 0
                        ? $"{result.ItemsCounted} item(s) counted, all matching."
                        : $"{result.ItemsCounted} item(s) counted, {result.ItemsAdjusted} corrected.",
                    "Count applied", MessageBoxButton.OK, MessageBoxImage.Information);
                DialogResult = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Nothing was changed. {ex.Message}", "Couldn't apply the count",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _busy = false;
            }
        }
    }
}
