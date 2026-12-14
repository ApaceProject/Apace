using Serilog;
using System.Buffers;
using System.IO.Pipelines;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace Apace.ObjectStore.Server;

public sealed partial class NetworkServer : IDisposable
{
    private readonly Server _server;
    private readonly TcpListener _serverSocket;
    private readonly CancellationTokenSource _cts = new();

    public NetworkServer(Server server, int port)
    {
        _server = server;
        _serverSocket = new TcpListener(IPAddress.Loopback, port);
    }

    public async Task RunAsync()
    {
        _serverSocket.Start();
        Log.Information("Server started on port {Port}", ((IPEndPoint)_serverSocket.LocalEndpoint).Port);

        try
        {
            while (!_cts.Token.IsCancellationRequested)
            {
                TcpClient client = await _serverSocket.AcceptTcpClientAsync(_cts.Token);
                Log.Information("Connection from {RemoteEndPoint}", client.Client.RemoteEndPoint);

                _ = HandleConnectionAsync(client);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _serverSocket.Stop();
        }
    }

    public void Dispose()
    {
        _cts.Dispose();
        _serverSocket.Dispose();
    }

    private async Task HandleConnectionAsync(TcpClient client)
    {
        using (client)
        {
            var stream = client.GetStream();
            var reader = PipeReader.Create(stream);
            var writer = PipeWriter.Create(stream);

            try
            {
                await ProcessLinesAsync(reader, writer);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Error processing connection");
            }
        }

        Log.Information("Connection closed");
    }

    private async Task ProcessLinesAsync(PipeReader reader, PipeWriter writer)
    {
        while (true)
        {
            ReadResult result = await reader.ReadAsync();
            ReadOnlySequence<byte> buffer = result.Buffer;

            while (TryReadLine(ref buffer, out ReadOnlySequence<byte> line))
            {
                string commandLine = Encoding.ASCII.GetString(line);
                string[] parts = commandLine.Split(' ', 2);

                if (parts.Length < 2)
                {
                    await WriteMessageAsync(writer, "ERR");
                    continue;
                }

                string cmd = parts[0].ToUpperInvariant();
                string arg = parts[1];

                switch (cmd)
                {
                    case "STORE":
                    {
                        // A malformed length must still answer, or the client hangs to its
                        // 60s timeout (every command below always writes a response).
                        if (!int.TryParse(arg, out int length) || length < 0)
                        {
                            await WriteMessageAsync(writer, "ERR");
                            break;
                        }

                        if (length == 0)
                        {
                            // A zero-length payload never arrives on the wire, so there is
                            // nothing to read here: ReadAtLeastAsync(0) throws (the minimum
                            // must be positive) and a plain ReadAsync would suspend forever
                            // waiting for bytes that by definition never come — the client
                            // connection died on its 60s timeout (import-without-preview hang).
                            string? emptyId = await _server.StoreAsync([]);
                            await WriteMessageAsync(writer, emptyId != null ? $"OK {emptyId}" : "ERR");
                            break;
                        }

                        reader.AdvanceTo(buffer.Start);

                        var payloadResult = await reader.ReadAtLeastAsync(length);
                        var payload = payloadResult.Buffer.Slice(0, length);

                        string? id = await _server.StoreAsync(payload.ToArray());
                        await WriteMessageAsync(writer, id != null ? $"OK {id}" : "ERR");

                        buffer = payloadResult.Buffer.Slice(length);
                        break;
                    }
                    case "GET":
                        if (!ValidateObjectId(arg))
                        {
                            await WriteMessageAsync(writer, "ERR");
                            break;
                        }

                        byte[]? data = await _server.LoadAsync(arg);
                        if (data != null)
                        {
                            await WriteMessageAsync(writer, $"OK {data.Length}");
                            await writer.WriteAsync(data);
                            await writer.FlushAsync();
                        }
                        else
                        {
                            await WriteMessageAsync(writer, "ERR");
                        }

                        break;
                    case "DEL":
                        // Same validation as GET: a malformed id answers ERR —
                        // it can never name a stored object, and an unchecked
                        // one would throw on the sharded path and kill the
                        // whole connection instead.
                        if (!ValidateObjectId(arg))
                        {
                            await WriteMessageAsync(writer, "ERR");
                            break;
                        }

                        bool deleted = await _server.DeleteAsync(arg);
                        await WriteMessageAsync(writer, deleted ? "OK" : "ERR");
                        break;
                    default:
                        await WriteMessageAsync(writer, "ERR");
                        break;
                }
            }

            reader.AdvanceTo(buffer.Start, buffer.End);

            if (result.IsCompleted)
            {
                break;
            }
        }

        await reader.CompleteAsync();
        await writer.CompleteAsync();
    }

    private static bool TryReadLine(ref ReadOnlySequence<byte> buffer, out ReadOnlySequence<byte> line)
    {
        SequencePosition? position = buffer.PositionOf((byte)'\n');

        if (position is null)
        {
            line = default;
            return false;
        }

        line = buffer.Slice(0, position.Value);
        buffer = buffer.Slice(buffer.GetPosition(1, position.Value));
        return true;
    }

    private static async Task WriteMessageAsync(PipeWriter writer, string message)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(message + "\n");
        await writer.WriteAsync(bytes);
        await writer.FlushAsync();
    }

    private static bool ValidateObjectId(string id)
    {
        if (!GetRegex1().IsMatch(id))
        {
            return false;
        }

        return true;
    }

    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$")]
    private static partial Regex GetRegex1();
}
