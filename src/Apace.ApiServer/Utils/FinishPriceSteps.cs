namespace Apace.ApiServer.Utils;

public static class FinishPriceSteps
{
    private const long Minute = 60_000;
    private const long FullPriceUntil = 10 * Minute;
    private const long HalfPriceUntil = 60 * Minute;
    private const long FullWeight = 8;
    private const long HalfWeight = 4;
    private const long WeightPerRuby = FullWeight * Minute;
    private const long FullPriceWeight = FullWeight * FullPriceUntil;
    private const long HalfPriceWeight = HalfWeight * (HalfPriceUntil - FullPriceUntil);

    public static int Price(int remainingTime)
    {
        long weight = FullWeight * Math.Min(remainingTime, FullPriceUntil)
            + HalfWeight * Math.Clamp(remainingTime - FullPriceUntil, 0, HalfPriceUntil - FullPriceUntil)
            + Math.Max(remainingTime - HalfPriceUntil, 0);

        return (int)((weight + WeightPerRuby - 1) / WeightPerRuby);
    }

    public static int LongestTimeFor(int price)
    {
        long weight = price * WeightPerRuby;
        if (weight <= FullPriceWeight)
        {
            return (int)(weight / FullWeight);
        }

        if (weight <= FullPriceWeight + HalfPriceWeight)
        {
            return (int)(FullPriceUntil + (weight - FullPriceWeight) / HalfWeight);
        }

        return (int)long.Min(HalfPriceUntil + (weight - FullPriceWeight - HalfPriceWeight), int.MaxValue);
    }
}
