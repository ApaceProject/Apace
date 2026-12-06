using System.Text.Json.Serialization;

namespace Apace.DB.Models.Player;

public sealed class TokenClaims
{
    [JsonInclude]
    public string? LastDailyLoginDate { get; set; }

    [JsonInclude]
    public int DailyLoginStreak { get; set; }

    [JsonInclude]
    public bool OobeAdventureCrystalGranted { get; set; }

    [JsonInclude]
    public bool OobeAdventureCrystalRedeemed { get; set; }

    [JsonInclude]
    public bool OobeEligible { get; set; }

    [JsonInclude]
    public int OobeVersion { get; set; }

    [JsonInclude]
    public long? OobeGrantedAtUtc { get; set; }

    [JsonInclude]
    public HashSet<string> OobeRedeemed { get; set; } = [];

    [JsonInclude]
    public bool OobeSkipped { get; set; }

    [JsonInclude]
    public HashSet<string> RedeemedDailyLoginDates { get; set; } = [];

    [JsonInclude]
    public HashSet<string> RedeemedChallengeRewardKeys { get; set; } = [];

    [JsonIgnore]
    public bool OobeGrantPending => OobeEligible && OobeVersion == 0 && !OobeSkipped;

    public void SkipOobe()
    {
        OobeSkipped = true;
    }
}
