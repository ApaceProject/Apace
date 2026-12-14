using System.Globalization;
using Serilog;
using Apace.Common.Utils;
using Apace.ApiServer.Controllers.EarthApi;
using Apace.DB;
using Apace.DB.Models.Player;

namespace Apace.ApiServer.Utils;

public static class TokenUtils
{

    public static EarthDB.Query AddToken(string playerId, Tokens.Token token)
    {
        var getQuery = new EarthDB.Query(true);
        getQuery.Get("tokens", playerId, typeof(Tokens));
        getQuery.Then(results =>
        {
            Tokens tokens = results.Get<Tokens>("tokens");
            string id = U.RandomUuid().ToString();
            tokens.AddToken(id, token);
            var updateQuery = new EarthDB.Query(true);
            updateQuery.Update("tokens", playerId, tokens);
            updateQuery.Extra("tokenId", id);
            return updateQuery;
        });
        return getQuery;
    }

    // one token per adventure instance, more loot is added to it
    public static EarthDB.Query AddOrUpdateAdventureRewardToken(string playerId, string instanceId, IReadOnlyDictionary<string, int> items, StaticData.StaticData staticData, bool deliver = false, long currentTime = 0)
    {
        var getQuery = new EarthDB.Query(true);
        getQuery.Get("tokens", playerId, typeof(Tokens));
        getQuery.Get("inventory", playerId, typeof(Inventory));
        getQuery.Then(results =>
        {
            Tokens tokens = results.Get<Tokens>("tokens");
            Inventory inventory = results.Get<Inventory>("inventory");

            Tokens.AdventureRewardToken[] pendingTokens = [.. tokens.GetTokens().Select(token => token.Token).OfType<Tokens.AdventureRewardToken>().Where(token => !token.Delivered)];
            Dictionary<string, int> granted = [];
            foreach ((string itemId, int count) in items)
            {
                if (AdventureCrystals.IsCrystal(staticData.Catalog.ItemsCatalog.GetItem(itemId)))
                {
                    int pending = pendingTokens.Sum(token => token.Rewards.Items.GetValueOrDefault(itemId) ?? 0);
                    int kept = Math.Min(count, AdventureCrystals.Room(inventory, itemId, pending));
                    if (kept < count)
                    {
                        Log.Debug("Crystal slots full for {PlayerId}: {ItemId} rolled {Rolled}, kept {Kept}", playerId, itemId, count, kept);
                    }

                    if (kept > 0)
                    {
                        granted[itemId] = kept;
                    }
                }
                else
                {
                    granted[itemId] = count;
                }
            }

            if (granted.Count == 0)
            {
                return new EarthDB.Query(false).Extra("items", granted);
            }

            Tokens.TokenWithId? existing = tokens.GetTokens()
                .FirstOrDefault(token => token.Token is Tokens.AdventureRewardToken adventureReward && adventureReward.InstanceId == instanceId && adventureReward.Delivered == deliver);

            Rewards rewards = existing is not null
                ? Rewards.FromDBRewardsModel(((Tokens.AdventureRewardToken)existing.Token).Rewards)
                : new Rewards();
            foreach ((string itemId, int count) in granted)
            {
                rewards.AddItem(itemId, count);
            }

            string id = existing?.Id ?? U.RandomUuid().ToString();
            tokens.AddToken(id, new Tokens.AdventureRewardToken(instanceId, rewards.ToDBRewardsModel(), deliver, (existing?.Token as Tokens.AdventureRewardToken)?.Backpack));

            EarthDB.Query updateQuery = new EarthDB.Query(true)
                .Update("tokens", playerId, tokens)
                .Extra("tokenId", id)
                .Extra("items", granted);

            if (deliver)
            {
                var delivered = new Rewards();
                foreach ((string itemId, int count) in granted)
                {
                    delivered.AddItem(itemId, count);
                }

                updateQuery
                    .Then(delivered.ToRedeemQuery(playerId, currentTime, staticData), false)
                    .Then(_ => AddToAdventureRewardBackpack(playerId, id, ToBackpackItems(delivered, staticData)), false);
            }

            return updateQuery;
        });
        return getQuery;
    }

    private static EarthDB.Query AddToAdventureRewardBackpack(string playerId, string tokenId, Tokens.AdventureRewardToken.BackpackItem[] items)
    {
        var getQuery = new EarthDB.Query(true);
        getQuery.Get("tokens", playerId, typeof(Tokens));
        getQuery.Then(results =>
        {
            Tokens tokens = results.Get<Tokens>("tokens");
            if (tokens.GetTokens().FirstOrDefault(token => token.Id == tokenId)?.Token is not Tokens.AdventureRewardToken token)
            {
                return null;
            }

            tokens.AddToken(tokenId, new Tokens.AdventureRewardToken(token.InstanceId, token.Rewards, token.Delivered, [.. token.Backpack, .. items]));
            return new EarthDB.Query(true).Update("tokens", playerId, tokens);
        });
        return getQuery;
    }

    private static Tokens.AdventureRewardToken.BackpackItem[] ToBackpackItems(Rewards delivered, StaticData.StaticData staticData)
        => [
            .. delivered.ToDBRewardsModel().Items
                .Where(item => item.Value is > 0 && staticData.Catalog.ItemsCatalog.GetItem(item.Key) is { Stackable: true })
                .Select(item => new Tokens.AdventureRewardToken.BackpackItem(item.Key, item.Value!.Value, null)),
            .. delivered.GrantedInstances.Select(instance => new Tokens.AdventureRewardToken.BackpackItem(instance.ItemId, 1, instance.InstanceId)),
        ];

    internal static async Task<(Tokens.Token? Token, EarthDB.Results Results)> RedeemTokenAsync(EarthDB earthDB, StaticData.StaticData staticData, AdventureBackpacks backpacks, string playerId, string tokenId, long currentTime, CancellationToken cancellationToken = default)
    {
        EarthDB.Results results = await new EarthDB.Query(true)
            .Get("tokens", playerId, typeof(Tokens))
            .Then(results1 =>
            {
                Tokens tokens = results1.Get<Tokens>("tokens");
                Tokens.Token? removedToken = tokens.RemoveToken(tokenId);
                if (removedToken is not null)
                {
                    return new EarthDB.Query(true)
                        .Update("tokens", playerId, tokens)
                        .Then(DoActionsOnRedeemedToken(removedToken, playerId, currentTime, staticData), false)
                        .Extra("success", true)
                        .Extra("token", removedToken);
                }
                else
                {
                    return new EarthDB.Query(false)
                        .Extra("success", false);
                }
            })
            .ExecuteAsync(earthDB, cancellationToken);

        if (!(bool)results.GetExtra("success"))
        {
            return (null, results);
        }

        var token = (Tokens.Token)results.GetExtra("token");
        if (token is Tokens.AdventureRewardToken { Delivered: true } adventureReward)
        {
            PutRedeemedLootInBackpack(backpacks, playerId, tokenId, adventureReward);
        }

        return (token, results);
    }

    private static void PutRedeemedLootInBackpack(AdventureBackpacks backpacks, string playerId, string tokenId, Tokens.AdventureRewardToken token)
    {
        if (token.Backpack.Length == 0)
        {
            return;
        }

        string? backpackPlayerId = backpacks.FindOpenPlayerId(token.InstanceId, playerId);
        if (backpackPlayerId is null)
        {
            Log.Information("Adventure reward token {TokenId} for instance {InstanceId}: backpack of {PlayerId} is closed, loot stays in the inventory only", tokenId, token.InstanceId, playerId);
            return;
        }

        if (AdventureDeathLoss.IsDead(token.InstanceId, playerId))
        {
            Log.Information("Adventure reward token {TokenId} for instance {InstanceId}: {PlayerId} is dead, loot stays in the inventory only", tokenId, token.InstanceId, playerId);
            return;
        }

        foreach (Tokens.AdventureRewardToken.BackpackItem item in token.Backpack)
        {
            backpacks.Add(token.InstanceId, backpackPlayerId, item.ItemId, item.Count, item.InstanceId);
        }

        Log.Information("Adventure reward token {TokenId} for instance {InstanceId}: {Count} loot entries put in the backpack of {PlayerId}", tokenId, token.InstanceId, token.Backpack.Length, playerId);
    }

    public static async Task EnsureDailyLoginToken(string playerId, CancellationToken cancellationToken)
    {
        string today = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        try
        {
            await EnsureDailyLoginTokenQuery(playerId, today, Program.TutorialEnabled).ExecuteAsync(Program.DB, cancellationToken);
        }
        catch (EarthDB.DatabaseException exception)
        {
            Log.Warning(exception, "Could not create daily login token for {PlayerId}", playerId);
        }
    }

    public static async Task EnsureOobeTokens(string playerId, bool forEveryone, CancellationToken cancellationToken)
    {
        try
        {
            await EnsureOobeTokensQuery(playerId, Program.staticData, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), forEveryone).ExecuteAsync(Program.DB, cancellationToken);
            await RepairTutorialChallengeQuery(playerId, Program.staticData).ExecuteAsync(Program.DB, cancellationToken);
        }
        catch (EarthDB.DatabaseException exception)
        {
            Log.Warning(exception, "Could not create tutorial tokens for {PlayerId}", playerId);
        }
    }

    internal static readonly TimeSpan OobeDailyLoginHoldBack = TimeSpan.FromHours(48);

    internal static readonly TimeSpan TutorialChallengeStepTimeout = TimeSpan.FromMinutes(10);

    internal static bool CompleteTutorialChallengeAfterTappables(Tokens tokens, TokenClaims tokenClaims, long nowUtc)
    {
        if (tokenClaims.OobeChallengeCompletedAtUtc is not null ||
            tokens.GetTokens().Any(token => token.Token is Tokens.OobeToken { ClientType: ClientTokenTypes.OobeFakeTappable }))
        {
            return false;
        }

        tokenClaims.OobeChallengeCompletedAtUtc = nowUtc;
        return IssueTutorialChallengeToken(tokens, tokenClaims);
    }

    internal static bool DropStalledTutorialChallengeStep(Tokens tokens, TokenClaims tokenClaims, long nowUtc)
    {
        Tokens.TokenWithId? step = tokens.GetTokens().FirstOrDefault(token => token.Token is Tokens.OobeToken { ClientType: ClientTokenTypes.OobeChallenges });
        if (step is null ||
            tokenClaims.OobeChallengeCompletedAtUtc is not long completedAt ||
            nowUtc - completedAt < (long)TutorialChallengeStepTimeout.TotalSeconds)
        {
            return false;
        }

        tokens.RemoveToken(step.Id);
        RemoveChallengesVisibleTokens(tokens);
        Log.Warning("The tutorial challenges step did not start within {Minutes} minutes, it is dropped", TutorialChallengeStepTimeout.TotalMinutes);
        return true;
    }

    internal static async Task DropStalledTutorialChallengeStepAsync(string playerId, long nowUtc, CancellationToken cancellationToken)
    {
        EarthDB.Results results = await new EarthDB.Query(false)
            .Get("tokenClaims", playerId, typeof(TokenClaims))
            .Get("tokens", playerId, typeof(Tokens))
            .ExecuteAsync(Program.DB, cancellationToken);
        if (!DropStalledTutorialChallengeStep(results.Get<Tokens>("tokens"), results.Get<TokenClaims>("tokenClaims"), nowUtc))
        {
            return;
        }

        await new EarthDB.Query(true)
            .Get("tokenClaims", playerId, typeof(TokenClaims))
            .Get("tokens", playerId, typeof(Tokens))
            .Then(results1 =>
            {
                Tokens tokens = results1.Get<Tokens>("tokens");
                return DropStalledTutorialChallengeStep(tokens, results1.Get<TokenClaims>("tokenClaims"), nowUtc)
                    ? new EarthDB.Query(true).Update("tokens", playerId, tokens)
                    : EarthDB.Query.Empty;
            })
            .ExecuteAsync(Program.DB, cancellationToken);
    }

    internal static bool IssueTutorialChallengeToken(Tokens tokens, TokenClaims tokenClaims)
    {
        if (!ChallengesController.ShowsTutorialChallenge(tokenClaims) ||
            !ChallengesController.TutorialChallengeComplete(tokenClaims) ||
            TutorialChallengeTokens(tokens).Length > 0)
        {
            return false;
        }

        tokens.AddToken(U.RandomUuid().ToString(), new Tokens.ChallengeCompletedToken(ChallengesController.TutorialChallengeId, ChallengesController.TutorialChallengeId));
        Log.Information("Tutorial challenge completed");
        return true;
    }

    internal static bool RemoveChallengesVisibleTokens(Tokens tokens)
    {
        Tokens.TokenWithId[] visible = [.. tokens.GetTokens().Where(token => token.Token is Tokens.OobeToken { ClientType: ClientTokenTypes.OobeChallengesVisible })];
        foreach (Tokens.TokenWithId token in visible)
        {
            tokens.RemoveToken(token.Id);
        }

        return visible.Length > 0;
    }

    private static Tokens.TokenWithId[] TutorialChallengeTokens(Tokens tokens)
        => [.. tokens.GetTokens().Where(token => token.Token is Tokens.ChallengeCompletedToken completed && completed.ChallengeId == ChallengesController.TutorialChallengeId)];

    internal static bool RepairTutorialChallenge(Tokens tokens, TokenClaims tokenClaims, bool stepEnabled)
    {
        Tokens.TokenWithId? step = tokens.GetTokens().FirstOrDefault(token => token.Token is Tokens.OobeToken { ClientType: ClientTokenTypes.OobeChallenges });
        if (step is null)
        {
            return false;
        }

        if (tokenClaims.OobeChallengeClaimed || !stepEnabled)
        {
            tokens.RemoveToken(step.Id);
            RemoveChallengesVisibleTokens(tokens);
            Log.Information("The tutorial challenges step is dropped ({Reason})", stepEnabled ? "challenge already collected" : "step removed from the tutorial tokens");
            return true;
        }

        return IssueTutorialChallengeToken(tokens, tokenClaims);
    }

    internal static EarthDB.Query RepairTutorialChallengeQuery(string playerId, StaticData.StaticData staticData)
        => new EarthDB.Query(true)
            .Get("tokenClaims", playerId, typeof(TokenClaims))
            .Get("tokens", playerId, typeof(Tokens))
            .Then(results =>
            {
                Tokens tokens = results.Get<Tokens>("tokens");
                bool stepEnabled = staticData.OobeTokens.Tokens.Any(entry => entry.ClientType == ClientTokenTypes.OobeChallenges);
                return RepairTutorialChallenge(tokens, results.Get<TokenClaims>("tokenClaims"), stepEnabled)
                    ? new EarthDB.Query(true).Update("tokens", playerId, tokens)
                    : EarthDB.Query.Empty;
            });

    private static bool HasSavedPlayerData(EarthDB.Results results)
        => results.GetResult("profile").Version > 1
            || results.GetResult("inventory").Version > 1
            || results.GetResult("journal").Version > 1;

    internal static bool IsValidOobeEntry(StaticData.StaticData staticData, StaticData.OobeTokens.Entry entry, out string problem)
    {
        problem = "";
        if (!ClientTokenTypes.IsOobe(entry.ClientType))
        {
            problem = "is not a type the client knows";
            return false;
        }

        foreach ((string itemId, int count) in (entry.Items ?? []).Concat(entry.ItemsOnGrant ?? []))
        {
            if (count <= 0 || staticData.Catalog.ItemsCatalog.GetItem(itemId) is null)
            {
                problem = $"has item {itemId} that is not in the catalog or has no count";
                return false;
            }
        }

        return true;
    }

    internal static EarthDB.Query EnsureOobeTokensQuery(string playerId, StaticData.StaticData staticData, long nowUtc, bool forEveryone = false)
        => new EarthDB.Query(true)
            .Get("tokenClaims", playerId, typeof(TokenClaims))
            .Get("tokens", playerId, typeof(Tokens))
            .Get("profile", playerId, typeof(Profile))
            .Get("inventory", playerId, typeof(Inventory))
            .Get("journal", playerId, typeof(Journal))
            .Then(results =>
            {
                StaticData.OobeTokens config = staticData.OobeTokens;
                TokenClaims tokenClaims = results.Get<TokenClaims>("tokenClaims");
                if (!tokenClaims.IsOobeDue(forEveryone))
                {
                    return EarthDB.Query.Empty;
                }

                if (!tokenClaims.SkipsSavedDataCheck(forEveryone) && HasSavedPlayerData(results))
                {
                    tokenClaims.OobeEligible = false;
                    return new EarthDB.Query(true).Update("tokenClaims", playerId, tokenClaims);
                }

                if (config.Error is not null)
                {
                    Log.Error("Could not read the tutorial tokens, none are granted: {Error}", config.Error);
                    return EarthDB.Query.Empty;
                }

                Tokens tokens = results.Get<Tokens>("tokens");
                foreach (Tokens.TokenWithId stale in TutorialChallengeTokens(tokens))
                {
                    tokens.RemoveToken(stale.Id);
                }

                Rewards itemsOnGrant = new();
                int granted = 0;
                bool started = tokenClaims.OobeStartAt is not { } startAt || !config.Tokens.Any(entry => entry.ClientType == startAt);
                foreach (StaticData.OobeTokens.Entry entry in config.Tokens)
                {
                    started |= entry.ClientType == tokenClaims.OobeStartAt;
                    if (!started)
                    {
                        continue;
                    }

                    if (!IsValidOobeEntry(staticData, entry, out string problem))
                    {
                        Log.Warning("Tutorial token {ClientType} {Problem}, skipping it", entry.ClientType, problem);
                        continue;
                    }

                    tokens.AddToken(U.RandomUuid().ToString(), new Tokens.OobeToken(entry.ClientType, EntryRewards(entry), entry.ClientProperties is { Count: > 0 } ? new(entry.ClientProperties) : null));
                    foreach ((string itemId, int count) in entry.ItemsOnGrant ?? [])
                    {
                        itemsOnGrant.AddItem(itemId, count);
                    }

                    granted++;
                }

                if (granted == 0)
                {
                    return EarthDB.Query.Empty;
                }

                tokenClaims.OobeVersion = 1;
                tokenClaims.OobeGrantedAtUtc = nowUtc;
                tokenClaims.OobeRegrant = false;
                tokenClaims.OobeStartAt = null;
                return new EarthDB.Query(true)
                    .Update("tokens", playerId, tokens)
                    .Update("tokenClaims", playerId, tokenClaims)
                    .Then(itemsOnGrant.ToRedeemQuery(playerId, nowUtc * 1000, staticData), false);
            });

    internal static DB.Models.Common.Rewards EntryRewards(StaticData.OobeTokens.Entry entry)
        => new(entry.Rubies, entry.ExperiencePoints, null, entry.Items?.ToDictionary(item => item.Key, item => (int?)item.Value) ?? [], [], []);

    public static async Task MarkOobeEligible(string playerId, CancellationToken cancellationToken)
    {
        try
        {
            await MarkOobeEligibleQuery(playerId).ExecuteAsync(Program.DB, cancellationToken);
        }
        catch (EarthDB.DatabaseException exception)
        {
            Log.Warning(exception, "Could not mark {PlayerId} for the tutorial", playerId);
        }
    }

    internal static EarthDB.Query MarkOobeEligibleQuery(string playerId)
        => new EarthDB.Query(true)
            .Get("tokenClaims", playerId, typeof(TokenClaims))
            .Get("profile", playerId, typeof(Profile))
            .Get("inventory", playerId, typeof(Inventory))
            .Get("journal", playerId, typeof(Journal))
            .Then(results =>
            {
                if (HasSavedPlayerData(results))
                {
                    return EarthDB.Query.Empty;
                }

                TokenClaims tokenClaims = results.Get<TokenClaims>("tokenClaims");
                tokenClaims.OobeEligible = true;
                return new EarthDB.Query(true).Update("tokenClaims", playerId, tokenClaims);
            });

    internal static EarthDB.Query EnsureDailyLoginTokenQuery(string playerId, string today, bool holdForTutorial = false, long? nowUtc = null)
        => new EarthDB.Query(true)
                .Get("tokenClaims", playerId, typeof(TokenClaims))
                .Get("tokens", playerId, typeof(Tokens))
                .Then(results =>
                {
                    TokenClaims tokenClaims = results.Get<TokenClaims>("tokenClaims");
                    Tokens tokens = results.Get<Tokens>("tokens");

                    int cycleDay = GetDailyLoginCycleDay(tokenClaims, today);
                    string challengeId = ChallengesController.DailyLoginChallengeIds[cycleDay - 1];
                    bool changed = false;
                    bool hasCurrent = false;
                    foreach (Tokens.TokenWithId existingToken in tokens.GetTokens())
                    {
                        if (existingToken.Token is not Tokens.DailyLoginToken dailyLoginToken)
                        {
                            continue;
                        }

                        bool current = dailyLoginToken.Date == today && dailyLoginToken.ChallengeId == challengeId && Guid.TryParse(existingToken.Id, out _);
                        if (current && !hasCurrent && !tokenClaims.RedeemedDailyLoginDates.Contains(today))
                        {
                            hasCurrent = true;
                            continue;
                        }

                        tokens.RemoveToken(existingToken.Id);
                        changed = true;
                    }

                    if (tokenClaims.RedeemedDailyLoginDates.Contains(today) || hasCurrent)
                    {
                        return changed
                            ? new EarthDB.Query(true).Update("tokens", playerId, tokens)
                            : EarthDB.Query.Empty;
                    }

                    long now = nowUtc ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    if (holdForTutorial && tokenClaims.OobeEligible && tokenClaims.OobeVersion > 0 && !tokenClaims.OobeSkipped && tokens.HasOobeTokens()
                        && now - (tokenClaims.OobeGrantedAtUtc ?? 0) < OobeDailyLoginHoldBack.TotalSeconds)
                    {
                        return changed
                            ? new EarthDB.Query(true).Update("tokens", playerId, tokens)
                            : EarthDB.Query.Empty;
                    }

                    // the streak advances when the token is claimed (DoActionsOnRedeemedToken), not when it is created
                    tokens.AddToken(U.RandomUuid().ToString(), new Tokens.DailyLoginToken(today, ChallengesController.DailyLoginRewards(cycleDay), challengeId));

                    return new EarthDB.Query(true).Update("tokens", playerId, tokens);
                });

    // port of Solace v0.0.7 ChallengeProgressVersion.GetDailyLoginDay: the cycle day is derived from the
    // last CLAIM date, so a streak whose last claim was neither today nor yesterday starts over at day 1
    public static int GetDailyLoginCycleDay(TokenClaims tokenClaims, string today)
    {
        int streak = tokenClaims.LastDailyLoginDate switch
        {
            null => 1,
            var date when date == today => Math.Max(1, tokenClaims.DailyLoginStreak),
            var date when date == GetPreviousDate(today) => Math.Max(1, tokenClaims.DailyLoginStreak) + 1,
            _ => 1
        };

        return (streak - 1) % 7 + 1;
    }

    public static int GetDailyLoginCycleDay(TokenClaims tokenClaims, long timestamp)
        => GetDailyLoginCycleDay(tokenClaims, GetDate(timestamp));

    public static bool IsDailyLoginClaimedToday(TokenClaims tokenClaims, string today)
        => tokenClaims.RedeemedDailyLoginDates.Contains(today);

    public static bool IsDailyLoginClaimedToday(TokenClaims tokenClaims, long timestamp)
        => IsDailyLoginClaimedToday(tokenClaims, GetDate(timestamp));

    // advances the streak for a claim on the given day; a last claim that is neither the same day nor the
    // previous one resets the streak to 1, and re-claiming the same day is a no-op
    private static void ClaimDailyLogin(TokenClaims tokenClaims, string date)
    {
        if (tokenClaims.LastDailyLoginDate == date)
        {
            return;
        }

        tokenClaims.DailyLoginStreak = tokenClaims.LastDailyLoginDate == GetPreviousDate(date)
            ? Math.Max(1, tokenClaims.DailyLoginStreak) + 1
            : 1;
        tokenClaims.LastDailyLoginDate = date;
    }

    internal static bool RecordDailyLoginClaim(TokenClaims tokenClaims, string date)
    {
        bool firstClaim = tokenClaims.RedeemedDailyLoginDates.Add(date);
        if (firstClaim)
        {
            ClaimDailyLogin(tokenClaims, date);
        }

        return firstClaim;
    }

    private static string GetDate(long timestamp)
        => DateTimeOffset.FromUnixTimeMilliseconds(timestamp).UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string GetPreviousDate(string date)
        => DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture).AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // does not handle redeeming the token itself (removing it from the list of tokens belonging to the player)
    public static EarthDB.Query DoActionsOnRedeemedToken(Tokens.Token token, string playerId, long currentTime, StaticData.StaticData staticData)
    {
        var getQuery = new EarthDB.Query(true);

        switch (token.Type)
        {
            case Tokens.Token.TypeE.LEVEL_UP:
                {
                    var levelUpToken = (Tokens.LevelUpToken)token;

                    getQuery.Then(results =>
                    {
                        var updateQuery = new EarthDB.Query(true);

                        updateQuery.Then(ActivityLogUtils.AddEntry(playerId, new ActivityLog.LevelUpEntry(currentTime, levelUpToken.Level)));

                        updateQuery.Then(Rewards.FromDBRewardsModel(levelUpToken.Rewards).ToRedeemQuery(playerId, currentTime, staticData));

                        return updateQuery;
                    }, false);
                }

                break;
            case Tokens.Token.TypeE.JOURNAL_ITEM_UNLOCKED:
                {
                    var journalItemUnlockedToken = (Tokens.JournalItemUnlockedToken)token;
                    getQuery.Then(results =>
                    {
                        var updateQuery = new EarthDB.Query(true);

                        updateQuery.Then(ActivityLogUtils.AddEntry(playerId, new ActivityLog.JournalItemUnlockedEntry(currentTime, journalItemUnlockedToken.ItemId)));

                        /*int experiencePoints = staticData.catalog.itemsCatalog.getItem(journalItemUnlockedToken.itemId).experience().journal();
                        if (experiencePoints > 0)
                        {
                            updateQuery.then(new Rewards().addExperiencePoints(experiencePoints).toRedeemQuery(playerId, currentTime, staticData));
                        }*/

                        return updateQuery;
                    }, false);
                }

                break;
            case Tokens.Token.TypeE.DAILY_LOGIN:
                {
                    var dailyLoginToken = (Tokens.DailyLoginToken)token;
                    getQuery.Get("tokenClaims", playerId, typeof(TokenClaims));
                    getQuery.Then(results =>
                    {
                        TokenClaims tokenClaims = results.Get<TokenClaims>("tokenClaims");

                        // the streak advances on claim (not on token creation); RedeemedDailyLoginDates keeps
                        // double claims of the same day from advancing the streak or granting rewards twice
                        bool firstClaim = RecordDailyLoginClaim(tokenClaims, dailyLoginToken.Date);

                        var updateQuery = new EarthDB.Query(true)
                            .Update("tokenClaims", playerId, tokenClaims);

                        if (firstClaim)
                        {
                            Rewards dailyRewards = Rewards.FromDBRewardsModel(dailyLoginToken.Rewards);
                            updateQuery.Then(dailyRewards.ToRedeemQuery(playerId, currentTime, staticData), false);

                            string signInDayId = dailyLoginToken.ChallengeId ?? ChallengesController.DailyLoginChallengeIds[GetDailyLoginCycleDay(tokenClaims, dailyLoginToken.Date) - 1];
                            updateQuery.Then(_ => AddChallengeCompletedEntry(playerId, signInDayId, dailyRewards.ToDBRewardsModel(), currentTime), false);
                        }

                        return updateQuery;
                    }, false);
                }

                break;
            case Tokens.Token.TypeE.OOBE_ADVENTURE_CRYSTAL:
                {
                    var oobeAdventureCrystalToken = (Tokens.OobeAdventureCrystalToken)token;
                    getQuery.Then(Rewards.FromDBRewardsModel(oobeAdventureCrystalToken.Rewards).ToRedeemQuery(playerId, currentTime, staticData), false);
                }

                break;
            case Tokens.Token.TypeE.OOBE:
                {
                    var oobeToken = (Tokens.OobeToken)token;
                    getQuery.Get("tokenClaims", playerId, typeof(TokenClaims));
                    getQuery.Get("tokens", playerId, typeof(Tokens));
                    getQuery.Then(results =>
                    {
                        TokenClaims tokenClaims = results.Get<TokenClaims>("tokenClaims");
                        tokenClaims.OobeRedeemed.Add(oobeToken.ClientType);
                        Log.Information("Tutorial token {ClientType} redeemed by {PlayerId}", oobeToken.ClientType, playerId);

                        var updateQuery = new EarthDB.Query(true)
                            .Update("tokenClaims", playerId, tokenClaims);

                        Tokens tokens = results.Get<Tokens>("tokens");
                        if ((oobeToken.ClientType == ClientTokenTypes.OobeFakeTappable &&
                                CompleteTutorialChallengeAfterTappables(tokens, tokenClaims, currentTime / 1000)) ||
                            (oobeToken.ClientType == ClientTokenTypes.OobeChallenges && RemoveChallengesVisibleTokens(tokens)))
                        {
                            updateQuery.Update("tokens", playerId, tokens);
                        }

                        return updateQuery
                            .Then(Rewards.FromDBRewardsModel(oobeToken.Rewards).ToRedeemQuery(playerId, currentTime, staticData), false);
                    }, false);
                }

                break;
            case Tokens.Token.TypeE.ADVENTURE_REWARD:
                {
                    var adventureRewardToken = (Tokens.AdventureRewardToken)token;
                    if (!adventureRewardToken.Delivered)
                    {
                        getQuery.Then(Rewards.FromDBRewardsModel(adventureRewardToken.Rewards).ToRedeemQuery(playerId, currentTime, staticData), false);
                    }
                }

                break;
            case Tokens.Token.TypeE.CHALLENGE_PROGRESS:
                break;
            case Tokens.Token.TypeE.CHALLENGE_COMPLETED:
                {
                    var completedToken = (Tokens.ChallengeCompletedToken)token;
                    if (completedToken.ChallengeId == ChallengesController.TutorialChallengeId)
                    {
                        getQuery.Get("tokenClaims", playerId, typeof(TokenClaims));
                        getQuery.Then(results =>
                        {
                            TokenClaims tokenClaims = results.Get<TokenClaims>("tokenClaims");
                            if (tokenClaims.OobeChallengeClaimed)
                            {
                                return EarthDB.Query.Empty;
                            }

                            tokenClaims.OobeChallengeClaimed = true;
                            Log.Information("Tutorial challenge collected by {PlayerId}", playerId);
                            return new EarthDB.Query(true)
                                .Update("tokenClaims", playerId, tokenClaims)
                                .Then(ToRedeemRewards(ChallengesController.TutorialChallengeRewards()).ToRedeemQuery(playerId, currentTime, staticData), false);
                        }, false);
                        break;
                    }

                    getQuery.Get("challenges", playerId, typeof(ChallengeProgressVersion));
                    getQuery.Then(results =>
                    {
                        ChallengeProgressVersion progress = results.Get<ChallengeProgressVersion>("challenges");
                        bool firstClaim = ClaimCompletedChallenge(progress, completedToken.ChallengeId, currentTime);

                        var updateQuery = new EarthDB.Query(true)
                            .Update("challenges", playerId, progress);

                        if (firstClaim)
                        {
                            Types.Common.Rewards? apiRewards = ChallengesController.GetSeasonChallengeRewards(completedToken.ChallengeId);
                            Rewards completedRewards = new();
                            if (apiRewards is not null)
                            {
                                completedRewards = ToRedeemRewards(apiRewards);
                                updateQuery.Then(completedRewards.ToRedeemQuery(playerId, currentTime, staticData), false);
                            }

                            updateQuery.Then(_ => AddChallengeCompletedEntry(playerId, completedToken.ChallengeId, completedRewards.ToDBRewardsModel(), currentTime), false);
                        }

                        return updateQuery;
                    }, false);
                }

                break;
        }

        getQuery.Extra("token", token);

        return getQuery;
    }

    internal static EarthDB.Query AddChallengeCompletedEntry(string playerId, string challengeId, DB.Models.Common.Rewards rewards, long currentTime)
        => ChallengesController.GetActivityLogChallengeInfo(challengeId) is { } info
            ? ActivityLogUtils.AddEntry(playerId, new ActivityLog.ChallengeCompletedEntry(currentTime, info.ReferenceId, info.Duration, info.Order, info.IsFinalSeasonChallenge, rewards))
            : EarthDB.Query.Empty;

    internal static bool ClaimCompletedChallenge(ChallengeProgressVersion progress, string challengeId, long currentTime)
    {
        progress.EnsureDate(currentTime);
        progress.ClaimedChallengeIds ??= [];
        var (isSeason, unlocked, complete) = ChallengesController.GetSeasonChallengeStatus(progress, challengeId);
        bool firstClaim = (!isSeason || (unlocked && complete)) && progress.ClaimedChallengeIds.Add(challengeId);
        progress.ActiveSeasonId = ChallengesController.ActiveSeasonId;
        progress.ActiveSeasonChallengeId = ChallengesController.SelectActiveSeasonChallengeId(progress, progress.ActiveSeasonChallengeId);
        progress.UpdatedAt = currentTime;
        return firstClaim;
    }

    private static Rewards ToRedeemRewards(Types.Common.Rewards rewards)
    {
        var result = new Rewards();
        if (rewards.Rubies is > 0)
        {
            result.AddRubies(rewards.Rubies.Value);
        }

        if (rewards.ExperiencePoints is > 0)
        {
            result.AddExperiencePoints(rewards.ExperiencePoints.Value);
        }

        foreach (var item in rewards.Inventory)
        {
            result.AddItem(item.Id, item.Amount);
        }

        foreach (string buildplateId in rewards.Buildplates)
        {
            result.AddBuildplate(buildplateId);
        }

        foreach (var challenge in rewards.Challenges)
        {
            result.AddChallenge(challenge.Id);
        }

        return result;
    }
}
