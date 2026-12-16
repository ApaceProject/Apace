using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Claims;
using System.Text;
using Apace.ApiServer.Exceptions;
using Apace.ApiServer.Types.Common;
using Apace.ApiServer.Utils;
using Apace.Common;
using Apace.Common.Utils;
using Apace.DB;
using Apace.DB.Models.Player;
using Apace.StaticData;
using DBRewards = Apace.DB.Models.Common.Rewards;
using Rewards = Apace.ApiServer.Types.Common.Rewards;

namespace Apace.ApiServer.Controllers.EarthApi;

[Authorize]
[ApiVersion("1.1")]
[Route("1/api/v{version:apiVersion}/player/challenges")]
internal sealed class ChallengesController : ControllerBase
{
    private const int DailyChallengeCount = 3;
    private const string DailyGroupId = "c1a1beef-0d01-4b1a-8d1e-000000000001";
    internal const string DailyBonusChallengeId = "c1a1beef-0d01-4b1a-8d1e-000000000002";
    private const string DailyLoginGroupId = "d4111000-0000-4000-8000-000000000000";
    internal const string DailyLoginParentId = "d4111000-0000-4000-8000-0000000000f0";
    /// <summary>
    /// The login parent card's reference id: one of the fourteen vanilla
    /// daily-challenge templates the 0.33 client carries baked-in names and
    /// icons for (the one the daily pool and the chains never use, so the
    /// parent never shares a title with a live card). The client resolves a
    /// challenge card's title ONLY from its baked templates - a custom UUID
    /// renders as unresolvable key gibberish ("challenge_jdjirkvnlalvjd"
    /// was the field report), and the parent card rode its own custom GUID.
    /// The sign-in day cards keep the client's own SignIn rendering (their
    /// baked day titles), so only the parent needed the template.
    /// </summary>
    private const string DailyLoginParentReferenceId = "2619913d-6504-4c74-9fc9-e03649a70efc";
    private const string TreasureHuntReferenceId = "2b64c950-f80b-4491-b81d-bf90cee88db1";
    private const string BestDefenseReferenceId = "06eb0e50-b18d-43e8-9aad-422203ffdf28";
    private const string ChopChopReferenceId = "bd9d3fd7-12ef-49e0-91fa-c971795f8e35";
    private const string MobReferenceId = "1d981b84-a03a-451d-82a6-9bfe0fc885fb";
    private const string TappablesReferenceId = "6b0655aa-cc63-4876-a1e1-afb319403c1c";
    private const string TappableChestReferenceId = "d5cbfe47-504a-4e8a-a7b8-481de901c20f";
    private const string LegacySeasonPersonaReward1Id = "00000000-0000-0000-0000-000000000001";
    private const string LegacySeasonPersonaReward2Id = "00000000-0000-0000-0000-000000000002";
    internal const string CommonAdventureCrystalId = "4f16a053-4929-263a-c91a-29663e29df76";
    internal const string ActiveSeasonId = "season_17";
    internal static readonly TimeSpan SeasonLength = TimeSpan.FromDays(14);

    internal const string TutorialChallengeId = "89bfc1fd-88a8-49aa-a9ed-bbb9bc0d2715";
    private const string FinalSeasonChallengeReferenceId = "1e4899f5-039e-48f0-a1cc-bd1bda871e96";
    internal const string DefaultActiveSeasonChallengeId = "b9b2dc74-31ec-443c-bbcf-84614278f83a";

    internal const int PlaceholderDailyLoginExperience = 25;

    internal const string MiningSpeedBoostId = "1b527574-8260-42f4-bd34-49d2cad6b91f";
    internal const string CoalBlockId = "00aaa165-3797-13f6-a8d1-6d5449316e15";
    internal const string UncommonAdventureCrystalId = "81a84b7e-928f-7157-254c-6543e90dbc59";
    /// <summary>The nether event's crystal (ContentInjector.ItemUuid("adventure_crystal_nether")) - the login day three hands it out.</summary>
    internal const string NetherCrystalId = "01ffa323-8f35-56c8-a9c6-f8bb88b44a88";
    internal const string StrengthBoostId = "b6bd9483-b995-413c-b9ba-447e4daf8e69";
    internal const string TappableRadiusBoostId = "234432db-03c6-46f3-85c6-289cc710ca90";
    internal const string HoardingBoostId = "bef8b1c2-54c6-4f69-a6c9-f1aa1ee18119";
    internal const string DiamondId = "408bb17b-da92-0cea-7496-ee01c6a542d7";

    private sealed record DailyLoginBonus(int Rubies, string ItemId, int Count);

    private static readonly DailyLoginBonus[] DailyLoginBonuses =
    [
        new(0, MiningSpeedBoostId, 1),
        new(0, CoalBlockId, 3),
        // login day three hands out the nether event's crystal instead of
        // the stock uncommon one - every player gets a shot at opening the
        // nether window once a week, and the common crystal still rides
        // along every login day
        new(0, NetherCrystalId, 1),
        new(0, StrengthBoostId, 1),
        new(0, TappableRadiusBoostId, 1),
        new(0, HoardingBoostId, 1),
        new(25, DiamondId, 3),
    ];

    internal static readonly string[] DailyLoginChallengeIds =
    [
        "d4111000-0000-4000-8000-000000000001",
        "d4111000-0000-4000-8000-000000000002",
        "d4111000-0000-4000-8000-000000000003",
        "d4111000-0000-4000-8000-000000000004",
        "d4111000-0000-4000-8000-000000000005",
        "d4111000-0000-4000-8000-000000000006",
        "d4111000-0000-4000-8000-000000000007",
    ];

    private sealed record ChallengeRecord(
        string ReferenceId,
        string? ParentId,
        string GroupId,
        string Duration,
        string Type,
        string Category,
        string? Rarity,
        int Order,
        string EndTimeUtc,
        string State,
        bool IsComplete,
        int PercentComplete,
        int CurrentCount,
        int TotalThreshold,
        string[] PrerequisiteIds,
        string PrerequisiteLogicalCondition,
        Rewards Rewards,
        object ClientProperties
    );

    private sealed record DailyChallengeDefinition(
        string Key,
        string ReferenceId,
        int Threshold = 1
    );

    private static readonly DailyChallengeDefinition[] DailyChallengePool =
    [
        new("2b64c950-9b12-4ef3-99a0-cd59c9e1c8d4", TreasureHuntReferenceId, 3),
        new("06eb0e50-05e7-49c7-9dfc-cf97bd94f377", BestDefenseReferenceId, 5),
        new("bd9d3fd7-bb4f-4ef8-aa6e-dfe5368fd1d1", ChopChopReferenceId, 3),
        new("14e99996-0b42-4d2d-ad84-4ff279827ea6", "14e99996-0b42-4d2d-ad84-4ff279827ea6", 3),
        new("170b8a07-e781-4509-8de9-ddcc0beb88ba", "170b8a07-e781-4509-8de9-ddcc0beb88ba", 3),
        new("1d981b84-a03a-451d-82a6-9bfe0fc885fb", "1d981b84-a03a-451d-82a6-9bfe0fc885fb", 5),
        new("2425a33a-8c73-48d9-9de9-2f11d66c8016", "2425a33a-8c73-48d9-9de9-2f11d66c8016", 5),
        new("252bb18b-5a96-4ac5-bca0-45c1a0d51269", "252bb18b-5a96-4ac5-bca0-45c1a0d51269", 4),
        new("61e55110-e206-4752-95a3-aeb2b98ad6ad", "61e55110-e206-4752-95a3-aeb2b98ad6ad", 5),
        new("6b0655aa-cc63-4876-a1e1-afb319403c1c", "6b0655aa-cc63-4876-a1e1-afb319403c1c", 5),
        new("6d01c0d0-2ac9-4549-be82-acd7f5631950", "6d01c0d0-2ac9-4549-be82-acd7f5631950", 5),
        new("d5cbfe47-504a-4e8a-a7b8-481de901c20f", "d5cbfe47-504a-4e8a-a7b8-481de901c20f", 3),
        new("e7b9715a-6c27-4708-bab6-ca4c80397625", "e7b9715a-6c27-4708-bab6-ca4c80397625", 3),
    ];

    internal static IEnumerable<string> DailyChallengeKeys => DailyChallengePool.Select(challenge => challenge.Key);

    private static readonly DailyChallengeDefinition[] ContinuousChallengePool =
    [
        new("b8fa3840-43f2-4c87-9d69-f51d77a1a001", TappablesReferenceId, 10),
        new("b8fa3840-43f2-4c87-9d69-f51d77a1a002", TappableChestReferenceId, 3),
        new("b8fa3840-43f2-4c87-9d69-f51d77a1a003", MobReferenceId, 5),
    ];

    internal static IEnumerable<string> ContinuousChallengeKeys => ContinuousChallengePool.Select(challenge => challenge.Key);

    internal static IEnumerable<string> TimedSeasonListChallengeIds()
        => (Json.Deserialize<Dictionary<string, ChallengeRecord>>(Season17Challenges.Json) ?? [])
            .Where(entry => entry.Value.Duration == "PersonalTimed")
            .Select(entry => entry.Key);

    internal static IEnumerable<string> SeasonChallengeIds()
        => (Json.Deserialize<Dictionary<string, ChallengeRecord>>(Season17Challenges.Json) ?? [])
            .Where(entry => IsSeasonChallenge(entry.Value))
            .Select(entry => entry.Key);

    internal static async Task<ChallengeProgressVersion> LoadProgressAsync(string playerId, long now, CancellationToken cancellationToken)
    {
        EarthDB.Results results = await new EarthDB.Query(false)
            .Get("challenges", playerId, typeof(ChallengeProgressVersion))
            .ExecuteAsync(Program.DB, cancellationToken);

        ChallengeProgressVersion progress = results.Get<ChallengeProgressVersion>("challenges");
        long seasonStartBefore = progress.SeasonStartedAt;
        progress.EnsureDate(now);
        await SaveIfSeasonChangedAsync(playerId, progress, seasonStartBefore, cancellationToken);
        return progress;
    }

    internal static async Task SaveIfSeasonChangedAsync(string playerId, ChallengeProgressVersion progress, long seasonStartBefore, CancellationToken cancellationToken)
    {
        if (progress.SeasonStartedAt == seasonStartBefore)
        {
            return;
        }

        await new EarthDB.Query(true)
            .Update("challenges", playerId, progress)
            .ExecuteAsync(Program.DB, cancellationToken);
    }

    private static DailyChallengeDefinition[] OrderedDailyChallenges(string playerId, string dailyDateUtc)
        => [.. DailyChallengePool
            .OrderBy(challenge => StableSortKey($"{playerId}:{dailyDateUtc}:{challenge.ReferenceId}"))
        ];

    private static DailyChallengeDefinition[] SelectDailyChallenges(string playerId, string dailyDateUtc)
    {
        DailyChallengeDefinition[] orderedChallenges = OrderedDailyChallenges(playerId, dailyDateUtc);
        if (!DateTime.TryParseExact(dailyDateUtc, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTime dailyDate))
        {
            return [.. orderedChallenges.Take(DailyChallengeCount)];
        }

        string yesterday = dailyDate.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        HashSet<string> yesterdayKeys = [.. OrderedDailyChallenges(playerId, yesterday)
            .Take(DailyChallengeCount)
            .Select(challenge => challenge.Key)];

        DailyChallengeDefinition[] freshChallenges = [.. orderedChallenges
            .Where(challenge => !yesterdayKeys.Contains(challenge.Key))
            .Take(DailyChallengeCount)];

        return freshChallenges.Length == DailyChallengeCount
            ? freshChallenges
            : [.. freshChallenges.Concat(orderedChallenges
                .Where(challenge => !freshChallenges.Any(freshChallenge => freshChallenge.Key == challenge.Key))
                .Take(DailyChallengeCount - freshChallenges.Length))];
    }

    private static ulong StableSortKey(string value)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return BitConverter.ToUInt64(hash, 0);
    }

    internal sealed record ChallengeListing(Dictionary<string, object> Challenges, string ActiveChallengeId, string ActiveSeasonChallengeId);

    internal static long EndOfUtcDay(DateTimeOffset now)
        => new DateTimeOffset(now.UtcDateTime.Date.AddDays(1), TimeSpan.Zero).ToUnixTimeMilliseconds();

    /// <summary>The end of the ISO week a timestamp sits in (next Monday, UTC midnight).</summary>
    internal static long EndOfIsoWeek(long timestamp)
    {
        DateTime date = DateTimeOffset.FromUnixTimeMilliseconds(timestamp).UtcDateTime.Date;
        int daysUntilMonday = ((int)DayOfWeek.Monday - (int)date.DayOfWeek + 7) % 7;
        if (daysUntilMonday == 0)
        {
            daysUntilMonday = 7;
        }

        return new DateTimeOffset(date.AddDays(daysUntilMonday), TimeSpan.Zero).ToUnixTimeMilliseconds();
    }

    internal static ChallengeListing BuildChallengeListing(string playerId, ChallengeProgressVersion progress, TokenClaims tokenClaims, long now, string dailyEndTime, string seasonEndTime, OobeTokens.TutorialChallengeEntry? tutorialChallenge = null)
    {
        DailyChallengeDefinition[] dailyChallenges = SelectDailyChallenges(playerId, progress.DailyDateUtc!);

        string activeSeasonChallengeId = SelectActiveSeasonChallengeId(progress, progress.ActiveSeasonChallengeId);

        Dictionary<string, object> challenges = BuildSeasonChallenges(seasonEndTime, dailyEndTime, progress, activeSeasonChallengeId);
        AddDailyLoginChallenges(challenges, dailyEndTime, tokenClaims, now);
        AddTutorialChallenge(challenges, dailyEndTime, tokenClaims, tutorialChallenge);

        // the wave-3.5 challenge chains: the three-step daily and the
        // five-step weekly with the golden step and the crystal finale
        string weeklyEndTime = TimeFormatter.FormatTime(EndOfIsoWeek(now));
        ChallengeChains.AddChainRecords(
            challenges,
            progress.GetObjectiveProgress,
            progress.GetSeasonObjectiveProgress,
            key => progress.ClaimedChallengeIds?.Contains(key) == true,
            now,
            dailyEndTime,
            weeklyEndTime,
            (step, order, done, currentCount, threshold, prerequisites) => new ChallengeRecord(
                // the reference id is one of the client's own challenge
                // templates (the vanilla daily-challenge UUIDs): the 0.33
                // client resolves the name and icon from its baked data, so
                // the chain card shows a real title - a custom UUID has no
                // client-side template and the card renders as key gibberish
                step.ReferenceId,
                null,
                step.Daily ? ChallengeChains.DailyChainGroupId : ChallengeChains.WeeklyChainGroupId,
                "PersonalTimed",
                "Regular",
                "retention",
                step.Daily ? "Common" : "Epic",
                order,
                step.Daily ? dailyEndTime : weeklyEndTime,
                done ? "Completed" : "Active",
                done,
                currentCount * 100 / threshold,
                currentCount,
                threshold,
                prerequisites,
                "And",
                new Types.Common.Rewards(
                    step.Rubies,
                    step.ExperiencePoints,
                    null,
                    step.ItemId is null ? [] : [new Types.Common.Rewards.Item(step.ItemId, step.ItemCount)],
                    [], [], [], []),
                new object()));
        for (int index = 0; index < dailyChallenges.Length; index++)
        {
            DailyChallengeDefinition challenge = dailyChallenges[index];
            int threshold = challenge.Threshold;
            int currentCount = Math.Min(progress.GetObjectiveProgress(challenge.ReferenceId), threshold);
            bool isComplete = currentCount >= threshold;
            bool isClaimed = progress.ClaimedChallengeIds?.Contains(challenge.Key) == true;
            bool done = isComplete || isClaimed;
            if (done)
            {
                currentCount = threshold;
            }

            challenges[challenge.Key] = new ChallengeRecord(
                challenge.ReferenceId,
                null,
                DailyGroupId,
                "PersonalTimed",
                "Regular",
                "retention",
                "Common",
                index + 1,
                dailyEndTime,
                done ? "Completed" : "Active",
                done,
                currentCount * 100 / threshold,
                currentCount,
                threshold,
                [],
                "And",
                new Rewards(0, 10, null, [], [], [], [], []),
                new object()
            );
        }

        for (int index = 0; index < ContinuousChallengePool.Length; index++)
        {
            DailyChallengeDefinition challenge = ContinuousChallengePool[index];
            if (progress.RemovedContinuousChallengeIds?.Contains(challenge.Key) == true)
            {
                continue;
            }

            int threshold = challenge.Threshold;
            int currentCount = Math.Min(progress.GetObjectiveProgress(challenge.ReferenceId), threshold);
            bool done = currentCount >= threshold || progress.ClaimedChallengeIds?.Contains(challenge.Key) == true;
            if (done)
            {
                currentCount = threshold;
            }

            challenges[challenge.Key] = new ChallengeRecord(
                challenge.ReferenceId,
                null,
                challenge.Key,
                "PersonalContinuous",
                "Regular",
                "retention",
                "Common",
                index + 1,
                dailyEndTime,
                done ? "Completed" : "Active",
                done,
                currentCount * 100 / threshold,
                currentCount,
                threshold,
                [],
                "And",
                new Rewards(0, 10, null, [], [], [], [], []),
                new object()
            );
        }

        string activeChallengeId = ContinuousChallengePool
            .FirstOrDefault(challenge =>
                progress.GetObjectiveProgress(challenge.ReferenceId) < challenge.Threshold &&
                progress.RemovedContinuousChallengeIds?.Contains(challenge.Key) != true &&
                progress.ClaimedChallengeIds?.Contains(challenge.Key) != true)
            ?.Key ?? DailyGroupId;

        return new ChallengeListing(challenges, activeChallengeId, activeSeasonChallengeId);
    }

    [HttpGet]
    public async Task<Results<ContentHttpResult, BadRequest>> Get(CancellationToken cancellationToken)
    {
        string? playerId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(playerId))
        {
            return TypedResults.BadRequest();
        }

        long endOfToday = EndOfUtcDay(DateTimeOffset.UtcNow);
        string dailyEndTime = TimeFormatter.FormatTime(endOfToday);
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        // keeps today's daily login token alive so the sign-in challenges can be claimed from this list
        await TokenUtils.EnsureDailyLoginToken(playerId, cancellationToken);

        ChallengeProgressVersion progress;
        TokenClaims tokenClaims;
        try
        {
            EarthDB.Results results = await new EarthDB.Query(false)
                .Get("challenges", playerId, typeof(ChallengeProgressVersion))
                .Get("tokenClaims", playerId, typeof(TokenClaims))
                .ExecuteAsync(Program.DB, cancellationToken);

            progress = results.Get<ChallengeProgressVersion>("challenges");
            long seasonStartBefore = progress.SeasonStartedAt;
            progress.EnsureDate(now);
            await SaveIfSeasonChangedAsync(playerId, progress, seasonStartBefore, cancellationToken);
            tokenClaims = results.Get<TokenClaims>("tokenClaims");
        }
        catch (EarthDB.DatabaseException ex)
        {
            throw new ServerErrorException(ex);
        }

        string seasonEndTime = TimeFormatter.FormatTime(progress.GetSeasonEndsAt());

        Response.Headers.CacheControl = "no-store";
        Response.Headers.ETag = $"\"challenges-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}\"";

        ChallengeListing listing = BuildChallengeListing(playerId, progress, tokenClaims, now, dailyEndTime, seasonEndTime, Program.staticData.OobeTokens.TutorialChallenge);

        string resp = Json.Serialize(new EarthApiResponse(new Dictionary<string, object>()
        {
            { "challenges", listing.Challenges },
            { "activeChallengeId", listing.ActiveChallengeId },
            { "activeSeasonChallenge", listing.ActiveSeasonChallengeId },
            { "activeSeasonId", ActiveSeasonId },
        }));
        return TypedResults.Content(resp, "application/json");
    }

    internal static bool ShowsTutorialChallenge(TokenClaims tokenClaims)
        => tokenClaims.OobeVersion > 0 &&
            !tokenClaims.OobeSkipped &&
            !tokenClaims.OobeChallengeClaimed &&
            (!tokenClaims.OobeRedeemed.Contains(ClientTokenTypes.OobeComplete) || TutorialChallengeComplete(tokenClaims));

    internal static bool TutorialChallengeComplete(TokenClaims tokenClaims)
        => tokenClaims.OobeChallengeCompletedAtUtc is not null;

    internal static Rewards TutorialChallengeRewards()
        => new(0, 50, null, [], [], [], [], []);

    private static void AddTutorialChallenge(Dictionary<string, object> challenges, string endTimeUtc, TokenClaims tokenClaims, OobeTokens.TutorialChallengeEntry? fields)
    {
        if (!ShowsTutorialChallenge(tokenClaims))
        {
            return;
        }

        bool complete = TutorialChallengeComplete(tokenClaims);
        challenges[TutorialChallengeId] = new ChallengeRecord(
            TutorialChallengeId,
            null,
            TutorialChallengeId,
            fields?.Duration ?? "OOBE",
            fields?.Type ?? "Regular",
            fields?.Category ?? "oobe",
            fields?.Rarity ?? "Common",
            0,
            endTimeUtc,
            complete ? "Completed" : "Active",
            complete,
            complete ? 100 : 0,
            complete ? 1 : 0,
            1,
            [],
            "And",
            TutorialChallengeRewards(),
            new object());
    }

    private static void AddDailyLoginChallenges(Dictionary<string, object> challenges, string endTimeUtc, TokenClaims tokenClaims, long now)
    {
        string today = DateTimeOffset.FromUnixTimeMilliseconds(now).UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        int currentDay = TokenUtils.GetDailyLoginCycleDay(tokenClaims, today);
        challenges[DailyLoginParentId] = new ChallengeRecord(
            DailyLoginParentReferenceId,
            null,
            DailyLoginGroupId,
            "SignIn",
            "Regular",
            "retention",
            "common",
            0,
            endTimeUtc,
            "Active",
            false,
            0,
            0,
            1,
            [],
            "And",
            new Utils.Rewards().ToApiResponse(),
            new Dictionary<string, object>());

        for (int index = 0; index < DailyLoginChallengeIds.Length; index++)
        {
            int day = index + 1;
            bool reached = day <= currentDay;
            Rewards rewards = Utils.Rewards.FromDBRewardsModel(DailyLoginRewards(day)).ToApiResponse();

            challenges[DailyLoginChallengeIds[index]] = new ChallengeRecord(
                DailyLoginChallengeIds[index],
                DailyLoginParentId,
                DailyLoginGroupId,
                "SignIn",
                "Regular",
                "retention",
                "common",
                day,
                endTimeUtc,
                reached ? "Completed" : "Locked",
                reached,
                reached ? 100 : 0,
                reached ? 1 : 0,
                1,
                index == 0 ? [] : [DailyLoginChallengeIds[index - 1]],
                "And",
                rewards,
                new Dictionary<string, object>
                {
                    ["day"] = day,
                    ["isFinalReward"] = day == 7,
                });
        }
    }

    internal static bool TryGetDailyLoginDay(string challengeId, out int day)
    {
        int index = Array.IndexOf(DailyLoginChallengeIds, challengeId);
        day = index + 1;
        return index >= 0;
    }

    internal static DBRewards DailyLoginRewards(int day)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(day, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(day, DailyLoginBonuses.Length);

        DailyLoginBonus bonus = DailyLoginBonuses[day - 1];
        var items = new Dictionary<string, int?>
        {
            [bonus.ItemId] = bonus.Count,
            [CommonAdventureCrystalId] = 1
        };

        return new(bonus.Rubies, PlaceholderDailyLoginExperience, null, items, [], []);
    }

    internal static DBRewards DailyLoginGift()
        => new(0, 0, null, new Dictionary<string, int?> { [CommonAdventureCrystalId] = 1 }, [], []);

    private static Dictionary<string, object> BuildSeasonChallenges(string seasonEndTime, string dailyEndTime, ChallengeProgressVersion progress, string activeSeasonChallengeId)
    {
        var templates = Json.Deserialize<Dictionary<string, ChallengeRecord>>(Season17Challenges.Json) ?? [];
        HashSet<string> unlocked = ComputeSeasonGraph(templates, progress).Unlocked;
        return templates.ToDictionary(
            entry => entry.Key,
            entry => (object)ApplyProgress(entry.Key, entry.Value with { EndTimeUtc = entry.Value.Duration == "PersonalTimed" ? dailyEndTime : seasonEndTime }, progress, activeSeasonChallengeId, unlocked));
    }

    private static ChallengeRecord ApplyProgress(string challengeId, ChallengeRecord challenge, ChallengeProgressVersion progress, string activeSeasonChallengeId, HashSet<string> unlocked)
    {
        int objectiveCount = challenge.ReferenceId == FinalSeasonChallengeReferenceId
            ? Math.Max(1, challenge.TotalThreshold)
            : GetChallengeProgress(challengeId, challenge, progress);
        bool isClaimed = progress.ClaimedChallengeIds?.Contains(challengeId) == true;
        if (challenge.IsComplete)
        {
            return challenge with { State = isClaimed ? "Completed" : challenge.State };
        }

        if (IsSeasonChallenge(challenge) && !isClaimed && !unlocked.Contains(challengeId))
        {
            return challenge;
        }

        int threshold = Math.Max(1, challenge.TotalThreshold);
        int currentCount = isClaimed ? threshold : Math.Min(objectiveCount, threshold);
        bool isComplete = currentCount >= threshold;
        string state = isComplete ? "Completed" : challenge.State == "Locked" || challengeId == activeSeasonChallengeId ? "Active" : challenge.State;

        return challenge with
        {
            State = state,
            IsComplete = isComplete,
            PercentComplete = currentCount * 100 / threshold,
            CurrentCount = currentCount,
        };
    }

    private static bool IsSeasonChallenge(ChallengeRecord challenge)
        => challenge.Duration == "Season" && challenge.Category == ActiveSeasonId;

    internal static (bool IsSeason, bool Unlocked, bool Complete) GetSeasonChallengeStatus(ChallengeProgressVersion progress, string challengeId)
    {
        var templates = Json.Deserialize<Dictionary<string, ChallengeRecord>>(Season17Challenges.Json) ?? [];
        if (!templates.TryGetValue(challengeId, out ChallengeRecord? challenge) || !IsSeasonChallenge(challenge))
        {
            return (false, false, false);
        }

        HashSet<string> unlocked = ComputeSeasonGraph(templates, progress).Unlocked;
        return (true, unlocked.Contains(challengeId), IsComplete(challengeId, challenge, progress));
    }

    private static (HashSet<string> Unlocked, HashSet<string> Done) ComputeSeasonGraph(Dictionary<string, ChallengeRecord> templates, ChallengeProgressVersion progress)
    {
        HashSet<string> unlocked = [];
        HashSet<string> done = [];

        foreach (var (challengeId, challenge) in templates)
        {
            if (IsSeasonChallenge(challenge) && challenge.State != "Locked")
            {
                unlocked.Add(challengeId);
            }
        }

        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var (challengeId, challenge) in templates)
            {
                if (!IsSeasonChallenge(challenge))
                {
                    continue;
                }

                if (!done.Contains(challengeId) &&
                    unlocked.Contains(challengeId) &&
                    (progress.ClaimedChallengeIds?.Contains(challengeId) == true || IsComplete(challengeId, challenge, progress)))
                {
                    done.Add(challengeId);
                    changed = true;
                }

                if (!unlocked.Contains(challengeId))
                {
                    bool met = challenge.PrerequisiteIds.Length == 0 ||
                        (challenge.PrerequisiteLogicalCondition == "Or"
                            ? challenge.PrerequisiteIds.Any(done.Contains)
                            : challenge.PrerequisiteIds.All(done.Contains));
                    if (met)
                    {
                        unlocked.Add(challengeId);
                        changed = true;
                    }
                }
            }
        }

        return (unlocked, done);
    }

    internal static string SelectActiveSeasonChallengeId(ChallengeProgressVersion progress, string? requestedChallengeId = null)
    {
        var templates = Json.Deserialize<Dictionary<string, ChallengeRecord>>(Season17Challenges.Json) ?? [];
        string preferredChallengeId = string.IsNullOrWhiteSpace(requestedChallengeId)
            ? DefaultActiveSeasonChallengeId
            : requestedChallengeId;

        HashSet<string> unlocked = ComputeSeasonGraph(templates, progress).Unlocked;

        if (templates.ContainsKey(preferredChallengeId) &&
            progress.ClaimedChallengeIds?.Contains(preferredChallengeId) != true &&
            (preferredChallengeId == DefaultActiveSeasonChallengeId || unlocked.Contains(preferredChallengeId)))
        {
            return preferredChallengeId;
        }

        int preferredOrder = templates.TryGetValue(preferredChallengeId, out ChallengeRecord? preferred)
            ? preferred.Order
            : -1;
        string? nextChallengeId = templates
            .Where(entry => IsSelectableActiveSeasonChallenge(entry.Key, entry.Value, unlocked, progress))
            .OrderBy(entry => entry.Value.Order <= preferredOrder ? 1 : 0)
            .ThenBy(entry => entry.Value.Order)
            .Select(entry => entry.Key)
            .FirstOrDefault();

        return nextChallengeId ?? DefaultActiveSeasonChallengeId;
    }

    private static bool IsSelectableActiveSeasonChallenge(
        string challengeId,
        ChallengeRecord challenge,
        HashSet<string> unlocked,
        ChallengeProgressVersion progress)
        => IsSeasonChallenge(challenge) &&
            challengeId != challenge.GroupId &&
            progress.ClaimedChallengeIds?.Contains(challengeId) != true &&
            unlocked.Contains(challengeId);

    private const string HostileGoldPickaxeChallengeId = "caec4847-19e2-40ae-b573-16249b9711a1";
    private const string SuperPrizesChallengeId = "971864f1-a56c-4004-a2c3-4eb2039690e4";

    private static int GetChallengeProgress(string challengeId, ChallengeRecord challenge, ChallengeProgressVersion progress)
    {
        if (!IsSeasonChallenge(challenge))
        {
            return progress.GetObjectiveProgress(challenge.ReferenceId);
        }

        int count = progress.GetSeasonChallengeProgress(challengeId);
        return challengeId == SuperPrizesChallengeId && progress.ClaimedChallengeIds?.Contains(HostileGoldPickaxeChallengeId) == true
            ? Math.Max(count, 1)
            : count;
    }

    private static bool IsComplete(string challengeId, ChallengeRecord challenge, ChallengeProgressVersion progress)
    {
        if (challenge.IsComplete || challenge.ReferenceId == FinalSeasonChallengeReferenceId)
        {
            return true;
        }

        int threshold = Math.Max(1, challenge.TotalThreshold);
        return GetChallengeProgress(challengeId, challenge, progress) >= threshold;
    }

    internal static (string ReferenceId, string Duration, int Order, bool IsFinalSeasonChallenge)? GetActivityLogChallengeInfo(string? challengeId)
    {
        if (string.IsNullOrWhiteSpace(challengeId))
        {
            return null;
        }

        int signInIndex = Array.IndexOf(DailyLoginChallengeIds, challengeId);
        if (signInIndex >= 0)
        {
            return (challengeId, "SignIn", signInIndex + 1, false);
        }

        DailyChallengeDefinition? daily = DailyChallengePool.FirstOrDefault(challenge => challenge.Key == challengeId);
        if (daily is not null)
        {
            return (daily.ReferenceId, "PersonalTimed", 0, false);
        }

        DailyChallengeDefinition? continuous = ContinuousChallengePool.FirstOrDefault(challenge => challenge.Key == challengeId);
        if (continuous is not null)
        {
            return (continuous.ReferenceId, "PersonalContinuous", 0, false);
        }

        var templates = Json.Deserialize<Dictionary<string, ChallengeRecord>>(Season17Challenges.Json) ?? [];
        return templates.TryGetValue(challengeId, out ChallengeRecord? challenge)
            ? (challenge.ReferenceId, challenge.Duration, challenge.Order, challenge.ReferenceId == FinalSeasonChallengeReferenceId)
            : null;
    }

    internal static string? GetSeasonChallengeReferenceId(string? challengeId)
    {
        if (string.IsNullOrWhiteSpace(challengeId))
        {
            return null;
        }

        var templates = Json.Deserialize<Dictionary<string, ChallengeRecord>>(Season17Challenges.Json) ?? [];
        return templates.TryGetValue(challengeId, out ChallengeRecord? challenge)
            ? challenge.ReferenceId
            : null;
    }

    internal static Rewards? GetSeasonChallengeRewards(string? challengeId)
    {
        if (string.IsNullOrWhiteSpace(challengeId))
        {
            return null;
        }

        if (challengeId == TutorialChallengeId)
        {
            return TutorialChallengeRewards();
        }

        if (challengeId == DailyGroupId)
        {
            return new Rewards(0, 25, null, [new Rewards.Item(CommonAdventureCrystalId, 1)], [], [], [], []);
        }

        if (DailyChallengePool.Any(challenge => challenge.Key == challengeId))
        {
            return new Rewards(0, 10, null, [], [], [], [], []);
        }

        if (ContinuousChallengePool.Any(challenge => challenge.Key == challengeId))
        {
            return new Rewards(0, 10, null, [], [], [], [], []);
        }

        var templates = Json.Deserialize<Dictionary<string, ChallengeRecord>>(Season17Challenges.Json) ?? [];
        return templates.TryGetValue(challengeId, out ChallengeRecord? challenge)
            ? challenge.Rewards
            : null;
    }

    internal static int GetSeasonChallengeThreshold(string? challengeId)
    {
        if (string.IsNullOrWhiteSpace(challengeId))
        {
            return 1;
        }

        var templates = Json.Deserialize<Dictionary<string, ChallengeRecord>>(Season17Challenges.Json) ?? [];
        return templates.TryGetValue(challengeId, out ChallengeRecord? challenge)
            ? Math.Max(1, challenge.TotalThreshold)
            : 1;
    }



    [HttpPost]
    public Task<Results<ContentHttpResult, BadRequest>> Post(CancellationToken cancellationToken)
        => Get(cancellationToken);
}
