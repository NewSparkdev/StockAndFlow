using ClosedXML.Excel;
using Microsoft.Data.Sqlite;
using StockAndFlow.Data;
using StockAndFlow.Tests.TestUtilities;

namespace StockAndFlow.Tests.Unit.Services;

/// <summary>
/// The mileage log: each trip is worth distance × the rate recorded on it, the year's total
/// lands in the tax summary, and trips survive a real database and a spreadsheet round trip.
/// </summary>
public class MileageTests : IDisposable
{
    private static readonly DateTime Now = new(2027, 2, 10, 10, 0, 0);

    private readonly InMemoryDataService _data;
    private readonly MileageService _mileage;
    private readonly List<string> _tempPaths = new();

    public MileageTests()
    {
        _data = new InMemoryDataService();
        _data.InitializeAsync().Wait();
        _mileage = new MileageService(_data);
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

    private string TempFile(string extension)
    {
        var path = Path.Combine(Path.GetTempPath(), $"sf-mileage-{Guid.NewGuid():N}.{extension}");
        _tempPaths.Add(path);
        return path;
    }

    private Task<MileageTrip> TripAsync(DateTime date, decimal distance, decimal rate = 0.70m,
        string unit = MileageService.Miles, string? purpose = "Craft fair", DateTime? created = null)
    {
        var trip = new MileageTrip
        {
            TripDate = date,
            Distance = distance,
            RatePerUnit = rate,
            DistanceUnit = unit,
            Purpose = purpose
        };
        if (created.HasValue)
            trip.CreatedDate = created.Value;
        return _mileage.SaveTripAsync(trip);
    }

    // ---- Rates -----------------------------------------------------------------------

    [Theory]
    [InlineData("2022-06-30", 0.585)]
    [InlineData("2022-07-01", 0.625)]
    [InlineData("2023-03-15", 0.655)]
    [InlineData("2024-12-31", 0.67)]
    [InlineData("2025-01-01", 0.70)]
    [InlineData("2026-06-30", 0.725)]
    [InlineData("2026-07-01", 0.76)]
    public void StandardRate_FollowsTheDateTheTripWasDriven(string date, double expected)
    {
        MileageService.StandardRateFor(DateTime.Parse(date), MileageService.Miles).Should().Be((decimal)expected);
    }

    [Fact]
    public void StandardRate_CarriesTheLatestRateForward_AndSaysSo()
    {
        var future = new DateTime(2027, 3, 1);

        MileageService.StandardRateFor(future, MileageService.Miles).Should().Be(0.76m);
        MileageService.IsRateCarriedOver(future).Should().BeTrue();
        MileageService.IsRateCarriedOver(new DateTime(2026, 12, 31)).Should().BeFalse();
    }

    [Fact]
    public void StandardRate_IsNotOfferedForKilometres_OrBeforeTheTableStarts()
    {
        MileageService.StandardRateFor(new DateTime(2026, 5, 1), MileageService.Kilometers).Should().BeNull();
        MileageService.StandardRateFor(new DateTime(2019, 5, 1), MileageService.Miles).Should().BeNull();
    }

    // ---- Trips -----------------------------------------------------------------------

    [Fact]
    public void Deduction_IsDistanceTimesRate_RoundedToCents()
    {
        new MileageTrip { Distance = 23.4m, RatePerUnit = 0.725m }.Deduction.Should().Be(16.97m);
    }

    [Fact]
    public async Task Save_TrimsText_AndDropsTheTimeOfDay()
    {
        var trip = await _mileage.SaveTripAsync(new MileageTrip
        {
            TripDate = new DateTime(2026, 5, 4, 17, 30, 0),
            Distance = 12m,
            RatePerUnit = 0.725m,
            Purpose = "  Supplies run ",
            Destination = "   ",
        });

        trip.TripDate.Should().Be(new DateTime(2026, 5, 4));
        trip.Purpose.Should().Be("Supplies run");
        trip.Destination.Should().BeNull();
        (await _mileage.GetAllTripsAsync()).Should().ContainSingle();
    }

    [Theory]
    [InlineData(0, 0.70, "mi")]
    [InlineData(-3, 0.70, "mi")]
    [InlineData(10, -0.10, "mi")]
    [InlineData(10, 0.70, "furlongs")]
    public async Task Save_RejectsATripThatCannotBeRight(double distance, double rate, string unit)
    {
        var trip = new MileageTrip { Distance = (decimal)distance, RatePerUnit = (decimal)rate, DistanceUnit = unit };

        MileageService.Validate(trip).Should().NotBeNull();
        await FluentActions.Awaiting(() => _mileage.SaveTripAsync(trip))
            .Should().ThrowAsync<InvalidOperationException>();
        (await _mileage.GetAllTripsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task SaveAndDelete_RaiseTheChangeEvent()
    {
        var raised = 0;
        _mileage.MileageChanged += (_, _) => raised++;

        var trip = await TripAsync(new DateTime(2026, 5, 4), 10m);
        await _mileage.DeleteTripAsync(trip.Id);

        raised.Should().Be(2);
        (await _mileage.GetAllTripsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Trips_AreNewestFirst_AndFilteredByYear()
    {
        await TripAsync(new DateTime(2025, 12, 31), 5m);
        await TripAsync(new DateTime(2026, 1, 1), 6m);
        await TripAsync(new DateTime(2026, 8, 9), 7m);

        (await _mileage.GetAllTripsAsync()).Select(t => t.Distance).Should().Equal(7m, 6m, 5m);
        (await _mileage.GetTripsForYearAsync(2026)).Select(t => t.Distance).Should().Equal(7m, 6m);
        (await _mileage.GetYearsAsync(Now)).Should().Equal(2027, 2026, 2025);
    }

    [Fact]
    public async Task Summary_AddsUpTrips_AndKeepsMilesAndKilometresApart()
    {
        await TripAsync(new DateTime(2026, 2, 1), 100m, rate: 0.725m);
        await TripAsync(new DateTime(2026, 9, 1), 50m, rate: 0.76m, purpose: null);
        await TripAsync(new DateTime(2026, 9, 2), 80m, rate: 0.30m, unit: MileageService.Kilometers);

        var summary = MileageService.Summarize(await _mileage.GetAllTripsAsync());

        summary.TripCount.Should().Be(3);
        summary.Deduction.Should().Be(72.50m + 38m + 24m);
        summary.TripsWithoutPurpose.Should().Be(1);
        summary.DistanceDisplay.Should().Be("150 mi + 80 km");
    }

    // ---- Defaults for a new trip -----------------------------------------------------

    [Fact]
    public async Task Defaults_FollowTheStandardRateForTheNewTripsDate_WhenTheLastTripUsedIt()
    {
        await TripAsync(new DateTime(2026, 3, 1), 10m, rate: 0.725m);

        var (unit, rate) = await _mileage.SuggestDefaultsAsync(new DateTime(2026, 9, 1));

        unit.Should().Be(MileageService.Miles);
        rate.Should().Be(0.76m, "the rate rose in July; an old trip's rate must not be carried into a new one");
    }

    [Fact]
    public async Task Defaults_KeepTheUsersOwnRate_AndUnit()
    {
        await TripAsync(new DateTime(2026, 3, 1), 10m, rate: 0.45m, unit: MileageService.Kilometers,
            created: new DateTime(2026, 3, 1));
        await TripAsync(new DateTime(2026, 3, 2), 10m, rate: 0.50m, created: new DateTime(2026, 3, 2));

        var (unit, rate) = await _mileage.SuggestDefaultsAsync(new DateTime(2026, 9, 1));

        unit.Should().Be(MileageService.Miles, "the most recently entered trip decides");
        rate.Should().Be(0.50m);
    }

    // ---- Tax-year summary ------------------------------------------------------------

    [Fact]
    public async Task TaxSummary_CountsMileageAsAnExpenseLine_InTheRightPeriods()
    {
        var tax = new TaxReportService(_data);
        var sale = TestDataBuilder.CreateSale(quantity: 1, salePrice: 200m, cost: 50m, saleDate: new DateTime(2026, 2, 1));
        await _data.SaveAsync(sale);
        await _data.SaveAsync(TestDataBuilder.CreateExpense(30m, "Office Supplies", expenseDate: new DateTime(2026, 2, 3)));
        await TripAsync(new DateTime(2026, 2, 10), 100m, rate: 0.725m);
        await TripAsync(new DateTime(2026, 8, 10), 50m, rate: 0.76m, purpose: null);
        await TripAsync(new DateTime(2025, 8, 10), 999m, rate: 0.70m);

        var report = await tax.BuildAsync(2026, Now);

        report.MileageTrips.Should().HaveCount(2);
        report.MileageDeduction.Should().Be(110.50m);
        report.MileageDistance.Should().Be("150 mi");

        var line = report.Expenses.Single(e => e.Label == TaxReportService.MileageLabel);
        line.Amount.Should().Be(110.50m);
        line.Count.Should().Be(2);
        report.Expenses[0].Should().BeSameAs(line, "expense lines are largest first");

        report.TotalExpenses.Should().Be(140.50m);
        report.NetProfit.Should().Be(200m - 50m - 140.50m);
        report.Quarters.Sum(q => q.NetProfit).Should().Be(report.NetProfit);
        report.Quarters[0].Costs.Should().Be(50m + 30m + 72.50m);
        report.Quarters[2].Costs.Should().Be(38m);

        report.Notes.Should().Contain(n => n.Contains("150 mi") && n.Contains("fuel") && n.Contains("1 trip(s) have no purpose"));
    }

    [Fact]
    public async Task TaxSummary_IsUnchanged_WhenNoTripsAreLogged()
    {
        var tax = new TaxReportService(_data);
        await _data.SaveAsync(TestDataBuilder.CreateExpense(30m, "Office Supplies", expenseDate: new DateTime(2026, 2, 3)));

        var report = await tax.BuildAsync(2026, Now);

        report.HasMileage.Should().BeFalse();
        report.Expenses.Should().ContainSingle().Which.Label.Should().Be("Office Supplies");
        report.Notes.Should().NotContain(n => n.Contains("trip"));
    }

    [Fact]
    public async Task TaxSummary_OffersAYearThatOnlyHasTrips_AndItIsNotEmpty()
    {
        var tax = new TaxReportService(_data);
        await TripAsync(new DateTime(2024, 5, 1), 20m, rate: 0.67m);

        (await tax.GetAvailableYearsAsync(Now)).Should().Contain(2024);
        (await tax.BuildAsync(2024, Now)).IsEmpty.Should().BeFalse();
    }

    [Fact]
    public async Task TaxSpreadsheet_ListsEveryTrip()
    {
        var tax = new TaxReportService(_data);
        await TripAsync(new DateTime(2026, 2, 10), 100m, rate: 0.725m, purpose: "Spring market");
        var path = TempFile("xlsx");

        await tax.ExportToExcelAsync(await tax.BuildAsync(2026, Now), path);

        using var workbook = new XLWorkbook(path);
        var sheet = workbook.Worksheet("Mileage");
        sheet.Cell(2, 2).GetString().Should().Be("Spring market");
        sheet.Cell(2, 4).GetValue<decimal>().Should().Be(100m);
        sheet.Cell(2, 7).GetValue<decimal>().Should().Be(72.50m);
    }

    [Fact]
    public async Task TaxPdf_IsWritten_WithMileage()
    {
        var tax = new TaxReportService(_data);
        await TripAsync(new DateTime(2026, 2, 10), 100m, rate: 0.725m);
        var path = TempFile("pdf");

        await tax.ExportToPdfAsync(await tax.BuildAsync(2026, Now), path);

        new FileInfo(path).Length.Should().BeGreaterThan(500);
    }

    // ---- Spreadsheet export and import -----------------------------------------------

    private ExportImportService CreateExportImport(IDataService data)
    {
        var inventory = new InventoryService(data);
        var sales = new SalesService(data, inventory, new BomService(data));
        return new ExportImportService(data, inventory, sales, new ExpenseService(data));
    }

    [Fact]
    public async Task Export_ThenImportIntoAnEmptyApp_RestoresEveryTrip()
    {
        await TripAsync(new DateTime(2026, 2, 10), 23.4m, rate: 0.725m, purpose: "Spring market");
        await TripAsync(new DateTime(2026, 9, 2), 80m, rate: 0.30m, unit: MileageService.Kilometers, purpose: null);
        var path = TempFile("xlsx");
        await CreateExportImport(_data).ExportToExcelAsync(path);

        var fresh = new InMemoryDataService();
        await fresh.InitializeAsync();
        var result = await CreateExportImport(fresh).ImportFromExcelAsync(path);

        result.Success.Should().BeTrue(result.ErrorMessage);
        result.MileageAdded.Should().Be(2);
        result.GetSummary().Should().Contain("Mileage trips: 2 added");

        var original = await _mileage.GetAllTripsAsync();
        var restored = await new MileageService(fresh).GetAllTripsAsync();
        restored.Should().BeEquivalentTo(original, options => options.Excluding(t => t.CreatedDate));
    }

    [Fact]
    public async Task ImportingTheSameExportTwice_UpdatesRatherThanDuplicates()
    {
        await TripAsync(new DateTime(2026, 2, 10), 23.4m, rate: 0.725m);
        var path = TempFile("xlsx");
        var service = CreateExportImport(_data);
        await service.ExportToExcelAsync(path);

        var result = await service.ImportFromExcelAsync(path);

        result.MileageAdded.Should().Be(0);
        result.MileageUpdated.Should().Be(1);
        (await _mileage.GetAllTripsAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task Import_OfASpreadsheetWithoutAMileageSheet_StillWorks()
    {
        var path = TempFile("xlsx");
        await CreateExportImport(_data).ExportToExcelAsync(path);
        using (var workbook = new XLWorkbook(path))
        {
            workbook.Worksheet("Mileage").Delete();
            workbook.Save();
        }

        var result = await CreateExportImport(_data).ImportFromExcelAsync(path);

        result.Success.Should().BeTrue(result.ErrorMessage);
        result.GetSummary().Should().NotContain("Mileage");
    }

    // ---- Real database ---------------------------------------------------------------

    [Fact]
    public async Task Sqlite_RoundTripsATrip_AndAddsTheTableToAnOlderDatabase()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"sf-mileage-db-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        _tempPaths.Add(folder);
        var dbPath = Path.Combine(folder, "stockandflow.db");
        var settingsPath = Path.Combine(folder, "settings.json");

        // A database from before the mileage log: initialised, then the table taken away.
        using (var old = new SQLiteDataService(dbPath, settingsPath))
        {
            await old.InitializeAsync();
        }
        SqliteConnection.ClearAllPools();
        using (var connection = new SqliteConnection($"Data Source={dbPath}"))
        {
            await connection.OpenAsync();
            using var drop = connection.CreateCommand();
            drop.CommandText = "DROP TABLE MileageTrips";
            await drop.ExecuteNonQueryAsync();
        }
        SqliteConnection.ClearAllPools();

        using var data = new SQLiteDataService(dbPath, settingsPath);
        await data.InitializeAsync();
        var service = new MileageService(data);
        var saved = await service.SaveTripAsync(new MileageTrip
        {
            TripDate = new DateTime(2026, 7, 4),
            Distance = 23.4m,
            RatePerUnit = 0.76m,
            Purpose = "Craft fair",
            Destination = "Riverside Park",
            Notes = "Round trip"
        });

        var loaded = (await service.GetAllTripsAsync()).Should().ContainSingle().Subject;
        loaded.Should().BeEquivalentTo(saved);
        loaded.Deduction.Should().Be(17.78m);

        await service.DeleteTripAsync(saved.Id);
        (await service.GetAllTripsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task MigrationHelper_AddsTheMileageTableAndItsIndex_AndCanRunAgain()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"sf-mileage-mig-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        _tempPaths.Add(folder);
        var dbPath = Path.Combine(folder, "stockandflow.db");

        using (var old = new SQLiteDataService(dbPath, Path.Combine(folder, "settings.json")))
        {
            await old.InitializeAsync();
        }
        SqliteConnection.ClearAllPools();

        async Task<int> CountAsync(string type, string name)
        {
            using var connection = new SqliteConnection($"Data Source={dbPath}");
            await connection.OpenAsync();
            using var query = connection.CreateCommand();
            query.CommandText = $"SELECT COUNT(*) FROM sqlite_master WHERE type='{type}' AND name='{name}'";
            return Convert.ToInt32(await query.ExecuteScalarAsync());
        }

        using (var connection = new SqliteConnection($"Data Source={dbPath}"))
        {
            await connection.OpenAsync();
            using var drop = connection.CreateCommand();
            drop.CommandText = "DROP TABLE MileageTrips";
            await drop.ExecuteNonQueryAsync();
        }
        SqliteConnection.ClearAllPools();
        (await CountAsync("table", "MileageTrips")).Should().Be(0);

        await DatabaseMigrationHelper.ApplySchemaUpdatesAsync(dbPath);
        await DatabaseMigrationHelper.ApplySchemaUpdatesAsync(dbPath);
        SqliteConnection.ClearAllPools();

        (await CountAsync("table", "MileageTrips")).Should().Be(1);
        (await CountAsync("index", "IX_MileageTrips_TripDate")).Should().Be(1);
    }
}
