using Apace.EventBus.Client;
using BusNetworkServer = Apace.EventBus.Server.NetworkServer;
using BusServer = Apace.EventBus.Server.Server;

namespace Apace.Tests;

[CollectionDefinition("EventBusStress", DisableParallelization = true)]
public sealed class EventBusStressCollection;

[Collection("EventBusStress")]
public sealed class EventBusServerTests : IDisposable
{
    private readonly int _port;
    private readonly BusNetworkServer _server;

    public EventBusServerTests()
    {
        var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        _port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        _server = new BusNetworkServer(new BusServer(), _port);
        _ = _server.RunAsync();
    }

    public void Dispose()
        => _server.Dispose();

    [Fact]
    public async Task ParallelRequestsToOneHandlerAllGetTheirAnswer()
    {
        int errors = 0;
        await using var handlerClient = await EventBusClient.ConnectAsync($"127.0.0.1:{_port}");
        await using var senderClient = await EventBusClient.ConnectAsync($"127.0.0.1:{_port}");
        await handlerClient.AddRequestHandlerAsync("tile", new RequestHandlerLister(
            request => Task.FromResult<string?>(request.Data),
            () =>
            {
                Interlocked.Increment(ref errors);
                return Task.CompletedTask;
            }));
        await Task.Delay(200);

        int wrong = 0;
        await Task.WhenAll(Enumerable.Range(0, 8).Select(async worker =>
        {
            RequestSender sender = await senderClient.AddRequestSenderAsync();
            for (int i = 0; i < 1000 && Volatile.Read(ref errors) == 0; i++)
            {
                string data = $"{worker}-{i}";
                if (await sender.RequestAsync("tile", "renderTile", data) != data)
                {
                    Interlocked.Increment(ref wrong);
                    break;
                }
            }
        })).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(0, errors);
        Assert.Equal(0, wrong);
    }
}
