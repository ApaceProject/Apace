// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using Apace.ApiServer.Controllers.EarthApi;
using Apace.DB;
using Apace.DB.Models.Player;

namespace Apace.ApiServer.Utils;

/// <summary>
/// The wave-3.5 challenge chains: a three-step daily chain and a five-step
/// weekly chain. Each step is an objective the map taps advance - the chain
/// is sequential, so only the first unfinished step of a matching category
/// counts - and completing a step claims its premium reward (rubies, a
/// sherd, a music disc, the netherite, and the nether event's crystal for
/// the weekly finale). The daily chain rides the daily objective bucket
/// (fresh every UTC midnight); the weekly chain rides the season bucket
/// under per-ISO-week objective ids, so every Monday the chain starts over.
/// </summary>
public static class ChallengeChains
{
    // the groups and the step record ids are real GUIDs: the 0.33 client
    // parses every id in the challenge listing as a GUID, and a plain
    // string id ("daily-chain", "chain-daily-1") breaks that parse - the
    // card renders as unresolvable key gibberish.
    public const string DailyChainGroupId = "f51b7e27-6938-5ccd-9ba9-8fc1eb5aefe7";
    public const string WeeklyChainGroupId = "ca1eb098-9892-5ab6-adc3-9ce6948eaf57";

    /// <summary>The categories a tap event can advance a chain step with.</summary>
    public enum Category
    {
        Tap,
        Items,
        Mob,
        Chest,
        Golden,
    }

    public sealed record ChainStep(
        string Key,
        string ObjectiveId,
        Category StepCategory,
        int Threshold,
        int Rubies,
        int ExperiencePoints,
        string? ItemId,
        int ItemCount,
        string ReferenceId,
        bool Daily);

    /// <summary>
    /// The daily chain: warm up with taps, collect the loot, meet the mob -
    /// the sherd step is the archaeology nudge. Each step's ReferenceId is
    /// one of the fourteen challenge templates the 0.33 client carries
    /// baked-in names and icons for (the vanilla daily-challenge set):
    /// the client resolves those reference ids from its own data, so the
    /// chain cards always show readable names - a custom UUID has no
    /// client-side template and renders as unresolvable key gibberish.
    /// The ids are distinct so no two cards share a template.
    /// </summary>
    private static readonly ChainStep[] DailySteps =
    [
        new("35c669c9-ae5d-5ea1-8bda-cc389bb3ea52", "chain-daily-taps", Category.Tap, 5, 2, 25, null, 0, "6b0655aa-cc63-4876-a1e1-afb319403c1c", Daily: true),
        new("16a24302-758c-5912-8c83-3a529e00ec20", "chain-daily-items", Category.Items, 10, 0, 25, "bea5f037-98d5-5341-b66d-949a7a5d915d", 1, "bd9d3fd7-12ef-49e0-91fa-c971795f8e35", Daily: true),
        new("2939425c-bb5a-590e-a2a0-db73f3ed9ca9", "chain-daily-mobs", Category.Mob, 3, 3, 25, null, 0, "6d01c0d0-2ac9-4549-be82-acd7f5631950", Daily: true),
    ];

    /// <summary>
    /// The weekly chain: five days' worth of pacing - the fourth step waits
    /// for a golden tappable, the finale hands out the nether event's
    /// crystal. The reference ids stay within the client's own template
    /// set (see the daily chain's note).
    /// </summary>
    private static readonly ChainStep[] WeeklySteps =
    [
        new("31294eca-6f5b-5f88-9595-e237d96c7be2", "chain-week-taps", Category.Tap, 15, 5, 50, null, 0, "2425a33a-8c73-48d9-9de9-2f11d66c8016", Daily: false),
        new("3c7c25ec-abae-5c8f-80af-b348c532e7a4", "chain-week-mobs", Category.Mob, 10, 0, 50, "1553015e-188d-506d-a3a5-14d928ef0759", 1, "61e55110-e206-4752-95a3-aeb2b98ad6ad", Daily: false),
        new("6f4b1964-3169-5670-9ea2-4cc2aaabdb42", "chain-week-items", Category.Items, 35, 0, 50, "74742eec-8464-59b6-964c-3431f80a5451", 1, "1d981b84-a03a-451d-82a6-9bfe0fc885fb", Daily: false),
        new("6f5e226f-75d9-5a2b-9735-b23c9a593ac7", "chain-week-golden", Category.Golden, 1, 0, 75, "e7dcfd2b-c479-5a44-b885-6899a6ce6f76", 1, "14e99996-0b42-4d2d-ad84-4ff279827ea6", Daily: false),
        new("db826c42-f568-5dbf-8fa3-6cacc9cddad1", "chain-week-chests", Category.Chest, 3, 5, 100, "01ffa323-8f35-56c8-a9c6-f8bb88b44a88", 1, "d5cbfe47-504a-4e8a-a7b8-481de901c20f", Daily: false),
    ];

    /// <summary>All chain step keys (for the daily/weekly claim resets).</summary>
    public static readonly string[] DailyChainKeys = [.. DailySteps.Select(step => step.Key)];

    public static readonly string[] WeeklyChainKeys = [.. WeeklySteps.Select(step => step.Key)];

    /// <summary>Every chain step with its client-known reference id (the tests pin the template coverage).</summary>
    internal static readonly ChainStep[] AllSteps = [.. DailySteps, .. WeeklySteps];

    /// <summary>The ISO-week stamp of a timestamp, e.g. <c>2026-W51</c>.</summary>
    public static string WeekKey(long timestamp)
        => System.Globalization.ISOWeek.GetYear(DateTimeOffset.FromUnixTimeMilliseconds(timestamp).UtcDateTime) is { } year
            ? $"{year}-W{System.Globalization.ISOWeek.GetWeekOfYear(DateTimeOffset.FromUnixTimeMilliseconds(timestamp).UtcDateTime):00}"
            : "week";

    private static string DailyObjectiveId(ChainStep step)
        => step.ObjectiveId;

    private static string WeeklyObjectiveId(ChainStep step, long now)
        => $"{WeekKey(now)}:{step.ObjectiveId}";

    /// <summary>
    /// Records a tap event against both chains: only the chain's CURRENT
    /// step counts - the first unfinished step - and only when the event
    /// carries that step's category (a mob tap counts its items while the
    /// item step is current, its mob-ness while the mob step is current).
    /// The daily chain rides the daily objective bucket (fresh every UTC
    /// midnight), the weekly the season bucket under per-ISO-week ids, so
    /// every Monday it starts over.
    /// </summary>
    public static void RecordTap(ChallengeProgressVersion progress, long now, bool mob, bool chest, bool golden, int itemCount)
    {
        if (CurrentStep(progress, DailySteps, daily: true, now) is { } dailyStep)
        {
            Advance(progress, now, dailyStep, daily: true, mob, chest, golden, itemCount);
        }

        if (CurrentStep(progress, WeeklySteps, daily: false, now) is { } weeklyStep)
        {
            Advance(progress, now, weeklyStep, daily: false, mob, chest, golden, itemCount);
        }
    }

    /// <summary>The first unfinished step of a chain (the current step).</summary>
    private static ChainStep? CurrentStep(ChallengeProgressVersion progress, ChainStep[] steps, bool daily, long now)
    {
        foreach (ChainStep step in steps)
        {
            if (progress.ClaimedChallengeIds?.Contains(step.Key) == true)
            {
                continue;
            }

            int current = daily
                ? progress.GetObjectiveProgress(step.ObjectiveId)
                : progress.GetSeasonObjectiveProgress(WeekKey(now) + ":" + step.ObjectiveId);
            if (current < step.Threshold)
            {
                return step;
            }
        }

        return null;
    }

    /// <summary>
    /// Advances the current step by the amounts the event carries for its
    /// category (a mob tap is also a plain tap, and its loot is also
    /// collected items - so a single tap moves the current step by whichever
    /// of those the step's category calls for).
    /// </summary>
    private static void Advance(ChallengeProgressVersion progress, long now, ChainStep step, bool daily, bool mob, bool chest, bool golden, int itemCount)
    {
        int amount = step.StepCategory switch
        {
            Category.Tap => 1,
            Category.Items => itemCount,
            Category.Mob => mob ? 1 : 0,
            Category.Chest => chest ? 1 : 0,
            Category.Golden => golden ? 1 : 0,
            _ => 0,
        };

        if (amount <= 0)
        {
            return;
        }

        if (daily)
        {
            progress.AddObjectiveProgress(now, step.ObjectiveId, amount);
        }
        else
        {
            progress.AddSeasonObjectiveProgress(now, WeekKey(now) + ":" + step.ObjectiveId, amount);
        }
    }

    /// <summary>
    /// Grants the rewards of every chain step the tap completed: a step
    /// whose objective reached its threshold and whose reward key (the day
    /// or the ISO week plus the step key) has not been redeemed yet hands
    /// out its rubies, experience and item.
    /// </summary>
    public static void AddCompletedChainRewards(
        EarthDB.Query query, string playerId, TokenClaims tokenClaims, ChallengeProgressVersion progress, Rewards rewards, long now)
    {
        string today = DateTimeOffset.FromUnixTimeMilliseconds(now).UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        string week = WeekKey(now);
        bool rewarded = false;
        tokenClaims.RedeemedChallengeRewardKeys ??= [];

        foreach (ChainStep step in DailySteps)
        {
            if (progress.GetObjectiveProgress(DailyObjectiveId(step)) >= step.Threshold
                && tokenClaims.RedeemedChallengeRewardKeys.Add($"{today}:{step.Key}"))
            {
                Grant(rewards, step);
                progress.ClaimedChallengeIds ??= [];
                progress.ClaimedChallengeIds.Add(step.Key);
                rewarded = true;
            }
        }

        foreach (ChainStep step in WeeklySteps)
        {
            if (progress.GetSeasonObjectiveProgress(WeeklyObjectiveId(step, now)) >= step.Threshold
                && tokenClaims.RedeemedChallengeRewardKeys.Add($"{week}:{step.Key}"))
            {
                Grant(rewards, step);
                progress.ClaimedChallengeIds ??= [];
                progress.ClaimedChallengeIds.Add(step.Key);
                rewarded = true;
            }
        }

        if (rewarded)
        {
            query.Update("tokenClaims", playerId, tokenClaims);
        }
    }

    private static void Grant(Rewards rewards, ChainStep step)
    {
        rewards.AddExperiencePoints(step.ExperiencePoints);
        if (step.Rubies > 0)
        {
            rewards.AddRubies(step.Rubies);
        }

        if (step.ItemId is not null && step.ItemCount > 0)
        {
            rewards.AddItem(step.ItemId, step.ItemCount);
        }
    }

    /// <summary>
    /// The chain steps as challenge records for the challenge listing: a
    /// step is Completed when its objective reached the threshold (or it was
    /// claimed), and every step after the first carries its predecessor as
    /// the prerequisite the client shows as the chain. The daily chain rides
    /// the daily objective bucket; the weekly chain the season bucket under
    /// per-ISO-week objective ids.
    /// </summary>
    internal static void AddChainRecords(
        Dictionary<string, object> challenges,
        Func<string, int> dailyProgress,
        Func<string, int> weeklyProgress,
        Func<string, bool> claimed,
        long now,
        string dailyEndTime,
        string weeklyEndTime,
        Func<ChainStep, int, bool, int, int, string?[], object> record)
    {
        string? previousKey = null;
        foreach ((ChainStep step, int index) in DailySteps.Select((step, index) => (step, index)))
        {
            int threshold = step.Threshold;
            int currentCount = Math.Min(dailyProgress(step.ObjectiveId), threshold);
            bool done = currentCount >= threshold || claimed(step.Key);
            if (done)
            {
                currentCount = threshold;
            }

            challenges[step.Key] = record(step, index + 1, done, currentCount, threshold, previousKey is null ? [] : [previousKey]);
            previousKey = step.Key;
        }

        previousKey = null;
        foreach ((ChainStep step, int index) in WeeklySteps.Select((step, index) => (step, index)))
        {
            int threshold = step.Threshold;
            int currentCount = Math.Min(weeklyProgress(WeekKey(now) + ":" + step.ObjectiveId), threshold);
            bool done = currentCount >= threshold || claimed(step.Key);
            if (done)
            {
                currentCount = threshold;
            }

            challenges[step.Key] = record(step, index + 1, done, currentCount, threshold, previousKey is null ? [] : [previousKey]);
            previousKey = step.Key;
        }
    }
}
