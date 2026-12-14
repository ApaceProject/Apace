using System.Text.Json.Serialization;
using Apace.Common.Utils;
using Apace.DB.Models.Common;

namespace Apace.DB.Models.Player;

public sealed class ActivityLog
{
    [JsonInclude, JsonPropertyName("entries")]
    public LinkedList<Entry> _entries;

    public ActivityLog()
    {
        _entries = new();
    }

    [JsonIgnore]
    public IEnumerable<Entry> Entries => _entries;

    public ActivityLog Copy()
    {
        var activityLog = new ActivityLog();
        activityLog._entries.AddRange(_entries);
        return activityLog;
    }

    public void AddEntry(Entry entry)
        => _entries.AddLast(entry);

    public bool ReplaceEntry(Entry existing, Entry replacement)
    {
        LinkedListNode<Entry>? node = _entries.Find(existing);
        if (node is null)
        {
            return false;
        }

        node.Value = replacement;
        return true;
    }

    public void Prune()
    {
        for (LinkedListNode<Entry>? node = _entries.First; node is not null;)
        {
            LinkedListNode<Entry>? next = node.Next;
            if (node.Value.Type == Entry.TypeE.UNKNOWN)
            {
                _entries.Remove(node);
            }

            node = next;
        }

        // it is widely known that the activity log is length limited but there is only ONE person who has stated how long it was limited to and apparently it is 40 entries
        while (_entries.Count > 40)
        {
            _entries.RemoveFirst();
        }
    }

    [JsonPolymorphic(TypeDiscriminatorPropertyName = "type", IgnoreUnrecognizedTypeDiscriminators = true)]
    [JsonDerivedType(typeof(LevelUpEntry), "LEVEL_UP")]
    [JsonDerivedType(typeof(TappableEntry), "TAPPABLE")]
    [JsonDerivedType(typeof(JournalItemUnlockedEntry), "JOURNAL_ITEM_UNLOCKED")]
    [JsonDerivedType(typeof(CraftingCompletedEntry), "CRAFTING_COMPLETED")]
    [JsonDerivedType(typeof(SmeltingCompletedEntry), "SMELTING_COMPLETED")]
    [JsonDerivedType(typeof(BoostActivatedEntry), "BOOST_ACTIVATED")]
    [JsonDerivedType(typeof(ChallengeCompletedEntry), "CHALLENGE_COMPLETED")]
    [JsonDerivedType(typeof(AdventurePlayedEntry), "ADVENTURE_PLAYED")]
    [JsonDerivedType(typeof(PlayerDiedEntry), "PLAYER_DIED")]
    public class Entry
    {
        public long Timestamp { get; init; }

        [JsonIgnore]
        public TypeE Type { get; init; }

        [JsonConstructor]
        public Entry(long timestamp)
            : this(timestamp, TypeE.UNKNOWN)
        {
        }

        protected Entry(long timestamp, TypeE type)
        {
            Timestamp = timestamp;
            Type = type;
        }

        [JsonConverter(typeof(JsonStringEnumConverter))]
        public enum TypeE
        {
#pragma warning disable CA1707 // Identifiers should not contain underscores
            LEVEL_UP,
            TAPPABLE,
            JOURNAL_ITEM_UNLOCKED,
            CRAFTING_COMPLETED,
            SMELTING_COMPLETED,
            BOOST_ACTIVATED,
            CHALLENGE_COMPLETED,
            ADVENTURE_PLAYED,
            PLAYER_DIED,
            UNKNOWN,
#pragma warning restore CA1707 // Identifiers should not contain underscores
        }
    }

    public sealed class LevelUpEntry : Entry
    {
        public int Level { get; init; }

        public LevelUpEntry(long timestamp, int level)
            : base(timestamp, TypeE.LEVEL_UP)
        {
            Level = level;
        }
    }

    public sealed class TappableEntry : Entry
    {
        public Rewards Rewards { get; init; }

        public TappableEntry(long timestamp, Rewards rewards)
            : base(timestamp, TypeE.TAPPABLE)
        {
            Rewards = rewards;
        }
    }

    public sealed class JournalItemUnlockedEntry : Entry
    {
        public string ItemId { get; init; }

        public JournalItemUnlockedEntry(long timestamp, string itemId)
            : base(timestamp, TypeE.JOURNAL_ITEM_UNLOCKED)
        {
            ItemId = itemId;
        }
    }

    public sealed class CraftingCompletedEntry : Entry
    {
        public Rewards Rewards { get; init; }

        public CraftingCompletedEntry(long timestamp, Rewards rewards)
            : base(timestamp, TypeE.CRAFTING_COMPLETED)
        {
            Rewards = rewards;
        }
    }

    public sealed class SmeltingCompletedEntry : Entry
    {
        public Rewards Rewards { get; init; }

        public SmeltingCompletedEntry(long timestamp, Rewards rewards)
            : base(timestamp, TypeE.SMELTING_COMPLETED)
        {
            Rewards = rewards;
        }
    }

    public sealed class BoostActivatedEntry : Entry
    {
        public string ItemId { get; init; }

        public BoostActivatedEntry(long timestamp, string itemId)
            : base(timestamp, TypeE.BOOST_ACTIVATED)
        {
            ItemId = itemId;
        }
    }

    public sealed class ChallengeCompletedEntry : Entry
    {
        public string ReferenceId { get; init; }
        public string Duration { get; init; }
        public int Order { get; init; }
        public bool IsFinalSeasonChallenge { get; init; }
        public Rewards Rewards { get; init; }

        public ChallengeCompletedEntry(long timestamp, string referenceId, string duration, int order, bool isFinalSeasonChallenge, Rewards rewards)
            : base(timestamp, TypeE.CHALLENGE_COMPLETED)
        {
            ReferenceId = referenceId;
            Duration = duration;
            Order = order;
            IsFinalSeasonChallenge = isFinalSeasonChallenge;
            Rewards = rewards;
        }
    }

    public sealed class AdventurePlayedEntry : Entry
    {
        public string InstanceId { get; init; }
        public string GameplayMode { get; init; }
        public Rewards Rewards { get; init; }

        public AdventurePlayedEntry(long timestamp, string instanceId, string gameplayMode, Rewards rewards)
            : base(timestamp, TypeE.ADVENTURE_PLAYED)
        {
            InstanceId = instanceId;
            GameplayMode = gameplayMode;
            Rewards = rewards;
        }
    }

    public sealed class PlayerDiedEntry : Entry
    {
        public PlayerDiedEntry(long timestamp)
            : base(timestamp, TypeE.PLAYER_DIED)
        {
        }
    }
}
