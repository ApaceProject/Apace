using System.Text.Json.Serialization;

namespace Apace.DB.Models.Player;

public sealed class PlayerStats
{
    [JsonInclude]
    public int Deaths { get; set; }

    [JsonInclude]
    public int ItemsCrafted { get; set; }

    [JsonInclude]
    public int ItemsSmelted { get; set; }

    [JsonInclude]
    public int BuildplateSeconds { get; set; }

    [JsonInclude]
    public int AdventuresPlayed { get; set; }

    [JsonInclude]
    public bool LogSeeded { get; set; }
}
