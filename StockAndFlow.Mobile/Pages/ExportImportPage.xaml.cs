using System.IO;
using StockAndFlow.Mobile.Services;
using StockAndFlow.Services;

namespace StockAndFlow.Mobile.Pages;

public partial class ExportImportPage : ContentPage
{
	private const string XlsxMimeType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
	private const string ZipMimeType = "application/zip";

	private readonly ExportImportService _service;
	private readonly BackupService _backup;

	public ExportImportPage(ExportImportService service)
	{
		InitializeComponent();
		_service = service;
		_backup = IPlatformApplication.Current!.Services.GetRequiredService<BackupService>();

		BackupHintLabel.Text = DeviceInfo.Platform == DevicePlatform.iOS
			? "When the share sheet opens, choose \"Save to Files\" and pick iCloud Drive (or email it to yourself) so the copy isn't only on this phone."
			: "Saved to Downloads › Stock & Flow. Share a copy to Google Drive or email so it isn't only on this phone.";

		// The system file browser opens on an empty "Recent" view, which reads as "no backup found".
		RestoreHintLabel.Text = DeviceInfo.Platform == DevicePlatform.iOS
			? "To restore, pick the backup .zip from the Files app (iCloud Drive or wherever you saved it)."
			: "To restore, your phone's file browser opens: tap the ☰ menu, then Downloads › Stock & Flow.";
	}

	protected override async void OnAppearing()
	{
		base.OnAppearing();
		await RefreshLastBackupAsync();
	}

	private async Task RefreshLastBackupAsync()
	{
		try
		{
			var last = await _backup.GetLastBackupAtAsync();
			LastBackupLabel.Text = $"Last backup: {BackupService.DescribeAge(last, DateTime.Now)}";
		}
		catch
		{
			// Purely informational; leave the placeholder.
		}
	}

	private void SetBusy(bool busy)
	{
		Busy.IsRunning = busy;
		Busy.IsVisible = busy;
		BackupButton.IsEnabled = !busy;
		RestoreButton.IsEnabled = !busy;
		ExportButton.IsEnabled = !busy;
		ImportButton.IsEnabled = !busy;
	}

	private async void OnBackupClicked(object? sender, EventArgs e)
	{
		try
		{
			SetBusy(true);
			var fileName = BackupService.SuggestedFileName(DateTime.Now);
			var cachePath = Path.Combine(FileSystem.CacheDirectory, fileName);
			var manifest = await _backup.CreateBackupAsync(cachePath);
			await RefreshLastBackupAsync();

			var savedLocation = TrySaveToDownloads(cachePath, fileName, ZipMimeType);
			if (savedLocation != null)
			{
				var share = await DisplayAlert(
					"Backup saved",
					$"{manifest.Summary}.\n\nSaved to {savedLocation}\n\nA backup on the same phone won't survive losing the phone — share a copy to cloud storage or email.",
					"Share a copy", "Done");
				if (share)
					await ShareFileAsync(cachePath, "Stock & Flow Backup");
			}
			else
			{
				// No public Downloads folder (e.g. iOS) — the share sheet is how it leaves the app.
				await ShareFileAsync(cachePath, "Stock & Flow Backup");
			}
		}
		catch (Exception ex)
		{
			await DisplayAlert("Backup failed", ex.Message, "OK");
		}
		finally
		{
			SetBusy(false);
		}
	}

	private async void OnRestoreClicked(object? sender, EventArgs e)
	{
		try
		{
			var zipType = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
			{
				[DevicePlatform.Android] = new[] { ZipMimeType, "application/x-zip-compressed" },
				[DevicePlatform.iOS] = new[] { "public.zip-archive" },
				[DevicePlatform.MacCatalyst] = new[] { "zip" },
				[DevicePlatform.WinUI] = new[] { ".zip" },
			});

			var file = await FilePicker.Default.PickAsync(new PickOptions
			{
				PickerTitle = "Select a Stock & Flow backup (.zip)",
				FileTypes = zipType
			});
			if (file == null)
				return; // user cancelled — stay on this page

			SetBusy(true);

			// Read-only check first, so the confirmation can say exactly what is about to
			// replace the current data — and a wrong file is rejected before anything changes.
			var manifest = await _backup.InspectBackupAsync(file.FullPath);

			var confirmed = await DisplayAlert(
				"Replace everything with this backup?",
				$"Backup from {manifest.CreatedAt:f}\n{manifest.Summary}.\n\nEverything currently in the app will be replaced. Anything added since this backup was made will be lost.",
				"Replace my data", "Cancel");
			if (!confirmed)
				return;

			await _backup.RestoreBackupAsync(file.FullPath);
			await RefreshLastBackupAsync();

			await DisplayAlert("Restore complete",
				$"Your data is back as it was on {manifest.CreatedAt:D}.", "OK");
		}
		catch (InvalidDataException ex)
		{
			await DisplayAlert("Can't restore that file", ex.Message, "OK");
		}
		catch (Exception ex)
		{
			await DisplayAlert("Restore failed", $"Nothing was changed.\n\n{ex.Message}", "OK");
		}
		finally
		{
			SetBusy(false);
		}
	}

	private async void OnExportClicked(object? sender, EventArgs e)
	{
		try
		{
			SetBusy(true);
			var fileName = $"StockAndFlow_Export_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx";
			var cachePath = Path.Combine(FileSystem.CacheDirectory, fileName);
			await _service.ExportToExcelAsync(cachePath);

			// Save a copy to a predictable Downloads/Stock & Flow folder so it's easy to find
			// again when importing. Returns null on platforms without a public Downloads folder.
			var savedLocation = TrySaveToDownloads(cachePath, fileName, XlsxMimeType);

			if (savedLocation != null)
			{
				var share = await DisplayAlert(
					"Export saved",
					$"Saved to {savedLocation}\n\nYou can find it there when importing, or share a copy now.",
					"Share", "Done");
				if (share)
					await ShareFileAsync(cachePath, "Stock & Flow Export");
			}
			else
			{
				// No public Downloads folder (e.g. iOS) — fall back to the share sheet.
				await ShareFileAsync(cachePath, "Stock & Flow Export");
			}
		}
		catch (Exception ex)
		{
			await DisplayAlert("Export failed", ex.Message, "OK");
		}
		finally
		{
			SetBusy(false);
		}
	}

	internal static Task ShareFileAsync(string path, string title) =>
		Share.Default.RequestAsync(new ShareFileRequest
		{
			Title = title,
			File = new ShareFile(path)
		});

	/// <summary>
	/// Copies the exported file into the platform's public Downloads folder (under a "Stock and Flow"
	/// subfolder) and returns a user-facing location string, or null if that isn't supported.
	/// </summary>
	internal static string? TrySaveToDownloads(string sourcePath, string fileName, string mimeType)
	{
#if ANDROID
		// Android 10+ (API 29): write into the public Downloads collection via MediaStore — no
		// storage permission required, and the file is visible in the Files app under Downloads.
		if (Android.OS.Build.VERSION.SdkInt < Android.OS.BuildVersionCodes.Q)
			return null;

		var resolver = Android.App.Application.Context.ContentResolver!;
		var values = new Android.Content.ContentValues();
		values.Put(Android.Provider.MediaStore.IMediaColumns.DisplayName, fileName);
		values.Put(Android.Provider.MediaStore.IMediaColumns.MimeType, mimeType);
		values.Put(Android.Provider.MediaStore.IMediaColumns.RelativePath, $"{Android.OS.Environment.DirectoryDownloads}/Stock & Flow");

		var uri = resolver.Insert(Android.Provider.MediaStore.Downloads.ExternalContentUri!, values);
		if (uri == null)
			return null;

		using (var dest = resolver.OpenOutputStream(uri)!)
		using (var src = File.OpenRead(sourcePath))
			src.CopyTo(dest);

		return $"Downloads › Stock & Flow › {fileName}";
#elif WINDOWS
		var folder = Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Stock & Flow");
		Directory.CreateDirectory(folder);
		File.Copy(sourcePath, Path.Combine(folder, fileName), overwrite: true);
		return $"Downloads\\Stock & Flow\\{fileName}";
#else
		return null;
#endif
	}

	private async void OnImportClicked(object? sender, EventArgs e)
	{
		try
		{
			// Filter to Excel files so the picker opens a proper, navigable document browser
			// (rather than a dead-end empty "Recent" view) that returns to the app on cancel.
			var xlsxType = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
			{
				[DevicePlatform.Android] = new[] { "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" },
				[DevicePlatform.iOS] = new[] { "org.openxmlformats.spreadsheetml.sheet" },
				[DevicePlatform.MacCatalyst] = new[] { "xlsx" },
				[DevicePlatform.WinUI] = new[] { ".xlsx" },
			});

			var file = await FilePicker.Default.PickAsync(new PickOptions
			{
				PickerTitle = "Select an exported .xlsx file",
				FileTypes = xlsxType
			});
			if (file == null)
				return; // user cancelled — stay on this page

			// Free tier: 2 imports per month (export is never metered — the data is the user's).
			// Consumed only after a file is actually chosen so a cancelled picker costs nothing.
			var entitlements = IPlatformApplication.Current!.Services.GetRequiredService<EntitlementService>();
			if (!await entitlements.TryConsumeMonthlyAllowanceAsync(
				EntitlementService.ImportQuota, EntitlementService.FreeMaxImportsPerMonth))
			{
				await EntitlementService.ShowPaywallAsync(
					$"The free plan includes {EntitlementService.FreeMaxImportsPerMonth} Excel imports per month — you've used them for now. They reset next month, or Pro makes them unlimited.");
				return;
			}

			SetBusy(true);
			var result = await _service.ImportFromExcelAsync(file.FullPath);

			var summary =
				$"Inventory: +{result.InventoryAdded} added, {result.InventoryUpdated} updated\n" +
				$"Sales: +{result.SalesAdded} added, {result.SalesUpdated} updated\n" +
				$"Expenses: +{result.ExpensesAdded} added, {result.ExpensesUpdated} updated";

			await DisplayAlert(result.Success ? "Import complete" : "Import finished with issues", summary, "OK");
		}
		catch (Exception ex)
		{
			await DisplayAlert("Import failed", ex.Message, "OK");
		}
		finally
		{
			SetBusy(false);
		}
	}

	private async void OnCloseClicked(object? sender, EventArgs e)
	{
		await Navigation.PopModalAsync();
	}
}
