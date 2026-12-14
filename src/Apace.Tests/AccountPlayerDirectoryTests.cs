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
        foreach ((string id, string login, string? first) in new (string, string, string?)[]
        {
            ("a1", "login_one", "Alice"),
            ("a2", "login_two", "alfred"),
            ("b1", "bobby_login", null),
            ("a3", "login_three", "Ålborg"),
            ("c1", "login_four", "  "),
        })
        {
            db.Accounts.Add(new Account { Id = id, CreatedDate = 0, Username = login, ProfilePictureUrl = "", FirstName = first, PasswordSalt = new byte[16], PasswordHash = new byte[64] });
        }

        db.SaveChanges();
    }

    public void Dispose()
    {
        _services.Dispose();
        SqliteConnection.ClearAllPools();
        _data.Dispose();
    }

    private AccountPlayerDirectory Create()
        => new(_services.GetRequiredService<IServiceScopeFactory>());

    [Fact]
    public async Task SearchMatchesTheNonLoginNameIgnoringCaseAndSkipsTheCaller()
    {
        IReadOnlyList<PlayerName> found = await Create().SearchByPrefixAsync("AL", 10, "a1");

        Assert.Equal(["alfred"], found.Select(player => player.DisplayName));
        Assert.Equal(["Ålborg"], (await Create().SearchByPrefixAsync("ålb", 10, null)).Select(player => player.DisplayName));
        Assert.Equal(2, (await Create().SearchByPrefixAsync("al", 10, null)).Count);
        Assert.Single(await Create().SearchByPrefixAsync("al", 1, null));
    }

    [Fact]
    public async Task FragmentSearchMatchesInsideTheNameWithPrefixesFirst()
    {
        Assert.Equal(["alfred", "Alice"], (await Create().SearchByFragmentAsync("al", 10, null)).Select(player => player.DisplayName));
        Assert.Equal(["Alice"], (await Create().SearchByFragmentAsync("lic", 10, null)).Select(player => player.DisplayName));
        Assert.Equal(["Ålborg"], (await Create().SearchByFragmentAsync("-lb", 10, null)).Select(player => player.DisplayName));
        Assert.Equal(["Ålborg", "login_four", "bobby_login", "alfred"], (await Create().SearchByFragmentAsync("l", 10, "a1")).Select(player => player.DisplayName).OrderDescending(StringComparer.Ordinal));
        Assert.Single(await Create().SearchByFragmentAsync("al", 1, null));
    }

    [Fact]
    public async Task FragmentSearchFindsUsernamesOnlyWhenThereIsNoDisplayName()
    {
        Assert.Equal(["login_four", "bobby_login"], (await Create().SearchByFragmentAsync("login", 10, null)).Select(player => player.DisplayName));
        Assert.Equal(["bobby_login"], (await Create().SearchByFragmentAsync("bobby", 10, null)).Select(player => player.DisplayName));
        Assert.Empty(await Create().SearchByFragmentAsync("one", 10, null));
    }

    [Fact]
    public async Task FragmentSearchRejectsUnsafeText()
    {
        Assert.Empty(await Create().SearchByFragmentAsync("%", 10, null));
        Assert.Empty(await Create().SearchByFragmentAsync("a_", 10, null));
        Assert.Empty(await Create().SearchByFragmentAsync("", 10, null));
    }

    [Fact]
    public async Task PrefixSearchFallsBackToTheUsername()
    {
        Assert.Equal(["login_four"], (await Create().SearchByPrefixAsync("login", 10, null)).Select(player => player.DisplayName));
        Assert.Equal(["bobby_login"], (await Create().SearchByPrefixAsync("bobby", 10, null)).Select(player => player.DisplayName));
    }

    [Fact]
    public async Task NamesFallBackToTheUsername()
    {
        IReadOnlyDictionary<string, string> names = await Create().GetNamesAsync(["a1", "b1", "zz", "b1", "c1"]);

        Assert.Equal("Alice", names["a1"]);
        Assert.Equal("bobby_login", names["b1"]);
        Assert.Equal("login_four", names["c1"]);
        Assert.False(names.ContainsKey("zz"));
        Assert.Empty(await Create().GetNamesAsync([]));
    }

    [Fact]
    public async Task ListedNamesUseTheUsernameWhenThereIsNoDisplayName()
    {
        IReadOnlyDictionary<string, string> names = await Create().GetListedNamesAsync(["a1", "b1", "c1", "a3"]);

        Assert.Equal(["a1", "a3", "b1", "c1"], names.Keys.Order());
        Assert.Equal("Alice", names["a1"]);
        Assert.Equal("bobby_login", names["b1"]);
    }
}
