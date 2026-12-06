using Serilog;
using Apace.StaticData;

namespace Apace.ApiServer.Utils;

public static class TutorialAdventure
{
    public static bool IsTutorialTemplate(StaticData.StaticData staticData, string? templateId)
        => templateId is not null && staticData.AdventuresConfig.GetBuildplateFolder(templateId) == AdventureChestRewards.TutorialFolder;

    public static bool EndAfterChest(TappablesManager tappablesManager, StaticData.StaticData staticData, BuildplateInstancesManager.InstanceInfo instanceInfo)
    {
        if (instanceInfo.Type is not BuildplateInstancesManager.InstanceType.PLAYER_ADVENTURE ||
            instanceInfo.PlayerId is null ||
            instanceInfo.EncounterId is null ||
            !IsTutorialTemplate(staticData, instanceInfo.BuildplateId))
        {
            return false;
        }

        if (!tappablesManager.EndPlayerAdventure(instanceInfo.PlayerId, instanceInfo.EncounterId))
        {
            return false;
        }

        Log.Information("Tutorial adventure {AdventureId} of {PlayerId} ended with its chest in instance {InstanceId}", instanceInfo.EncounterId, instanceInfo.PlayerId, instanceInfo.InstanceId);
        return true;
    }
}
