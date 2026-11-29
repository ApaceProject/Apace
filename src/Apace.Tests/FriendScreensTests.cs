using Apace.ApiServer;
using Apace.ApiServer.Controllers.EarthApi;
using Apace.ApiServer.Services;
using Apace.ApiServer.Types.Buildplates;
using Apace.DB;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Data.Sqlite;
using static Apace.ApiServer.Utils.BuildplateInstancesManager;

namespace Apace.Tests;

[Collection("Database")]
public sealed class FriendScreensTests : IDisposable
{
    private const string Alice = "a000000000000001";
    private const string Bob = "b000000000000002";
    private const string Carol = "c000000000000003";
    private const string Dave = "d000000000000004";
    private const string Erin = "e000000000000005";
    private const long Day = 24L * 60 * 60 * 1000;

    private readonly TempStaticData _data = new();
    private readonly FriendsTests.FakeDirectory _directory = new();
    private readonly FriendsTests.FakeSessions _sessions = new();
    private readonly byte[] _secret = [1, 2, 3, 4, 5, 6, 7, 8];
    private readonly long _now = 100 * Day;
    private EarthDB? _earthDB;

    public FriendScreensTests()
    {
        _directory.Add(Alice, "alice");
        _directory.Add(Bob, "bob");
        _directory.Add(Carol, "carol");
        _directory.Add(Dave, "dave");
        _directory.Add(Erin, "erin");
    }

    public void Dispose()
    {
        try
        {
            _earthDB?.Dispose();
        }
        catch (InvalidOperationException)
        {
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        SqliteConnection.ClearAllPools();
        try
        {
            _data.Dispose();
        }
        catch (IOException)
        {
        }
    }

    private (FriendsService Friends, FriendRows Rows) Create(bool screens = true)
    {
        _earthDB ??= EarthDB.Open(Path.Combine(_data.Root, "earth.db"));
        var friends = new FriendsService(_earthDB, _directory, _sessions, clock: () => _now);
        return (friends, new FriendRows(friends, _secret, () => _now, screens: screens));
    }

    private static InstanceInfo Instance(string id, InstanceType type, string owner)
        => new(type, id, owner, null, "template", "localhost", 19132, true, false);

    private static async Task Befriend(FriendsService friends, string a, string b)
    {
        await friends.SendRequestAsync(a, b);
        await friends.AcceptAsync(b, a);
    }

    private async Task<(FriendsService Friends, FriendRows Rows)> Populated()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.TouchAsync(Dave);
        await Befriend(friends, Alice, Bob);
        await friends.SendRequestAsync(Carol, Alice);
        await friends.SendRequestAsync(Alice, Erin);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob));
        return (friends, rows);
    }

    private static async Task<T> WithScreens<T>(FriendsService friends, FriendRows rows, bool screens, Func<Task<T>> body)
    {
        FriendRows? oldRows = Program.FriendRows;
        FriendsService? oldFriends = Program.Friends;
        bool oldScreens = Program.FriendsScreens;
        Program.FriendRows = rows;
        Program.Friends = friends;
        Program.FriendsScreens = screens;
        try
        {
            return await body();
        }
        finally
        {
            Program.FriendRows = oldRows!;
            Program.Friends = oldFriends!;
            Program.FriendsScreens = oldScreens;
        }
    }

    private static OwnedBuildplate Plate(string id)
        => new(id, "00000000-0000-0000-0000-000000000000", new Dimension(8, 8), new Offset(0, 0, 0), 33, OwnedBuildplate.TypeE.SURVIVAL, SurfaceOrientation.HORIZONTAL, "model", 0, false, 0, false, "2020-01-01T00:00:00.000Z", 0, "");

    [Fact]
    public async Task TheFriendsPageHasInvitesThenFriendsThenPlayersThenSentInvites()
    {
        (FriendsService friends, FriendRows rows) = await Populated();

        OwnedBuildplate[] page = await WithScreens(friends, rows, true, () => BuildplatesController.BuildFriendScreenAsync(Alice, online: false, CancellationToken.None));

        Assert.Equal(["carol", "bob", "dave", "erin"], page.Select(plate => plate.TemplateId));
        Assert.Equal([1, 2, 3, 4], page.Select(plate => plate.Dimension.X));
        Assert.All(page, plate => Assert.Equal(plate.Dimension.X, plate.Dimension.Z));
        Assert.Equal([false, true, false, true], page.Select(plate => plate.Locked));
        Assert.Equal([0, 1, 2, 3], page.Select(plate => plate.Order));
        Assert.All(page, plate => Assert.Equal("", plate.Model));
        Assert.All(page, plate => Assert.True(FriendRows.IsRowId(plate.Id)));
    }

    [Fact]
    public async Task TitlesNeverExceedTheLimit()
    {
        (FriendsService friends, FriendRows rows) = Create();
        _directory.Add("f000000000000006", "averyveryverylongplayername");
        await friends.SendRequestAsync("f000000000000006", Alice);

        FriendRow row = (await rows.ListPageAsync(Alice)).Single();

        Assert.True(row.Title.Length <= FriendRows.MaxScreenTitleLength);
        Assert.StartsWith("averyveryverylongplayern", row.Title);
    }

    [Fact]
    public async Task TheOnlineListHoldsOnlyFriendSessionsWhoseHostIsPresent()
    {
        (FriendsService friends, FriendRows rows) = await Populated();
        await Befriend(friends, Alice, Carol);
        _sessions.Add(Carol, Instance("i-2", InstanceType.PLAYER_ADVENTURE, Carol), connected: false);
        _sessions.Add(Dave, Instance("i-3", InstanceType.BUILD, Dave));

        OwnedBuildplate[] online = await WithScreens(friends, rows, true, () => BuildplatesController.BuildFriendScreenAsync(Alice, online: true, CancellationToken.None, (_, _) => Task.FromResult<FriendPlate?>(new FriendPlate("preview", 16, 3, 20))));

        OwnedBuildplate only = Assert.Single(online);
        Assert.Equal("bob", only.TemplateId);
        Assert.Equal("preview", only.Model);
        Assert.Equal(new Dimension(16, 16), only.Dimension);
        Assert.Equal(3, only.Offset.Y);
        Assert.Equal(20, only.BlocksPerMeter);
        Assert.False(only.Locked);

        _sessions.Disconnect("i-1", Bob);
        rows.Invalidate(Alice);
        Assert.Empty(await WithScreens(friends, rows, true, () => BuildplatesController.BuildFriendScreenAsync(Alice, online: true, CancellationToken.None, (_, _) => Task.FromResult<FriendPlate?>(null))));
    }

    [Fact]
    public async Task OrderIsTheRowIndexAndLastUpdatedStrictlyDescends()
    {
        (FriendsService friends, FriendRows rows) = await Populated();
        await Befriend(friends, Alice, Carol);

        OwnedBuildplate[] page = await WithScreens(friends, rows, true, () => BuildplatesController.BuildFriendScreenAsync(Alice, online: false, CancellationToken.None));
        OwnedBuildplate[] online = await WithScreens(friends, rows, true, () => BuildplatesController.BuildFriendScreenAsync(Alice, online: true, CancellationToken.None, (_, _) => Task.FromResult<FriendPlate?>(new FriendPlate("m", 8, 0, 33))));

        foreach (OwnedBuildplate[] list in new[] { page, online })
        {
            Assert.Equal(Enumerable.Range(0, list.Length), list.Select(plate => plate.Order));
            DateTime[] times = [.. list.Select(plate => DateTime.Parse(plate.LastUpdated, null, System.Globalization.DateTimeStyles.RoundtripKind))];
            for (int i = 1; i < times.Length; i++)
            {
                Assert.True(times[i] < times[i - 1]);
            }
        }

        Assert.True(page.Length > 1);
    }

    [Fact]
    public async Task EveryOnlineCardHasAModelAndThePageKeepsItEmpty()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        await Befriend(friends, Alice, Carol);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob));
        _sessions.Add(Carol, Instance("i-2", InstanceType.PLAYER_ADVENTURE, Carol));

        OwnedBuildplate[] online = await WithScreens(friends, rows, true, () => BuildplatesController.BuildFriendScreenAsync(
            Alice,
            online: true,
            CancellationToken.None,
            (row, _) => Task.FromResult<FriendPlate?>(row.TargetId == Bob ? new FriendPlate("", 16, 2, 20) : null),
            (_, _, _) => Task.FromResult<FriendPlate?>(new FriendPlate("generic", 8, 0, 33))));
        OwnedBuildplate[] page = await WithScreens(friends, rows, true, () => BuildplatesController.BuildFriendScreenAsync(Alice, online: false, CancellationToken.None));

        Assert.Equal(2, online.Length);
        Assert.All(online, plate => Assert.Equal("generic", plate.Model));
        Assert.Equal(new Dimension(16, 16), online.Single(plate => plate.TemplateId == "bob").Dimension);
        Assert.All(page, plate => Assert.Equal("", plate.Model));
    }

    [Fact]
    public void TheEnvelopeHasResultAndUpdates()
    {
        string json = Apace.Common.Json.Serialize(new Apace.ApiServer.Utils.EarthApiResponse(new[] { Plate("a") }));

        Assert.StartsWith("{\"result\":[", json);
        Assert.EndsWith("\"updates\":{}}", json);
    }

    [Fact]
    public async Task APresentAdventureHostIsListedByName()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.PLAYER_ADVENTURE, Bob));

        Assert.Equal("bob", (await rows.ListOnlineAsync(Alice)).Single().Title);
    }

    [Fact]
    public async Task TheBuildplateListHoldsOnlyOwnPlatesWithScreensOnAndFriendRowsWithScreensOff()
    {
        (FriendsService friends, FriendRows rows) = await Populated();
        OwnedBuildplate[] own = [Plate("a"), Plate("b")];

        OwnedBuildplate[] on = await WithScreens(friends, rows, true, () => BuildplatesController.ComposeBuildplateListAsync(Alice, own, CancellationToken.None));
        Assert.Same(own, on);

        (FriendsService friendsOff, FriendRows rowsOff) = Create(screens: false);
        OwnedBuildplate[] off = await WithScreens(friendsOff, rowsOff, false, () => BuildplatesController.ComposeBuildplateListAsync(Alice, own, CancellationToken.None));
        Assert.True(off.Length > own.Length);
        Assert.Equal(own, off.TakeLast(own.Length));
    }

    [Fact]
    public async Task TheDefaultRowsAreUnchangedWithScreensOff()
    {
        (FriendsService friends, FriendRows rows) = Create(screens: false);
        await Befriend(friends, Alice, Bob);

        Assert.Equal("bob · friend", (await rows.ListAsync(Alice)).Single().Title);
    }

    [Fact]
    public async Task AcceptDeclineRemoveAndCancelWorkWithOneTap()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.SendRequestAsync(Bob, Alice);
        await friends.SendRequestAsync(Carol, Alice);
        await Befriend(friends, Alice, Dave);
        await friends.SendRequestAsync(Alice, Erin);
        IReadOnlyList<FriendRow> page = await rows.ListPageAsync(Alice);
        string Id(string target)
        {
            return page.Single(row => row.TargetId == target).Id;
        }

        Assert.Equal(RowActionKind.Done, (await rows.PlayAsync(Alice, Id(Bob))).Kind);
        Assert.Equal(RowActionKind.Done, (await rows.TapBuildAsync(Alice, Id(Carol))).Kind);
        Assert.Equal(RowActionKind.Done, (await rows.TapBuildAsync(Alice, Id(Dave))).Kind);
        Assert.Equal(RowActionKind.Done, (await rows.TapBuildAsync(Alice, Id(Erin))).Kind);

        FriendsOverview overview = await friends.GetOverviewAsync(Alice);
        Assert.Equal(Bob, Assert.Single(overview.Friends).PlayerId);
        Assert.Empty(overview.Incoming);
        Assert.Empty(overview.Outgoing);
    }

    [Fact]
    public async Task PlayOnAFriendOrASentInviteDoesNothing()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        await friends.SendRequestAsync(Alice, Erin);

        foreach (FriendRow row in await rows.ListPageAsync(Alice))
        {
            Assert.Equal(RowActionKind.NoChange, (await rows.PlayAsync(Alice, row.Id)).Kind);
        }

        FriendsOverview overview = await friends.GetOverviewAsync(Alice);
        Assert.Single(overview.Friends);
        Assert.Single(overview.Outgoing);
    }

    [Fact]
    public async Task APlayerRowInvitesWithPlay()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.TouchAsync(Dave);
        FriendRow row = (await rows.ListPageAsync(Alice)).Single();

        await rows.PlayAsync(Alice, row.Id);

        Assert.Equal(Dave, Assert.Single((await friends.GetOverviewAsync(Alice)).Outgoing).PlayerId);
    }

    [Fact]
    public async Task JoiningAPresentFriendsSessionResolvesFromTheOnlineList()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob));
        string id = (await rows.ListOnlineAsync(Alice)).Single().Id;

        RowActionResult play = await rows.PlayAsync(Alice, id);
        RowActionResult build = await rows.TapBuildAsync(Alice, id);

        Assert.Equal(RowActionKind.Join, play.Kind);
        Assert.Equal(RowActionKind.Join, build.Kind);
        Assert.Equal("i-1", (await rows.ResolveJoinAsync(Alice, id))?.InstanceId);
    }

    [Fact]
    public async Task ActionsAnswer400WithTheDistanceErrorBodyWhenScreensAreOn()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.SendRequestAsync(Bob, Alice);
        string id = (await rows.ListPageAsync(Alice)).Single().Id;

        var result = await WithScreens(friends, rows, true, () => BuildplatesController.HandleFriendRowAsync(Alice, id, play: true, CancellationToken.None));

        ContentHttpResult content = Assert.IsType<ContentHttpResult>(result.Result);
        Assert.Equal(400, content.StatusCode);
        Assert.Equal("{\"namespace\":\"genoa\",\"code\":\"DistanceTooFar\",\"message\":\"\",\"customData\":{}}", content.ResponseContent);
        Assert.Equal("application/json; charset=utf-8", content.ContentType);
        Assert.Equal(Bob, Assert.Single((await friends.GetOverviewAsync(Alice)).Friends).PlayerId);
    }

    [Fact]
    public async Task ANoOpTapAnswers404InsteadOfTheDoneBody()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        string id = (await rows.ListPageAsync(Alice)).Single().Id;

        var result = await WithScreens(friends, rows, true, () => BuildplatesController.HandleFriendRowAsync(Alice, id, play: true, CancellationToken.None));

        Assert.IsType<NotFound>(result.Result);
        Assert.Single((await friends.GetOverviewAsync(Alice)).Friends);
    }

    [Fact]
    public async Task AnInviteThatCannotBeSentAnswers404()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.TouchAsync(Dave);
        string id = (await rows.ListPageAsync(Alice)).Single().Id;
        await Befriend(friends, Alice, Dave);

        var result = await WithScreens(friends, rows, true, () => BuildplatesController.HandleFriendRowAsync(Alice, id, play: true, CancellationToken.None));

        Assert.IsType<NotFound>(result.Result);
    }

    [Fact]
    public async Task TheNewListsAnswer404WhenTheSettingIsOff()
    {
        (FriendsService friends, FriendRows rows) = Create();
        var controller = new BuildplatesController();

        Assert.IsType<NotFound>((await WithScreens(friends, rows, false, async () => await controller.GetFriendsPage(CancellationToken.None))).Result);
        Assert.IsType<NotFound>((await WithScreens(friends, rows, false, async () => await controller.GetFriendsOnline(CancellationToken.None))).Result);
    }

    [Fact]
    public async Task AStaleRowStillAnswers404WithScreensOn()
    {
        (FriendsService friends, FriendRows rows) = Create();

        var result = await WithScreens(friends, rows, true, () => BuildplatesController.HandleFriendRowAsync(Alice, "f1f1f1f1-f1f1-5000-8000-000000000000", play: false, CancellationToken.None));

        Assert.IsType<NotFound>(result.Result);
    }
}
