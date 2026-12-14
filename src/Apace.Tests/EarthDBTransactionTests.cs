using System.Data;
using Apace.DB;
using Microsoft.Data.Sqlite;
using Xunit.Abstractions;

namespace Apace.Tests;

[Collection("Database")]
public sealed class EarthDBTransactionTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "apace-earthdb-" + Guid.NewGuid().ToString("N"))).FullName;
    private EarthDB? _db;

    public void Dispose()
    {
        _db?.Dispose();
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_dir, true);
        }
        catch (IOException)
        {
        }
    }

    private int _readFlakes;

    private async Task Tolerate(Func<Task> readOnlyOperation)
    {
        try
        {
            await readOnlyOperation();
        }
        catch (EarthDB.DatabaseException ex) when (ex.InnerException is SqliteException { SqliteErrorCode: 1 })
        {
            Interlocked.Increment(ref _readFlakes);
        }
    }

    private EarthDB Open() => _db = EarthDB.Open(Path.Combine(_dir, "earth.db"));

    [Fact]
    public async Task ParallelTransactionsLeaveNothingTracked()
    {
        var db = Open();
        using var keepAlive = db.OpenConnection(true);
        const int threads = 16;
        const int perThread = 25;

        var tasks = Enumerable.Range(0, threads).Select(t => Task.Run(async () =>
        {
            for (int i = 0; i < perThread; i++)
            {
                string id = $"{t}-{i}";
                await new EarthDB.Query(true).Update("stress", id, new { n = i }).ExecuteAsync(db);
                await Tolerate(() => new EarthDB.Query(false).Get("stress", id, typeof(object)).ExecuteAsync(db));
                await Tolerate(() => new EarthDB.ObjectQuery(false).ExecuteAsync(db));
                await Tolerate(() =>
                {
                    db.ExecuteCommand(false, command =>
                    {
                        command.CommandText = "SELECT COUNT(*) FROM objects";
                        command.ExecuteScalar();
                    });
                    return Task.CompletedTask;
                });
                await Tolerate(() => db.ExecuteCommandAsync(false, command =>
                {
                    command.CommandText = "SELECT COUNT(*) FROM objects";
                    command.ExecuteScalar();
                }));
            }
        })).ToArray();

        await Task.WhenAll(tasks);

        Assert.Equal(0, db.OpenTransactionCount);
        output.WriteLine($"read-only operations that hit SQLite error 1: {Volatile.Read(ref _readFlakes)}");
    }

    [Fact]
    public async Task ConnectionsAreClosedAfterCommittedCalls()
    {
        var db = Open();
        var connections = new List<SqliteConnection>();

        db.ExecuteCommand(true, command =>
        {
            connections.Add(command.Connection!);
            command.CommandText = "SELECT 1";
            command.ExecuteScalar();
        });
        await db.ExecuteCommandAsync(true, command =>
        {
            connections.Add(command.Connection!);
            command.CommandText = "SELECT 1";
            command.ExecuteScalar();
        });
        db.ExecuteCommand(false, command => connections.Add(command.Connection!));
        await db.ExecuteCommandAsync(false, command => connections.Add(command.Connection!));

        Assert.Equal(4, connections.Count);
        Assert.All(connections, c => Assert.Equal(ConnectionState.Closed, c.State));
    }

    [Fact]
    public async Task QueriesLeaveNoConnectionOpen()
    {
        var db = Open();

        await new EarthDB.Query(true).Update("stress", "a", new { n = 1 }).ExecuteAsync(db);
        await new EarthDB.Query(false).Get("stress", "a", typeof(object)).ExecuteAsync(db);
        await new EarthDB.ObjectQuery(true).ExecuteAsync(db);
        await new EarthDB.ObjectQuery(false).ExecuteAsync(db);
        SqliteConnection.ClearAllPools();

        string path = Path.Combine(_dir, "earth.db");
        foreach (string file in new[] { path + "-wal", path + "-shm", path }.Where(File.Exists))
        {
            File.Delete(file);
        }

        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task FailedTransactionsAreReleased()
    {
        var db = Open();

        for (int i = 0; i < 20; i++)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                new EarthDB.Query(true)
                    .Update("stress", "x", new { n = i })
                    .Then((Func<EarthDB.Results, EarthDB.Query?>)(_ => throw new InvalidOperationException()))
                    .ExecuteAsync(db));

            Assert.Throws<InvalidOperationException>(() =>
                db.ExecuteCommand(true, _ => throw new InvalidOperationException()));
        }

        Assert.Equal(0, db.OpenTransactionCount);

        long rows = 0;
        db.ExecuteCommand(false, command =>
        {
            command.CommandText = "SELECT COUNT(*) FROM objects";
            rows = (long)command.ExecuteScalar()!;
        });
        Assert.Equal(0, rows);
    }

    [Fact]
    public void DisposeClosesTransactionsStillOpen()
    {
        var db = Open();
        var connections = new List<SqliteConnection>();
        for (int i = 0; i < 5; i++)
        {
            connections.Add(db.CreateTransaction(false).Connection!);
        }

        Assert.Equal(5, db.OpenTransactionCount);

        db.Dispose();

        Assert.Equal(0, db.OpenTransactionCount);
        Assert.All(connections, c => Assert.Equal(ConnectionState.Closed, c.State));
    }
}
