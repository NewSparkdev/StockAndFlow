using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using StockAndFlow.Services;

namespace StockAndFlow.Views.Dialogs
{
    public partial class ExportImportDialog : Window
    {
        private readonly ExportImportService _exportImportService;
        private readonly BackupService _backup;
        private bool _dataChanged;
        private bool _busy;

        public ExportImportDialog(ExportImportService exportImportService)
        {
            InitializeComponent();
            _exportImportService = exportImportService;
            _backup = App.Services.GetRequiredService<BackupService>();

            if (!_backup.IsSupported)
            {
                BackupCard.IsEnabled = false;
                RestoreCard.IsEnabled = false;
                BackupUnavailableText.Visibility = Visibility.Visible;
            }

            Loaded += async (_, _) => await RefreshLastBackupAsync();
            // Closing with the X after a restore must still tell the caller to reload.
            Closing += (_, _) =>
            {
                if (_dataChanged && DialogResult != true)
                    DialogResult = true;
            };
        }

        private async Task RefreshLastBackupAsync()
        {
            try
            {
                var last = await _backup.GetLastBackupAtAsync();
                LastBackupText.Text = $"Last backup: {BackupService.DescribeAge(last, DateTime.Now)}";
            }
            catch (Exception)
            {
                LastBackupText.Text = string.Empty;
            }
        }

        private async void BackupOption_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || !_backup.IsSupported)
                return;

            var saveDialog = new SaveFileDialog
            {
                Filter = "Stock & Flow backup (*.zip)|*.zip",
                FileName = BackupService.SuggestedFileName(DateTime.Now),
                DefaultExt = BackupService.FileExtension,
                InitialDirectory = Ui.DownloadsFolder()
            };
            if (saveDialog.ShowDialog(this) != true)
                return;

            try
            {
                _busy = true;
                Mouse.OverrideCursor = Cursors.Wait;
                var manifest = await _backup.CreateBackupAsync(saveDialog.FileName);
                Mouse.OverrideCursor = null;
                await RefreshLastBackupAsync();

                MessageBox.Show(this,
                    $"{manifest.Summary}.\n\nSaved to:\n{saveDialog.FileName}\n\n" +
                    "A backup on the same computer won't survive losing the computer. Copy it to a USB stick or cloud storage.",
                    "Backup saved", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Mouse.OverrideCursor = null;
                MessageBox.Show(this, ex.Message, "Backup failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _busy = false;
            }
        }

        private async void RestoreOption_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || !_backup.IsSupported)
                return;

            var openDialog = new OpenFileDialog
            {
                Title = "Select a Stock & Flow backup (.zip)",
                Filter = "Stock & Flow backup (*.zip)|*.zip",
                DefaultExt = BackupService.FileExtension
            };
            if (openDialog.ShowDialog(this) != true)
                return;

            try
            {
                _busy = true;
                Mouse.OverrideCursor = Cursors.Wait;

                // Read-only check first, so the confirmation can say exactly what is about to
                // replace the current data, and a wrong file is rejected before anything changes.
                var manifest = await _backup.InspectBackupAsync(openDialog.FileName);
                Mouse.OverrideCursor = null;

                var confirmed = MessageBox.Show(this,
                    $"Backup from {manifest.CreatedAt:f}\n{manifest.Summary}.\n\n" +
                    "Everything currently in the app will be replaced. Anything added since this backup was made will be lost.\n\n" +
                    "Replace my data with this backup?",
                    "Replace everything with this backup?", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (confirmed != MessageBoxResult.Yes)
                    return;

                Mouse.OverrideCursor = Cursors.Wait;
                await _backup.RestoreBackupAsync(openDialog.FileName);
                Mouse.OverrideCursor = null;
                _dataChanged = true;
                await RefreshLastBackupAsync();

                MessageBox.Show(this, $"Your data is back as it was on {manifest.CreatedAt:D}.",
                    "Restore complete", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (InvalidDataException ex)
            {
                Mouse.OverrideCursor = null;
                MessageBox.Show(this, ex.Message, "Can't restore that file", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                Mouse.OverrideCursor = null;
                MessageBox.Show(this, $"Nothing was changed.\n\n{ex.Message}", "Restore failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _busy = false;
            }
        }

        private async void ExportOption_Click(object sender, RoutedEventArgs e)
        {
            var saveDialog = new SaveFileDialog
            {
                Filter = "Excel Files (*.xlsx)|*.xlsx",
                FileName = $"StockAndFlow_Export_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx",
                DefaultExt = ".xlsx"
            };

            if (saveDialog.ShowDialog() == true)
            {
                try
                {
                    Mouse.OverrideCursor = Cursors.Wait;

                    await _exportImportService.ExportToExcelAsync(saveDialog.FileName);

                    Mouse.OverrideCursor = null;

                    MessageBox.Show(
                        $"Data exported successfully!\n\nFile saved to:\n{saveDialog.FileName}\n\nYou can now edit this file offline and import it back later.",
                        "Export Successful",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);

                    DialogResult = true;
                    Close();
                }
                catch (Exception ex)
                {
                    Mouse.OverrideCursor = null;

                    MessageBox.Show(
                        $"Export failed: {ex.Message}",
                        "Export Error",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
            }
        }

        private async void ImportOption_Click(object sender, RoutedEventArgs e)
        {
            var openDialog = new OpenFileDialog
            {
                Filter = "Excel Files (*.xlsx)|*.xlsx",
                DefaultExt = ".xlsx"
            };

            if (openDialog.ShowDialog() == true)
            {
                try
                {
                    Mouse.OverrideCursor = Cursors.Wait;

                    var result = await _exportImportService.ImportFromExcelAsync(openDialog.FileName);

                    Mouse.OverrideCursor = null;

                    if (result.Success)
                    {
                        var message = result.GetSummary();

                        if (result.HasDuplicateWarning)
                        {
                            var warningResult = MessageBox.Show(
                                $"{result.DuplicateMessage}\n\nDo you want to continue with the import?\n\nThis will add any new records found in the file.",
                                "Duplicate Import Warning",
                                MessageBoxButton.YesNo,
                                MessageBoxImage.Warning);

                            if (warningResult == MessageBoxResult.No)
                            {
                                Close();
                                return;
                            }
                        }

                        MessageBox.Show(
                            message,
                            "Import Successful",
                            MessageBoxButton.OK,
                            MessageBoxImage.Information);

                        DialogResult = true;
                        Close();
                    }
                    else
                    {
                        MessageBox.Show(
                            result.ErrorMessage ?? "Import failed",
                            "Import Error",
                            MessageBoxButton.OK,
                            MessageBoxImage.Error);
                    }
                }
                catch (Exception ex)
                {
                    Mouse.OverrideCursor = null;

                    MessageBox.Show(
                        $"Import failed: {ex.Message}",
                        "Import Error",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = _dataChanged;
        }
    }
}
