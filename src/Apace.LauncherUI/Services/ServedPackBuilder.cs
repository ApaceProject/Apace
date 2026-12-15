using System.Globalization;
using MCEPatcher.Core;

namespace Apace.LauncherUI.Services;

public static class ServedPackBuilder
{
    public const int VersionStep = 100;

    public const string ServedFileName = "vanilla.served.zip";

    public static string? Ensure(bool friendsScreens, bool removeSunsetButtons, Serilog.ILogger logger)
        => Ensure(Path.Combine(Program.StaticDataDir, "resourcepacks"), friendsScreens, removeSunsetButtons, logger);

    public static string? Ensure(string resourcePackDir, bool friendsScreens, bool removeSunsetButtons, Serilog.ILogger logger)
    {
        string stockPath = Path.GetFullPath(Path.Combine(resourcePackDir, "vanilla.zip"));
        string servedPath = Path.GetFullPath(Path.Combine(resourcePackDir, ServedFileName));
        string statePath = servedPath + ".state";

        try
        {
            string[] state = File.Exists(statePath) ? File.ReadAllLines(statePath) : [];
            int lastPatch = state.Length == 3 && int.TryParse(state[1], NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) ? parsed : -1;
            if (lastPatch < 0 && !friendsScreens && !removeSunsetButtons)
            {
                return null;
            }

            var stock = new FileInfo(stockPath);
            if (!stock.Exists)
            {
                logger.Warning($"The served resource pack is built from {stockPath}, which is missing");
                return null;
            }

            string[] changes = [.. new[] { friendsScreens ? "friends" : null, removeSunsetButtons ? "sunset" : null }.OfType<string>()];
            string kind = changes.Length == 0 ? "stock" : string.Join('+', changes);
            string source = friendsScreens
                ? $"{stock.Length}|{stock.LastWriteTimeUtc.Ticks}|{FriendsScreensUi.Revision()}"
                : $"{stock.Length}|{stock.LastWriteTimeUtc.Ticks}";
            if (lastPatch >= 0 && state[0] == kind && state[2] == source && File.Exists(servedPath))
            {
                return servedPath;
            }

            int[] version = ServedResourcePack.ReadHeaderVersion(stockPath);
            int patch = Math.Max(lastPatch, version[2]) + VersionStep;
            logger.Information(changes.Length == 0
                ? "Building the stock resource pack under a newer version, so clients that had the changed pack switch back"
                : $"Building the resource pack with: {string.Join(", ", changes)}");
            ServedResourcePack.Build(stockPath, servedPath, new ServedResourcePack.Options
            {
                FriendsScreens = friendsScreens,
                RemoveSunsetButtons = removeSunsetButtons,
                HeaderVersion = [version[0], version[1], patch],
            });
            File.WriteAllLines(statePath, [kind, patch.ToString(CultureInfo.InvariantCulture), source]);
            logger.Information($"Resource pack {version[0]}.{version[1]}.{patch} ready: {servedPath}");
            return servedPath;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        {
            logger.Error($"Could not build the served resource pack, serving the stock pack: {exception.Message}");
            return null;
        }
    }
}
