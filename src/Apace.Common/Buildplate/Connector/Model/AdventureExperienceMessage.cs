#pragma warning disable IDE0130 // Namespace does not match folder structure
namespace Apace.Buildplate.Connector.Model;
#pragma warning restore IDE0130 // Namespace does not match folder structure

public sealed record AdventureExperienceMessage(
    string InstanceId,
    string PlayerId,
    int Amount,
    int Total
)
{
    public const string EventType = "adventureExperience";

    public static string QueueName(string instanceId)
        => AdventureChestLootMessage.QueueName(instanceId);

    public static IEnumerable<string> QueueNames(string instanceId)
        => AdventureChestLootMessage.QueueNames(instanceId);
}
