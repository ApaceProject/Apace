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
    private long _now = 100 * Day;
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
        Thread.Sleep(200);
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
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                _data.Dispose();
                return;
            }
            catch (IOException) when (attempt < 50)
            {
                Thread.Sleep(100);
                SqliteConnection.ClearAllPools();
            }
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

    private static Task<FriendPlate?> NoFace(string playerId, CancellationToken cancellationToken)
        => Task.FromResult<FriendPlate?>(null);

    private static Task<FriendPlate?> FaceOf(string playerId, CancellationToken cancellationToken)
        => Task.FromResult<FriendPlate?>(new FriendPlate($"face-{playerId}", FriendRows.PageCardWidth, 2, 40));

    private static OwnedBuildplate Plate(string id)
        => new(id, "00000000-0000-0000-0000-000000000000", new Dimension(8, 8), new Offset(0, 0, 0), 33, OwnedBuildplate.TypeE.SURVIVAL, SurfaceOrientation.HORIZONTAL, "model", 0, false, 0, false, "2020-01-01T00:00:00.000Z", 0, "");

    [Fact]
    public async Task TheFriendsPageHasInvitesThenFriendsThenPlayersThenSentInvites()
    {
        (FriendsService friends, FriendRows rows) = await Populated();

        OwnedBuildplate[] page = await WithScreens(friends, rows, true, () => BuildplatesController.BuildFriendScreenAsync(Alice, online: false, CancellationToken.None, faceLoader: NoFace));

        Assert.Equal(["carol", "bob", "dave", "erin"], page.Select(plate => plate.TemplateId));
        Assert.All(page, plate => Assert.Equal(FriendRows.PageCardWidth, plate.Dimension.X));
        Assert.Equal([1, 2, 3, 4], page.Select(plate => plate.Dimension.Z));
        Assert.All(page, plate => Assert.False(plate.Locked));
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

        OwnedBuildplate[] page = await WithScreens(friends, rows, true, () => BuildplatesController.BuildFriendScreenAsync(Alice, online: false, CancellationToken.None, faceLoader: NoFace));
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
    public async Task EveryOnlineCardHasAModelAndThePageHasNoneWithoutAFace()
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
        OwnedBuildplate[] page = await WithScreens(friends, rows, true, () => BuildplatesController.BuildFriendScreenAsync(Alice, online: false, CancellationToken.None, faceLoader: NoFace));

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
    public async Task AcceptDeclineAndCancelWorkWithOneTapButRemoveNeverDoes()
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
        Assert.Equal(RowActionKind.NoChange, (await rows.TapBuildAsync(Alice, Id(Dave))).Kind);
        Assert.Equal(RowActionKind.Done, (await rows.TapBuildAsync(Alice, Id(Erin))).Kind);

        FriendsOverview overview = await friends.GetOverviewAsync(Alice);
        Assert.Equal([Bob, Dave], overview.Friends.Select(friend => friend.PlayerId).Order());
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

    private static async Task<OwnedBuildplate[]> Tap(FriendsService friends, FriendRows rows, string viewer, bool play, int index)
        => await WithScreens(friends, rows, true, () => BuildplatesController.BuildFriendScreenAsync(viewer, online: false, CancellationToken.None, tap: (play, index), faceLoader: FaceOf));

    private static async Task<OwnedBuildplate[]> Open(FriendsService friends, FriendRows rows, string viewer)
        => await WithScreens(friends, rows, true, () => BuildplatesController.BuildFriendScreenAsync(viewer, online: false, CancellationToken.None, faceLoader: FaceOf));

    private static int IndexOf(OwnedBuildplate[] page, string title, int kind)
        => Array.FindIndex(page, plate => plate.TemplateId == title && plate.Dimension.Z == kind);

    [Theory]
    [InlineData("paaa", true, 0)]
    [InlineData("baab", false, 1)]
    [InlineData("pabc", true, 0x012)]
    [InlineData("bppp", false, 0xfff)]
    public void APageTapCodeCarriesTheSlotAndTheRowIndex(string code, bool play, int index)
    {
        Assert.True(FriendRows.TryParsePageTap(code, out bool parsedPlay, out int parsedIndex));
        Assert.Equal(play, parsedPlay);
        Assert.Equal(index, parsedIndex);
    }

    [Theory]
    [InlineData("ates")]
    [InlineData("atef")]
    [InlineData("xaaa")]
    [InlineData("paaq")]
    [InlineData("paa")]
    [InlineData(null)]
    public void OtherSuffixesAreNoPageTaps(string? code)
        => Assert.False(FriendRows.TryParsePageTap(code, out _, out _));

    [Fact]
    public async Task TapsAnswerInvitesAndTheAnswerIsTheUpdatedList()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.SendRequestAsync(Bob, Alice);
        await friends.SendRequestAsync(Carol, Alice);
        await friends.SendRequestAsync(Alice, Erin);
        await friends.TouchAsync(Dave);
        OwnedBuildplate[] page = await Open(friends, rows, Alice);

        page = await Tap(friends, rows, Alice, play: true, IndexOf(page, "bob", 1));
        Assert.Equal(2, page[IndexOf(page, "bob", 2)].Dimension.Z);
        page = await Tap(friends, rows, Alice, play: false, IndexOf(page, "carol", 1));
        Assert.Equal(-1, IndexOf(page, "carol", 1));
        page = await Tap(friends, rows, Alice, play: false, IndexOf(page, "erin", 4));
        Assert.Equal(-1, IndexOf(page, "erin", 4));
        page = await Tap(friends, rows, Alice, play: true, IndexOf(page, "dave", 3));
        Assert.True(IndexOf(page, "dave", 4) >= 0);

        FriendsOverview overview = await friends.GetOverviewAsync(Alice);
        Assert.Equal(Bob, Assert.Single(overview.Friends).PlayerId);
        Assert.Empty(overview.Incoming);
        Assert.Equal(Dave, Assert.Single(overview.Outgoing).PlayerId);
    }

    [Fact]
    public async Task AFriendIsRemovedOnlyThroughTheProfileAndTheConfirmStep()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        await Befriend(friends, Alice, Carol);
        OwnedBuildplate[] page = await Open(friends, rows, Alice);

        page = await Tap(friends, rows, Alice, play: false, IndexOf(page, "bob", 2));
        Assert.Equal(2, (await friends.GetOverviewAsync(Alice)).Friends.Count);

        page = await Tap(friends, rows, Alice, play: true, IndexOf(page, "bob", 2));
        Assert.Equal([5, 6, 7], page.Select(plate => plate.Dimension.Z));
        Assert.All(page, plate => Assert.Equal("bob", plate.TemplateId));
        Assert.Equal("face-" + Bob, page[0].Model);
        Assert.Equal("", page[1].Model);

        page = await Tap(friends, rows, Alice, play: false, 1);
        Assert.Equal([5, 7, 8], page.Select(plate => plate.Dimension.Z));
        Assert.Equal(2, (await friends.GetOverviewAsync(Alice)).Friends.Count);

        page = await Tap(friends, rows, Alice, play: true, 2);
        Assert.Equal([5, 6, 7], page.Select(plate => plate.Dimension.Z));

        page = await Tap(friends, rows, Alice, play: false, 1);
        Assert.Equal([5, 7, 8], page.Select(plate => plate.Dimension.Z));
        Assert.Equal(2, (await friends.GetOverviewAsync(Alice)).Friends.Count);

        _now += 2000;
        page = await Tap(friends, rows, Alice, play: false, 2);
        Assert.Equal(["carol"], page.Select(plate => plate.TemplateId));
        Assert.Equal(Carol, Assert.Single((await friends.GetOverviewAsync(Alice)).Friends).PlayerId);
        Assert.Empty((await friends.GetOverviewAsync(Bob)).Friends);
    }

    [Fact]
    public async Task BackLeavesTheProfileWithoutChangingAnything()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        await Open(friends, rows, Alice);

        await Tap(friends, rows, Alice, play: true, 0);
        OwnedBuildplate[] page = await Tap(friends, rows, Alice, play: true, 2);

        Assert.Equal(["bob"], page.Select(plate => plate.TemplateId));
        Assert.Equal(2, page[0].Dimension.Z);
        Assert.Single((await friends.GetOverviewAsync(Alice)).Friends);
    }

    [Fact]
    public async Task ATapThatFitsNoRowOnlyRedrawsTheCurrentView()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        await Open(friends, rows, Alice);
        await Tap(friends, rows, Alice, play: true, 0);

        OwnedBuildplate[] page = await Tap(friends, rows, Alice, play: false, 40);
        Assert.Equal([5, 6, 7], page.Select(plate => plate.Dimension.Z));
        page = await Tap(friends, rows, Alice, play: true, 0);
        Assert.Equal([5, 6, 7], page.Select(plate => plate.Dimension.Z));
        Assert.Single((await friends.GetOverviewAsync(Alice)).Friends);
    }

    [Fact]
    public async Task OpeningThePageAgainStartsAtTheList()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        await Open(friends, rows, Alice);
        await Tap(friends, rows, Alice, play: true, 0);

        OwnedBuildplate[] page = await Open(friends, rows, Alice);

        Assert.Equal(2, Assert.Single(page).Dimension.Z);
    }

    [Fact]
    public async Task AProfileOfSomeoneNoLongerAFriendFallsBackToTheList()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        await friends.SendRequestAsync(Carol, Alice);
        OwnedBuildplate[] page = await Open(friends, rows, Alice);
        await Tap(friends, rows, Alice, play: true, IndexOf(page, "bob", 2));
        await friends.RemoveAsync(Bob, Alice);
        await rows.InvalidateFriendsOfAsync(Bob);
        rows.Invalidate(Alice);

        page = await Tap(friends, rows, Alice, play: false, 1);

        Assert.Equal(["carol"], page.Select(plate => plate.TemplateId));
    }

    [Fact]
    public async Task PageRowsCarryTheFaceAndItsFraming()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.SendRequestAsync(Bob, Alice);

        OwnedBuildplate row = Assert.Single(await Open(friends, rows, Alice));

        Assert.Equal("face-" + Bob, row.Model);
        Assert.Equal(new Dimension(FriendRows.PageCardWidth, 1), row.Dimension);
        Assert.Equal(2, row.Offset.Y);
        Assert.Equal(40, row.BlocksPerMeter);
    }

    [Fact]
    public async Task TheTapRouteAnswers404WhenTheSettingIsOff()
    {
        (FriendsService friends, FriendRows rows) = Create();
        var controller = new BuildplatesController();

        Assert.IsType<NotFound>((await WithScreens(friends, rows, false, async () => await controller.TapFriendsPage("paaa", CancellationToken.None))).Result);
    }

    [Theory]
    [InlineData("paab", true)]
    [InlineData("bppp", true)]
    [InlineData("ates", false)]
    [InlineData("atef", false)]
    [InlineData("ateo", false)]
    [InlineData("paabx", false)]
    public void TheTapRouteTemplateParsesAndMatchesOnlyTapCodes(string suffix, bool matches)
    {
        System.Reflection.MethodInfo action = typeof(BuildplatesController).GetMethod(nameof(BuildplatesController.TapFriendsPage))!;
        string template = Assert.Single(action.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.HttpGetAttribute), false).Cast<Microsoft.AspNetCore.Mvc.HttpGetAttribute>()).Template!;
        string unescaped = Microsoft.AspNetCore.Mvc.ApplicationModels.AttributeRouteModel.ReplaceTokens(template, new Dictionary<string, string?>());

        Microsoft.AspNetCore.Routing.Patterns.RoutePattern pattern = Microsoft.AspNetCore.Routing.Patterns.RoutePatternFactory.Parse(unescaped);
        Microsoft.AspNetCore.Routing.Patterns.RoutePatternParameterPart code = Assert.Single(pattern.Parameters);
        string policy = Assert.Single(code.ParameterPolicies).Content!;
        Assert.StartsWith("regex(", policy);
        var constraint = new Microsoft.AspNetCore.Routing.Constraints.RegexRouteConstraint(policy["regex(".Length..^1]);
        Assert.Equal("buildpl", Assert.IsType<Microsoft.AspNetCore.Routing.Patterns.RoutePatternLiteralPart>(Assert.Single(pattern.PathSegments).Parts[0]).Content);
        bool matched = constraint.Match(null, null, "code", new Microsoft.AspNetCore.Routing.RouteValueDictionary { ["code"] = suffix }, Microsoft.AspNetCore.Routing.RouteDirection.IncomingRequest);

        Assert.Equal(matches, matched);
    }

    [Fact]
    public async Task ARepeatedTapRightAfterAChangeOnlyRedraws()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.SendRequestAsync(Bob, Alice);
        await friends.SendRequestAsync(Carol, Alice);
        await Open(friends, rows, Alice);

        await Tap(friends, rows, Alice, play: true, 0);
        await Tap(friends, rows, Alice, play: true, 0);

        Assert.Single((await friends.GetOverviewAsync(Alice)).Friends);
        Assert.Single((await friends.GetOverviewAsync(Alice)).Incoming);

        _now += 2000;
        await Tap(friends, rows, Alice, play: true, 0);
        Assert.Equal(2, (await friends.GetOverviewAsync(Alice)).Friends.Count);
    }

    [Fact]
    public async Task ATapOnTheNextPageAtTheSameIndexActsAtOnce()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        await Befriend(friends, Alice, Carol);
        OwnedBuildplate[] list = await OpenRich(friends, rows, Alice);
        int carol = IndexOf(list, "carol", 2);

        OwnedBuildplate[] profile = await Tap(friends, rows, Alice, play: true, carol);
        int back = Array.FindIndex(profile, plate => plate.Dimension.Z == 7);
        Assert.Equal(carol, back);

        OwnedBuildplate[] again = await Tap(friends, rows, Alice, play: true, back);
        Assert.True(IndexOf(again, "bob", 2) >= 0);
        Assert.True(IndexOf(again, "carol", 2) >= 0);
    }

    [Fact]
    public async Task OnlyTapsThatChangeFriendshipsAreRateLimited()
    {
        Assert.True(FriendRows.ChangesFriends(FriendRowKind.InviteIn, true));
        Assert.True(FriendRows.ChangesFriends(FriendRowKind.InviteIn, false));
        Assert.True(FriendRows.ChangesFriends(FriendRowKind.Player, true));
        Assert.True(FriendRows.ChangesFriends(FriendRowKind.Found, true));
        Assert.True(FriendRows.ChangesFriends(FriendRowKind.InviteOut, false));
        Assert.True(FriendRows.ChangesFriends(FriendRowKind.ConfirmRemove, false));
        Assert.False(FriendRows.ChangesFriends(FriendRowKind.Friend, true));
        Assert.False(FriendRows.ChangesFriends(FriendRowKind.RemoveFriend, false));
        Assert.False(FriendRows.ChangesFriends(FriendRowKind.BackToFriends, true));
        Assert.False(FriendRows.ChangesFriends(FriendRowKind.ConfirmRemove, true));

        FriendsService friends = Create().Friends;
        await Befriend(friends, Alice, Bob);
        var limited = new FriendRows(friends, _secret, () => _now, allowAction: _ => false, screens: true);
        await Open(friends, limited, Alice);

        OwnedBuildplate[] page = await Tap(friends, limited, Alice, play: true, 0);

        Assert.Equal([5, 6, 7], page.Select(plate => plate.Dimension.Z));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(100, 100)]
    [InlineData(100, 1600)]
    [InlineData(1600, 1600)]
    [InlineData(5000, 5000)]
    public async Task RepeatingTheRemoveFriendTapNeverConfirmsTheRemoval(long secondAfter, long thirdAfter)
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        await Open(friends, rows, Alice);
        await Tap(friends, rows, Alice, play: true, 0);

        await Tap(friends, rows, Alice, play: false, 1);
        _now += secondAfter;
        await Tap(friends, rows, Alice, play: false, 1);
        _now += thirdAfter;
        OwnedBuildplate[] page = await Tap(friends, rows, Alice, play: false, 1);

        Assert.Equal([5, 7, 8], page.Select(plate => plate.Dimension.Z));
        Assert.Single((await friends.GetOverviewAsync(Alice)).Friends);
    }

    [Fact]
    public async Task ASuppressedRepeatKeepsTheTimeOfTheTapItRepeats()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.SendRequestAsync(Bob, Alice);
        await friends.SendRequestAsync(Carol, Alice);
        await friends.SendRequestAsync(Dave, Alice);
        await Open(friends, rows, Alice);

        await Tap(friends, rows, Alice, play: true, 0);
        _now += 100;
        await Tap(friends, rows, Alice, play: true, 0);
        _now += 100;
        await Tap(friends, rows, Alice, play: true, 0);
        Assert.Single((await friends.GetOverviewAsync(Alice)).Friends);

        _now += 1400;
        await Tap(friends, rows, Alice, play: true, 0);
        Assert.Equal(2, (await friends.GetOverviewAsync(Alice)).Friends.Count);
    }

    private static async Task<OwnedBuildplate[]> OpenRich(FriendsService friends, FriendRows rows, string viewer)
        => await WithScreens(friends, rows, true, () => BuildplatesController.BuildFriendScreenAsync(viewer, online: false, CancellationToken.None, faceLoader: FaceOf, rich: true));

    private static async Task<OwnedBuildplate[]> Search(FriendsService friends, FriendRows rows, string viewer, string query)
        => await WithScreens(friends, rows, true, () => BuildplatesController.BuildFriendScreenAsync(viewer, online: false, CancellationToken.None, faceLoader: FaceOf, search: query));

    private static async Task<OwnedBuildplate[]> OpenRichProfile(FriendsService friends, FriendRows rows, string viewer, string name)
    {
        OwnedBuildplate[] page = await OpenRich(friends, rows, viewer);
        return await Tap(friends, rows, viewer, play: true, IndexOf(page, name, 2));
    }

    [Theory]
    [InlineData(InstanceType.BUILD, FriendRows.BuildplateSessionKind)]
    [InlineData(InstanceType.PLAY, FriendRows.BuildplateSessionKind)]
    [InlineData(InstanceType.PLAYER_ADVENTURE, FriendRows.AdventureSessionKind)]
    [InlineData(InstanceType.ENCOUNTER, FriendRows.AdventureSessionKind)]
    public async Task ARichProfileShowsTheFriendsLiveSessionBetweenRemoveAndBack(InstanceType type, int kind)
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        await Befriend(friends, Alice, Carol);
        _sessions.Add(Bob, Instance("i-1", type, Bob));
        _sessions.Add(Carol, Instance("i-2", InstanceType.BUILD, Carol));

        OwnedBuildplate[] page = await OpenRichProfile(friends, rows, Alice, "bob");

        Assert.Equal([5, 6, kind, 7], page.Select(plate => plate.Dimension.Z));
        Assert.All(page, plate => Assert.Equal(FriendRows.PageCardWidth, plate.Dimension.X));
        Assert.All(page, plate => Assert.Equal("bob", plate.TemplateId));
        Assert.Equal("", page[2].Model);
        Assert.Equal(page[2].Id, (await rows.ListOnlineAsync(Alice)).Single(row => row.TargetId == Bob).Id);
    }

    [Fact]
    public async Task ALegacyProfileNeverShowsTheSessionCard()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob));

        OwnedBuildplate[] list = await Open(friends, rows, Alice);
        OwnedBuildplate[] profile = await Tap(friends, rows, Alice, play: true, IndexOf(list, "bob", 2));
        OwnedBuildplate[] confirm = await Tap(friends, rows, Alice, play: false, 1);

        Assert.Equal([2], list.Select(plate => plate.Dimension.Z));
        Assert.Equal([5, 6, 7], profile.Select(plate => plate.Dimension.Z));
        Assert.Equal([5, 7, 8], confirm.Select(plate => plate.Dimension.Z));
    }

    [Fact]
    public async Task ALegacyListHasNoSearchCardAndTheRichListStartsWithOne()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);

        Assert.Equal([2], (await Open(friends, rows, Alice)).Select(plate => plate.Dimension.Z));
        Assert.Equal([11, 2], (await OpenRich(friends, rows, Alice)).Select(plate => plate.Dimension.Z));
    }

    [Fact]
    public async Task TapsAfterALegacyOpenStayLegacyAndAfterARichOpenStayRich()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob));

        OwnedBuildplate[] rich = await OpenRichProfile(friends, rows, Alice, "bob");
        OwnedBuildplate[] richBack = await Tap(friends, rows, Alice, play: true, 3);
        await Open(friends, rows, Alice);
        OwnedBuildplate[] legacy = await Tap(friends, rows, Alice, play: true, 0);

        Assert.Equal([5, 6, 9, 7], rich.Select(plate => plate.Dimension.Z));
        Assert.Equal([11, 2], richBack.Select(plate => plate.Dimension.Z));
        Assert.Equal([5, 6, 7], legacy.Select(plate => plate.Dimension.Z));
    }

    [Fact]
    public async Task JoinOnTheProfileSessionJoinsLikeFriendsOnline()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob));
        OwnedBuildplate[] profile = await OpenRichProfile(friends, rows, Alice, "bob");

        RowActionResult join = await rows.TapBuildAsync(Alice, profile[2].Id);

        Assert.Equal(RowActionKind.Join, join.Kind);
        Assert.Equal("i-1", join.Instance?.InstanceId);
    }

    [Fact]
    public async Task APageTapOnTheSessionCardDoesNothing()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob));
        await OpenRichProfile(friends, rows, Alice, "bob");

        OwnedBuildplate[] page = await Tap(friends, rows, Alice, play: false, 2);
        Assert.Equal([5, 6, 9, 7], page.Select(plate => plate.Dimension.Z));
        _now += 2000;
        page = await Tap(friends, rows, Alice, play: true, 2);
        Assert.Equal([5, 6, 9, 7], page.Select(plate => plate.Dimension.Z));

        Assert.Single((await friends.GetOverviewAsync(Alice)).Friends);
    }

    [Fact]
    public async Task BackStillResolvesAfterTheSessionEnds()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob));
        OwnedBuildplate[] profile = await OpenRichProfile(friends, rows, Alice, "bob");
        Assert.Equal([5, 6, 9, 7], profile.Select(plate => plate.Dimension.Z));

        _sessions.Disconnect("i-1", Bob);
        rows.Invalidate(Alice);
        OwnedBuildplate[] page = await Tap(friends, rows, Alice, play: true, 3);

        Assert.Equal([11, 2], page.Select(plate => plate.Dimension.Z));
    }

    [Fact]
    public async Task TheProfileDropsTheSessionCardOnceTheSessionEnds()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob));
        await OpenRichProfile(friends, rows, Alice, "bob");

        _sessions.Disconnect("i-1", Bob);
        rows.Invalidate(Alice);
        OwnedBuildplate[] page = await Tap(friends, rows, Alice, play: false, 40);

        Assert.Equal([5, 6, 7], page.Select(plate => plate.Dimension.Z));
    }

    [Fact]
    public async Task ALateConfirmTapOnAProfileWithASessionRemovesNobody()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob));
        await OpenRichProfile(friends, rows, Alice, "bob");
        OwnedBuildplate[] confirm = await Tap(friends, rows, Alice, play: false, 1);
        int confirmIndex = Array.FindIndex(confirm, plate => plate.Dimension.Z == 8);
        await Tap(friends, rows, Alice, play: true, confirmIndex);

        _now += 2000;
        OwnedBuildplate[] page = await Tap(friends, rows, Alice, play: false, confirmIndex);

        Assert.Equal([5, 6, 9, 7], page.Select(plate => plate.Dimension.Z));
        Assert.Single((await friends.GetOverviewAsync(Alice)).Friends);
    }

    [Fact]
    public async Task TheOnlineListKeepsThePlateFramingForSessions()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob));

        OwnedBuildplate[] online = await WithScreens(friends, rows, true, () => BuildplatesController.BuildFriendScreenAsync(Alice, online: true, CancellationToken.None, (_, _) => Task.FromResult<FriendPlate?>(new FriendPlate("preview", 16, 3, 20))));

        Assert.Equal(new Dimension(16, 16), Assert.Single(online).Dimension);
    }

    [Theory]
    [InlineData("Bob", "bob")]
    [InlineData("  b o b ", "b-o-b")]
    [InlineData("ÅLB", "-lb")]
    [InlineData("a_b.c", "a-b-c")]
    [InlineData("--x--", "--x")]
    [InlineData(null, "")]
    public void SearchTextIsNormalizedToTheUrlAlphabet(string? text, string expected)
        => Assert.Equal(expected, FriendRows.NormalizeSearch(text));

    [Fact]
    public async Task SearchFindsPartialNamesWithPrefixMatchesFirst()
    {
        (FriendsService friends, FriendRows rows) = Create();
        _directory.Add("f000000000000006", "Kabob");
        _directory.Add("f000000000000007", "Bobby");
        _directory.Add("f000000000000008", "hidden_bob", listed: false);

        OwnedBuildplate[] page = await Search(friends, rows, Alice, "bob");

        Assert.Equal(11, page[0].Dimension.Z);
        Assert.Equal("bob", page[0].TemplateId);
        Assert.Equal(["bob", "Bobby", "Kabob"], page[1..^1].Select(plate => plate.TemplateId));
        Assert.All(page[1..^1], plate => Assert.Equal(14, plate.Dimension.Z));
        Assert.Equal(7, page[^1].Dimension.Z);
    }

    [Fact]
    public async Task ADashMatchesAnyOneCharacter()
    {
        (FriendsService friends, FriendRows rows) = Create();
        _directory.Add("f000000000000006", "Ålborg");

        OwnedBuildplate[] page = await Search(friends, rows, Alice, "-lb");

        Assert.Equal(["Ålborg"], page[1..^1].Select(plate => plate.TemplateId));
    }

    [Theory]
    [InlineData("big steve")]
    [InlineData("BIG STEVE")]
    [InlineData("big-steve")]
    [InlineData("g st")]
    public async Task SearchFindsUsernamesWithCapitalsSpacesAndDashes(string query)
    {
        (FriendsService friends, FriendRows rows) = Create();
        _directory.Add("f000000000000006", "Big Steve");
        _directory.Add("f000000000000007", "Big-Steve_2");

        OwnedBuildplate[] page = await Search(friends, rows, Alice, query);

        Assert.Equal(["Big Steve", "Big-Steve_2"], page[1..^1].Select(plate => plate.TemplateId));
    }

    [Fact]
    public async Task ALeadingDashStillMatchesExactlyOneCharacterBeforeTheText()
    {
        (FriendsService friends, FriendRows rows) = Create();
        _directory.Add("f000000000000006", "Ålborg");
        _directory.Add("f000000000000007", "Lbert");

        OwnedBuildplate[] page = await Search(friends, rows, Alice, "-lb");

        Assert.Equal(["Ålborg"], page[1..^1].Select(plate => plate.TemplateId));
    }

    [Theory]
    [InlineData("a")]
    [InlineData("-")]
    [InlineData("--a")]
    [InlineData("")]
    public async Task AnInvalidQueryDoesNotSpendASearchToken(string query)
    {
        FriendsService friends = Create().Friends;
        int searches = 0;
        var rows = new FriendRows(friends, _secret, () => _now, screens: true, allowSearch: _ => ++searches > 0);

        OwnedBuildplate[] page = await Search(friends, rows, Alice, query);

        Assert.Equal(0, searches);
        Assert.Equal([11, 12, 7], page.Select(plate => plate.Dimension.Z));
    }

    [Fact]
    public async Task AHitBlockedAfterTheSearchIsDroppedWhenThePageRedraws()
    {
        (FriendsService friends, FriendRows rows) = Create();
        Assert.Equal(["bob"], (await Search(friends, rows, Alice, "bob"))[1..^1].Select(plate => plate.TemplateId));

        await friends.BlockAsync(Bob, Alice);
        OwnedBuildplate[] page = await Tap(friends, rows, Alice, play: false, 40);

        Assert.Equal([11, 12, 7], page.Select(plate => plate.Dimension.Z));
    }

    [Fact]
    public async Task AHitTheViewerBlockedAfterTheSearchIsDroppedWhenThePageRedraws()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Search(friends, rows, Alice, "bob");

        await friends.BlockAsync(Alice, Bob);
        OwnedBuildplate[] page = await Tap(friends, rows, Alice, play: false, 40);

        Assert.Equal([11, 12, 7], page.Select(plate => plate.Dimension.Z));
    }

    [Fact]
    public async Task AnExpiredSearchPageFallsBackToTheRichList()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Search(friends, rows, Alice, "bob");

        _now += 11 * 60_000;
        OwnedBuildplate[] page = await Tap(friends, rows, Alice, play: true, 1);

        Assert.Equal(11, page[0].Dimension.Z);
    }

    [Fact]
    public async Task SearchNeverMatchesLoginNamesOrTheViewer()
    {
        (FriendsService friends, FriendRows rows) = Create();

        Assert.Equal([11, 12, 7], (await Search(friends, rows, Alice, "alice")).Select(plate => plate.Dimension.Z));
        Assert.Equal([11, 12, 7], (await Search(friends, rows, Alice, "a")).Select(plate => plate.Dimension.Z));
        Assert.Equal([11, 12, 7], (await Search(friends, rows, Alice, "zz")).Select(plate => plate.Dimension.Z));
    }

    [Fact]
    public async Task SearchHidesBlockedPlayersBothWays()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.BlockAsync(Bob, Alice);

        Assert.Equal([11, 12, 7], (await Search(friends, rows, Alice, "bob")).Select(plate => plate.Dimension.Z));
        Assert.Equal([11, 12, 7], (await Search(friends, rows, Bob, "alice")).Select(plate => plate.Dimension.Z));
    }

    [Fact]
    public async Task SearchResultsAreCapped()
    {
        (FriendsService friends, FriendRows rows) = Create();
        for (int i = 0; i < 30; i++)
        {
            _directory.Add($"f0000000000001{i:D2}", $"player{i:D2}");
        }

        OwnedBuildplate[] page = await Search(friends, rows, Alice, "player");

        Assert.Equal(FriendRows.MaxSearchRows + 2, page.Length);
    }

    [Fact]
    public async Task SearchesAreRateLimited()
    {
        FriendsService friends = Create().Friends;
        int allowed = 2;
        var rows = new FriendRows(friends, _secret, () => _now, screens: true, allowSearch: _ => allowed-- > 0);

        await Search(friends, rows, Alice, "bob");
        await Search(friends, rows, Alice, "bob");
        OwnedBuildplate[] page = await Search(friends, rows, Alice, "bob");

        Assert.Equal([11, 13, 7], page.Select(plate => plate.Dimension.Z));
    }

    [Fact]
    public async Task AResultShowsTheRelationAndAnInviteTapStaysOnTheResults()
    {
        (FriendsService friends, FriendRows rows) = Create();
        _directory.Add("f000000000000006", "carla");
        await Befriend(friends, Alice, Carol);

        OwnedBuildplate[] page = await Search(friends, rows, Alice, "car");
        Assert.Equal(["carla", "carol"], page[1..^1].Select(plate => plate.TemplateId));
        Assert.Equal([14, 2], page[1..^1].Select(plate => plate.Dimension.Z));
        Assert.Equal("face-f000000000000006", page[1].Model);

        page = await Tap(friends, rows, Alice, play: true, 1);

        Assert.Equal([11, 4, 2, 7], page.Select(plate => plate.Dimension.Z));
        Assert.Equal("f000000000000006", Assert.Single((await friends.GetOverviewAsync(Alice)).Outgoing).PlayerId);
    }

    [Fact]
    public async Task AFriendResultOpensTheProfileAndBackLeavesTheResults()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);

        await Search(friends, rows, Alice, "bob");
        OwnedBuildplate[] profile = await Tap(friends, rows, Alice, play: true, 1);
        Assert.Equal([5, 6, 7], profile.Select(plate => plate.Dimension.Z));

        await Search(friends, rows, Alice, "bob");
        OwnedBuildplate[] list = await Tap(friends, rows, Alice, play: true, 2);
        Assert.Equal([11, 2], list.Select(plate => plate.Dimension.Z));
    }

    [Fact]
    public async Task AStaleTapOnTheResultsRedrawsWithoutSearchingAgain()
    {
        FriendsService friends = Create().Friends;
        int searches = 0;
        var rows = new FriendRows(friends, _secret, () => _now, screens: true, allowSearch: _ => ++searches > 0);

        await Search(friends, rows, Alice, "bob");
        OwnedBuildplate[] page = await Tap(friends, rows, Alice, play: false, 40);

        Assert.Equal(1, searches);
        Assert.Equal(["bob"], page[1..^1].Select(plate => plate.TemplateId));
    }

    [Theory]
    [InlineData("bob", true)]
    [InlineData("b-b", true)]
    [InlineData("abcdefghij", true)]
    [InlineData("abcdefghijk", false)]
    [InlineData("Bob", true)]
    [InlineData("b_b", false)]
    [InlineData("", false)]
    public void TheSearchRouteAcceptsOnlyTheUrlAlphabet(string query, bool matches)
    {
        System.Reflection.MethodInfo action = typeof(BuildplatesController).GetMethod(nameof(BuildplatesController.SearchFriendsPage))!;
        string template = Assert.Single(action.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.HttpGetAttribute), false).Cast<Microsoft.AspNetCore.Mvc.HttpGetAttribute>()).Template!;
        string unescaped = Microsoft.AspNetCore.Mvc.ApplicationModels.AttributeRouteModel.ReplaceTokens(template, new Dictionary<string, string?>());
        Microsoft.AspNetCore.Routing.Patterns.RoutePattern pattern = Microsoft.AspNetCore.Routing.Patterns.RoutePatternFactory.Parse(unescaped);
        string policy = Assert.Single(Assert.Single(pattern.Parameters).ParameterPolicies).Content!;
        var constraint = new Microsoft.AspNetCore.Routing.Constraints.RegexRouteConstraint(policy["regex(".Length..^1]);

        Assert.Equal("buildplfind", Assert.IsType<Microsoft.AspNetCore.Routing.Patterns.RoutePatternLiteralPart>(Assert.Single(pattern.PathSegments).Parts[0]).Content);
        Assert.Equal(matches, constraint.Match(null, null, "query", new Microsoft.AspNetCore.Routing.RouteValueDictionary { ["query"] = query }, Microsoft.AspNetCore.Routing.RouteDirection.IncomingRequest));
    }

    [Fact]
    public async Task TheConfirmRowSitsWhereNoProfileButtonWas()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        await Open(friends, rows, Alice);

        OwnedBuildplate[] profile = await Tap(friends, rows, Alice, play: true, 0);
        OwnedBuildplate[] confirm = await Tap(friends, rows, Alice, play: false, Array.FindIndex(profile, plate => plate.Dimension.Z == 6));

        Assert.NotEqual(Array.FindIndex(profile, plate => plate.Dimension.Z == 6), Array.FindIndex(confirm, plate => plate.Dimension.Z == 8));
    }
}
