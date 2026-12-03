using System.IO.Compression;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using StockAndFlow.Data;
using StockAndFlow.Platform;

namespace StockAndFlow.Tests.Unit.Services;

/// <summary>
/// Backup is the only thing standing between a lost phone and a lost business, and restore
/// overwrites everything the user has. Both run against a real SQLite database and real
/// files on disk — the same code path the app uses.
/// </summary>
public class BackupServiceTests : IDisposable
{
    private readonly string _root;
    private readonly TestPaths _paths;
    private readonly SQLiteDataService _dataService;
    private readonly InventoryService _inventoryService;
    private readonly SalesService _salesService;
    private readonly BackupService _backup;

    public BackupServiceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"sf-backup-test-{Guid.NewGuid():N}");
        _paths = new TestPaths(_root);
        _dataService = new SQLiteDataService(
            Path.Combine(_paths.DataDirectory, "stockandflow.db"),
            Path.Combine(_paths.DataDirectory, "settings.json"));
        _dataService.InitializeAsync().Wait();
        _inventoryService = new InventoryService(_dataService);
        _salesService = new SalesService(_dataService, _inventoryService, new BomService(_dataService));
        _backup = new BackupService(_dataService, _paths);
    }

    public void Dispose()
    {
        _dataService.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, recursive: true); } catch { /* best effort */ }
    }

    private string BackupPath(string name = "backup.zip") => Path.Combine(_root, name);

    private async Task<InventoryItem> SeedBusinessAsync()
    {
        var item = await _inventoryService.CreateOrUpdateItemAsync(new InventoryItem
        {
            Name = "Lavender Candle",
            Sku = "CND-1",
            CostPerUnit = 6.25m,
            SalePrice = 24m,
            QuantityOnHand = 12.5m,
            UnitOfMeasure = "each",
            ImagePath = Path.Combine(_paths.ImagesDirectory, "candle.jpg")
        });
        File.WriteAllBytes(Path.Combine(_paths.ImagesDirectory, "candle.jpg"), new byte[] { 1, 2, 3, 4 });

        await _salesService.RecordSaleAsync(item.Id, 2, platformFee: 1.80m, salesChannel: "Etsy", paymentMethod: "Card");
        await _dataService.SaveAsync(new Customer { Name = "Dana Whitfield", Email = "dana@example.com" });
        await _dataService.SaveAsync(new Expense { Category = "Supplies", Amount = 42.10m, ExpenseDate = DateTime.Now });
        return item;
    }

    [Fact]
    public async Task Backup_ThenRestore_BringsEverythingBack()
    {
        var item = await SeedBusinessAsync();
        var manifest = await _backup.CreateBackupAsync(BackupPath());

        manifest.InventoryItems.Should().Be(1);
        manifest.Sales.Should().Be(1);
        manifest.Customers.Should().Be(1);
        manifest.Expenses.Should().Be(1);
        manifest.Images.Should().Be(1);

        // The disaster: everything recorded since is different or gone.
        foreach (var sale in await _salesService.GetAllSalesAsync())
            await _dataService.DeleteAsync<Sale>(sale.Id);
        foreach (var customer in await _dataService.GetAllAsync<Customer>())
            await _dataService.DeleteAsync<Customer>(customer.Id);
        item.QuantityOnHand = 0;
        item.Name = "Renamed";
        await _dataService.SaveAsync(item);
        File.Delete(Path.Combine(_paths.ImagesDirectory, "candle.jpg"));

        var restoredRaised = false;
        _backup.DataRestored += (_, _) => restoredRaised = true;
        await _backup.RestoreBackupAsync(BackupPath());

        var restoredItem = (await _inventoryService.GetAllItemsAsync()).Single();
        restoredItem.Name.Should().Be("Lavender Candle");
        restoredItem.QuantityOnHand.Should().Be(10.5m);      // 12.5 less the 2 sold
        restoredItem.CostPerUnit.Should().Be(6.25m);

        var restoredSale = (await _salesService.GetAllSalesAsync()).Single();
        restoredSale.PlatformFee.Should().Be(1.80m);
        restoredSale.SalesChannel.Should().Be("Etsy");
        restoredSale.PaymentMethod.Should().Be("Card");

        (await _dataService.GetAllAsync<Customer>()).Single().Name.Should().Be("Dana Whitfield");
        (await _dataService.GetAllAsync<Expense>()).Single().Amount.Should().Be(42.10m);
        File.ReadAllBytes(Path.Combine(_paths.ImagesDirectory, "candle.jpg")).Should().Equal(1, 2, 3, 4);
        restoredRaised.Should().BeTrue("screens need to be told to reload");
    }

    [Fact]
    public async Task Restore_RemovesRecordsAddedAfterTheBackup()
    {
        await SeedBusinessAsync();
        await _backup.CreateBackupAsync(BackupPath());

        await _inventoryService.CreateOrUpdateItemAsync(new InventoryItem { Name = "Added later", SalePrice = 5m });
        await _backup.RestoreBackupAsync(BackupPath());

        (await _inventoryService.GetAllItemsAsync()).Select(i => i.Name).Should().Equal("Lavender Candle");
    }

    [Fact]
    public async Task Restore_OntoAFreshInstall_Works()
    {
        // The real scenario: new phone, empty app, backup file from the old phone.
        await SeedBusinessAsync();
        await _backup.CreateBackupAsync(BackupPath());

        var newRoot = Path.Combine(_root, "new-phone");
        var newPaths = new TestPaths(newRoot);
        using var newData = new SQLiteDataService(
            Path.Combine(newPaths.DataDirectory, "stockandflow.db"),
            Path.Combine(newPaths.DataDirectory, "settings.json"));
        await newData.InitializeAsync();

        await new BackupService(newData, newPaths).RestoreBackupAsync(BackupPath());

        (await newData.GetAllAsync<InventoryItem>()).Single().Name.Should().Be("Lavender Candle");
        (await newData.GetAllAsync<Sale>()).Should().HaveCount(1);
        File.Exists(Path.Combine(newPaths.ImagesDirectory, "candle.jpg")).Should().BeTrue();
    }

    [Fact]
    public async Task Restore_OfABackupFromAnOlderVersion_UpgradesItsSchema()
    {
        await SeedBusinessAsync();
        await _backup.CreateBackupAsync(BackupPath());

        // Rewrite the backup's database as an older version would have written it: no
        // true-profit columns on Sales.
        var oldBackup = BackupPath("old.zip");
        var work = Path.Combine(_root, "rewrite");
        ZipFile.ExtractToDirectory(BackupPath(), work);
        using (var connection = new SqliteConnection($"Data Source={Path.Combine(work, "data", "stockandflow.db")};Pooling=False"))
        {
            connection.Open();
            foreach (var column in new[] { "DiscountAmount", "PlatformFee", "ShippingCost", "PaymentMethod", "SalesChannel" })
            {
                using var drop = connection.CreateCommand();
                drop.CommandText = $"ALTER TABLE Sales DROP COLUMN {column}";
                drop.ExecuteNonQuery();
            }
        }
        ZipFile.CreateFromDirectory(work, oldBackup);

        await _backup.RestoreBackupAsync(oldBackup);

        var sale = (await _salesService.GetAllSalesAsync()).Single();
        sale.PlatformFee.Should().Be(0m);
        sale.SalesChannel.Should().BeNull();
        sale.Quantity.Should().Be(2);

        // And the upgraded database accepts the new fields straight away.
        sale.PlatformFee = 3m;
        await _salesService.UpdateSaleAsync(sale);
        (await _salesService.GetSaleByIdAsync(sale.Id))!.PlatformFee.Should().Be(3m);
    }

    [Fact]
    public async Task Restore_KeepsACopyOfWhatItReplaced()
    {
        await SeedBusinessAsync();
        await _backup.CreateBackupAsync(BackupPath());
        await _inventoryService.CreateOrUpdateItemAsync(new InventoryItem { Name = "Only in the replaced data", SalePrice = 5m });

        await _backup.RestoreBackupAsync(BackupPath());

        var safetyCopy = Path.Combine(_paths.DataDirectory, "before-last-restore.db");
        File.Exists(safetyCopy).Should().BeTrue();
        using var connection = new SqliteConnection($"Data Source={safetyCopy};Mode=ReadOnly;Pooling=False");
        connection.Open();
        using var count = connection.CreateCommand();
        count.CommandText = "SELECT COUNT(*) FROM InventoryItems";
        Convert.ToInt32(count.ExecuteScalar()).Should().Be(2);
    }

    [Fact]
    public async Task Restore_RejectsAFileThatIsNotABackup_AndChangesNothing()
    {
        await SeedBusinessAsync();
        var notABackup = BackupPath("random.zip");
        File.WriteAllText(notABackup, "this is not a zip file");

        var action = async () => await _backup.RestoreBackupAsync(notABackup);

        await action.Should().ThrowAsync<InvalidDataException>();
        (await _inventoryService.GetAllItemsAsync()).Should().HaveCount(1);
        (await _salesService.GetAllSalesAsync()).Should().HaveCount(1);
    }

    [Fact]
    public async Task Restore_RejectsAnUnrelatedZip()
    {
        var unrelated = BackupPath("photos.zip");
        using (var zip = ZipFile.Open(unrelated, ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(zip.CreateEntry("holiday.txt").Open());
            writer.Write("not ours");
        }

        var action = async () => await _backup.InspectBackupAsync(unrelated);

        await action.Should().ThrowAsync<InvalidDataException>().WithMessage("*isn't a Stock & Flow backup*");
    }

    [Fact]
    public async Task Restore_RejectsABackupWithACorruptDatabase_AndChangesNothing()
    {
        await SeedBusinessAsync();
        await _backup.CreateBackupAsync(BackupPath());

        var corrupt = BackupPath("corrupt.zip");
        var work = Path.Combine(_root, "corrupt");
        ZipFile.ExtractToDirectory(BackupPath(), work);
        File.WriteAllBytes(Path.Combine(work, "data", "stockandflow.db"), new byte[4096]);
        ZipFile.CreateFromDirectory(work, corrupt);

        var action = async () => await _backup.RestoreBackupAsync(corrupt);

        await action.Should().ThrowAsync<InvalidDataException>();
        (await _inventoryService.GetAllItemsAsync()).Single().Name.Should().Be("Lavender Candle");
    }

    [Fact]
    public async Task Restore_RejectsABackupFromANewerAppVersion()
    {
        await SeedBusinessAsync();
        await _backup.CreateBackupAsync(BackupPath());

        var newer = BackupPath("newer.zip");
        var work = Path.Combine(_root, "newer");
        ZipFile.ExtractToDirectory(BackupPath(), work);
        var manifestPath = Path.Combine(work, "manifest.json");
        var manifest = JsonSerializer.Deserialize<BackupManifest>(File.ReadAllText(manifestPath))!;
        manifest.FormatVersion = BackupService.FormatVersion + 1;
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest));
        ZipFile.CreateFromDirectory(work, newer);

        var action = async () => await _backup.InspectBackupAsync(newer);

        await action.Should().ThrowAsync<InvalidDataException>().WithMessage("*newer version*");
    }

    [Fact]
    public async Task Restore_NeverWritesImagesOutsideTheImagesFolder()
    {
        await SeedBusinessAsync();
        await _backup.CreateBackupAsync(BackupPath());

        // A hand-crafted backup whose "image" tries to climb out of the Images folder.
        var hostile = BackupPath("hostile.zip");
        File.Copy(BackupPath(), hostile);
        using (var zip = ZipFile.Open(hostile, ZipArchiveMode.Update))
        {
            using var writer = new StreamWriter(zip.CreateEntry("images/../../escaped.txt").Open());
            writer.Write("should not land outside Images");
        }

        await _backup.RestoreBackupAsync(hostile);

        File.Exists(Path.Combine(_root, "escaped.txt")).Should().BeFalse();
        File.Exists(Path.Combine(Directory.GetParent(_root)!.FullName, "escaped.txt")).Should().BeFalse();
        Directory.GetFiles(_paths.DataDirectory, "escaped.txt", SearchOption.AllDirectories).Should().BeEmpty();
    }

    [Fact]
    public async Task Backup_DoesNotContainCredentials()
    {
        // Shopify credentials live in settings.json; a backup file gets emailed and dropped
        // in cloud folders, so they must not ride along.
        await SeedBusinessAsync();
        var settings = await _dataService.GetSettingsAsync();
        settings.ShopifyAccessTokenEncrypted = "shpat_SECRET_TOKEN_VALUE";
        await _dataService.SaveSettingsAsync(settings);

        await _backup.CreateBackupAsync(BackupPath());

        using var zip = ZipFile.OpenRead(BackupPath());
        zip.Entries.Select(e => e.FullName).Should().NotContain(n => n.Contains("settings.json"));
        foreach (var entry in zip.Entries)
        {
            using var reader = new StreamReader(entry.Open(), System.Text.Encoding.Latin1);
            reader.ReadToEnd().Should().NotContain("shpat_SECRET_TOKEN_VALUE");
        }
    }

    // ---- Reminders ----------------------------------------------------------------------

    [Fact]
    public async Task Reminder_StaysQuietForANearlyEmptyApp()
    {
        (await _backup.ShouldRemindAsync(DateTime.Now)).Should().BeFalse();
    }

    [Fact]
    public async Task Reminder_FiresWhenThereIsDataAndNoBackup_ThenSnoozes()
    {
        await SeedManyItemsAsync();
        var now = new DateTime(2026, 12, 1, 9, 0, 0);

        (await _backup.ShouldRemindAsync(now)).Should().BeTrue();

        await _backup.MarkRemindedAsync(now);
        (await _backup.ShouldRemindAsync(now.AddDays(1))).Should().BeFalse("it was just shown");
        (await _backup.ShouldRemindAsync(now + BackupService.ReminderSnooze)).Should().BeTrue();
    }

    [Fact]
    public async Task Reminder_StaysQuietAfterABackup_UntilItGoesStale()
    {
        await SeedManyItemsAsync();
        await _backup.CreateBackupAsync(BackupPath());
        var backedUpAt = (await _backup.GetLastBackupAtAsync())!.Value;

        (await _backup.ShouldRemindAsync(backedUpAt.AddDays(3))).Should().BeFalse();
        (await _backup.ShouldRemindAsync(backedUpAt + BackupService.ReminderAge)).Should().BeTrue();
    }

    [Theory]
    [InlineData(0, "Today")]
    [InlineData(1, "Yesterday")]
    [InlineData(9, "9 days ago")]
    public void DescribeAge_ReadsNaturally(int daysAgo, string expected)
    {
        var now = new DateTime(2026, 12, 1, 9, 0, 0);
        BackupService.DescribeAge(now.AddDays(-daysAgo), now).Should().Be(expected);
    }

    [Fact]
    public void DescribeAge_WithNoBackup_SaysNever()
    {
        BackupService.DescribeAge(null, DateTime.Now).Should().Be("Never");
    }

    private async Task SeedManyItemsAsync()
    {
        for (int i = 0; i < BackupService.ReminderMinimumRecords; i++)
            await _inventoryService.CreateOrUpdateItemAsync(new InventoryItem { Name = $"Item {i}", SalePrice = 5m });
    }

    private sealed class TestPaths : IPathProvider
    {
        public string DataDirectory { get; }
        public string ImagesDirectory { get; }
        public string LogsDirectory { get; }

        public TestPaths(string root)
        {
            DataDirectory = Path.Combine(root, "Data");
            ImagesDirectory = Path.Combine(root, "Images");
            LogsDirectory = Path.Combine(root, "Logs");
            Directory.CreateDirectory(DataDirectory);
            Directory.CreateDirectory(ImagesDirectory);
            Directory.CreateDirectory(LogsDirectory);
        }
    }
}
