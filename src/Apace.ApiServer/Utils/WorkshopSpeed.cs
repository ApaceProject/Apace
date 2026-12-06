using Apace.DB.Models.Player;
using Apace.DB.Models.Player.Workshop;
using Apace.StaticData;

using CICIBIEActivation = Apace.StaticData.Catalog.ItemsCatalogR.Item.BoostInfoR.Effect.ActivationE;
using CICIBIEType = Apace.StaticData.Catalog.ItemsCatalogR.Item.BoostInfoR.Effect.TypeE;

namespace Apace.ApiServer.Utils;

public static class WorkshopSpeed
{
    private const int NormalSpeed = 100;

    public static long EffectiveElapsed(long startTime, long time, SpeedWindow[]? windows)
    {
        if (windows is not { Length: > 0 } || time <= startTime)
        {
            return time - startTime;
        }

        long[] points = BreakPoints(startTime, windows, time);
        long total = 0;
        for (int index = 0; index + 1 < points.Length; index++)
        {
            total += (points[index + 1] - points[index]) * SpeedAt(points[index], points[index + 1], windows);
        }

        return total / NormalSpeed;
    }

    public static long RealTime(long startTime, long effectiveElapsed, SpeedWindow[]? windows)
    {
        if (windows is not { Length: > 0 } || effectiveElapsed <= 0)
        {
            return startTime + effectiveElapsed;
        }

        long target = effectiveElapsed * NormalSpeed;
        long total = 0;
        long[] points = BreakPoints(startTime, windows, null);
        for (int index = 0; index + 1 < points.Length; index++)
        {
            int speed = SpeedAt(points[index], points[index + 1], windows);
            long amount = (points[index + 1] - points[index]) * speed;
            if (total + amount >= target)
            {
                return points[index] + CeilDiv(target - total, speed);
            }

            total += amount;
        }

        return points[^1] + CeilDiv(target - total, NormalSpeed);
    }

    public static long ToRealTime(long startTime, long effectiveTime, SpeedWindow[]? windows)
        => RealTime(startTime, effectiveTime - startTime, windows);

    public static SpeedWindow[] ForActiveBoosts(Boosts boosts, long currentTime, Catalog.ItemsCatalogR itemsCatalog, CICIBIEType effectType)
    {
        List<SpeedWindow> windows = [];
        foreach (Boosts.ActiveBoost? activeBoost in boosts.ActiveBoosts)
        {
            if (activeBoost is null)
            {
                continue;
            }

            Catalog.ItemsCatalogR.Item? item = itemsCatalog.GetItem(activeBoost.ItemId);
            if (item is not null)
            {
                windows.AddRange(ForBoost(item, currentTime, activeBoost.StartTime + activeBoost.Duration, effectType));
            }
        }

        return [.. windows];
    }

    public static SpeedWindow[] ForBoost(Catalog.ItemsCatalogR.Item item, long startTime, long endTime, CICIBIEType effectType)
    {
        if (item.BoostInfo is null || endTime <= startTime)
        {
            return [];
        }

        return [.. item.BoostInfo.Effects
            .Where(effect => effect.Type == effectType && effect.Activation == CICIBIEActivation.TIMED && effect.Value > 0)
            .Select(effect => new SpeedWindow(startTime, endTime, NormalSpeed + effect.Value))];
    }

    public static bool AddToRunningJobs(CraftingSlots craftingSlots, SpeedWindow[] added, long currentTime, Catalog catalog)
    {
        bool changed = false;
        foreach (CraftingSlot slot in craftingSlots.Slots)
        {
            if (added.Length > 0 && slot.ActiveJob is { FinishedEarly: false } activeJob && !CraftingCalculator.CalculateState(currentTime, activeJob, catalog).Completed)
            {
                slot.ActiveJob = activeJob with { SpeedWindows = Add(activeJob.SpeedWindows, added) };
                changed = true;
            }
        }

        return changed;
    }

    public static bool AddToRunningJobs(SmeltingSlots smeltingSlots, SpeedWindow[] added, long currentTime, Catalog catalog)
    {
        bool changed = false;
        foreach (SmeltingSlot slot in smeltingSlots.Slots)
        {
            if (added.Length > 0 && slot.ActiveJob is { FinishedEarly: false } activeJob && !SmeltingCalculator.CalculateState(currentTime, activeJob, slot.Burning, catalog).Completed)
            {
                slot.ActiveJob = activeJob with { SpeedWindows = Add(activeJob.SpeedWindows, added) };
                changed = true;
            }
        }

        return changed;
    }

    public static bool CutRunningJobs(CraftingSlots craftingSlots, SpeedWindow[] removed, long cutTime)
    {
        bool changed = false;
        foreach (CraftingSlot slot in craftingSlots.Slots)
        {
            if (slot.ActiveJob is not { } activeJob)
            {
                continue;
            }

            SpeedWindow[]? windows = activeJob.SpeedWindows;
            foreach (SpeedWindow window in removed)
            {
                windows = Cut(windows, window, cutTime) ?? windows;
            }

            if (windows != activeJob.SpeedWindows)
            {
                slot.ActiveJob = activeJob with { SpeedWindows = windows };
                changed = true;
            }
        }

        return changed;
    }

    public static bool CutRunningJobs(SmeltingSlots smeltingSlots, SpeedWindow[] removed, long cutTime)
    {
        bool changed = false;
        foreach (SmeltingSlot slot in smeltingSlots.Slots)
        {
            if (slot.ActiveJob is not { } activeJob)
            {
                continue;
            }

            SpeedWindow[]? windows = activeJob.SpeedWindows;
            foreach (SpeedWindow window in removed)
            {
                windows = Cut(windows, window, cutTime) ?? windows;
            }

            if (windows != activeJob.SpeedWindows)
            {
                slot.ActiveJob = activeJob with { SpeedWindows = windows };
                changed = true;
            }
        }

        return changed;
    }

    public static SpeedWindow[] Add(SpeedWindow[]? windows, SpeedWindow[] added)
        => [.. windows ?? [], .. added];

    private static SpeedWindow[]? Cut(SpeedWindow[]? windows, SpeedWindow removed, long cutTime)
    {
        if (windows is not { Length: > 0 } || !windows.Any(window => Matches(window, removed, cutTime)))
        {
            return null;
        }

        return [.. windows
            .Where(window => !Matches(window, removed, cutTime) || window.StartTime < cutTime)
            .Select(window => Matches(window, removed, cutTime) ? window with { EndTime = cutTime } : window)];
    }

    private static bool Matches(SpeedWindow window, SpeedWindow removed, long cutTime)
        => window.EndTime == removed.EndTime && window.SpeedPercent == removed.SpeedPercent && window.EndTime > cutTime;

    private static long[] BreakPoints(long startTime, SpeedWindow[] windows, long? endTime)
    {
        SortedSet<long> points = [startTime];
        foreach (long point in windows.SelectMany(window => new[] { window.StartTime, window.EndTime }))
        {
            if (point > startTime && (endTime is null || point < endTime))
            {
                points.Add(point);
            }
        }

        if (endTime is not null)
        {
            points.Add(endTime.Value);
        }

        return [.. points];
    }

    private static int SpeedAt(long from, long to, SpeedWindow[] windows)
    {
        int speed = NormalSpeed;
        foreach (SpeedWindow window in windows)
        {
            if (window.StartTime <= from && window.EndTime >= to && window.SpeedPercent > speed)
            {
                speed = window.SpeedPercent;
            }
        }

        return speed;
    }

    private static long CeilDiv(long value, long divisor)
        => (value + divisor - 1) / divisor;
}
