using Apace.ApiServer;
using Apace.ApiServer.Models;
using Apace.ApiServer.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Apace.Tests;

[Collection("Database")]
public sealed class AccountPlayerDirectoryTests : IDisposable
{
    private readonly TempStaticData _data = new();
    private readonly ServiceProvider _services;

    public AccountPlayerDirectoryTests()
    {
        string path = Path.Combine(_data.Root, "live.db");
        _services = new ServiceCollection()
            .AddDbContext<LiveDbContext>(options => options.UseSqlite("Data Source=" + path))
            .BuildServiceProvider();

        using IServiceScope scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LiveDbContext>();
        db.Database.EnsureCreated();
        foreach ((string id, string name) in new[] { ("a1", "Alice"), ("a2", "alfred"), ("b1", "Bob"), ("a3", "Ålborg") })
        {
            db.Accounts.Add(new Account { Id = id, CreatedDate = 0, Username = name, ProfilePictureUrl = "", FirstName = "secret", PasswordSalt = new byte[16], PasswordHash = new byte[64] });
        }

        db.SaveChanges();
    }

    public void Dispose()
    {
        _services.Dispose();
        SqliteConnection.ClearAllPools();
        _data.Dispose();
    }

    [Fact]
    public async Task SearchMatchesPrefixesIgnoringCaseAndSkipsTheCaller()
    {
        var directory = new AccountPlayerDirectory(_services.GetRequiredService<IServiceScopeFactory>());

        IReadOnlyList<PlayerName> found = await directory.SearchByPrefixAsync("AL", 10, "a1");

        Assert.Equal(["alfred"], found.Select(player => player.DisplayName));
        Assert.Equal(["Ålborg"], (await directory.SearchByPrefixAsync("ålb", 10, null)).Select(player => player.DisplayName));
        Assert.Equal(2, (await directory.SearchByPrefixAsync("al", 10, null)).Count);
        Assert.Single(await directory.SearchByPrefixAsync("al", 1, null));
    }

    [Fact]
    public async Task NamesAreLookedUpByIdAndUnknownIdsAreLeftOut()
    {
        var directory = new AccountPlayerDirectory(_services.GetRequiredService<IServiceScopeFactory>());

        IReadOnlyDictionary<string, string> names = await directory.GetNamesAsync(["b1", "zz", "b1"]);

        Assert.Equal("Bob", Assert.Single(names).Value);
        Assert.Empty(await directory.GetNamesAsync([]));
    }

    [Fact]
    public async Task ListingIsOrderedByNameAndSkipsTheCaller()
    {
        var directory = new AccountPlayerDirectory(_services.GetRequiredService<IServiceScopeFactory>());

        IReadOnlyList<PlayerName> all = await directory.ListAsync("b1", 10);

        Assert.Equal(3, all.Count);
        Assert.Equal(new[] { "Alice", "alfred", "Ålborg" }.Order(StringComparer.CurrentCultureIgnoreCase), all.Select(player => player.DisplayName));
        Assert.DoesNotContain(all, player => player.PlayerId == "b1");
        Assert.Single(await directory.ListAsync(null, 1));
    }
}
