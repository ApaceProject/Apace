using System.Text.Json.Nodes;
using Apace.ApiServer.Controllers.EarthApi;
using Apace.ApiServer.Utils;
using Apace.Common;
using Apace.DB;
using Apace.DB.Models.Player;

namespace Apace.Tests;

public sealed class ChallengeChainsTests
{
    private const string PlayerId = "6bd8769afeba7d52";

    private static long At(string utc)
        => DateTimeOffset.Parse(utc, null, System.Globalization.DateTimeStyles.AssumeUniversal).ToUnixTimeMilliseconds();

    private static JsonObject List(ChallengeProgressVersion progress, long now)
    {
        progress.EnsureDate(now);
        string end = TimeFormatter.FormatTime(progress.GetSeasonEndsAt());
        var listing = ChallengesController.BuildChallengeListing(PlayerId, progress, new TokenClaims(), now, end, end);
        return JsonNode.Parse(Json.Serialize(listing.Challenges))!.AsObject();
    }

    private static void Tap(ChallengeProgressVersion progress, long now, string icon, int itemCount = 1, bool chest = false, bool golden = false)
    {
        bool mob = icon.Contains("cow", StringComparison.OrdinalIgnoreCase)
            || icon.Contains("sheep", StringComparison.OrdinalIgnoreCase)
            || icon.Contains("pig", StringComparison.OrdinalIgnoreCase)
            || icon.Contains("chicken", StringComparison.OrdinalIgnoreCase)
            || icon.StartsWith("genoa:goat", StringComparison.Ordinal)
            || icon.StartsWith("genoa:frog", StringComparison.Ordinal);
        bool isChest = chest || icon.Contains("chest", StringComparison.OrdinalIgnoreCase);
        bool isGolden = golden || icon.Contains("_golden_", StringComparison.Ordinal);
        ChallengeChains.RecordTap(progress, now, mob, isChest, isGolden, itemCount);
    }

    [Fact]
    public void TheDailyChainAdvancesItsStepsInOrder()
    {
        long now = At("2026-12-05T10:00:00Z");
        var progress = new ChallengeProgressVersion();

        // five taps finish step one, but the item step does not move yet
        for (int tap = 0; tap < 5; tap++)
        {
            Tap(progress, now, "genoa:cow_tappable_map", itemCount: 2);
        }

        Assert.Equal(5, progress.GetObjectiveProgress("chain-daily-taps"));
        Assert.Equal(0, progress.GetObjectiveProgress("chain-daily-items"));

        // a chestful of items walks the item step to its threshold of ten
        Tap(progress, now, "genoa:chest_tappable_map", itemCount: 10);
        Assert.Equal(10, progress.GetObjectiveProgress("chain-daily-items"));
        Assert.Equal(0, progress.GetObjectiveProgress("chain-daily-mobs"));

        // three mob taps close the chain
        for (int tap = 0; tap < 3; tap++)
        {
            Tap(progress, now, "genoa:goat_tappable_map");
        }

        Assert.Equal(3, progress.GetObjectiveProgress("chain-daily-mobs"));
    }

    [Fact]
    public void TheDailyChainResetsAtUtcMidnight()
    {
        long day = At("2026-12-05T10:00:00Z");
        var progress = new ChallengeProgressVersion();
        Tap(progress, day, "genoa:cow_tappable_map", itemCount: 3);

        long nextDay = At("2026-12-06T00:30:00Z");
        progress.EnsureDate(nextDay);
        Assert.Equal(0, progress.GetObjectiveProgress("chain-daily-taps"));
    }

    [Fact]
    public void TheWeeklyChainPersistsAcrossDaysAndStartsOverOnANewWeek()
    {
        long monday = At("2026-12-07T10:00:00Z");   // a Monday
        long tuesday = At("2026-12-08T10:00:00Z");
        long nextMonday = At("2026-12-14T10:00:00Z");
        var progress = new ChallengeProgressVersion();

        for (int tap = 0; tap < 10; tap++)
        {
            Tap(progress, monday, "genoa:cow_tappable_map");
        }

        // the weekly objective rides the season bucket: a day later the
        // progress is still there
        progress.EnsureDate(tuesday);
        Assert.Equal(10, progress.GetSeasonObjectiveProgress(ChallengeChains.WeekKey(tuesday) + ":chain-week-taps"));

        // the next Monday the key rolls over and the chain starts over
        progress.EnsureDate(nextMonday);
        Assert.Equal(0, progress.GetSeasonObjectiveProgress(ChallengeChains.WeekKey(nextMonday) + ":chain-week-taps"));
    }

    [Fact]
    public void TheGoldenTappableCountsItsOwnWeeklyStep()
    {
        long now = At("2026-12-05T10:00:00Z");
        var progress = new ChallengeProgressVersion();

        // walk the first three weekly steps so the golden step is current
        for (int tap = 0; tap < 15; tap++)
        {
            Tap(progress, now, "genoa:cow_tappable_map", itemCount: 4);
        }

        for (int tap = 0; tap < 10; tap++)
        {
            Tap(progress, now, "genoa:goat_tappable_map");
        }

        Tap(progress, now, "genoa:chest_tappable_map", itemCount: 35);
        Assert.Equal(0, progress.GetSeasonObjectiveProgress(ChallengeChains.WeekKey(now) + ":chain-week-golden"));

        // the golden step is current now - the golden tap lands
        Tap(progress, now, "genoa:cow_golden_tappable_map");
        Assert.Equal(1, progress.GetSeasonObjectiveProgress(ChallengeChains.WeekKey(now) + ":chain-week-golden"));
    }

    [Fact]
    public void TheChainStepsAreListedAsAChainWithPrerequisites()
    {
        long now = At("2026-12-05T10:00:00Z");
        var progress = new ChallengeProgressVersion();
        progress.EnsureDate(now);
        JsonObject challenges = List(progress, now);

        JsonNode daily = challenges["chain-daily-1"]!;
        Assert.Equal("daily-chain", daily["groupId"]!.GetValue<string>());
        Assert.Equal("Active", daily["state"]!.GetValue<string>());
        Assert.Empty(daily["prerequisiteIds"]!.AsArray());

        JsonNode daily2 = challenges["chain-daily-2"]!;
        JsonArray prerequisites = daily2["prerequisiteIds"]!.AsArray();
        Assert.Single(prerequisites);
        Assert.Equal("chain-daily-1", prerequisites[0]!.GetValue<string>());

        JsonNode weekly = challenges["chain-week-1"]!;
        Assert.Equal("weekly-chain", weekly["groupId"]!.GetValue<string>());
        Assert.Equal("Epic", weekly["rarity"]!.GetValue<string>());

        JsonNode weeklyFinale = challenges["chain-week-5"]!;
        Assert.Equal("chain-week-4", weeklyFinale["prerequisiteIds"]!.AsArray()[0]!.GetValue<string>());
        JsonNode finaleRewards = weeklyFinale["rewards"]!;
        Assert.NotNull(finaleRewards["inventory"]);
    }

    [Fact]
    public void CompletedChainStepsPayTheirRewardsOncePerDay()
    {
        long day = At("2026-12-05T10:00:00Z");
        var progress = new ChallengeProgressVersion();
        var claims = new TokenClaims();
        var rewards = new Apace.ApiServer.Utils.Rewards();
        var query = new EarthDB.Query(true);

        // five taps complete the first daily step
        for (int tap = 0; tap < 5; tap++)
        {
            Tap(progress, day, "genoa:cow_tappable_map");
        }

        ChallengeChains.AddCompletedChainRewards(query, PlayerId, claims, progress, rewards, day);
        Assert.Equal(2, rewards.ToApiResponse().Rubies);
        Assert.Equal(25, rewards.ToApiResponse().ExperiencePoints);

        // the second redeem of the same day does not double-pay
        var secondRewards = new Apace.ApiServer.Utils.Rewards();
        ChallengeChains.AddCompletedChainRewards(new EarthDB.Query(true), PlayerId, claims, progress, secondRewards, day);
        Assert.Equal(0, secondRewards.ToApiResponse().Rubies);
    }
}
