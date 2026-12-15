using Apace.Common.Utils;
using Apace.LauncherUI.Programs;

namespace Apace.Tests;

/// <summary>
/// The bridge jar shipped in the 1.20.4 content image is a newer fountain
/// build than the stock 0.0.1 jar (built by the Fountain-bridge CI with the
/// mob translator cases). The runtime resolves the jar by pattern, not by
/// file name - these tests pin down that a content image carrying only
/// fountain-0.0.2 boots the bridge without any manual jar swap, and that
/// nothing regresses to a below-minimum or wrong-major jar.
/// </summary>
public sealed class ServerJarResolutionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "apace-jar-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private void Touch(string fileName)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, fileName), "jar");
    }

    private bool TryResolve(out string? path)
        => File.TryFindCompatibleFile(
            _dir,
            BuildplateLauncher.MinimumFountainBridgeVersion,
            "fountain-{{version}}-SNAPSHOT-jar-with-dependencies.jar",
            out path);

    [Fact]
    public void NewestVersionWinsWhenBothJarsArePresent()
    {
        Touch("fountain-0.0.1-SNAPSHOT-jar-with-dependencies.jar");
        Touch("fountain-0.0.2-SNAPSHOT-jar-with-dependencies.jar");

        Assert.True(TryResolve(out var path));
        Assert.Equal("fountain-0.0.2-SNAPSHOT-jar-with-dependencies.jar", Path.GetFileName(path));
    }

    [Fact]
    public void ContentImageScenario_NewerJarAloneResolves()
    {
        // exactly what the content image ships: the rebuilt jar replaces
        // the stock one in server_jars before publish
        Touch("fountain-0.0.2-SNAPSHOT-jar-with-dependencies.jar");

        Assert.True(TryResolve(out var path));
        Assert.Equal("fountain-0.0.2-SNAPSHOT-jar-with-dependencies.jar", Path.GetFileName(path));
    }

    [Fact]
    public void WrongMajorIsRejected()
    {
        // a hypothetical fountain-1.x build is a different bridge line and
        // must never silently replace the 0.x one the panel was built for
        Touch("fountain-1.0.0-SNAPSHOT-jar-with-dependencies.jar");

        Assert.False(TryResolve(out _));
    }

    [Fact]
    public void MultiDigitVersionsSortNumerically()
    {
        Touch("fountain-0.0.9-SNAPSHOT-jar-with-dependencies.jar");
        Touch("fountain-0.0.10-SNAPSHOT-jar-with-dependencies.jar");

        Assert.True(TryResolve(out var path));
        Assert.Equal("fountain-0.0.10-SNAPSHOT-jar-with-dependencies.jar", Path.GetFileName(path));
    }

    [Fact]
    public void UnrelatedFilesAreIgnored()
    {
        Touch("buildplate-connector-plugin-0.0.1-SNAPSHOT-jar-with-dependencies.jar");
        Touch("fountain-0.0.2-SNAPSHOT-jar-with-dependencies.jar");

        Assert.True(TryResolve(out var path));
        Assert.Equal("fountain-0.0.2-SNAPSHOT-jar-with-dependencies.jar", Path.GetFileName(path));
    }
}
