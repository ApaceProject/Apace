using Microsoft.Data.Sqlite;
using Serilog;
using Apace.Buildplate.Model;
using Apace.BuildplateImporter;
using Apace.DB;
using Apace.ObjectStore.Client;
using Apace.ObjectStore.Server;

namespace Apace.Tests;

// The panel's buildplate import lifecycle (new contract, replacing the fully
// passive store gate of f84ac8d/ff6ff9c): the import STARTS whatever it needs
// for its own duration — the object store — and STOPS it again when the import
// is finished, success or error; a store that was already running before the
// import is left exactly as it was. The preview-only components (event bus /
// Buildplate Launcher) are never started by the import: with no event bus
// running at all, ImportTemplateAsync still stores the row, the world data
// and an empty preview object, and the template id goes to the pending-preview
// queue (applied once the Buildplate Launcher is online).
[Collection("Database")]
public sealed class BuildplateImportStoreEnqueueTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "apace-import-store-" + Guid.NewGuid().ToString("N")));
    private readonly int _port;
    private readonly NetworkServer _server;
    private readonly Task _runTask;
    private readonly EarthDB _earthDB;
    private readonly string _queuePath;

    public BuildplateImportStoreEnqueueTests()
    {
        // Reserve a free loopback port, then hand it to the object store
        // server (the only server the import needs — the test runs with NO
        // event bus at all).
        var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        _port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        _server = new NetworkServer(new Server(new DataStore(Directory.CreateDirectory(Path.Combine(_root.FullName, "object_store")))), _port);
        _runTask = _server.RunAsync();

        _earthDB = EarthDB.Open(Path.Combine(_root.FullName, "earth.db"));
        _queuePath = Path.Combine(_root.FullName, "pending-buildplate-previews.json");
    }

    public void Dispose()
    {
        _server.Dispose();
        _earthDB.Dispose();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        SqliteConnection.ClearAllPools();
        _root.Delete(true);
    }

    private async Task<ObjectStoreClient> ConnectAsync()
    {
        var client = await ObjectStoreClient.ConnectAsync($"127.0.0.1:{_port}");

        // The probe connection verifies reachability; give the accept loop a
        // moment so the first real command cannot race the listener startup.
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                string? ping = await client.StoreAsync("ping"u8.ToArray());
                if (ping is not null)
                {
                    return client;
                }
            }
            catch (Exception) when (attempt < 20)
            {
            }

            if (attempt >= 20)
            {
                throw new InvalidOperationException("ObjectStore test server never became reachable");
            }

            await Task.Delay(50);
        }
    }

    [Fact]
    public async Task ImportWithoutEventBusStoresAndQueues()
    {
        // Exactly the importer the panel builds when the preview generator is
        // offline: no event bus client at all (the page passes createEventBus:
        // false). If the import needed anything beyond the object store and
        // the SQLite file, this would fail — nothing else is running.
        ObjectStoreClient objectStore = await ConnectAsync();
        await using var importer = new Importer(_earthDB, null, objectStore, Log.Logger);

        string templateId = Guid.NewGuid().ToString();
        using var zip = BuildZip();
        var result = await importer.ImportTemplateAsync(templateId, "No-bus import", zip);

        // Stored without a preview — the preview is the only part that needs
        // another service (the Buildplate Launcher over the event bus).
        Assert.True(result.Stored);
        Assert.False(result.PreviewGenerated);

        // The row is queryable and points at stored objects.
        var template = (await new EarthDB.ObjectQuery(false)
            .GetBuildplate(templateId)
            .ExecuteAsync(_earthDB))
            .GetBuildplate(templateId);

        Assert.NotNull(template);
        Assert.Equal("No-bus import", template!.Name);
        Assert.False(string.IsNullOrEmpty(template.ServerDataObjectId));
        Assert.False(string.IsNullOrEmpty(template.PreviewObjectId));

        // The world data round-trips from the object store (the store half).
        byte[]? serverData = await importer.ObjectStoreClient.GetAsync(template.ServerDataObjectId);
        Assert.NotNull(serverData);

        WorldData? reloaded = await WorldData.LoadFromZipAsync(new MemoryStream(serverData), Log.Logger);
        Assert.NotNull(reloaded);
        Assert.Equal(16, reloaded!.Size);
        Assert.Equal(63, reloaded.Offset);
        Assert.False(reloaded.Night);

        // The preview object is stored but empty (the STORE 0 contract) — the
        // game-side listing turns it into an empty preview model, not a drop.
        byte[]? preview = await importer.ObjectStoreClient.GetAsync(template.PreviewObjectId);
        Assert.NotNull(preview);
        Assert.Empty(preview);

        // The enqueue half: the preview-less template lands in the
        // pending-preview queue and survives a "panel restart" (a fresh queue
        // instance reading the same file), so it is applied for preview
        // generation the next time the Buildplate Launcher is online.
        var queue = new PendingPreviewQueue(_queuePath);
        Assert.True(queue.Enqueue(templateId));

        PendingPreviewQueue reloadedQueue = new(_queuePath);
        Assert.False(reloadedQueue.IsEmpty);
        Assert.Equal([templateId], reloadedQueue.Snapshot());
    }

    // New contract: an import with NOTHING running starts the object store
    // for its own duration and stops it again afterwards (the state from
    // before the import is restored).
    [Fact]
    public async Task ImportWithNothingRunningStartsTheStoreForTheImportAndStopsItAfter()
    {
        int port = ReservePort();
        using var store = new ImportStartedStore(port);
        bool storeRunning = false;

        await using var scope = await ImportComponentScope.OpenAsync(
            () =>
            {
                if (storeRunning)
                {
                    return Task.FromResult<bool?>(false);
                }

                storeRunning = store.Start();
                return Task.FromResult<bool?>(storeRunning);
            },
            () =>
            {
                store.Stop();
                storeRunning = false;
                return Task.CompletedTask;
            },
            Log.Logger);

        Assert.NotNull(scope);
        Assert.True(scope.StartedByImport);

        // The import runs while the store it started is up: a real import
        // round-trip through the temporarily started store.
        ObjectStoreClient client = await ConnectToAsync(port);
        await using var importer = new Importer(_earthDB, null, client, Log.Logger);
        var result = await importer.ImportTemplateAsync(Guid.NewGuid().ToString(), "Temp-store import", BuildZip());
        Assert.True(result.Stored);

        // Symmetric restore: the store the import started is stopped again.
        await scope.DisposeAsync();
        Assert.False(storeRunning);
        await Assert.ThrowsAnyAsync<Exception>(() => ObjectStoreClient.ConnectAsync($"127.0.0.1:{port}"));
    }

    // New contract: an import while the object store is ALREADY running uses
    // that store and does NOT turn it off.
    [Fact]
    public async Task ImportWithTheStoreAlreadyRunningLeavesItRunning()
    {
        int port = ReservePort();
        using var store = new ImportStartedStore(port);
        Assert.True(store.Start());

        bool stopAttempted = false;

        await using var scope = await ImportComponentScope.OpenAsync(
            () => Task.FromResult<bool?>(false), // snapshot: already running before the import
            () =>
            {
                stopAttempted = true;
                return Task.CompletedTask;
            },
            Log.Logger);

        Assert.NotNull(scope);
        Assert.False(scope.StartedByImport);

        ObjectStoreClient client = await ConnectToAsync(port);
        await using var importer = new Importer(_earthDB, null, client, Log.Logger);
        var result = await importer.ImportTemplateAsync(Guid.NewGuid().ToString(), "Already-running import", BuildZip());
        Assert.True(result.Stored);

        await scope.DisposeAsync();
        Assert.False(stopAttempted);

        // The store that ran before the import is still up.
        _ = await ObjectStoreClient.ConnectAsync($"127.0.0.1:{port}");
    }

    // New contract: the restore also runs when the import itself fails (the
    // `await using` dispose is the import's finally).
    [Fact]
    public async Task AFailingImportStillStopsTheStoreItStarted()
    {
        int port = ReservePort();
        using var store = new ImportStartedStore(port);
        bool storeRunning = false;

        var scope = await ImportComponentScope.OpenAsync(
            () =>
            {
                storeRunning = store.Start();
                return Task.FromResult<bool?>(storeRunning);
            },
            () =>
            {
                store.Stop();
                storeRunning = false;
                return Task.CompletedTask;
            },
            Log.Logger);

        Assert.NotNull(scope);
        Assert.True(storeRunning);

        // The `await using` dispose (the import's finally) runs although the
        // import body threw.
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await using var s = scope;
            throw new InvalidOperationException("the import failed");
        });

        Assert.False(storeRunning);
        await Assert.ThrowsAnyAsync<Exception>(() => ObjectStoreClient.ConnectAsync($"127.0.0.1:{port}"));
    }

    private static int ReservePort()
    {
        var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        int port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    private static async Task<ObjectStoreClient> ConnectToAsync(int port)
    {
        var client = await ObjectStoreClient.ConnectAsync($"127.0.0.1:{port}");

        for (int attempt = 0; ; attempt++)
        {
            try
            {
                string? ping = await client.StoreAsync("ping"u8.ToArray());
                if (ping is not null)
                {
                    return client;
                }
            }
            catch (Exception) when (attempt < 20)
            {
            }

            if (attempt >= 20)
            {
                throw new InvalidOperationException("ObjectStore test server never became reachable");
            }

            await Task.Delay(50);
        }
    }

    /// <summary>The object store of one import-lifecycle test: an in-process server standing in for the temporarily started store process.</summary>
    private sealed class ImportStartedStore : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "apace-import-store-temp-" + Guid.NewGuid().ToString("N")));
        private readonly NetworkServer _server;
        private Task? _runTask;

        public ImportStartedStore(int port)
        {
            _server = new NetworkServer(new Server(new DataStore(Directory.CreateDirectory(Path.Combine(_root.FullName, "object_store")))), port);
        }

        public bool Start()
        {
            if (_runTask is not null)
            {
                return false;
            }

            _runTask = _server.RunAsync();
            return true;
        }

        public void Stop()
        {
            _server.Dispose();
            _runTask = null;
            TryCleanup();
        }

        public void Dispose()
        {
            _server.Dispose();
            TryCleanup();
        }

        private void TryCleanup()
        {
            try
            {
                _root.Delete(true);
            }
            catch (Exception)
            {
            }
        }
    }

    private static MemoryStream BuildZip()
    {
        var stream = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, true))
        {
            foreach (var (dir, name) in new (string, string)[]
                     {
                         ("region", "r.0.0.mca"), ("region", "r.0.-1.mca"), ("region", "r.-1.0.mca"), ("region", "r.-1.-1.mca"),
                         ("entities", "r.0.0.mca"), ("entities", "r.0.-1.mca"), ("entities", "r.-1.0.mca"), ("entities", "r.-1.-1.mca"),
                     })
            {
                var entry = zip.CreateEntry($"{dir}/{name}");
                using var entryStream = entry.Open();
                entryStream.Write([1, 2, 3, 4]);
            }

            var metadataEntry = zip.CreateEntry(WorldData.MetadataFileName);
            using var metadataStream = metadataEntry.Open();
            metadataStream.Write(System.Text.Encoding.UTF8.GetBytes("""{"version":1,"size":16,"offset":63,"night":false}"""));
        }

        stream.Position = 0;
        return stream;
    }
}
