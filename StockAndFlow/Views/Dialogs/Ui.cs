using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StockAndFlow.Views.Dialogs
{
    /// <summary>
    /// Small building blocks for the dialogs that lay themselves out in code (reorder list,
    /// tax-year summary): a card, a label-and-amount row, a caption. Keeps them looking alike.
    /// </summary>
    internal static class Ui
    {
        public static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);

        public static Brush FromHex(string hex)
        {
            try
            {
                return (Brush)new BrushConverter().ConvertFromString(hex)!;
            }
            catch (Exception)
            {
                return Brush("OnSurface");
            }
        }

        public static TextBlock Title(string text) => new()
        {
            Text = text,
            Style = (Style)Application.Current.FindResource("SectionTitle"),
            Margin = new Thickness(0, 0, 0, 8),
            TextWrapping = TextWrapping.Wrap
        };

        public static TextBlock Caption(string text) => new()
        {
            Text = text,
            Style = (Style)Application.Current.FindResource("Caption"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 2)
        };

        public static TextBlock Text(string text, bool bold = false) => new()
        {
            Text = text,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap
        };

        /// <summary>A label on the left and a figure on the right.</summary>
        public static Grid Row(string label, string value, bool bold = false, Brush? valueBrush = null)
        {
            var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var left = Text(label, bold);
            var right = Text(value, bold);
            right.Margin = new Thickness(16, 0, 0, 0);
            right.TextAlignment = TextAlignment.Right;
            if (valueBrush != null)
                right.Foreground = valueBrush;

            Grid.SetColumn(right, 1);
            grid.Children.Add(left);
            grid.Children.Add(right);
            return grid;
        }

        /// <summary>A white rounded panel holding the given rows, top to bottom.</summary>
        public static Border Card(params UIElement[] children)
        {
            var stack = new StackPanel();
            foreach (var child in children)
                stack.Children.Add(child);

            return new Border
            {
                Background = Brush("Surface"),
                BorderBrush = Brush("Outline"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(16),
                Margin = new Thickness(0, 0, 0, 12),
                Child = stack
            };
        }

        public static StackPanel Body(Border card) => (StackPanel)card.Child;

        public static string DownloadsFolder()
        {
            var folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            Directory.CreateDirectory(folder);
            return folder;
        }

        /// <summary>Opens a saved file in whatever program handles it. Failing to is not an error worth a crash.</summary>
        public static void OpenFile(string path)
        {
            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"The file was saved, but couldn't be opened:\n\n{ex.Message}", "Couldn't open the file",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        /// <summary>The dialog a new one should sit on top of: the active window, else the main one.</summary>
        public static Window? ActiveOwner()
        {
            foreach (Window window in Application.Current.Windows)
            {
                if (window.IsActive)
                    return window;
            }
            return Application.Current.MainWindow is { IsLoaded: true } main ? main : null;
        }
    }
}
