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

    [JsonInclude]
    public bool OobeRegrant { get; set; }

    [JsonInclude]
    public bool OobeChallengeClaimed { get; set; }

    [JsonInclude]
    public long? OobeChallengeCompletedAtUtc { get; set; }

    [JsonInclude]
    public string? OobeStartAt { get; set; }

    public bool IsOobeDue(bool forEveryone)
        => OobeVersion == 0 && !OobeSkipped && (OobeEligible || OobeRegrant || forEveryone);

    public bool SkipsSavedDataCheck(bool forEveryone)
        => OobeRegrant || forEveryone;

    public void ResetOobe(string? startAt = null)
    {
        OobeStartAt = startAt;
        OobeVersion = 0;
        OobeGrantedAtUtc = null;
        OobeSkipped = false;
        OobeEligible = false;
        OobeRegrant = true;
        OobeRedeemed.Clear();
        OobeChallengeClaimed = false;
        OobeChallengeCompletedAtUtc = null;
    }

    public void SkipOobe()
    {
        OobeSkipped = true;
    }
}
