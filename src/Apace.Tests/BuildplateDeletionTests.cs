using Microsoft.Data.Sqlite;
using Serilog;
using Apace.DB;
using Apace.DB.Models.Global;
using Apace.BuildplateImporter;
using Apace.ObjectStore.Client;
using Apace.ObjectStore.Server;

namespace Apace.Tests;

// The panel's buildplate delete must work with EVERY component offline (the
// field report: the delete started the object store itself and then failed on
// its own start race) and never start anything. This locks the service-level
// contract the no-start guarantee relies on: the database half
// (RemoveTemplateFromDatabaseAsync / RemoveBuildplateFromPlayerFromDatabaseAsync)
// needs nothing but the SQLite file, and the object half (ObjectStoreCleanup)
// deletes the objects either through the protocol when the store is already
// online or straight from the volume's file-per-object layout when it is not —
// parking anything it cannot confirm in the cleanup queue, so a buildplate is
// never left undeletable.
[Collection("Database")]
public sealed class BuildplateDeletionTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "apace-deletion-" + Guid.NewGuid().ToString("N")));
    private readonly EarthDB _earthDB;
    private readonly DirectoryInfo _objectStoreDir;
    private readonly string _pendingPreviewsPath;
    private readonly string _pendingCleanupsPath;

    public BuildplateDeletionTests()
    {
        _earthDB = EarthDB.Open(Path.Combine(_root.FullName, "earth.db"));
        _objectStoreDir = Directory.CreateDirectory(Path.Combine(_root.FullName, "object_store"));
        _pendingPreviewsPath = Path.Combine(_root.FullName, "pending-buildplate-previews.json");
        _pendingCleanupsPath = Path.Combine(_root.FullName, "pending-objectstore-deletions.json");
    }

    public void Dispose()
    {
        _earthDB.Dispose();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        SqliteConnection.ClearAllPools();
        _root.Delete(true);
    }

    private string ObjectIdPath(string objectId)
        => Path.Combine(_objectStoreDir.FullName, objectId[..2], objectId);

    [Fact]
    public async Task DeleteTemplateWithEverythingOfflineWorksViaLocalFiles()
    {
        // NOTHING is running — no event bus, no object store, no buildplate
        // launcher. The objects are placed in the volume the same way the
        // store itself does (the real DataStore, offline file writes only).
        var dataStore = new DataStore(_objectStoreDir);
        string serverDataId = await dataStore.StoreAsync([1, 2, 3]);
        string previewId = await dataStore.StoreAsync([]);
        string instanceServerDataId = await dataStore.StoreAsync([4, 5, 6]);
        string instancePreviewId = await dataStore.StoreAsync([]);

        string templateId = Guid.NewGuid().ToString();
        string playerId = "player-1";
        string instanceId = Guid.NewGuid().ToString();

        await StoreTemplateRowAsync(templateId, serverDataId, previewId);
        await StorePlayerInstanceRowAsync(playerId, instanceId, templateId, instanceServerDataId, instancePreviewId);

        // The template sits in the pending-preview queue (imported while the
        // preview generator was offline) — the delete must drop it.
        var pendingPreviews = new PendingPreviewQueue(_pendingPreviewsPath);
        Assert.True(pendingPreviews.Enqueue(templateId));

        // The database half: nothing but the SQLite file.
        TemplateRemoval? removal = await Importer.RemoveTemplateFromDatabaseAsync(_earthDB, templateId, removeFromPlayers: true, Log.Logger);

        Assert.NotNull(removal);
        Assert.Equal(4, removal!.ObjectIds.Count);
        Assert.Equal([(playerId, instanceId)], removal.RemovedInstances);

        // Both rows are gone.
        Assert.Null((await new EarthDB.ObjectQuery(false)
            .GetBuildplate(templateId)
            .ExecuteAsync(_earthDB))
            .GetBuildplate(templateId));
        Assert.Null((await new EarthDB.Query(false)
            .Get("buildplates", playerId, typeof(DB.Models.Player.Buildplates))
            .ExecuteAsync(_earthDB))
            .Get<DB.Models.Player.Buildplates>("buildplates")
            .GetBuildplate(instanceId));

        // The queued preview job is moot now.
        Assert.True(pendingPreviews.Remove(templateId));

        // The object half with the store OFFLINE: the object files are
        // deleted straight from the volume, nothing is left queued.
        var pendingCleanups = new PendingStoreCleanupQueue(_pendingCleanupsPath);
        await ObjectStoreCleanup.CleanupAsync(removal.ObjectIds, _objectStoreDir.FullName, OfflineStore, pendingCleanups, Log.Logger);

        Assert.False(File.Exists(ObjectIdPath(serverDataId)));
        Assert.False(File.Exists(ObjectIdPath(previewId)));
        Assert.False(File.Exists(ObjectIdPath(instanceServerDataId)));
        Assert.False(File.Exists(ObjectIdPath(instancePreviewId)));
        Assert.True(pendingCleanups.IsEmpty);
    }

    [Fact]
    public async Task DeletePlayerBuildplateWithEverythingOfflineWorksViaLocalFiles()
    {
        var dataStore = new DataStore(_objectStoreDir);
        string serverDataId = await dataStore.StoreAsync([1, 2, 3]);
        string previewId = await dataStore.StoreAsync([]);

        string playerId = "player-2";
        string instanceId = Guid.NewGuid().ToString();
        await StorePlayerInstanceRowAsync(playerId, instanceId, Guid.NewGuid().ToString(), serverDataId, previewId);

        IReadOnlyList<string>? objectIds = await Importer.RemoveBuildplateFromPlayerFromDatabaseAsync(_earthDB, instanceId, playerId, Log.Logger);

        Assert.NotNull(objectIds);
        Assert.Equal([serverDataId, previewId], objectIds);

        Assert.Null((await new EarthDB.Query(false)
            .Get("buildplates", playerId, typeof(DB.Models.Player.Buildplates))
            .ExecuteAsync(_earthDB))
            .Get<DB.Models.Player.Buildplates>("buildplates")
            .GetBuildplate(instanceId));

        var pendingCleanups = new PendingStoreCleanupQueue(_pendingCleanupsPath);
        await ObjectStoreCleanup.CleanupAsync(objectIds, _objectStoreDir.FullName, OfflineStore, pendingCleanups, Log.Logger);

        Assert.False(File.Exists(ObjectIdPath(serverDataId)));
        Assert.False(File.Exists(ObjectIdPath(previewId)));
        Assert.True(pendingCleanups.IsEmpty);
    }

    [Fact]
    public async Task DeleteTemplateWithObjectStoreOnlineDeletesObjectsViaProtocol()
    {
        // The only thing running is a real object store on a loopback port —
        // exactly the "store online, everything else offline" case.
        var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        int port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        var server = new NetworkServer(new Server(new DataStore(_objectStoreDir)), port);
        Task runTask = server.RunAsync();
        try
        {
            ObjectStoreClient store = await WaitUntilReachableAsync(port);

            // Everything the template and its player instance reference was
            // stored through the protocol (the store's own layout).
            string serverDataId = NotNull(await store.StoreAsync(new byte[] { 1, 2, 3 }.AsMemory()));
            string previewId = NotNull(await store.StoreAsync(Array.Empty<byte>().AsMemory()));
            string instanceServerDataId = NotNull(await store.StoreAsync(new byte[] { 4, 5, 6 }.AsMemory()));
            string instancePreviewId = NotNull(await store.StoreAsync(Array.Empty<byte>().AsMemory()));

            string templateId = Guid.NewGuid().ToString();
            string playerId = "player-3";
            string instanceId = Guid.NewGuid().ToString();

            await StoreTemplateRowAsync(templateId, serverDataId, previewId);
            await StorePlayerInstanceRowAsync(playerId, instanceId, templateId, instanceServerDataId, instancePreviewId);

            TemplateRemoval? removal = await Importer.RemoveTemplateFromDatabaseAsync(_earthDB, templateId, removeFromPlayers: true, Log.Logger);

            Assert.NotNull(removal);
            Assert.Equal(4, removal!.ObjectIds.Count);

            var pendingCleanups = new PendingStoreCleanupQueue(_pendingCleanupsPath);
            await ObjectStoreCleanup.CleanupAsync(removal.ObjectIds, _objectStoreDir.FullName, () => ConnectAsync(port), pendingCleanups, Log.Logger);

            // The store answered the DELs, so nothing is left anywhere.
            Assert.Null(await store.GetAsync(serverDataId));
            Assert.Null(await store.GetAsync(previewId));
            Assert.Null(await store.GetAsync(instanceServerDataId));
            Assert.Null(await store.GetAsync(instancePreviewId));
            Assert.True(pendingCleanups.IsEmpty);

            await store.DisposeAsync();
        }
        finally
        {
            server.Dispose();
        }
    }

    [Fact]
    public async Task DeleteTemplateOfflineQueuesUnconfirmableObjectsUntilTheStoreIsOnline()
    {
        // A preview object that is NOT in the volume (e.g. a store running
        // with a different data directory, or a row referencing an object
        // that was never stored): an offline delete cannot confirm it gone,
        // so it must park it in the cleanup queue instead of failing — a
        // buildplate may never end up undeletable.
        var dataStore = new DataStore(_objectStoreDir);
        string serverDataId = await dataStore.StoreAsync([1, 2, 3]);
        string orphanPreviewId = Guid.NewGuid().ToString();

        string templateId = Guid.NewGuid().ToString();
        await StoreTemplateRowAsync(templateId, serverDataId, orphanPreviewId);

        TemplateRemoval? removal = await Importer.RemoveTemplateFromDatabaseAsync(_earthDB, templateId, removeFromPlayers: false, Log.Logger);

        Assert.NotNull(removal);

        var pendingCleanups = new PendingStoreCleanupQueue(_pendingCleanupsPath);
        await ObjectStoreCleanup.CleanupAsync(removal!.ObjectIds, _objectStoreDir.FullName, OfflineStore, pendingCleanups, Log.Logger);

        // The volume object is gone, the unconfirmable one is queued.
        Assert.False(File.Exists(ObjectIdPath(serverDataId)));
        Assert.Equal([orphanPreviewId], pendingCleanups.Snapshot());

        // The queued id survives a "panel restart" (a fresh queue reading the
        // same file) and is deleted (protocol DEL) once the store is online —
        // the drain PendingStoreCleanups runs whenever the store is online.
        var reloadedQueue = new PendingStoreCleanupQueue(_pendingCleanupsPath);
        Assert.Equal([orphanPreviewId], reloadedQueue.Snapshot());

        var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        int port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        var server = new NetworkServer(new Server(new DataStore(_objectStoreDir)), port);
        Task runTask = server.RunAsync();
        try
        {
            ObjectStoreClient store = await WaitUntilReachableAsync(port);

            foreach (string objectId in reloadedQueue.Snapshot())
            {
                // DEL answers OK even for an object that does not exist, so
                // the drain clears the id for good.
                if (await store.DeleteAsync(objectId))
                {
                    reloadedQueue.Remove(objectId);
                }
            }

            Assert.True(reloadedQueue.IsEmpty);

            await store.DisposeAsync();
        }
        finally
        {
            server.Dispose();
        }
    }

    private static Task<ObjectStoreClient?> OfflineStore()
        => Task.FromResult<ObjectStoreClient?>(null);

    private static async Task<ObjectStoreClient?> ConnectAsync(int port)
        => await ObjectStoreClient.ConnectAsync($"127.0.0.1:{port}");

    private static string NotNull(string? id)
    {
        Assert.NotNull(id);
        return id!;
    }

    private async Task StoreTemplateRowAsync(string templateId, string serverDataId, string previewId)
        => await new EarthDB.ObjectQuery(true)
            .UpdateBuildplate(templateId, new TemplateBuildplate("Offline delete", 16, 63, 33, false, serverDataId, previewId, LastModified: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()))
            .ExecuteAsync(_earthDB);

    private async Task StorePlayerInstanceRowAsync(string playerId, string instanceId, string templateId, string serverDataId, string previewId)
    {
        var buildplates = new DB.Models.Player.Buildplates();
        buildplates.AddBuildplate(instanceId, new DB.Models.Player.Buildplates.Buildplate(templateId, "Offline delete", 16, 63, 33, false, 0, serverDataId, previewId));

        await new EarthDB.Query(true)
            .Update("buildplates", playerId, buildplates)
            .ExecuteAsync(_earthDB);
    }

    private static async Task<ObjectStoreClient> WaitUntilReachableAsync(int port)
    {
        var client = await ObjectStoreClient.ConnectAsync($"127.0.0.1:{port}");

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
}
