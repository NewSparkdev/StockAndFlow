using Microsoft.Data.Sqlite;
using StockAndFlow.Data;
using StockAndFlow.Platform;
using StockAndFlow.Tests.TestUtilities;
using StockAndFlow.ViewModels;

namespace StockAndFlow.Tests.Unit.Services;

/// <summary>
/// Variants: one product in several sizes or colours, each a full item with its own stock,
/// tied together by a group id and named "product - variant".
/// </summary>
public class VariantTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 3, 9, 0, 0);

    private readonly InMemoryDataService _data;
    private readonly InventoryService _inventory;
    private readonly BomService _bom;
    private readonly VariantService _variants;
    private readonly List<string> _tempPaths = new();

    public VariantTests()
    {
        _data = new InMemoryDataService();
        _data.InitializeAsync().Wait();
        _inventory = new InventoryService(_data);
        _bom = new BomService(_data);
        _variants = new VariantService(_inventory, _bom);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var path in _tempPaths)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
                else if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            }
            catch { /* best effort */ }
        }
    }

    private string TempFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"sf-variants-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        _tempPaths.Add(folder);
        return folder;
    }

    private async Task<InventoryItem> TeeAsync(decimal quantity = 12)
    {
        var item = new InventoryItem
        {
            Name = "Logo tee",
            Sku = "TEE-S",
            Category = "Clothing",
            CostPerUnit = 6m,
            ExtraCostPerUnit = 1m,
            SalePrice = 20m,
            QuantityOnHand = quantity,
            MinimumStockLevel = 3,
            Supplier = "PrintCo",
            Notes = "Cotton",
            ImagePath = "tee.jpg",
            ShopifyProductId = "111",
            ShopifyVariantId = "222",
            CreatedDate = Now.AddDays(-10)
        };
        await _inventory.CreateOrUpdateItemAsync(item);
        return item;
    }

    private async Task<List<InventoryItem>> StoredGroupAsync(InventoryItem item) =>
        (await _variants.GetGroupAsync((await _inventory.GetItemByIdAsync(item.Id))!))!.Variants;

    // ---- Names ----

    [Theory]
    [InlineData("Logo tee", "Small", "Logo tee - Small")]
    [InlineData("  Logo tee ", " Small ", "Logo tee - Small")]
    [InlineData("Logo tee", "", "Logo tee")]
    [InlineData("Logo tee", null, "Logo tee")]
    [InlineData("", "Small", "Small")]
    public void ComposeName_JoinsProductAndVariant(string? product, string? variant, string expected)
    {
        VariantService.ComposeName(product, variant).Should().Be(expected);
    }

    [Fact]
    public void ParseNames_SplitsTrimsAndDropsBlanksAndRepeats()
    {
        VariantService.ParseNames(" Medium, Large ;XL\nmedium,, ").Should().Equal("Medium", "Large", "XL");
        VariantService.ParseNames(null).Should().BeEmpty();
        VariantService.ParseNames("  ").Should().BeEmpty();
    }

    // ---- Adding variants ----

    [Fact]
    public async Task AddVariants_ToAPlainItem_MakesItTheFirstVariant()
    {
        var tee = await TeeAsync();

        await _variants.AddVariantsAsync(tee, "Small", new[] { "Medium", "Large" }, Now);

        var stored = (await _inventory.GetItemByIdAsync(tee.Id))!;
        stored.IsVariant.Should().BeTrue();
        stored.ProductName.Should().Be("Logo tee");
        stored.VariantName.Should().Be("Small");
        stored.Name.Should().Be("Logo tee - Small");
        stored.QuantityOnHand.Should().Be(12, "the original keeps its stock");
        stored.Sku.Should().Be("TEE-S");
    }

    [Fact]
    public async Task AddVariants_CopiesDetailsButNotStockCodeOrShopifyLink()
    {
        var tee = await TeeAsync();

        var added = await _variants.AddVariantsAsync(tee, "Small", new[] { "Medium" }, Now);

        var medium = added.Should().ContainSingle().Subject;
        medium.Id.Should().NotBe(tee.Id);
        medium.Name.Should().Be("Logo tee - Medium");
        medium.ProductName.Should().Be("Logo tee");
        medium.VariantName.Should().Be("Medium");
        medium.VariantGroupId.Should().Be(tee.VariantGroupId);
        medium.Category.Should().Be("Clothing");
        medium.CostPerUnit.Should().Be(6m);
        medium.ExtraCostPerUnit.Should().Be(1m);
        medium.SalePrice.Should().Be(20m);
        medium.MinimumStockLevel.Should().Be(3);
        medium.Supplier.Should().Be("PrintCo");
        medium.ImagePath.Should().Be("tee.jpg");
        medium.QuantityOnHand.Should().Be(0);
        medium.Sku.Should().BeNullOrEmpty();
        medium.ShopifyProductId.Should().BeNull();
        medium.ShopifyVariantId.Should().BeNull();
    }

    [Fact]
    public async Task AddVariants_KeepsTheOrderTheyWereTypedIn()
    {
        var tee = await TeeAsync();

        await _variants.AddVariantsAsync(tee, "Small", new[] { "Medium", "Large", "XL" }, Now);

        (await StoredGroupAsync(tee)).Select(v => v.VariantName)
            .Should().Equal("Small", "Medium", "Large", "XL");
    }

    [Fact]
    public async Task AddVariants_ToAnExistingGroup_NeedsNoNameForTheSource()
    {
        var tee = await TeeAsync();
        await _variants.AddVariantsAsync(tee, "Small", new[] { "Medium" }, Now);

        await _variants.AddVariantsAsync(tee, null, new[] { "Large" }, Now.AddDays(1));

        (await StoredGroupAsync(tee)).Select(v => v.Name)
            .Should().Equal("Logo tee - Small", "Logo tee - Medium", "Logo tee - Large");
    }

    [Fact]
    public async Task AddVariants_CopiesTheRecipe()
    {
        var blank = TestDataBuilder.CreateInventoryItem("Blank tee", cost: 4m);
        await _inventory.CreateOrUpdateItemAsync(blank);
        var tee = await TeeAsync();
        await _bom.SaveComponentsForItemAsync(tee.Id, new[]
        {
            new BomComponent { ComponentItemId = blank.Id, QuantityPerUnit = 1m }
        });

        var added = await _variants.AddVariantsAsync(tee, "Small", new[] { "Medium" }, Now);

        var copied = (await _bom.GetComponentsForItemAsync(added[0].Id)).Should().ContainSingle().Subject;
        copied.ComponentItemId.Should().Be(blank.Id);
        copied.QuantityPerUnit.Should().Be(1m);
        (await _bom.GetComponentsForItemAsync(tee.Id)).Should().ContainSingle("the original keeps its own recipe");
    }

    [Fact]
    public async Task AddVariants_ToAPlainItemWithoutItsOwnVariantName_IsRefused()
    {
        var tee = await TeeAsync();

        var act = () => _variants.AddVariantsAsync(tee, " ", new[] { "Medium" }, Now);

        await act.Should().ThrowAsync<ArgumentException>();
        (await _inventory.GetItemByIdAsync(tee.Id))!.IsVariant.Should().BeFalse("a refused request changes nothing");
    }

    [Fact]
    public async Task AddVariants_WithNoNames_IsRefused()
    {
        var tee = await TeeAsync();

        var act = () => _variants.AddVariantsAsync(tee, "Small", new[] { " ", "" }, Now);

        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Theory]
    [InlineData("small")]
    [InlineData("MEDIUM")]
    public async Task AddVariants_RepeatingAnExistingVariant_IsRefused(string repeated)
    {
        var tee = await TeeAsync();
        await _variants.AddVariantsAsync(tee, "Small", new[] { "Medium" }, Now);

        var act = () => _variants.AddVariantsAsync(tee, null, new[] { "Large", repeated }, Now);

        await act.Should().ThrowAsync<ArgumentException>();
        (await StoredGroupAsync(tee)).Should().HaveCount(2, "nothing is added when one name clashes");
    }

    [Fact]
    public async Task AddVariants_RepeatingTheSourcesOwnName_IsRefused()
    {
        var tee = await TeeAsync();

        var act = () => _variants.AddVariantsAsync(tee, "Small", new[] { "small" }, Now);

        await act.Should().ThrowAsync<ArgumentException>();
        (await _inventory.GetAllItemsAsync()).Should().ContainSingle();
    }

    // ---- Groups ----

    [Fact]
    public async Task Group_TotalsStockAcrossVariants()
    {
        var tee = await TeeAsync(quantity: 12);
        var added = await _variants.AddVariantsAsync(tee, "Small", new[] { "Medium", "Large" }, Now);
        added[0].QuantityOnHand = 5;
        await _inventory.CreateOrUpdateItemAsync(added[0]);

        var group = (await _variants.GetGroupAsync(tee))!;

        group.ProductName.Should().Be("Logo tee");
        group.Variants.Should().HaveCount(3);
        group.TotalQuantity.Should().Be(17);
        group.TotalQuantityDisplay.Should().Be("17");
        group.TotalValue.Should().Be(102m);
        group.OutOfStockCount.Should().Be(1);
    }

    [Fact]
    public async Task Group_ForAPlainItem_IsNull()
    {
        var tee = await TeeAsync();

        (await _variants.GetGroupAsync(tee)).Should().BeNull();
        (await _variants.GetGroupsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Group_LeavesOutDeletedVariants()
    {
        var tee = await TeeAsync();
        var added = await _variants.AddVariantsAsync(tee, "Small", new[] { "Medium", "Large" }, Now);

        await _inventory.DeleteItemAsync(added[1].Id);

        (await StoredGroupAsync(tee)).Select(v => v.VariantName).Should().Equal("Small", "Medium");
    }

    [Fact]
    public async Task Groups_AreListedByProductName()
    {
        var tee = await TeeAsync();
        await _variants.AddVariantsAsync(tee, "Small", new[] { "Large" }, Now);
        var candle = TestDataBuilder.CreateInventoryItem("Candle");
        await _inventory.CreateOrUpdateItemAsync(candle);
        await _variants.AddVariantsAsync(candle, "Lavender", new[] { "Vanilla" }, Now);

        (await _variants.GetGroupsAsync()).Select(g => g.ProductName).Should().Equal("Candle", "Logo tee");
    }

    [Fact]
    public async Task RemoveFromGroup_MakesTheItemStandAloneAndKeepsItsNameAndStock()
    {
        var tee = await TeeAsync();
        await _variants.AddVariantsAsync(tee, "Small", new[] { "Medium" }, Now);

        await _variants.RemoveFromGroupAsync(tee);

        var stored = (await _inventory.GetItemByIdAsync(tee.Id))!;
        stored.IsVariant.Should().BeFalse();
        stored.ProductName.Should().BeNull();
        stored.VariantName.Should().BeNull();
        stored.Name.Should().Be("Logo tee - Small");
        stored.QuantityOnHand.Should().Be(12);
        (await _variants.GetGroupsAsync()).Single().Variants.Should().ContainSingle()
            .Which.VariantName.Should().Be("Medium");
    }

    [Fact]
    public async Task RenameProduct_RenamesEveryVariant()
    {
        var tee = await TeeAsync();
        await _variants.AddVariantsAsync(tee, "Small", new[] { "Medium" }, Now);

        await VariantService.RenameProductAsync(_inventory, tee.VariantGroupId!.Value, " Band tee ");

        (await StoredGroupAsync(tee)).Select(v => v.Name).Should().Equal("Band tee - Small", "Band tee - Medium");
        (await StoredGroupAsync(tee)).Should().OnlyContain(v => v.ProductName == "Band tee");
    }

    [Fact]
    public async Task RenameProduct_ToNothing_IsRefused()
    {
        var tee = await TeeAsync();
        await _variants.AddVariantsAsync(tee, "Small", new[] { "Medium" }, Now);

        var act = () => VariantService.RenameProductAsync(_inventory, tee.VariantGroupId!.Value, "  ");

        await act.Should().ThrowAsync<ArgumentException>();
    }

    // ---- Editing a variant ----

    private AddEditInventoryViewModel EditVm(InventoryItem item, IDialogService? dialogs = null) =>
        new(_inventory, _bom, item, Substitute.For<IFilePickerService>(), dialogs ?? Substitute.For<IDialogService>());

    [Fact]
    public async Task Editor_ForAVariant_ShowsProductAndVariantSeparately()
    {
        var tee = await TeeAsync();
        await _variants.AddVariantsAsync(tee, "Small", new[] { "Medium" }, Now);

        var vm = EditVm(tee);

        vm.IsVariant.Should().BeTrue();
        vm.Name.Should().Be("Logo tee");
        vm.VariantName.Should().Be("Small");
        vm.NameLabel.Should().Be("Product name");
    }

    [Fact]
    public async Task Editor_ForAPlainItem_IsUnchanged()
    {
        var tee = await TeeAsync();

        var vm = EditVm(tee);
        vm.SalePrice = 22m;
        vm.SaveCommand.Execute(null);
        await Task.Delay(150);

        vm.IsVariant.Should().BeFalse();
        vm.NameLabel.Should().Be("Name");
        var stored = (await _inventory.GetItemByIdAsync(tee.Id))!;
        stored.Name.Should().Be("Logo tee");
        stored.ProductName.Should().BeNull();
        stored.SalePrice.Should().Be(22m);
    }

    [Fact]
    public async Task Editor_RenamingTheVariant_RenamesOnlyThatItem()
    {
        var tee = await TeeAsync();
        await _variants.AddVariantsAsync(tee, "Small", new[] { "Medium" }, Now);

        var vm = EditVm(tee);
        vm.VariantName = "S";
        vm.SaveCommand.Execute(null);
        await Task.Delay(150);

        (await StoredGroupAsync(tee)).Select(v => v.Name).Should().Equal("Logo tee - S", "Logo tee - Medium");
    }

    [Fact]
    public async Task Editor_RenamingTheProduct_RenamesEveryVariant()
    {
        var tee = await TeeAsync();
        await _variants.AddVariantsAsync(tee, "Small", new[] { "Medium" }, Now);

        var vm = EditVm(tee);
        vm.Name = "Band tee";
        vm.SaveCommand.Execute(null);
        await Task.Delay(150);

        (await StoredGroupAsync(tee)).Select(v => v.Name).Should().Equal("Band tee - Small", "Band tee - Medium");
    }

    [Fact]
    public async Task Editor_AVariantWithoutAVariantName_CannotBeSaved()
    {
        var tee = await TeeAsync();
        await _variants.AddVariantsAsync(tee, "Small", new[] { "Medium" }, Now);

        var vm = EditVm(tee);
        vm.VariantName = " ";

        vm.IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task Editor_RenamingToASiblingsVariantName_IsRefused()
    {
        var tee = await TeeAsync();
        await _variants.AddVariantsAsync(tee, "Small", new[] { "Medium" }, Now);
        var dialogs = Substitute.For<IDialogService>();

        var vm = EditVm(tee, dialogs);
        vm.VariantName = "medium";
        vm.SaveCommand.Execute(null);
        await Task.Delay(150);

        await dialogs.Received().ShowAlertAsync(Arg.Is<string>(t => t.Contains("Variant already exists")), Arg.Any<string>());
        (await _inventory.GetItemByIdAsync(tee.Id))!.VariantName.Should().Be("Small");
    }

    // ---- Spreadsheet and database ----

    private static ExportImportService ExportImport(IDataService data)
    {
        var inventory = new InventoryService(data);
        var sales = new SalesService(data, inventory, new BomService(data));
        return new ExportImportService(data, inventory, sales, new ExpenseService(data));
    }

    [Fact]
    public async Task Spreadsheet_RoundTripsVariants()
    {
        var tee = await TeeAsync();
        await _variants.AddVariantsAsync(tee, "Small", new[] { "Medium" }, Now);
        var plain = TestDataBuilder.CreateInventoryItem("Tote bag");
        await _inventory.CreateOrUpdateItemAsync(plain);
        var path = Path.Combine(TempFolder(), "export.xlsx");

        await ExportImport(_data).ExportToExcelAsync(path);
        var fresh = new InMemoryDataService();
        await fresh.InitializeAsync();
        var result = await ExportImport(fresh).ImportFromExcelAsync(path);

        result.Success.Should().BeTrue(result.ErrorMessage);
        var imported = await fresh.GetAllAsync<InventoryItem>();
        var groups = VariantService.BuildGroups(imported);
        var group = groups.Should().ContainSingle().Subject;
        group.Id.Should().Be(tee.VariantGroupId!.Value);
        group.ProductName.Should().Be("Logo tee");
        group.Variants.Select(v => v.VariantName).Should().BeEquivalentTo("Small", "Medium");
        imported.Single(i => i.Name == "Tote bag").IsVariant.Should().BeFalse();
    }

    [Fact]
    public async Task Sqlite_KeepsVariantFields_AndAddsTheColumnsToAnOlderDatabase()
    {
        var folder = TempFolder();
        var dbPath = Path.Combine(folder, "stockandflow.db");
        var settingsPath = Path.Combine(folder, "settings.json");

        // A database from before variants: initialised, then the columns taken away.
        Guid oldId;
        using (var old = new SQLiteDataService(dbPath, settingsPath))
        {
            await old.InitializeAsync();
            var existing = new InventoryItem { Name = "Old item", QuantityOnHand = 4 };
            oldId = existing.Id;
            await old.SaveAsync(existing);
        }
        SqliteConnection.ClearAllPools();
        using (var connection = new SqliteConnection($"Data Source={dbPath}"))
        {
            await connection.OpenAsync();
            foreach (var sql in new[]
            {
                "DROP INDEX IF EXISTS IX_InventoryItems_VariantGroupId",
                "ALTER TABLE InventoryItems DROP COLUMN VariantGroupId",
                "ALTER TABLE InventoryItems DROP COLUMN ProductName",
                "ALTER TABLE InventoryItems DROP COLUMN VariantName"
            })
            {
                using var command = connection.CreateCommand();
                command.CommandText = sql;
                await command.ExecuteNonQueryAsync();
            }
        }
        SqliteConnection.ClearAllPools();

        // Running the upgrade twice must be harmless.
        await DatabaseMigrationHelper.ApplySchemaUpdatesAsync(dbPath);
        await DatabaseMigrationHelper.ApplySchemaUpdatesAsync(dbPath);
        SqliteConnection.ClearAllPools();

        using var data = new SQLiteDataService(dbPath, settingsPath);
        await data.InitializeAsync();
        var inventory = new InventoryService(data);
        var variants = new VariantService(inventory, new BomService(data));

        var oldItem = (await inventory.GetItemByIdAsync(oldId))!;
        oldItem.IsVariant.Should().BeFalse("items from before the upgrade have no variants");
        oldItem.QuantityOnHand.Should().Be(4);

        await variants.AddVariantsAsync(oldItem, "Small", new[] { "Large" }, Now);

        var group = (await variants.GetGroupsAsync()).Should().ContainSingle().Subject;
        group.ProductName.Should().Be("Old item");
        group.Variants.Select(v => v.Name).Should().Equal("Old item - Small", "Old item - Large");
        group.Variants.Should().OnlyContain(v => v.VariantGroupId == group.Id);
    }
}
