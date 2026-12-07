namespace Apace.Tests;

// The panel's global rule: NO page or panel-side service may start a
// component on its own (not on init, not on load, not as a side effect of an
// action) — components are started only by the explicit Start buttons on the
// Server Status page and by the enabled autostart. The buildplate import is
// the single exception: it starts the object store IT needs for its own
// duration and stops it again after (restore). This locks the rule where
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
    // - ServerManager.cs — the manager the buttons and autostart delegate to,
    //   including the import's temporary Object Store start/stop pair
    // - ImportBuildplate.razor — the ONE page exception: the import starts the
    //   Object Store it needs for its own duration and stops it again after
    //   (restore), see the temporary-start test below; never the preview-only
    //   components (event bus / Buildplate Launcher)
    // - Buildplates.razor — the community import ("Import by community code")
    //   is an import flow too and uses the same import-scoped temporary
    //   Object Store start/stop pair as the import page (restore after)
    // - ComponentSupervisor.cs — crash supervision, restarts only auto-restart components
    private static readonly string[] AllowedFiles =
    [
        "ServerStatus.razor",
        "ServerStatus.razor.cs",
        "Program.cs",
        "ServerManager.cs",
        "ImportBuildplate.razor",
        "Buildplates.razor",
        "ComponentSupervisor.cs",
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
        // The import-scoped temporary start/stop pair — only the import page
        // (allowlisted above) and ServerManager itself may use them.
        "StartObjectStoreForImportAsync(",
        "StopObjectStoreAfterImportAsync(",
        "ImportComponentScope.OpenAsync(",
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

    // The import may start the object store, but ONLY as a temporary,
    // import-scoped start: whatever it starts must be stopped again —
    // symmetrically, on every path (success, per-file errors, a failing
    // import). Acquiring the scope with `await using` is what guarantees the
    // restore runs in finally semantics; a bare call without the using would
    // leave the store running after a failed import.
    [Theory]
    [InlineData("ImportBuildplate.razor")] // the file-upload import page
    [InlineData("Buildplates.razor")] // the community (import by code) import
    public void ImportTemporaryStartIsPairedWithTheStop(string pageName)
    {
        string page = Directory
            .EnumerateFiles(FindLauncherUiSourceDir(), pageName, SearchOption.AllDirectories)
            .Single();

        string[] lines = File.ReadAllLines(page);
        List<string> acquisitions = lines.Where(line => line.Contains("ImportComponentScope.OpenAsync(")).ToList();

        Assert.True(acquisitions.Count == 1,
            $"{pageName} must acquire exactly one import component scope (the object store), found {acquisitions.Count}.");
        Assert.True(acquisitions[0].Contains("await using"),
            $"The import scope must be acquired with `await using` so its restore (stop) runs on every path: {acquisitions[0].Trim()}");
        Assert.Contains(lines, line => line.Contains("await using (importComponents)"));
    }
}
