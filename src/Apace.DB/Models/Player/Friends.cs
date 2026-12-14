using System.Text.Json.Serialization;

namespace Apace.DB.Models.Player;

public sealed class Friends
{
    [JsonInclude]
    public string? FriendCode { get; set; }

    [JsonInclude]
    public bool HideSessions { get; set; }

    [JsonInclude]
    public long LastSeen { get; set; }

    [JsonInclude]
    public List<string> Blocked { get; set; } = [];

    [JsonInclude]
    public List<DeclineEntry> Declines { get; set; } = [];

    [JsonInclude]
    public List<FriendEntry> Members { get; set; } = [];

    [JsonInclude]
    public List<FriendRequestEntry> Incoming { get; set; } = [];

    [JsonInclude]
    public List<FriendRequestEntry> Outgoing { get; set; } = [];

    public bool IsFriend(string playerId)
        => Members.Any(entry => entry.PlayerId == playerId);

    public bool HasBlocked(string playerId)
        => Blocked.Contains(playerId);

    public bool HasIncoming(string playerId)
        => Incoming.Any(entry => entry.PlayerId == playerId);

    public bool HasOutgoing(string playerId)
        => Outgoing.Any(entry => entry.PlayerId == playerId);

    public sealed class DeclineEntry
    {
        [JsonInclude]
        public string PlayerId { get; set; } = "";

        [JsonInclude]
        public long At { get; set; }

        [JsonInclude]
        public int Count { get; set; }
    }

    public sealed class FriendEntry
    {
        [JsonInclude]
        public string PlayerId { get; set; } = "";

        [JsonInclude]
        public long Since { get; set; }
    }

    public sealed class FriendRequestEntry
    {
        [JsonInclude]
        public string PlayerId { get; set; } = "";

        [JsonInclude]
        public long Sent { get; set; }
    }
}
