namespace Apace.ApiServer.Utils;

internal static class PlayerHealthPolicy
{
    public static bool UsesHealth(BuildplateInstancesManager.InstanceType type)
        => type is BuildplateInstancesManager.InstanceType.PLAY
            or BuildplateInstancesManager.InstanceType.SHARED_PLAY
            or BuildplateInstancesManager.InstanceType.ENCOUNTER
            or BuildplateInstancesManager.InstanceType.PLAYER_ADVENTURE;

    public static float InitialHealth(bool resetsEachSession, BuildplateInstancesManager.InstanceType type, int storedHealth, float maxHealth)
        => UsesHealth(type) && !resetsEachSession ? float.Min(storedHealth, maxHealth) : maxHealth;

    public static bool PersistsOnDisconnect(bool resetsEachSession, BuildplateInstancesManager.InstanceType type)
        => UsesHealth(type) && !resetsEachSession;

    public const int HealthAfterDeath = 10;

    public static int HealthAfterSession(float reportedHealth)
        => reportedHealth > 0 ? (int)MathF.Ceiling(reportedHealth) : HealthAfterDeath;

    public static int ProfileHealth(bool resetsEachSession, int storedHealth, int maxHealth)
        => resetsEachSession ? maxHealth : int.Min(storedHealth, maxHealth);
}
