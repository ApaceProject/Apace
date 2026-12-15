// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;

namespace Apace.ContentUpdate;

/// <summary>
/// The persisted nether event window: the end timestamp and the steady map
/// theme to revert to, written to <c>nether-window.json</c> in the staticdata
/// directory by the tappables generator when a window opens, cleared when it
/// closes. The panel reads it at component start so a boot mid-event does not
/// "heal" the nether palette back to the steady theme before the revert.
/// </summary>
public static class NetherWindowState
{
    /// <summary>The window file, beside the tappables pool in the staticdata directory.</summary>
    public static string PathFor(string staticDataDir)
        => System.IO.Path.Combine(staticDataDir, "nether-window.json");

    /// <summary>The active window's end (epoch ms) and the steady theme to revert to, or null when no window is recorded.</summary>
    public static (long End, string Steady)? TryRead(string staticDataDir)
    {
        string path = PathFor(staticDataDir);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            JsonNode? root = JsonNode.Parse(File.ReadAllText(path));
            long? end = root?["end"]?.GetValue<long>();
            string? steady = root?["steady"]?.GetValue<string>();
            if (end is null || steady is null)
            {
                return null;
            }

            return (end.Value, steady);
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return null;
        }
    }

    /// <summary>True while the recorded window has not ended yet.</summary>
    public static bool IsActive((long End, string Steady) window, long now)
        => now < window.End;

    /// <summary>Records the window and the theme to revert to.</summary>
    public static void Write(string staticDataDir, long end, string steady)
    {
        File.WriteAllText(PathFor(staticDataDir), new JsonObject
        {
            ["end"] = end,
            ["steady"] = steady,
        }.ToJsonString(JsonOpts));
    }

    /// <summary>Clears the window record - the event ended.</summary>
    public static void Clear(string staticDataDir)
    {
        string path = PathFor(staticDataDir);
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
}
