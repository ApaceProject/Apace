using System.Text.Json.Serialization;

namespace Apace.DB.Models.Global;

public sealed class FriendCodeOwner
{
    [JsonInclude]
    public string? PlayerId { get; set; }
}
