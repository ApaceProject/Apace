using Apace.ObjectStore.Client;
using Apace.ObjectStore.Server;

namespace Apace.Tests;

// The importer stores an EMPTY preview object when preview generation is
// unavailable, and the game-side buildplate listing drops any plate whose
// preview object cannot be loaded — so a 0-byte STORE must succeed end to
// end. It used to kill the connection instead: the server called
// ReadAtLeastAsync(0) which can never complete, and the client died on its
// 60s timeout (panel import hang).
public sealed class ObjectStoreServerTests : IDisposable
{
    private readonly DirectoryInfo _dataDir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "apace-objectstore-" + Guid.NewGuid().ToString("N")));
    private readonly int _port;
    private readonly NetworkServer _server;
    private readonly Task _runTask;

    public ObjectStoreServerTests()
    {
        // Reserve a free loopback port, then hand it to the server.
        var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        _port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        _server = new NetworkServer(new Server(new DataStore(_dataDir)), _port);
        _runTask = _server.RunAsync();
    }

    public void Dispose()
    {
        _server.Dispose();
        _dataDir.Delete(true);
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
    public async Task StoreGetDeleteRoundTrip()
    {
        await using var client = await ConnectAsync();

        string? id = await client.StoreAsync("hello world"u8.ToArray());

        Assert.False(string.IsNullOrEmpty(id));
        byte[]? data = await client.GetAsync(id!);
        Assert.Equal("hello world"u8.ToArray(), data);

        Assert.True(await client.DeleteAsync(id!));
        Assert.Null(await client.GetAsync(id!));
    }

    [Fact]
    public async Task StoreEmptyPayloadSucceeds()
    {
        await using var client = await ConnectAsync();

        string? id = await client.StoreAsync(ReadOnlyMemory<byte>.Empty);

        Assert.False(string.IsNullOrEmpty(id));

        // The stored object must be readable again and empty — the game-side
        // listing turns the empty content into an empty preview model instead
        // of dropping the buildplate.
        byte[]? data = await client.GetAsync(id!);
        Assert.NotNull(data);
        Assert.Empty(data);

        Assert.True(await client.DeleteAsync(id!));
    }

    [Fact]
    public async Task GetMissingIdReturnsNull()
    {
        await using var client = await ConnectAsync();

        // Canonical UUID form — the server answers ERR for well-formed but
        // unknown ids (and used to ghost malformed ones, hanging the client
        // until its 60s timeout).
        Assert.Null(await client.GetAsync("00000000-0000-0000-0000-000000000000"));
    }
}
