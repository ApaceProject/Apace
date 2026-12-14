
using System.Text.Json.Serialization;
using Apace.ApiServer.Utils;

namespace Apace.ApiServer.Types.Common;

public sealed record Token(
    Token.Type ClientType,
    Dictionary<string, string> ClientProperties,
    Rewards Rewards,
    Token.LifetimeE Lifetime
)
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum Type
    {
#pragma warning disable CA1707 // Identifiers should not contain underscores
        [JsonStringEnumMemberName("adv_zyki")]
        LEVEL_UP,
        [JsonStringEnumMemberName("redeemtappable")]
        TAPPABLE,
        [JsonStringEnumMemberName("item.unlocked")]
        JOURNAL_ITEM_UNLOCKED,
        [JsonStringEnumMemberName("daily.login")]
        DAILY_LOGIN,
        [JsonStringEnumMemberName("oobe.adventure_crystal")]
        OOBE_ADVENTURE_CRYSTAL,
        [JsonStringEnumMemberName("challenge.progress")]
        CHALLENGE_PROGRESS,
        [JsonStringEnumMemberName("challenge.completed")]
        CHALLENGE_COMPLETED,
        [JsonStringEnumMemberName(ClientTokenTypes.AdventureReward)]
        ADVENTURE_REWARD,
        [JsonStringEnumMemberName(ClientTokenTypes.OobePermissions)]
        OOBE_PERMISSIONS,
        [JsonStringEnumMemberName(ClientTokenTypes.OobeTappableReward)]
        OOBE_TAPPABLE_REWARD,
        [JsonStringEnumMemberName(ClientTokenTypes.OobeSpawnCrystal)]
        OOBE_SPAWN_CRYSTAL,
        [JsonStringEnumMemberName(ClientTokenTypes.OobeInAr)]
        OOBE_IN_AR,
        [JsonStringEnumMemberName(ClientTokenTypes.OobeFakeTappable)]
        OOBE_FAKE_TAPPABLE,
        [JsonStringEnumMemberName(ClientTokenTypes.OobeChallenges)]
        OOBE_CHALLENGES,
        [JsonStringEnumMemberName(ClientTokenTypes.OobeChallengesVisible)]
        OOBE_CHALLENGES_VISIBLE,
        [JsonStringEnumMemberName(ClientTokenTypes.OobeJournal)]
        OOBE_JOURNAL,
        [JsonStringEnumMemberName(ClientTokenTypes.OobeFakeMap)]
        OOBE_FAKE_MAP,
        [JsonStringEnumMemberName(ClientTokenTypes.OobeMapPermissions)]
        OOBE_MAP_PERMISSIONS,
        [JsonStringEnumMemberName(ClientTokenTypes.OobeComplete)]
        OOBE_COMPLETE,
        [JsonStringEnumMemberName(ClientTokenTypes.OobeSeasonPickChallenge)]
        OOBE_SEASON_PICK_CHALLENGE
#pragma warning restore CA1707 // Identifiers should not contain underscores
    }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum LifetimeE
    {
        [JsonStringEnumMemberName("Persistent")]
        PERSISTENT,
        [JsonStringEnumMemberName("Transient")]
        TRANSIENT
    }
}
