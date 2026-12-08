using System;
using System.IO;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using StockAndFlow.Platform;
using StockAndFlow.ViewModels;

namespace StockAndFlow.Views.Dialogs
{
    /// <summary>
    /// Keeps the last fee rates and target margin used in the item editor's pricing help, in
    /// a small file beside the database. They are a convenience only: any failure to read or
    /// write them is ignored and the defaults stand.
    /// </summary>
    internal static class PricingHelpPreferences
    {
        private const string FileName = "pricing-help.json";

        private sealed class Stored
        {
            public decimal FeePercent { get; set; }
            public decimal FeeFixed { get; set; }
            public decimal TargetMarginPercent { get; set; }
        }

        private static string? FilePath()
        {
            try
            {
                var paths = App.Services.GetRequiredService<IPathProvider>();
                return Path.Combine(paths.DataDirectory, FileName);
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static void ApplyTo(AddEditInventoryViewModel viewModel)
        {
            try
            {
                var path = FilePath();
                if (path == null || !File.Exists(path))
                    return;

                var stored = JsonSerializer.Deserialize<Stored>(File.ReadAllText(path));
                if (stored == null)
                    return;

                viewModel.FeePercent = stored.FeePercent;
                viewModel.FeeFixed = stored.FeeFixed;
                viewModel.TargetMarginPercent = stored.TargetMarginPercent;
            }
            catch (Exception)
            {
                // A bad stored value only costs the convenience.
            }
        }

        public static void Remember(AddEditInventoryViewModel viewModel)
        {
            try
            {
                var path = FilePath();
                if (path == null)
                    return;

                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, JsonSerializer.Serialize(new Stored
                {
                    FeePercent = viewModel.FeePercent,
                    FeeFixed = viewModel.FeeFixed,
                    TargetMarginPercent = viewModel.TargetMarginPercent
                }));
            }
            catch (Exception)
            {
                // Same as above.
            }
        }
    }
}
