using System.Text.Json.Serialization;
using Apace.Common.Utils;
using Apace.DB.Models.Common;

namespace Apace.DB.Models.Player;

public sealed class Tokens
{
    [JsonInclude, JsonPropertyName("tokens")]
    public Dictionary<string, Token> _tokens;

    public Tokens()
    {
        _tokens = [];
    }

    public Tokens Copy()
    {
        var tokens = new Tokens();
        tokens._tokens.AddRange(_tokens);
        return tokens;
    }

    public sealed record TokenWithId(
        string Id,
        Token Token
    );

    public TokenWithId[] GetTokens()
        => [.. _tokens.Select(item => new TokenWithId(item.Key, item.Value))];

    public void AddToken(string id, Token token)
        => _tokens[id] = token;

    public Token? RemoveToken(string id)
    {
        Token? res = null;
        if (_tokens.TryGetValue(id, out Token? t))
        {
            res = t;
        }

        _tokens.Remove(id);

        return res;
    }

    public bool HasOobeTokens()
        => _tokens.Values.Any(token => token is OobeToken);

    public int RemoveOobeTokens()
    {
        string[] ids = [.. _tokens.Where(item => item.Value is OobeToken).Select(item => item.Key)];
        foreach (string id in ids)
        {
            _tokens.Remove(id);
        }

        return ids.Length;
    }

    [JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
    [JsonDerivedType(typeof(LevelUpToken), "LEVEL_UP")]
    [JsonDerivedType(typeof(JournalItemUnlockedToken), "JOURNAL_ITEM_UNLOCKED")]
    [JsonDerivedType(typeof(DailyLoginToken), "DAILY_LOGIN")]
    [JsonDerivedType(typeof(OobeAdventureCrystalToken), "OOBE_ADVENTURE_CRYSTAL")]
    [JsonDerivedType(typeof(ChallengeProgressToken), "CHALLENGE_PROGRESS")]
    [JsonDerivedType(typeof(ChallengeCompletedToken), "CHALLENGE_COMPLETED")]
    [JsonDerivedType(typeof(AdventureRewardToken), "ADVENTURE_REWARD")]
    [JsonDerivedType(typeof(OobeToken), "OOBE")]
    public abstract class Token
    {
        [JsonIgnore]
        public TypeE Type { get; init; }

        protected Token(TypeE type)
        {
            Type = type;
        }

        [JsonConverter(typeof(JsonStringEnumConverter))]
        public enum TypeE
        {
#pragma warning disable CA1707 // Identifiers should not contain underscores
            LEVEL_UP,
            JOURNAL_ITEM_UNLOCKED,
            DAILY_LOGIN,
            OOBE_ADVENTURE_CRYSTAL,
            CHALLENGE_PROGRESS,
            CHALLENGE_COMPLETED,
            ADVENTURE_REWARD,
            OOBE
#pragma warning restore CA1707 // Identifiers should not contain underscores
        }
    }

    public sealed class LevelUpToken : Token
    {
        public int Level { get; init; }
        public Rewards Rewards { get; init; }

        public LevelUpToken(int level, Rewards rewards)
            : base(TypeE.LEVEL_UP)
        {
            Level = level;
            Rewards = rewards;
        }
    }

    public sealed class JournalItemUnlockedToken : Token
    {
        public string ItemId { get; init; }

        public JournalItemUnlockedToken(string itemId)
            : base(TypeE.JOURNAL_ITEM_UNLOCKED)
        {
            ItemId = itemId;
        }
    }

    public sealed class DailyLoginToken : Token
    {
        public string Date { get; init; }
        public Rewards Rewards { get; init; }
        public string? ChallengeId { get; init; }

        public DailyLoginToken(string date, Rewards rewards, string? challengeId = null)
            : base(TypeE.DAILY_LOGIN)
        {
            Date = date;
            Rewards = rewards;
            ChallengeId = challengeId;
        }
    }

    public sealed class OobeAdventureCrystalToken : Token
    {
        public string ItemId { get; init; }
        public Rewards Rewards { get; init; }

        public OobeAdventureCrystalToken(string itemId, Rewards rewards)
            : base(TypeE.OOBE_ADVENTURE_CRYSTAL)
        {
            ItemId = itemId;
            Rewards = rewards;
        }
    }

    public sealed class ChallengeProgressToken : Token
    {
        public string ChallengeId { get; init; }
        public string ChallengeReferenceId { get; init; }

        public ChallengeProgressToken(string challengeId, string challengeReferenceId)
            : base(TypeE.CHALLENGE_PROGRESS)
        {
            ChallengeId = challengeId;
            ChallengeReferenceId = challengeReferenceId;
        }
    }

    public sealed class ChallengeCompletedToken : Token
    {
        public string ChallengeId { get; init; }
        public string ChallengeReferenceId { get; init; }

        public ChallengeCompletedToken(string challengeId, string challengeReferenceId)
            : base(TypeE.CHALLENGE_COMPLETED)
        {
            ChallengeId = challengeId;
            ChallengeReferenceId = challengeReferenceId;
        }
    }

    public sealed class AdventureRewardToken : Token
    {
        public string InstanceId { get; init; }
        public Rewards Rewards { get; init; }
        public bool Delivered { get; init; }
        public BackpackItem[] Backpack { get; init; }

        public AdventureRewardToken(string instanceId, Rewards rewards, bool delivered = false, BackpackItem[]? backpack = null)
            : base(TypeE.ADVENTURE_REWARD)
        {
            InstanceId = instanceId;
            Rewards = rewards;
            Delivered = delivered;
            Backpack = backpack ?? [];
        }

        public sealed record BackpackItem(
            string ItemId,
            int Count,
            string? InstanceId
        );
    }

    public sealed class OobeToken : Token
    {
        public string ClientType { get; init; }
        public Rewards Rewards { get; init; }
        public Dictionary<string, string>? ClientProperties { get; init; }

        public OobeToken(string clientType, Rewards rewards, Dictionary<string, string>? clientProperties = null)
            : base(TypeE.OOBE)
        {
            ClientType = clientType;
            Rewards = rewards;
            ClientProperties = clientProperties;
        }
    }
}
