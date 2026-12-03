using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Serilog;
using StockAndFlow.Models;
using StockAndFlow.Platform;

namespace StockAndFlow.Services
{
    /// <summary>
    /// Full backup and restore. A backup is one .zip holding the whole database and every
    /// product, receipt and logo image, so a lost or replaced phone doesn't take the business
    /// records with it. Unlike the Excel export it is lossless: customers, adjustments,
    /// recipes, tax and business details all come back.
    ///
    /// Nothing leaves the device unless the user moves the file somewhere themselves.
    /// </summary>
    public class BackupService
    {
        public const string FileExtension = ".zip";
        public const string FormatName = "stockandflow-backup";
        public const int FormatVersion = 1;

        /// <summary>Remind once a backup is this old (or was never made).</summary>
        public static readonly TimeSpan ReminderAge = TimeSpan.FromDays(14);

        /// <summary>After a reminder is shown, stay quiet for this long.</summary>
        public static readonly TimeSpan ReminderSnooze = TimeSpan.FromDays(7);

        /// <summary>Below this many records there is too little to lose to nag about.</summary>
        public const int ReminderMinimumRecords = 5;

        private const string ManifestEntry = "manifest.json";
        private const string DatabaseEntry = "data/stockandflow.db";
        private const string ImagesPrefix = "images/";
        private const string PreRestoreFileName = "before-last-restore.db";

        private static readonly string[] RequiredTables = { "InventoryItems", "Sales", "Expenses" };

        private readonly IDataService _dataService;
        private readonly IPathProvider _paths;
        private readonly string _stateFile;

        /// <summary>Raised after a restore has replaced the data, so screens can reload.</summary>
        public event EventHandler? DataRestored;

        public BackupService(IDataService dataService, IPathProvider paths)
        {
            _dataService = dataService;
            _paths = paths;
            _stateFile = Path.Combine(paths.DataDirectory, "backup_state.json");
        }

        /// <summary>False when the data lives in a store that can't be snapshotted (legacy JSON mode).</summary>
        public bool IsSupported => _dataService is IDatabaseSnapshotStore;

        public static string SuggestedFileName(DateTime now) =>
            $"StockAndFlow_Backup_{now:yyyyMMdd_HHmmss}{FileExtension}";

        /// <summary>
        /// Writes a full backup to <paramref name="destinationPath"/> and records the time so
        /// reminders know the data is safe.
        /// </summary>
        public async Task<BackupManifest> CreateBackupAsync(string destinationPath)
        {
            var store = RequireStore();
            var workDir = CreateWorkDirectory();
            try
            {
                var snapshotPath = Path.Combine(workDir, "snapshot.db");
                await store.ExportSnapshotAsync(snapshotPath);

                var images = Directory.Exists(_paths.ImagesDirectory)
                    ? Directory.GetFiles(_paths.ImagesDirectory, "*", SearchOption.TopDirectoryOnly)
                    : Array.Empty<string>();

                var appSettings = await _dataService.GetSettingsAsync();
                var manifest = new BackupManifest
                {
                    Format = FormatName,
                    FormatVersion = FormatVersion,
                    CreatedAt = DateTime.Now,
                    InventoryItems = (await _dataService.GetAllAsync<InventoryItem>()).Count,
                    // Counted as the user thinks of them: one sale per checkout, not per line.
                    Sales = (await _dataService.GetAllAsync<Sale>()).Select(s => s.TransactionId).Distinct().Count(),
                    Expenses = (await _dataService.GetAllAsync<Expense>()).Count,
                    Customers = (await _dataService.GetAllAsync<Customer>()).Count,
                    Images = images.Length,
                    AllowNegativeInventory = appSettings.AllowNegativeInventory
                };

                // Built beside the destination and moved into place, so a failure half-way
                // never leaves a truncated file that looks like a good backup.
                var tempZip = Path.Combine(workDir, "backup.zip");
                using (var zip = ZipFile.Open(tempZip, ZipArchiveMode.Create))
                {
                    var manifestEntry = zip.CreateEntry(ManifestEntry);
                    await using (var stream = manifestEntry.Open())
                        await JsonSerializer.SerializeAsync(stream, manifest, new JsonSerializerOptions { WriteIndented = true });

                    zip.CreateEntryFromFile(snapshotPath, DatabaseEntry, CompressionLevel.Optimal);

                    foreach (var image in images)
                        zip.CreateEntryFromFile(image, ImagesPrefix + Path.GetFileName(image), CompressionLevel.NoCompression);
                }

                var destinationDir = Path.GetDirectoryName(Path.GetFullPath(destinationPath));
                if (!string.IsNullOrEmpty(destinationDir))
                    Directory.CreateDirectory(destinationDir);
                File.Copy(tempZip, destinationPath, overwrite: true);

                var state = await LoadStateAsync();
                state.LastBackupAt = manifest.CreatedAt;
                await SaveStateAsync(state);

                Log.Information("Backup created: {Items} items, {Sales} sales, {Expenses} expenses, {Images} images",
                    manifest.InventoryItems, manifest.Sales, manifest.Expenses, manifest.Images);
                return manifest;
            }
            finally
            {
                TryDeleteDirectory(workDir);
            }
        }

        /// <summary>
        /// Checks that a file is a usable Stock &amp; Flow backup and returns what it contains,
        /// without changing anything. Throws <see cref="InvalidDataException"/> with a message
        /// fit to show the user when it isn't.
        /// </summary>
        public async Task<BackupManifest> InspectBackupAsync(string backupPath)
        {
            var workDir = CreateWorkDirectory();
            try
            {
                using var zip = OpenBackup(backupPath);
                var manifest = await ReadManifestAsync(zip);
                ExtractAndVerifyDatabase(zip, workDir);
                return manifest;
            }
            finally
            {
                TryDeleteDirectory(workDir);
            }
        }

        /// <summary>
        /// Replaces all data in the app with the contents of a backup. The current database is
        /// first saved beside the live one, so a restore from the wrong file is recoverable.
        /// </summary>
        public async Task<BackupManifest> RestoreBackupAsync(string backupPath)
        {
            var store = RequireStore();
            var workDir = CreateWorkDirectory();
            try
            {
                BackupManifest manifest;
                string databasePath;
                using (var zip = OpenBackup(backupPath))
                {
                    manifest = await ReadManifestAsync(zip);
                    databasePath = ExtractAndVerifyDatabase(zip, workDir);

                    // Everything above only reads. From here the app's data changes.
                    var preRestorePath = Path.Combine(_paths.DataDirectory, PreRestoreFileName);
                    await store.ExportSnapshotAsync(preRestorePath);
                    try
                    {
                        await store.ImportSnapshotAsync(databasePath);
                    }
                    catch (Exception ex)
                    {
                        // Put back what was there a moment ago rather than leave the app on a
                        // half-applied backup.
                        Log.Error(ex, "Restore failed; rolling back to the pre-restore data");
                        await store.ImportSnapshotAsync(preRestorePath);
                        throw;
                    }
                    ExtractImages(zip);
                }

                if (manifest.AllowNegativeInventory.HasValue)
                {
                    var appSettings = await _dataService.GetSettingsAsync();
                    if (appSettings.AllowNegativeInventory != manifest.AllowNegativeInventory.Value)
                    {
                        appSettings.AllowNegativeInventory = manifest.AllowNegativeInventory.Value;
                        await _dataService.SaveSettingsAsync(appSettings);
                    }
                }

                // What is on the device now is exactly what is in that backup file.
                var state = await LoadStateAsync();
                state.LastBackupAt = manifest.CreatedAt;
                await SaveStateAsync(state);

                Log.Information("Backup from {Created} restored: {Items} items, {Sales} sales",
                    manifest.CreatedAt, manifest.InventoryItems, manifest.Sales);

                DataRestored?.Invoke(this, EventArgs.Empty);
                return manifest;
            }
            finally
            {
                TryDeleteDirectory(workDir);
            }
        }

        public async Task<DateTime?> GetLastBackupAtAsync() => (await LoadStateAsync()).LastBackupAt;

        /// <summary>
        /// True when it is worth interrupting the user about backing up: there is real data,
        /// the last backup is old or missing, and they haven't just been asked.
        /// </summary>
        public async Task<bool> ShouldRemindAsync(DateTime now)
        {
            if (!IsSupported)
                return false;

            var state = await LoadStateAsync();
            if (state.LastBackupAt.HasValue && now - state.LastBackupAt.Value < ReminderAge)
                return false;
            if (state.LastRemindedAt.HasValue && now - state.LastRemindedAt.Value < ReminderSnooze)
                return false;

            var records = (await _dataService.GetAllAsync<InventoryItem>()).Count
                          + (await _dataService.GetAllAsync<Sale>()).Count
                          + (await _dataService.GetAllAsync<Expense>()).Count;
            return records >= ReminderMinimumRecords;
        }

        /// <summary>Records that the reminder was shown, starting the snooze period.</summary>
        public async Task MarkRemindedAsync(DateTime now)
        {
            var state = await LoadStateAsync();
            state.LastRemindedAt = now;
            await SaveStateAsync(state);
        }

        /// <summary>"Today", "3 days ago", "Never" — for the backup screen.</summary>
        public static string DescribeAge(DateTime? lastBackupAt, DateTime now)
        {
            if (!lastBackupAt.HasValue)
                return "Never";

            var days = (now.Date - lastBackupAt.Value.Date).Days;
            return days switch
            {
                <= 0 => "Today",
                1 => "Yesterday",
                _ => $"{days} days ago"
            };
        }

        private IDatabaseSnapshotStore RequireStore() =>
            _dataService as IDatabaseSnapshotStore
            ?? throw new NotSupportedException("Backup is only available when data is stored in the app database.");

        private static ZipArchive OpenBackup(string backupPath)
        {
            if (!File.Exists(backupPath))
                throw new InvalidDataException("The backup file could not be found.");

            try
            {
                return ZipFile.OpenRead(backupPath);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                throw new InvalidDataException("That file isn't a Stock & Flow backup.", ex);
            }
        }

        private static async Task<BackupManifest> ReadManifestAsync(ZipArchive zip)
        {
            var entry = zip.GetEntry(ManifestEntry)
                ?? throw new InvalidDataException("That file isn't a Stock & Flow backup.");

            BackupManifest? manifest;
            try
            {
                await using var stream = entry.Open();
                manifest = await JsonSerializer.DeserializeAsync<BackupManifest>(stream);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("That file isn't a Stock & Flow backup.", ex);
            }

            if (manifest == null || manifest.Format != FormatName)
                throw new InvalidDataException("That file isn't a Stock & Flow backup.");
            if (manifest.FormatVersion > FormatVersion)
                throw new InvalidDataException(
                    "This backup was made by a newer version of Stock & Flow. Update the app, then restore it.");

            return manifest;
        }

        /// <summary>
        /// Extracts the database from the backup and proves it is an intact SQLite file with
        /// the tables the app needs, before anything is allowed to overwrite live data.
        /// </summary>
        private static string ExtractAndVerifyDatabase(ZipArchive zip, string workDir)
        {
            var entry = zip.GetEntry(DatabaseEntry)
                ?? throw new InvalidDataException("This backup is incomplete: its database is missing.");

            var databasePath = Path.Combine(workDir, "restore.db");
            entry.ExtractToFile(databasePath, overwrite: true);

            try
            {
                using var connection = new SqliteConnection($"Data Source={databasePath};Mode=ReadOnly;Pooling=False");
                connection.Open();

                using (var check = connection.CreateCommand())
                {
                    check.CommandText = "PRAGMA integrity_check";
                    var result = Convert.ToString(check.ExecuteScalar());
                    if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("This backup is damaged and can't be restored.");
                }

                foreach (var table in RequiredTables)
                {
                    using var tableCheck = connection.CreateCommand();
                    tableCheck.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=@name";
                    tableCheck.Parameters.AddWithValue("@name", table);
                    if (Convert.ToInt32(tableCheck.ExecuteScalar()) == 0)
                        throw new InvalidDataException("This backup is incomplete and can't be restored.");
                }
            }
            catch (SqliteException ex)
            {
                throw new InvalidDataException("This backup is damaged and can't be restored.", ex);
            }

            return databasePath;
        }

        private void ExtractImages(ZipArchive zip)
        {
            Directory.CreateDirectory(_paths.ImagesDirectory);
            var imagesRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_paths.ImagesDirectory));

            foreach (var entry in zip.Entries)
            {
                if (!entry.FullName.StartsWith(ImagesPrefix, StringComparison.Ordinal))
                    continue;

                // Only ever a bare file name inside the Images folder: an entry named with
                // "../" must not be able to write anywhere else on the device.
                var fileName = Path.GetFileName(entry.FullName);
                if (string.IsNullOrEmpty(fileName))
                    continue;

                var target = Path.GetFullPath(Path.Combine(imagesRoot, fileName));
                if (!string.Equals(Path.GetDirectoryName(target), imagesRoot, StringComparison.OrdinalIgnoreCase))
                    continue;

                try
                {
                    entry.ExtractToFile(target, overwrite: true);
                }
                catch (IOException ex)
                {
                    // A picture that can't be written shouldn't undo a restore whose data
                    // has already landed.
                    Log.Warning(ex, "Could not restore image {Image}", fileName);
                }
            }
        }

        private async Task<BackupState> LoadStateAsync()
        {
            try
            {
                if (!File.Exists(_stateFile))
                    return new BackupState();

                var json = await File.ReadAllTextAsync(_stateFile);
                return JsonSerializer.Deserialize<BackupState>(json) ?? new BackupState();
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                Log.Warning(ex, "Could not read backup state at {Path}", _stateFile);
                return new BackupState();
            }
        }

        private async Task SaveStateAsync(BackupState state)
        {
            try
            {
                Directory.CreateDirectory(_paths.DataDirectory);
                await File.WriteAllTextAsync(_stateFile, JsonSerializer.Serialize(state));
            }
            catch (IOException ex)
            {
                // Only feeds the "last backup" label and reminder; never worth failing a
                // backup or restore that already succeeded.
                Log.Warning(ex, "Could not save backup state at {Path}", _stateFile);
            }
        }

        private static string CreateWorkDirectory()
        {
            var dir = Path.Combine(Path.GetTempPath(), "sf-backup-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void TryDeleteDirectory(string dir)
        {
            try
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Debug(ex, "Could not clean up {Dir}", dir);
            }
        }

        private class BackupState
        {
            public DateTime? LastBackupAt { get; set; }
            public DateTime? LastRemindedAt { get; set; }
        }
    }

    /// <summary>Describes a backup file: when it was made and what it holds.</summary>
    public class BackupManifest
    {
        public string Format { get; set; } = string.Empty;
        public int FormatVersion { get; set; }
        public DateTime CreatedAt { get; set; }
        public int InventoryItems { get; set; }
        public int Sales { get; set; }
        public int Expenses { get; set; }
        public int Customers { get; set; }
        public int Images { get; set; }
        public bool? AllowNegativeInventory { get; set; }

        [System.Text.Json.Serialization.JsonIgnore]
        public string Summary =>
            $"{InventoryItems} items, {Sales} sales, {Expenses} expenses, {Customers} customers, {Images} photos";
    }
}
