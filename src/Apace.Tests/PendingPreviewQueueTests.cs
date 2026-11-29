using Apace.BuildplateImporter;

namespace Apace.Tests;

// The pending-preview queue backs the "apply the world data the next time
// the Buildplate Launcher runs" behavior: templates imported while the
// launcher was not running are queued in a JSON file, so the queue must
// survive a "panel restart" (a fresh instance reading the same file) and
// stay deduplicated.
public sealed class PendingPreviewQueueTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "apace-pending-preview-" + Guid.NewGuid().ToString("N")));
    private readonly string _path;

    public PendingPreviewQueueTests()
    {
        _path = Path.Combine(_root.FullName, "pending-buildplate-previews.json");
    }

    public void Dispose()
    {
        _root.Delete(true);
    }

    [Fact]
    public void EnqueueStoresAndDeduplicates()
    {
        var queue = new PendingPreviewQueue(_path);

        Assert.True(queue.Enqueue("a"));
        Assert.False(queue.Enqueue("a"));
        Assert.True(queue.Enqueue("b"));

        Assert.Equal(2, queue.Count);
        Assert.Equal(["a", "b"], queue.Snapshot());
    }

    [Fact]
    public void QueueSurvivesRestartAsSeparateFileInstance()
    {
        new PendingPreviewQueue(_path).Enqueue("template-1");
        new PendingPreviewQueue(_path).Enqueue("template-2");

        var reloaded = new PendingPreviewQueue(_path);

        Assert.False(reloaded.IsEmpty);
        Assert.Equal(["template-1", "template-2"], reloaded.Snapshot());
    }

    [Fact]
    public void RemoveDropsTheEntryAndPersists()
    {
        var queue = new PendingPreviewQueue(_path);
        queue.Enqueue("a");
        queue.Enqueue("b");

        Assert.True(queue.Remove("a"));
        Assert.False(queue.Remove("a"));

        Assert.Equal(["b"], new PendingPreviewQueue(_path).Snapshot());
    }

    [Fact]
    public void MissingFileStartsEmpty()
    {
        var queue = new PendingPreviewQueue(_path);

        Assert.True(queue.IsEmpty);
        Assert.Empty(queue.Snapshot());
    }

    [Fact]
    public void CorruptQueueFileStartsEmpty()
    {
        File.WriteAllText(_path, "not json at all");

        var queue = new PendingPreviewQueue(_path);

        Assert.True(queue.IsEmpty);
        Assert.True(queue.Enqueue("fresh"));
        Assert.Equal(["fresh"], new PendingPreviewQueue(_path).Snapshot());
    }
}
