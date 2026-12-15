using Serilog;
using Apace.ApiServer.Controllers.EarthApi;
using Apace.Common.Utils;
using Apace.DB;
using Apace.DB.Models.Player;

namespace Apace.ApiServer.Utils;

internal static class ChallengeEvents
{
    private const string AdventuresChallengeId = "ad8ee327-9cbc-45ec-b92c-489a98fdfda4";
    private const string AdventuresReferenceId = "c5ca8220-d28c-482f-bcb8-856393cdef0b";
    private const int AdventuresThreshold = 2;
    private const string PlaceAnimalsChallengeId = "341b47c2-62f4-45b3-b126-a065c9ddedd7";
    private const string PlaceAnimalsReferenceId = "0fe32f24-7132-47e4-b067-e836657502c7";
    private const int PlaceAnimalsThreshold = 2;
    private const string SpiderChallengeId = "8d81e197-1767-46ee-970e-1eda90c8065d";
    private const string SpiderReferenceId = "40ff2fe2-f6ec-4f26-808f-884017064a73";
    private const string SaplingsChallengeId = "57850a23-b7fe-4745-b1f2-901125804aa4";
    private const string SaplingsReferenceId = "ee0facb4-b181-41d0-9041-156970abb4de";
    private const string LeavesChallengeId = "ad8ee327-9cbc-45ec-b92c-489a98fdfda4";
    private const string LeavesReferenceId = "c5ca8220-d28c-482f-bcb8-856393cdef0b";
    private const string OakLogsChallengeId = "af0ce4d5-06b6-43b2-b996-d4daf5f7723d";
    private const string OakLogsReferenceId = "6dfbd55f-a90a-4e90-aa07-001a95212b64";
    private const string PlaceUncommonMobChallengeId = "f3191ef5-b54d-4f42-92c5-3eb12f73424d";
    private const string PlaceUncommonMobReferenceId = "5ea707e4-7ec6-4676-8599-7c7f61f6254c";
    private const string HostileGoldPickaxeChallengeId = "caec4847-19e2-40ae-b573-16249b9711a1";
    private const string HostileGoldPickaxeReferenceId = "e6702081-beba-4986-b8f0-548f55a93d50";
    private const string SuperPrizesChallengeId = "971864f1-a56c-4004-a2c3-4eb2039690e4";
    private const string SuperPrizesReferenceId = "ac7277b4-8c7a-4577-8c08-148726a8c02d";
    private const string TerracottaChallengeId = "2b241c56-362d-4508-bd31-809250149f9b";
    private const string TerracottaReferenceId = "32802868-e10c-4258-86c7-3d334478cf44";
    private const string GoldOreChallengeId = "0b5629e3-2c15-4c1a-afa7-c35d63db3fde";
    private const string GoldOreReferenceId = "ff7bec0c-c576-46c4-a7fd-33eaaeb2a2d2";
    private const string PlaceThreeMobsChallengeId = "38a2a012-def8-4a5b-9eb7-1e372757410f";
    private const string PlaceThreeMobsReferenceId = "872fe67f-5057-4ae1-82af-8997debf4217";
    private const string HostileTntChallengeId = "649d1b82-f5c8-4084-be8b-e99cdcf37a21";
    private const string HostileTntReferenceId = "110b0f6a-49db-4e57-bc16-c8269fe72b68";
    private const string PlaceSquidsChallengeId = "547ab9d5-3210-478f-8331-d2a1e71f0eea";
    private const string PlaceSquidsReferenceId = "b1ec3dff-d433-42df-8488-246e6559fd6d";
    private const string SalmonChallengeId = "01d5da25-3690-48ef-b193-0eddc42a4fc4";
    private const string SalmonReferenceId = "a8315846-74fc-4393-bb87-1b695300ea99";
    private const string CreeperFlintChallengeId = "b9b2dc74-31ec-443c-bbcf-84614278f83a";
    private const string CreeperFlintReferenceId = "3302d408-e8ee-4a15-8e28-61d204d5ec11";
    private const string DarkOakSlabChallengeId = "a8aae94f-6b50-47fd-a9db-23bdce408ddc";
    private const string DarkOakSlabReferenceId = "68b75169-9e41-4895-91e0-99ae3611681d";
    private const string PlaceRareMobsChallengeId = "78957d96-5bd9-425e-9e31-abdf9ed58ee0";
    private const string PlaceRareMobsReferenceId = "3a91c3ce-dd27-4dc9-bcea-a7ccbb390436";
    private const string SpiderKillsChallengeId = "30330af0-c67c-4df8-82f8-fe394319dd6d";
    private const string SpiderKillsReferenceId = "5421e0ae-b851-450a-8846-c7f4f073f6e2";
    private const string RareChestChallengeId = "ee34d4f5-acb4-4ced-9989-6557d3acb12f";
    private const string RareChestReferenceId = "48a8ae9d-d4c0-4f6f-8365-c83db676cbdd";

    private static readonly string[] TerracottaColors = ["white", "orange", "magenta", "light_blue", "yellow", "lime", "pink", "gray", "light_gray", "cyan", "purple", "blue", "brown", "green", "red", "black"];

    private static readonly Dictionary<string, string> TerracottaItemEvents = new()
    {
        ["8130deac-949a-4016-f7f2-e5dad0df7018"] = "glazed_terracotta_black",
        ["ab5e5e1e-1b73-9ba0-0e6b-2d5051585e69"] = "glazed_terracotta_blue",
        ["595660a4-85b5-ac91-45be-ded273457fe4"] = "glazed_terracotta_brown",
        ["cc92a51e-e8a0-b0b8-d81d-3dbc7f25a8e8"] = "glazed_terracotta_cyan",
        ["f00bc1de-33b7-9420-6638-8c6753f71643"] = "glazed_terracotta_gray",
        ["706e6a56-816f-5b91-d7f9-efbf17455cb9"] = "glazed_terracotta_green",
        ["32932f8e-56cb-9a0d-8c52-6c91b254068a"] = "glazed_terracotta_light_blue",
        ["b6c38658-3dd1-5e14-1ffd-956c4bb4348b"] = "glazed_terracotta_lime",
        ["aa27137d-eb9f-473b-290e-2b8467add1c4"] = "glazed_terracotta_magenta",
        ["7411f28b-5ea9-ce1e-46d4-e1f31ec4b0fe"] = "glazed_terracotta_orange",
        ["96c15281-3347-1b4e-b464-4613d4047bba"] = "glazed_terracotta_pink",
        ["6116b348-0b54-d20f-ac3a-09d285ea5dc5"] = "glazed_terracotta_purple",
        ["e6e669cd-4fb6-dd0f-8eee-1644b53c3eaf"] = "glazed_terracotta_red",
        ["c0589660-aa65-740c-f0c9-08349929460a"] = "glazed_terracotta_light_gray",
        ["a06bf8c7-f350-1a55-ee58-f50dac614b34"] = "terracotta_white",
        ["8fc68864-b1fa-eb75-662a-6f698c642dfc"] = "terracotta_purple",
        ["14a85d17-620d-907c-e76e-303c0ed719be"] = "terracotta_blue",
        ["a8a7d0e5-e606-648d-32cc-4387faa63f70"] = "terracotta_brown",
        ["5f0ada46-8ea4-d3da-efde-bacee07f98c7"] = "terracotta_green",
        ["c55740e4-2c67-ddd1-a9bc-ee4aef35602c"] = "terracotta_red",
        ["65e4db5b-ec63-0fa1-318b-ae1c5e604c22"] = "terracotta_black",
        ["13a8341a-ef9e-ecdb-5400-27eaddd85c37"] = "terracotta_orange",
        ["b1ec391b-2f3c-dd99-cfff-4bee68b01146"] = "terracotta_magenta",
        ["881dc57f-051e-e292-7b18-59a6bf9c1107"] = "terracotta_light_blue",
        ["1c237665-1c0f-6216-c25f-6ebaa7a52af6"] = "terracotta_yellow",
        ["2ac19db3-1394-f4a2-6d47-8102ff4b73e9"] = "terracotta_lime",
        ["6040742d-0d46-8fd9-062c-b36470ba2030"] = "terracotta_pink",
        ["a0b5b0cb-a71f-2889-c3f4-e4558ffaf30c"] = "terracotta_gray",
        ["bd180107-9041-75ce-54ee-4489bd84d07f"] = "terracotta_light_gray",
        ["5d64119b-e9ae-6666-62d6-c6772ea41531"] = "terracotta_cyan",
        ["e7c7f2ff-4233-0824-5d87-3344c9082616"] = "glazed_terracotta_white",
        ["33ed746f-7115-d1b5-1a47-056422800c5d"] = "glazed_terracotta_yellow",
    };

    private static readonly string[] TreeTypes = ["oak", "spruce", "birch", "jungle", "acacia", "dark_oak"];

    internal sealed record EventRule(string ChallengeId, string ReferenceId, int Threshold, bool Unique, bool RequiresOwnBuildplate, bool RequiresAdventure = false);

    internal static EventRule? GetEventRule(string eventName)
    {
        if (eventName == "spider_sword")
        {
            return new EventRule(SpiderChallengeId, SpiderReferenceId, 2, false, false);
        }

        if (eventName == "adventure_rare_chest")
        {
            return new EventRule(RareChestChallengeId, RareChestReferenceId, 1, false, false, true);
        }

        if (eventName == "dark_oak_slab")
        {
            return new EventRule(DarkOakSlabChallengeId, DarkOakSlabReferenceId, 6, false, false);
        }

        if (eventName == "placed_rare")
        {
            return new EventRule(PlaceRareMobsChallengeId, PlaceRareMobsReferenceId, 2, false, true);
        }

        if (eventName == "spider_kill")
        {
            return new EventRule(SpiderKillsChallengeId, SpiderKillsReferenceId, 3, false, false);
        }

        if (eventName == "collect_salmon")
        {
            return new EventRule(SalmonChallengeId, SalmonReferenceId, 2, false, true);
        }

        if (eventName == "creeper_flint")
        {
            return new EventRule(CreeperFlintChallengeId, CreeperFlintReferenceId, 1, true, false, true);
        }

        if (eventName == "hostile_tnt")
        {
            return new EventRule(HostileTntChallengeId, HostileTntReferenceId, 5, false, false);
        }

        if (eventName is "placed_squid" or "placed_glow_squid")
        {
            return new EventRule(PlaceSquidsChallengeId, PlaceSquidsReferenceId, 2, true, true);
        }

        if (eventName == "gold_ore")
        {
            return new EventRule(GoldOreChallengeId, GoldOreReferenceId, 8, false, false, true);
        }

        if (eventName is "placed_pale_pig" or "placed_parrot" or "placed_salmon")
        {
            return new EventRule(PlaceThreeMobsChallengeId, PlaceThreeMobsReferenceId, 3, true, true);
        }

        if ((eventName.StartsWith("terracotta_", StringComparison.Ordinal) && TerracottaColors.Contains(eventName["terracotta_".Length..])) ||
            (eventName.StartsWith("glazed_terracotta_", StringComparison.Ordinal) && TerracottaColors.Contains(eventName["glazed_terracotta_".Length..])))
        {
            return new EventRule(TerracottaChallengeId, TerracottaReferenceId, 3, true, false);
        }

        if (eventName == "hostile_gold_pickaxe")
        {
            return new EventRule(HostileGoldPickaxeChallengeId, HostileGoldPickaxeReferenceId, 4, false, false);
        }

        if (eventName == "oak_log")
        {
            return new EventRule(OakLogsChallengeId, OakLogsReferenceId, 8, false, false, true);
        }

        if (eventName == "placed_uncommon")
        {
            return new EventRule(PlaceUncommonMobChallengeId, PlaceUncommonMobReferenceId, 1, true, true);
        }

        if (eventName.StartsWith("sapling_", StringComparison.Ordinal) && TreeTypes.Contains(eventName["sapling_".Length..]))
        {
            return new EventRule(SaplingsChallengeId, SaplingsReferenceId, 2, true, true);
        }

        if (eventName.StartsWith("leaves_", StringComparison.Ordinal) && TreeTypes.Contains(eventName["leaves_".Length..]))
        {
            return new EventRule(LeavesChallengeId, LeavesReferenceId, 2, true, false);
        }

        return null;
    }

    internal static string? GetTerracottaEventName(string itemId)
        => TerracottaItemEvents.GetValueOrDefault(itemId);

    internal static bool CountSeasonReference(ChallengeProgressVersion progress, Tokens tokens, long now, string referenceId, string? flagKey = null)
    {
        progress.EnsureDate(now);
        string activeChallengeId = ChallengesController.SelectActiveSeasonChallengeId(progress, progress.ActiveSeasonChallengeId);
        return ChallengesController.GetSeasonChallengeReferenceId(activeChallengeId) == referenceId &&
            CountSeasonProgress(progress, tokens, now, activeChallengeId, referenceId, ChallengesController.GetSeasonChallengeThreshold(activeChallengeId), flagKey);
    }

    internal static bool ApplyChallengeEvent(ChallengeProgressVersion progress, Tokens tokens, long now, string eventName, EventRule rule)
        => CountSeasonProgress(progress, tokens, now, rule.ChallengeId, rule.ReferenceId, rule.Threshold, rule.Unique ? $"event:{eventName}" : null);

    internal static bool ApplyMobPlaced(ChallengeProgressVersion progress, Tokens tokens, long now, string mob)
    {
        if (mob is not "chicken" and not "cow")
        {
            return false;
        }

        return CountSeasonProgress(progress, tokens, now, PlaceAnimalsChallengeId, PlaceAnimalsReferenceId, PlaceAnimalsThreshold, $"placed:{mob}");
    }

    internal static bool ApplyAdventureCompleted(ChallengeProgressVersion progress, Tokens tokens, long now)
        => CountSeasonProgress(progress, tokens, now, AdventuresChallengeId, AdventuresReferenceId, AdventuresThreshold);

    internal static Task<bool> RecordChallengeEventAsync(string playerId, string eventName, EventRule rule, EarthDB? earthDB = null, CancellationToken cancellationToken = default)
        => RecordAsync(playerId, eventName, (progress, tokens, now) => ApplyChallengeEvent(progress, tokens, now, eventName, rule), earthDB, cancellationToken);

    internal static Task<bool> RecordMobPlacedAsync(string playerId, string mob, EarthDB? earthDB = null, CancellationToken cancellationToken = default)
        => RecordAsync(playerId, $"placed {mob}", (progress, tokens, now) => ApplyMobPlaced(progress, tokens, now, mob), earthDB, cancellationToken);

    internal static Task<bool> RecordAdventureCompletedAsync(string playerId, EarthDB? earthDB = null, CancellationToken cancellationToken = default)
        => RecordAsync(playerId, "adventure completed", ApplyAdventureCompleted, earthDB, cancellationToken);

    private static async Task<bool> RecordAsync(string playerId, string what, Func<ChallengeProgressVersion, Tokens, long, bool> apply, EarthDB? earthDB, CancellationToken cancellationToken)
    {
        try
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            bool applied = false;

            await new EarthDB.Query(true)
                .Get("challenges", playerId, typeof(ChallengeProgressVersion))
                .Get("tokens", playerId, typeof(Tokens))
                .Then(queryResults =>
                {
                    ChallengeProgressVersion progress = queryResults.Get<ChallengeProgressVersion>("challenges");
                    Tokens tokens = queryResults.Get<Tokens>("tokens");

                    applied = apply(progress, tokens, now);
                    if (!applied)
                    {
                        return new EarthDB.Query(false);
                    }

                    return new EarthDB.Query(true)
                        .Update("challenges", playerId, progress)
                        .Update("tokens", playerId, tokens);
                })
                .ExecuteAsync(earthDB ?? Program.DB, cancellationToken);

            if (applied)
            {
                Log.Information($"[challenges] counted {what} for player {playerId}");
            }

            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"[challenges] failed to count {what} for player {playerId}: {ex}");
            return false;
        }
    }

    private static bool IsUnlocked(ChallengeProgressVersion progress, string challengeId)
    {
        var (isSeason, unlocked, _) = ChallengesController.GetSeasonChallengeStatus(progress, challengeId);
        return !isSeason || unlocked;
    }

    private static bool IsActiveAndUnlocked(ChallengeProgressVersion progress, string challengeId)
        => ChallengesController.SelectActiveSeasonChallengeId(progress, progress.ActiveSeasonChallengeId) == challengeId &&
            progress.ClaimedChallengeIds?.Contains(challengeId) != true &&
            ChallengesController.GetSeasonChallengeStatus(progress, challengeId) is (true, true, _);

    private static bool CountSeasonProgress(ChallengeProgressVersion progress, Tokens tokens, long now, string challengeId, string referenceId, int threshold, string? flagKey = null)
    {
        progress.EnsureDate(now);

        if (!IsActiveAndUnlocked(progress, challengeId) ||
            (flagKey is not null && !progress.SeasonEventFlags.Add(flagKey)))
        {
            return false;
        }

        int before = Math.Min(progress.GetSeasonChallengeProgress(challengeId), threshold);
        progress.AddSeasonChallengeProgress(now, challengeId);
        int after = Math.Min(progress.GetSeasonChallengeProgress(challengeId), threshold);

        if (after > before)
        {
            Tokens.Token token = after >= threshold
                ? new Tokens.ChallengeCompletedToken(challengeId, referenceId)
                : new Tokens.ChallengeProgressToken(challengeId, referenceId);
            tokens.AddToken(U.RandomUuid().ToString(), token);
        }

        if (challengeId == HostileGoldPickaxeChallengeId && after >= threshold && progress.GetSeasonChallengeProgress(SuperPrizesChallengeId) < 1)
        {
            progress.AddSeasonChallengeProgress(now, SuperPrizesChallengeId);
            if (progress.ClaimedChallengeIds?.Contains(SuperPrizesChallengeId) != true && IsUnlocked(progress, SuperPrizesChallengeId))
            {
                tokens.AddToken(U.RandomUuid().ToString(), new Tokens.ChallengeCompletedToken(SuperPrizesChallengeId, SuperPrizesReferenceId));
            }
        }

        return true;
    }
}
