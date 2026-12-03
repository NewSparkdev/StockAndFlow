using StockAndFlow.Platform;
using StockAndFlow.Tests.TestUtilities;
using StockAndFlow.ViewModels;

namespace StockAndFlow.Tests.Unit.Services;

/// <summary>
/// The pricing helper: what a price leaves after selling fees, and what price reaches a
/// target margin. A wrong answer here quietly costs the seller money on every sale.
/// </summary>
public class PricingAdvisorTests
{
    [Fact]
    public void Fees_ArePercentOfPricePlusTheFlatFee()
    {
        PricingAdvisor.Fees(20m, 9.5m, 0.45m).Should().Be(2.35m);
    }

    [Fact]
    public void Fees_AreZeroForAFreeItem()
    {
        PricingAdvisor.Fees(0m, 9.5m, 0.45m).Should().Be(0m);
    }

    [Fact]
    public void Keep_IsPriceLessFeesAndCost()
    {
        PricingAdvisor.Keep(20m, 8m, 9.5m, 0.45m).Should().Be(9.65m);
    }

    [Fact]
    public void Margin_IsAShareOfTheSellingPrice()
    {
        PricingAdvisor.MarginPercent(20m, 8m, 0m, 0m).Should().Be(60m);
        PricingAdvisor.MarginPercent(0m, 8m, 0m, 0m).Should().Be(0m);
    }

    [Fact]
    public void PriceForMargin_WithNoFees_IsCostOverWhatIsLeft()
    {
        PricingAdvisor.PriceForMargin(8m, 0m, 0m, 50m).Should().Be(16m);
    }

    [Theory]
    [InlineData(8, 9.5, 0.45, 50)]
    [InlineData(3.33, 13.6, 0.40, 40)]
    [InlineData(0.30, 2.6, 0.15, 30)]
    [InlineData(125, 3.49, 0.49, 20)]
    [InlineData(8, 2.9, 0.30, 0)]
    public void PriceForMargin_ReachesTheTarget_AndACentLessDoesNot(double cost, double percent, double flat, double target)
    {
        var (c, p, f, t) = ((decimal)cost, (decimal)percent, (decimal)flat, (decimal)target);

        var price = PricingAdvisor.PriceForMargin(c, p, f, t);

        price.Should().NotBeNull();
        PricingAdvisor.MarginPercent(price!.Value, c, p, f).Should().BeGreaterThanOrEqualTo(t);
        PricingAdvisor.MarginPercent(price.Value - 0.01m, c, p, f).Should().BeLessThan(t,
            "the suggestion should be the lowest price that works");
    }

    [Fact]
    public void PriceForMargin_IsNull_WhenFeesAndTargetTakeTheWholePrice()
    {
        PricingAdvisor.PriceForMargin(8m, 13.6m, 0.40m, 90m).Should().BeNull();
        PricingAdvisor.PriceForMargin(8m, 0m, 0m, 100m).Should().BeNull();
    }

    [Fact]
    public void PriceForMargin_IsNull_ForNegativeInputs()
    {
        PricingAdvisor.PriceForMargin(8m, 0m, 0m, -5m).Should().BeNull();
        PricingAdvisor.PriceForMargin(-1m, 0m, 0m, 50m).Should().BeNull();
    }

    [Fact]
    public void BreakEvenPrice_CoversCostAndFees()
    {
        var price = PricingAdvisor.BreakEvenPrice(8m, 9.5m, 0.45m);

        price.Should().NotBeNull();
        PricingAdvisor.Keep(price!.Value, 8m, 9.5m, 0.45m).Should().BeGreaterThanOrEqualTo(0m);
        PricingAdvisor.Keep(price.Value - 0.01m, 8m, 9.5m, 0.45m).Should().BeLessThan(0m);
    }

    [Fact]
    public void Presets_StartWithNoFees_EndWithOwnRates_AndHaveUniqueNames()
    {
        PricingAdvisor.Presets[0].Should().BeSameAs(PricingAdvisor.NoFees);
        PricingAdvisor.Presets[^1].Should().BeSameAs(PricingAdvisor.Custom);
        PricingAdvisor.Presets.Select(p => p.Name).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void PresetMatching_FindsThePresetWithThoseRates_OrOwnRates()
    {
        PricingAdvisor.PresetMatching(9.5m, 0.45m).Name.Should().Be("Etsy");
        PricingAdvisor.PresetMatching(0m, 0m).Should().BeSameAs(PricingAdvisor.NoFees);
        PricingAdvisor.PresetMatching(7m, 0.10m).Should().BeSameAs(PricingAdvisor.Custom);
    }

    [Fact]
    public void PresetByName_FallsBackToNoFees()
    {
        PricingAdvisor.PresetByName("etsy").Name.Should().Be("Etsy");
        PricingAdvisor.PresetByName("A marketplace that closed").Should().BeSameAs(PricingAdvisor.NoFees);
        PricingAdvisor.PresetByName(null).Should().BeSameAs(PricingAdvisor.NoFees);
    }

    // ---- The helper as the item screen uses it ---------------------------------------

    private static AddEditInventoryViewModel CreateVm()
    {
        var data = new InMemoryDataService();
        data.InitializeAsync().Wait();
        return new AddEditInventoryViewModel(new InventoryService(data), new BomService(data),
            Substitute.For<IFilePickerService>(), Substitute.For<IDialogService>());
    }

    private static FeePreset Preset(string name) => PricingAdvisor.Presets.First(p => p.Name == name);

    [Fact]
    public void ViewModel_ChoosingAPreset_FillsInItsRates()
    {
        var vm = CreateVm();

        vm.SelectedFeePreset = Preset("Etsy");

        vm.FeePercent.Should().Be(9.5m);
        vm.FeeFixed.Should().Be(0.45m);
        vm.SelectedFeePreset.Name.Should().Be("Etsy");
    }

    [Fact]
    public void ViewModel_EditingARate_SwitchesToOwnRates_AndKeepsTheNumbers()
    {
        var vm = CreateVm();
        vm.SelectedFeePreset = Preset("Etsy");

        vm.FeePercent = 12m;

        vm.SelectedFeePreset.Should().BeSameAs(PricingAdvisor.Custom);
        vm.FeePercent.Should().Be(12m);
        vm.FeeFixed.Should().Be(0.45m);
    }

    [Fact]
    public void ViewModel_ChoosingOwnRates_LeavesTheNumbersAlone()
    {
        var vm = CreateVm();
        vm.SelectedFeePreset = Preset("eBay");

        vm.SelectedFeePreset = PricingAdvisor.Custom;

        vm.FeePercent.Should().Be(13.6m);
        vm.FeeFixed.Should().Be(0.40m);
    }

    [Fact]
    public void ViewModel_SummaryShowsWhatIsKeptAfterFees()
    {
        var vm = CreateVm();
        vm.CostPerUnit = 8m;
        vm.SalePrice = 20m;
        vm.SelectedFeePreset = Preset("Etsy");

        vm.FeesAtPrice.Should().Be(2.35m);
        vm.KeepAfterFees.Should().Be(9.65m);
        vm.MarginAfterFees.Should().Be(48.25m);
        vm.PricingSummary.Should().Contain($"{9.65m:C2}").And.Contain("48.3%");
        vm.HasPricingWarning.Should().BeFalse();
    }

    [Fact]
    public void ViewModel_WarnsWhenFeesTurnAProfitIntoALoss()
    {
        var vm = CreateVm();
        vm.CostPerUnit = 9m;
        vm.SalePrice = 10m;
        vm.SelectedFeePreset = Preset("eBay");

        vm.KeepAfterFees.Should().BeLessThan(0m);
        vm.PricingWarning.Should().Contain("lose money").And.Contain("break even");
    }

    [Fact]
    public void ViewModel_WarnsWhenPriceIsBelowCost_OrCostIsMissing()
    {
        var vm = CreateVm();
        vm.SalePrice = 10m;
        vm.PricingWarning.Should().Contain("No cost");

        vm.CostPerUnit = 12m;
        vm.PricingWarning.Should().Contain("below your cost");
    }

    [Fact]
    public void ViewModel_ApplyingTheSuggestion_SetsThePrice_AndMeetsTheTarget()
    {
        var vm = CreateVm();
        vm.CostPerUnit = 8m;
        vm.SalePrice = 10m;
        vm.SelectedFeePreset = Preset("Etsy");
        vm.TargetMarginPercent = 50m;

        vm.CanApplySuggestedPrice.Should().BeTrue();
        vm.ApplySuggestedPriceCommand.Execute(null);

        vm.SalePrice.Should().Be(vm.SuggestedPrice);
        vm.MarginAfterFees.Should().BeGreaterThanOrEqualTo(50m);
        vm.CanApplySuggestedPrice.Should().BeFalse("the price already is the suggestion");
    }

    [Fact]
    public void ViewModel_HasNoSuggestion_WithoutACost_OrWithAnImpossibleTarget()
    {
        var vm = CreateVm();
        vm.SalePrice = 10m;
        vm.SuggestedPrice.Should().BeNull();
        vm.SuggestionText.Should().Contain("Enter your cost");

        vm.CostPerUnit = 8m;
        vm.SelectedFeePreset = Preset("eBay");
        vm.TargetMarginPercent = 95m;
        vm.SuggestedPrice.Should().BeNull();
        vm.SuggestionText.Should().Contain("lower target");
        vm.CanApplySuggestedPrice.Should().BeFalse();
    }

    [Fact]
    public void ViewModel_HidesPricingHelp_ForSuppliesThatAreNotSold()
    {
        var vm = CreateVm();
        vm.ShowPricingHelp.Should().BeTrue();

        vm.IsSellable = false;

        vm.ShowPricingHelp.Should().BeFalse();
    }

    [Fact]
    public void ViewModel_PricingChoicesAreNotSavedOnTheItem()
    {
        var vm = CreateVm();
        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        vm.TargetMarginPercent = 35m;

        raised.Should().Contain(nameof(AddEditInventoryViewModel.SuggestionText));
        raised.Should().NotContain(nameof(AddEditInventoryViewModel.SalePrice));
    }
}
