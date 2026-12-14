using Apace.ApiServer.Utils;

namespace Apace.Tests;

public sealed class WorkshopFinishPriceTests
{
    [Theory]
    [InlineData(233_000, 4)]
    [InlineData(109_000 + 29 * 570_000, 63)]
    public void ThePriceIsWhatTwoScreenshotsOfTheGameShow(int remainingTime, int price)
    {
        Assert.Equal(price, CraftingCalculator.CalculateFinishPrice(remainingTime).Price);
        Assert.Equal(price, SmeltingCalculator.CalculateFinishPrice(remainingTime).Price);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(5_000, 1)]
    [InlineData(60_000, 1)]
    [InlineData(60_001, 2)]
    [InlineData(600_000, 10)]
    [InlineData(600_001, 11)]
    [InlineData(720_000, 11)]
    [InlineData(720_001, 12)]
    [InlineData(1_200_000, 15)]
    [InlineData(3_600_000, 35)]
    [InlineData(3_600_001, 36)]
    [InlineData(4_080_000, 36)]
    [InlineData(4_080_001, 37)]
    [InlineData(28_800_000, 88)]
    [InlineData(int.MaxValue, 4502)]
    public void ARubyBuysAMinuteThenTwoThenEight(int remainingTime, int price)
    {
        Assert.Equal(price, CraftingCalculator.CalculateFinishPrice(remainingTime).Price);
        Assert.Equal(price, SmeltingCalculator.CalculateFinishPrice(remainingTime).Price);
    }

    [Theory]
    [InlineData(233_000, 53_000)]
    [InlineData(60_000, 60_000)]
    [InlineData(60_001, 1)]
    [InlineData(1_200_000, 120_000)]
    [InlineData(109_000 + 29 * 570_000, 79_000)]
    public void ThePriceHoldsUntilTheTimeLeftReachesTheNextLowerPrice(int remainingTime, int validFor)
    {
        Assert.Equal(validFor, CraftingCalculator.CalculateFinishPrice(remainingTime).ValidFor);
        Assert.Equal(validFor, SmeltingCalculator.CalculateFinishPrice(remainingTime).ValidFor);
    }

    [Fact]
    public void EveryPriceDropsByOneWhenItsTimeIsUp()
    {
        for (int remainingTime = 1; remainingTime < 40_000_000; remainingTime += 7_919)
        {
            CraftingCalculator.FinishPrice price = CraftingCalculator.CalculateFinishPrice(remainingTime);

            Assert.InRange(price.ValidFor, 1, 480_000);
            Assert.Equal(price.Price - 1, CraftingCalculator.CalculateFinishPrice(remainingTime - price.ValidFor).Price);
            Assert.Equal(price.Price, CraftingCalculator.CalculateFinishPrice(remainingTime - price.ValidFor + 1).Price);
        }
    }
}
