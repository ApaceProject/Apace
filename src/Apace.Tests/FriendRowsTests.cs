using System.Text.Json;
using Apace.ApiServer;
using Apace.ApiServer.Controllers.EarthApi;
using Apace.ApiServer.Services;
using Apace.ApiServer.Types.Buildplates;
using Apace.DB;
using Microsoft.Data.Sqlite;
using static Apace.ApiServer.Utils.BuildplateInstancesManager;

namespace Apace.Tests;

[Collection("Database")]
public sealed class FriendRowsTests : IDisposable
{
    private const string Alice = "a000000000000001";
    private const string Bob = "b000000000000002";
    private const string Carol = "c000000000000003";
    private const string Dave = "d000000000000004";
    private const long Day = 24L * 60 * 60 * 1000;

    private readonly TempStaticData _data = new();
    private readonly FriendsTests.FakeDirectory _directory = new();
    private readonly FriendsTests.FakeSessions _sessions = new();
    private readonly byte[] _secret = [1, 2, 3, 4, 5, 6, 7, 8];
    private long _now = 100 * Day;
    private bool _allowInvites = true;
    private bool _allowActions = true;
    private EarthDB? _earthDB;

    public FriendRowsTests()
    {
        _directory.Add(Alice, "alice");
        _directory.Add(Bob, "bob");
        _directory.Add(Carol, "carol");
        _directory.Add(Dave, "dave");
    }

    public void Dispose()
    {
        _earthDB?.Dispose();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        SqliteConnection.ClearAllPools();
        _data.Dispose();
    }

    private (FriendsService Friends, FriendRows Rows) Create()
    {
        _earthDB ??= EarthDB.Open(Path.Combine(_data.Root, "earth.db"));
        var friends = new FriendsService(_earthDB, _directory, _sessions, clock: () => _now);
        return (friends, new FriendRows(friends, _secret, () => _now, _ => _allowInvites, _ => _allowActions));
    }

    private static InstanceInfo Instance(string id, InstanceType type, string owner, bool ready = true)
        => new(type, id, owner, null, "template", "localhost", 19132, ready, false);

    private static async Task<IReadOnlyList<FriendRow>> Fresh(FriendRows rows, string viewer)
    {
        rows.Invalidate(viewer);
        return await rows.ListAsync(viewer);
    }

    private static async Task Befriend(FriendsService friends, string a, string b)
    {
        await friends.SendRequestAsync(a, b);
        await friends.AcceptAsync(b, a);
    }

    [Fact]
    public async Task RowsComeInTheDocumentedOrderWithTheDocumentedTitles()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.TouchAsync(Dave);
        await Befriend(friends, Alice, Bob);
        await friends.SendRequestAsync(Carol, Alice);
        _directory.Add("e000000000000005", "erin");
        await friends.SendRequestAsync(Alice, "e000000000000005");
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob));

        IReadOnlyList<FriendRow> list = await Fresh(rows, Alice);

        Assert.Equal(
            [FriendRowKind.FriendSession, FriendRowKind.InviteIn, FriendRowKind.Friend, FriendRowKind.InviteOut, FriendRowKind.Player],
            list.Select(row => row.Kind));
        Assert.Equal(
            [
                "bob · playing now: tap Play to join",
                "carol · wants to be friends: Play = accept, Build = decline",
                "bob · friend",
                "erin · invite sent",
                "dave · tap Play to add as friend",
            ],
            list.Select(row => row.Title));
    }

    [Fact]
    public async Task AnAdventureSessionSaysSo()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.PLAYER_ADVENTURE, Bob));

        Assert.Equal("bob · in an adventure: tap Play to join", (await Fresh(rows, Alice))[0].Title);
    }

    [Fact]
    public async Task RowIdsAreMarkedValidGuidsThatAreStablePerViewer()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);

        FriendRow first = (await Fresh(rows, Alice)).Single();
        FriendRow again = (await Fresh(rows, Alice)).Single();
        FriendRow other = (await Fresh(rows, Bob)).Single();

        Assert.Equal(first.Id, again.Id);
        Assert.NotEqual(first.Id, other.Id);
        Assert.True(FriendRows.IsRowId(first.Id));
        Assert.StartsWith("f1f1f1f1-f1f1-5", first.Id);
        Assert.True(Guid.TryParse(first.Id, out _));
        Assert.False(FriendRows.IsRowId("00000000-0000-0000-0000-000000000000"));
        Assert.False(FriendRows.IsRowId(null));
    }

    [Fact]
    public async Task RowIdsDependOnTheServerSecret()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        var otherRows = new FriendRows(friends, [9, 9, 9], () => _now);

        Assert.NotEqual((await Fresh(rows, Alice)).Single().Id, (await Fresh(otherRows, Alice)).Single().Id);
    }

    [Fact]
    public async Task PlayersListOnlyHoldsRecentlyActivePlayersWhoAreNotAlreadyRelated()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.TouchAsync(Bob);
        _now += 40 * Day;
        await friends.TouchAsync(Carol);
        await friends.TouchAsync(Dave);
        await friends.BlockAsync(Alice, Dave);

        IReadOnlyList<FriendRow> list = await Fresh(rows, Alice);

        Assert.Equal("carol", Assert.Single(list).DisplayName);
    }

    [Fact]
    public async Task APlayerWhoBlockedYouNeverShowsUp()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.TouchAsync(Bob);
        await friends.BlockAsync(Bob, Alice);

        Assert.Empty(await Fresh(rows, Alice));
        Assert.Empty(await friends.SearchAsync(Alice, "bo"));
        Assert.Equal(FriendOutcome.Blocked, await friends.SendRequestAsync(Alice, Bob));
    }

    [Fact]
    public async Task PlayOnAPlayerRowSendsAnInviteAndAnswers404()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.TouchAsync(Bob);
        FriendRow row = (await Fresh(rows, Alice)).Single();

        RowActionResult result = await rows.PlayAsync(Alice, row.Id);

        Assert.Equal(RowActionKind.Done, result.Kind);
        Assert.Equal(Bob, Assert.Single((await friends.GetOverviewAsync(Alice)).Outgoing).PlayerId);
        Assert.Equal(FriendRowKind.InviteOut, (await Fresh(rows, Alice)).Single().Kind);
    }

    [Fact]
    public async Task InvitesAreRateLimited()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.TouchAsync(Bob);
        FriendRow row = (await Fresh(rows, Alice)).Single();
        _allowInvites = false;

        Assert.Equal(RowActionKind.RateLimited, (await rows.PlayAsync(Alice, row.Id)).Kind);
        Assert.Empty((await friends.GetOverviewAsync(Alice)).Outgoing);
    }

    [Fact]
    public async Task PlayOnAnInviteRowAcceptsAndBuildDeclines()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.SendRequestAsync(Bob, Alice);
        await friends.SendRequestAsync(Carol, Alice);
        FriendRow fromBob = (await Fresh(rows, Alice)).Single(row => row.TargetId == Bob);
        FriendRow fromCarol = (await Fresh(rows, Alice)).Single(row => row.TargetId == Carol);

        Assert.Equal(RowActionKind.Done, (await rows.PlayAsync(Alice, fromBob.Id)).Kind);
        Assert.Equal(RowActionKind.Done, (await rows.TapBuildAsync(Alice, fromCarol.Id)).Kind);

        FriendsOverview overview = await friends.GetOverviewAsync(Alice);
        Assert.Equal(Bob, Assert.Single(overview.Friends).PlayerId);
        Assert.Empty(overview.Incoming);
        Assert.Empty((await friends.GetOverviewAsync(Carol)).Outgoing);
    }

    [Fact]
    public async Task BuildOnAnInviteSentRowCancelsIt()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.SendRequestAsync(Alice, Bob);
        FriendRow row = (await Fresh(rows, Alice)).Single();

        await rows.TapBuildAsync(Alice, row.Id);

        Assert.Empty((await friends.GetOverviewAsync(Bob)).Incoming);
    }

    [Fact]
    public async Task RemovingAFriendNeedsTwoBuildTapsWithinThirtySeconds()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        string id = (await Fresh(rows, Alice)).Single().Id;

        await rows.TapBuildAsync(Alice, id);
        Assert.Single((await friends.GetOverviewAsync(Alice)).Friends);
        Assert.Equal("bob · tap Build again to remove", (await Fresh(rows, Alice)).Single().Title);

        _now += 31_000;
        Assert.Equal("bob · friend", (await Fresh(rows, Alice)).Single().Title);
        await rows.TapBuildAsync(Alice, id);
        Assert.Single((await friends.GetOverviewAsync(Alice)).Friends);

        _now += 5_000;
        await rows.TapBuildAsync(Alice, id);
        Assert.Empty((await friends.GetOverviewAsync(Alice)).Friends);
        Assert.Empty((await friends.GetOverviewAsync(Bob)).Friends);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PlayAndBuildOnAFriendSessionRowJoinTheFriendsInstance(bool play)
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob));
        string id = (await Fresh(rows, Alice)).First(row => row.Kind == FriendRowKind.FriendSession).Id;

        RowActionResult result = play ? await rows.PlayAsync(Alice, id) : await rows.TapBuildAsync(Alice, id);

        Assert.Equal(RowActionKind.Join, result.Kind);
        Assert.Equal("i-1", result.Instance?.InstanceId);
    }

    [Fact]
    public async Task ASessionRowStopsJoiningOnceTheFriendHidesSessionsOrTheFriendshipEnds()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob));
        string id = (await Fresh(rows, Alice)).First(row => row.Kind == FriendRowKind.FriendSession).Id;

        await friends.SetHideSessionsAsync(Bob, true);
        Assert.DoesNotContain(await Fresh(rows, Alice), row => row.Kind == FriendRowKind.FriendSession);
        Assert.Equal(RowActionKind.NotFound, (await rows.PlayAsync(Alice, id)).Kind);

        await friends.SetHideSessionsAsync(Bob, false);
        await Fresh(rows, Alice);
        Assert.Equal(RowActionKind.Join, (await rows.PlayAsync(Alice, id)).Kind);

        await friends.RemoveAsync(Bob, Alice);
        Assert.Equal(RowActionKind.NotFound, (await rows.PlayAsync(Alice, id)).Kind);
    }

    [Fact]
    public async Task ARowIdOfAnotherViewerOrUnknownIdResolvesToNothing()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        string aliceRow = (await Fresh(rows, Alice)).Single().Id;

        Assert.Equal(RowActionKind.NotFound, (await rows.PlayAsync(Bob, aliceRow)).Kind);
        Assert.Equal(RowActionKind.NotFound, (await rows.PlayAsync(Alice, "f1f1f1f1-f1f1-5000-8000-000000000000")).Kind);
    }

    [Fact]
    public async Task BlockingRemovesFriendshipAndPendingInvitesBothWays()
    {
        (FriendsService friends, _) = Create();
        await Befriend(friends, Alice, Bob);
        await friends.SendRequestAsync(Carol, Alice);

        await friends.BlockAsync(Alice, Bob);
        await friends.BlockAsync(Alice, Carol);

        Assert.Empty((await friends.GetOverviewAsync(Alice)).Friends);
        Assert.Empty((await friends.GetOverviewAsync(Bob)).Friends);
        Assert.Empty((await friends.GetOverviewAsync(Alice)).Incoming);
        Assert.Empty((await friends.GetOverviewAsync(Carol)).Outgoing);
        Assert.Equal(FriendOutcome.Blocked, await friends.SendRequestAsync(Bob, Alice));

        Assert.Equal(FriendOutcome.Ok, await friends.UnblockAsync(Alice, Bob));
        Assert.Equal(FriendOutcome.Ok, await friends.SendRequestAsync(Bob, Alice));
    }

    [Fact]
    public async Task HidingSessionsAlsoBlocksTheFriendCodeJoin()
    {
        (FriendsService friends, _) = Create();
        string code = await friends.GetFriendCodeAsync(Bob);
        await Befriend(friends, Alice, Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob));
        Assert.NotNull(await friends.ResolveFriendCodeJoinAsync(Alice, code));

        await friends.SetHideSessionsAsync(Bob, true);

        Assert.Null(await friends.ResolveFriendCodeJoinAsync(Alice, code));
        Assert.Empty(await friends.GetFriendSessionsAsync(Alice));
    }

    [Fact]
    public async Task TheLastSeenStampOnlyMovesAfterTheRefreshInterval()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.TouchAsync(Bob);
        _now += 60 * Day;
        Assert.Empty(await Fresh(rows, Alice));

        await friends.TouchAsync(Bob);
        Assert.Single(await Fresh(rows, Alice));
    }

    [Fact]
    public async Task VirtualRowsSerializeToTheDocumentedBuildplateShape()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob));
        FriendRow row = (await Fresh(rows, Alice))[0];

        string json = Apace.Common.Json.Serialize(FriendRows.ToOwnedBuildplate(row, 0, "", _now));

        using var document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        Assert.Equal(
            ["id", "templateId", "dimension", "offset", "blocksPerMeter", "type", "surfaceOrientation", "model", "order", "locked", "requiredLevel", "isModified", "lastUpdated", "numberOfBlocks", "eTag"],
            root.EnumerateObject().Select(property => property.Name));
        Assert.Equal(row.Id, root.GetProperty("id").GetString());
        Assert.Equal("bob · playing now: tap Play to join", root.GetProperty("templateId").GetString());
        Assert.Equal(8, root.GetProperty("dimension").GetProperty("x").GetInt32());
        Assert.Equal(8, root.GetProperty("dimension").GetProperty("z").GetInt32());
        Assert.Equal(0, root.GetProperty("offset").GetProperty("y").GetDouble());
        Assert.Equal(33, root.GetProperty("blocksPerMeter").GetInt32());
        Assert.Equal("Survival", root.GetProperty("type").GetString());
        Assert.Equal("Horizontal", root.GetProperty("surfaceOrientation").GetString());
        Assert.Equal("", root.GetProperty("model").GetString());
        Assert.False(root.GetProperty("locked").GetBoolean());
        Assert.Equal("", root.GetProperty("eTag").GetString());
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$", root.GetProperty("lastUpdated").GetString());
    }

    [Fact]
    public async Task TheListIsCachedForThirtySecondsAndTapsDoNotRescan()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.TouchAsync(Bob);
        IReadOnlyList<FriendRow> first = await rows.ListAsync(Alice);
        int lookups = _directory.ListedLookups;

        _now += 20_000;
        Assert.Same(first, await rows.ListAsync(Alice));
        await rows.PlayAsync(Alice, first.Single().Id);
        Assert.Equal(lookups, _directory.ListedLookups);

        _now += 20_000;
        Assert.NotSame(first, await rows.ListAsync(Alice));
        Assert.True(_directory.ListedLookups > lookups);
    }

    [Fact]
    public async Task AnActionInvalidatesTheListForBothPlayers()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.SendRequestAsync(Bob, Alice);
        IReadOnlyList<FriendRow> aliceRows = await rows.ListAsync(Alice);
        IReadOnlyList<FriendRow> bobRows = await rows.ListAsync(Bob);

        await rows.PlayAsync(Alice, aliceRows.Single().Id);

        Assert.Equal(FriendRowKind.Friend, (await rows.ListAsync(Alice)).Single().Kind);
        Assert.Equal(FriendRowKind.Friend, (await rows.ListAsync(Bob)).Single().Kind);
        Assert.Equal(FriendRowKind.InviteOut, bobRows.Single().Kind);
    }

    [Fact]
    public async Task ATapWithoutAListedRowResolvesToNothing()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.TouchAsync(Bob);
        string id = (await Fresh(rows, Alice)).Single().Id;
        var other = new FriendRows(friends, _secret, () => _now);

        Assert.Equal(RowActionKind.NotFound, (await other.PlayAsync(Alice, id)).Kind);
        Assert.Empty((await friends.GetOverviewAsync(Alice)).Outgoing);

        _now += 11 * 60_000;
        Assert.Equal(RowActionKind.NotFound, (await rows.PlayAsync(Alice, id)).Kind);
    }

    [Fact]
    public async Task RowActionsAreRateLimited()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.TouchAsync(Bob);
        string id = (await Fresh(rows, Alice)).Single().Id;
        _allowActions = false;

        Assert.Equal(RowActionKind.RateLimited, (await rows.PlayAsync(Alice, id)).Kind);
        Assert.Equal(RowActionKind.RateLimited, (await rows.TapBuildAsync(Alice, id)).Kind);
        Assert.Null(await rows.ResolveJoinAsync(Alice, id));
        Assert.Empty((await friends.GetOverviewAsync(Alice)).Outgoing);
    }

    [Fact]
    public async Task TheJoinEndpointOnlyResolvesFriendSessionRows()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.SendRequestAsync(Bob, Alice);
        await Befriend(friends, Alice, Carol);
        _sessions.Add(Carol, Instance("i-1", InstanceType.BUILD, Carol));
        IReadOnlyList<FriendRow> list = await Fresh(rows, Alice);
        FriendRow invite = list.Single(row => row.Kind == FriendRowKind.InviteIn);
        FriendRow session = list.Single(row => row.Kind == FriendRowKind.FriendSession);

        Assert.Null(await rows.ResolveJoinAsync(Alice, invite.Id));
        Assert.Single((await friends.GetOverviewAsync(Alice)).Incoming);
        Assert.Equal("i-1", (await rows.ResolveJoinAsync(Alice, session.Id))?.InstanceId);
    }

    [Fact]
    public void AnEmptyRowListLeavesTheOwnPlatesUntouched()
    {
        OwnedBuildplate[] own = [Plate("a"), Plate("b")];

        Assert.Same(own, FriendRows.Compose([], own, _ => "", retitleOwnPlates: true, 0));
    }

    [Fact]
    public async Task OwnPlatesKeepTheirTitleAndOrderUnlessRetitlingIsOn()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        IReadOnlyList<FriendRow> list = await Fresh(rows, Alice);
        OwnedBuildplate[] own = [Plate("a"), Plate("b")];

        OwnedBuildplate[] plain = FriendRows.Compose(list, own, _ => "", retitleOwnPlates: false, _now);
        Assert.Equal(own, plain.Skip(list.Count));
        Assert.All(plain.Take(list.Count), plate => Assert.Equal(0, plate.Order));

        OwnedBuildplate[] titled = FriendRows.Compose(list, own, _ => "", retitleOwnPlates: true, _now);
        Assert.Equal([FriendRows.OwnPlateTitle, FriendRows.OwnPlateTitle], titled.Skip(list.Count).Select(plate => plate.TemplateId));
        Assert.Equal([list.Count, list.Count + 1], titled.Skip(list.Count).Select(plate => plate.Order));
        Assert.Equal(Enumerable.Range(0, list.Count), titled.Take(list.Count).Select(plate => plate.Order));
        Assert.Equal(own.Select(plate => plate.Id), titled.Skip(list.Count).Select(plate => plate.Id));
    }

    [Fact]
    public async Task WithFriendsOffTheBuildplateListIsReturnedAsIs()
    {
        OwnedBuildplate[] own = [Plate("a")];
        FriendRows? oldRows = Program.FriendRows;
        FriendsService? oldFriends = Program.Friends;
        Program.FriendRows = null!;
        Program.Friends = null!;
        try
        {
            Assert.Same(own, await BuildplatesController.AddFriendRowsAsync(Alice, own, CancellationToken.None));
        }
        finally
        {
            Program.FriendRows = oldRows!;
            Program.Friends = oldFriends!;
        }
    }

    [Fact]
    public async Task WithFriendsOnTheRowsComeFirstAndAFailureFallsBackToTheOwnPlates()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        OwnedBuildplate[] own = [Plate("a")];
        FriendRows? oldRows = Program.FriendRows;
        FriendsService? oldFriends = Program.Friends;
        bool oldTitles = Program.FriendsOwnPlateTitles;
        Program.FriendRows = rows;
        Program.Friends = friends;
        Program.FriendsOwnPlateTitles = false;
        try
        {
            OwnedBuildplate[] result = await BuildplatesController.AddFriendRowsAsync(Alice, own, CancellationToken.None, (_, _) => Task.FromResult("model"));
            Assert.Equal(own[0], result[^1]);
            Assert.Equal("model", result[0].Model);
            Assert.Equal("bob · friend", result[0].TemplateId);

            Program.FriendRows = new FriendRows(friends, _secret, () => _now);
            Assert.Same(own, await BuildplatesController.AddFriendRowsAsync(Alice, own, CancellationToken.None, (_, _) => throw new InvalidOperationException()));
        }
        finally
        {
            Program.FriendRows = oldRows!;
            Program.Friends = oldFriends!;
            Program.FriendsOwnPlateTitles = oldTitles;
        }
    }

    [Fact]
    public async Task AFriendRowTapOnTheInstanceEndpointsAnswers404AndDoesTheAction()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.SendRequestAsync(Bob, Alice);
        FriendRows? oldRows = Program.FriendRows;
        FriendsService? oldFriends = Program.Friends;
        Program.FriendRows = rows;
        Program.Friends = friends;
        try
        {
            string id = (await Fresh(rows, Alice)).Single().Id;

            var result = await BuildplatesController.HandleFriendRowAsync(Alice, id, play: true, CancellationToken.None);

            Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.NotFound>(result.Result);
            Assert.Equal(Bob, Assert.Single((await friends.GetOverviewAsync(Alice)).Friends).PlayerId);
            var unknown = await BuildplatesController.HandleFriendRowAsync(Alice, "f1f1f1f1-f1f1-5000-8000-000000000000", play: false, CancellationToken.None);
            Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.NotFound>(unknown.Result);
        }
        finally
        {
            Program.FriendRows = oldRows!;
            Program.Friends = oldFriends!;
        }
    }

    [Fact]
    public async Task ATapOnAStaleSessionRowIsRefusedOnceTheHostHasLeft()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob));
        string id = (await Fresh(rows, Alice)).Single(row => row.Kind == FriendRowKind.FriendSession).Id;

        _sessions.Disconnect("i-1", Bob);

        Assert.Equal(RowActionKind.NotFound, (await rows.PlayAsync(Alice, id)).Kind);
        Assert.Equal(RowActionKind.NotFound, (await rows.TapBuildAsync(Alice, id)).Kind);
        Assert.Null(await rows.ResolveJoinAsync(Alice, id));
    }

    [Fact]
    public async Task APresenceChangeRefreshesTheListsOfTheHostAndTheHostsFriends()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        await Befriend(friends, Carol, Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob));
        IReadOnlyList<FriendRow> aliceBefore = await rows.ListAsync(Alice);
        await rows.ListAsync(Carol);
        await rows.ListAsync(Dave);

        _sessions.Disconnect("i-1", Bob);
        Assert.Same(aliceBefore, await rows.ListAsync(Alice));

        await rows.InvalidateFriendsOfAsync(Bob);

        Assert.DoesNotContain(await rows.ListAsync(Alice), row => row.Kind == FriendRowKind.FriendSession);
        Assert.DoesNotContain(await rows.ListAsync(Carol), row => row.Kind == FriendRowKind.FriendSession);
    }

    [Fact]
    public async Task AnInvalidationDuringABuildLeavesTheStoredListStale()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.TouchAsync(Bob);
        _directory.OnListedLookup = () => rows.Invalidate(Alice);

        IReadOnlyList<FriendRow> first = await rows.ListAsync(Alice);
        _directory.OnListedLookup = null;
        int lookups = _directory.ListedLookups;

        Assert.NotSame(first, await rows.ListAsync(Alice));
        Assert.True(_directory.ListedLookups > lookups);
    }

    private static OwnedBuildplate Plate(string id)
        => new(id, "00000000-0000-0000-0000-000000000000", new Dimension(8, 8), new Offset(0, 0, 0), 33, OwnedBuildplate.TypeE.SURVIVAL, SurfaceOrientation.HORIZONTAL, "model-" + id, 0, false, 0, false, "2026-01-01T00:00:00Z", 0, "");
}
