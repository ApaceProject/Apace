using System.Text;

namespace Apace.ApiServer.Utils;

// the client matches clientType by its FNV-1a hash
internal static class ClientTokenTypes
{
    public const string AdventureReward = "adventure.reward.khx6bcq";
    public const uint AdventureRewardHash = 0xe37ab0e7;

    public const string OobePermissions = "oobe.permissions";
    public const string OobeTappableReward = "oobe.adventure.tappable_reward";
    public const string OobeSpawnCrystal = "oobe.adventure.spawn_crystal";
    public const string OobeInAr = "oobe.adventure.in_ar";
    public const string OobeFakeTappable = "oobe.fake_tappable";
    public const string OobeChallenges = "oobe.challenges";
    public const string OobeChallengesVisible = "oobe.challenges.visible";
    public const string OobeJournal = "oobe.journal";
    public const string OobeFakeMap = "oobe.fake_map";
    public const string OobeMapPermissions = "oobe.map_permissions";
    public const string OobeComplete = "oobe.complete";
    public const string OobeSeasonPickChallenge = "oobe.season.pick_challenge";

    public static readonly IReadOnlyDictionary<string, uint> OobeHashes = new Dictionary<string, uint>
    {
        [OobePermissions] = 0x27686958,
        [OobeTappableReward] = 0x409dab05,
        [OobeSpawnCrystal] = 0x0525918c,
        [OobeInAr] = 0x656484e5,
        [OobeFakeMap] = 0x34ac1080,
        [OobeMapPermissions] = 0x373306f9,
        [OobeFakeTappable] = 0xb2758e9d,
        [OobeChallenges] = 0x51c31232,
        [OobeChallengesVisible] = 0x3cc2c9d6,
        [OobeJournal] = 0x95390f13,
        [OobeComplete] = 0xcf422c6b,
        [OobeSeasonPickChallenge] = 0x666f912e,
    };

    public static bool IsOobe(string clientType)
        => OobeHashes.TryGetValue(clientType, out uint hash) && Fnv1a32(clientType) == hash;

    public static uint Fnv1a32(string value)
    {
        uint hash = 0x811c9dc5;
        foreach (byte b in Encoding.UTF8.GetBytes(value))
        {
            hash ^= b;
            hash *= 0x01000193;
        }

        return hash;
    }
}
