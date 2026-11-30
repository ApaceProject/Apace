namespace Apace.Tests;

// The panel's global rule: NO page or panel-side service may start a
// component on its own (not on init, not on load, not as a side effect of an
// action) — components are started only by the explicit Start buttons on the
// Server Status page and by the enabled autostart. This locks the rule where
// regressions come from (the UI layer): every LauncherUI source file outside
// the allowlist must be free of component-start calls, and a page-triggered
// status refresh must always disable the crash supervisor so it can never
// (re)start a dead panel-started component either.
//
// The scan runs against the source tree the tests are executed from, so it
// fails fast when that tree cannot be located instead of silently passing.
public sealed class PanelPagesStartNothingTests
{
    private const string LauncherUiDir = "Apace.LauncherUI";

    // The only LauncherUI files allowed to (re)start components:
    // - ServerStatus.razor — the user's explicit Start / Start All buttons,
    //   plus the crash supervision driven from the component status page
    // - Program.cs — the APACE_AUTOSTART / settings autostart boot
    // - ServerManager.cs — the manager the buttons and autostart delegate to
    private static readonly string[] AllowedFiles =
    [
        "ServerStatus.razor",
        "ServerStatus.razor.cs",
        "Program.cs",
        "ServerManager.cs",
    ];

    // Call patterns that launch or (re)start a component. Searched with the
    // opening parenthesis so references in comments do not false-positive.
    private static readonly string[] StartCalls =
    [
        "EnsureComponentsOnline(",
        "StartComponents(",
        "ServerManager.Start(",
        "ServerManager.Restart(",
        "EventBusServer.Run(",
        "ObjectStoreServer.Run(",
        "BuildplateLauncher.Run(",
        "ApiServer.Run(",
        "TappablesGenerator.Run(",
        "TileRenderer.Run(",
    ];

    private static string FindLauncherUiSourceDir()
    {
        string? directory = Path.GetFullPath(AppContext.BaseDirectory);

        while (directory is not null)
        {
            string candidate = Path.Combine(directory, "src", LauncherUiDir);

            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            directory = Path.GetDirectoryName(directory);
        }

        throw new InvalidOperationException(
            "Could not locate the LauncherUI source tree — these tests must run from the repository checkout.");
    }

    private static IEnumerable<(string File, string Content)> PanelSources()
    {
        foreach (string pattern in new[] { "*.razor", "*.cs" })
        {
            foreach (string path in Directory.EnumerateFiles(FindLauncherUiSourceDir(), pattern, SearchOption.AllDirectories))
            {
                // Build outputs (generated copies) are not the sources this
                // assertion is about.
                if (path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                    || path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
                {
                    continue;
                }

                yield return (Path.GetFileName(path), File.ReadAllText(path));
            }
        }
    }

    [Fact]
    public void NoPanelSourceStartsComponentsOutsideTheAllowlist()
    {
        List<string> violations = [];

        foreach (var (file, content) in PanelSources())
        {
            if (AllowedFiles.Contains(file))
            {
                continue;
            }

            foreach (string startCall in StartCalls)
            {
                if (content.Contains(startCall))
                {
                    violations.Add($"{file} contains a component-start call: {startCall}");
                }
            }
        }

        Assert.True(violations.Count == 0,
            "Panel UI files must never start components (only the Server Status page's Start buttons and the enabled autostart may):\n"
            + string.Join("\n", violations));
    }

    [Fact]
    public void PagesRefreshComponentStatusesWithoutSupervision()
    {
        List<string> violations = [];

        foreach (var (file, content) in PanelSources())
        {
            if (AllowedFiles.Contains(file))
            {
                continue;
            }

            foreach (string line in content.Split('\n'))
            {
                if (line.Contains("RefreshComponentStatuses(") && !line.Contains("superviseComponents: false"))
                {
                    violations.Add($"{file} refreshes component statuses without superviseComponents: false: {line.Trim()}");
                }
            }
        }

        Assert.True(violations.Count == 0,
            "A page-triggered status refresh must disable the crash supervisor (superviseComponents: false),\n"
            + "otherwise a page can (re)start a dead panel-started component via the supervised refresh:\n"
            + string.Join("\n", violations));
    }
}
