using Apace.ApiServer.Utils;

namespace Apace.Tests;

public sealed class WorkshopFinishPriceTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(5_000, 1)]
    [InlineData(60_000, 1)]
    [InlineData(60_001, 2)]
    [InlineData(233_000, 4)]
    [InlineData(28_800_000, 480)]
    public void FinishingEarlyCostsOneRubyPerStartedMinute(int remainingTime, int price)
    {
        Assert.Equal(price, CraftingCalculator.CalculateFinishPrice(remainingTime).Price);
        Assert.Equal(price, SmeltingCalculator.CalculateFinishPrice(remainingTime).Price);
    }

    [Theory]
    [InlineData(233_000, 53_000)]
    [InlineData(60_000, 60_000)]
    [InlineData(60_001, 1)]
    public void ThePriceHoldsUntilTheNextFullMinute(int remainingTime, int validFor)
    {
        Assert.Equal(validFor, CraftingCalculator.CalculateFinishPrice(remainingTime).ValidFor);
        Assert.Equal(validFor, SmeltingCalculator.CalculateFinishPrice(remainingTime).ValidFor);
    }
}
