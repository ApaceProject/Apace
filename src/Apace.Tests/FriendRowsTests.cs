using System.Text.Json;
using Apace.ApiServer.Services;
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
        return (friends, new FriendRows(friends, _secret, () => _now, _ => _allowInvites));
    }

    private static InstanceInfo Instance(string id, InstanceType type, string owner, bool ready = true)
        => new(type, id, owner, null, "template", "localhost", 19132, ready, false);

    private async Task Befriend(FriendsService friends, string a, string b)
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
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob), true, "ABCD2345");

        IReadOnlyList<FriendRow> list = await rows.ListAsync(Alice);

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
        _sessions.Add(Bob, Instance("i-1", InstanceType.PLAYER_ADVENTURE, Bob), true, "ABCD2345");

        Assert.Equal("bob · in an adventure: tap Play to join", (await rows.ListAsync(Alice)).First().Title);
    }

    [Fact]
    public async Task RowIdsAreMarkedValidGuidsThatAreStablePerViewer()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);

        FriendRow first = (await rows.ListAsync(Alice)).Single();
        FriendRow again = (await rows.ListAsync(Alice)).Single();
        FriendRow other = (await rows.ListAsync(Bob)).Single();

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

        Assert.NotEqual((await rows.ListAsync(Alice)).Single().Id, (await otherRows.ListAsync(Alice)).Single().Id);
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

        IReadOnlyList<FriendRow> list = await rows.ListAsync(Alice);

        Assert.Equal("carol", Assert.Single(list).DisplayName);
    }

    [Fact]
    public async Task APlayerWhoBlockedYouNeverShowsUp()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.TouchAsync(Bob);
        await friends.BlockAsync(Bob, Alice);

        Assert.Empty(await rows.ListAsync(Alice));
        Assert.Empty(await friends.SearchAsync(Alice, "bo"));
        Assert.Equal(FriendOutcome.Blocked, await friends.SendRequestAsync(Alice, Bob));
    }

    [Fact]
    public async Task PlayOnAPlayerRowSendsAnInviteAndAnswers404()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.TouchAsync(Bob);
        FriendRow row = (await rows.ListAsync(Alice)).Single();

        RowActionResult result = await rows.PlayAsync(Alice, row.Id);

        Assert.Equal(RowActionKind.Done, result.Kind);
        Assert.Equal(Bob, Assert.Single((await friends.GetOverviewAsync(Alice)).Outgoing).PlayerId);
        Assert.Equal(FriendRowKind.InviteOut, (await rows.ListAsync(Alice)).Single().Kind);
    }

    [Fact]
    public async Task InvitesAreRateLimited()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await friends.TouchAsync(Bob);
        FriendRow row = (await rows.ListAsync(Alice)).Single();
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
        FriendRow fromBob = (await rows.ListAsync(Alice)).Single(row => row.TargetId == Bob);
        FriendRow fromCarol = (await rows.ListAsync(Alice)).Single(row => row.TargetId == Carol);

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
        FriendRow row = (await rows.ListAsync(Alice)).Single();

        await rows.TapBuildAsync(Alice, row.Id);

        Assert.Empty((await friends.GetOverviewAsync(Bob)).Incoming);
    }

    [Fact]
    public async Task RemovingAFriendNeedsTwoBuildTapsWithinThirtySeconds()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        string id = (await rows.ListAsync(Alice)).Single().Id;

        await rows.TapBuildAsync(Alice, id);
        Assert.Single((await friends.GetOverviewAsync(Alice)).Friends);
        Assert.Equal("bob · tap Build again to remove", (await rows.ListAsync(Alice)).Single().Title);

        _now += 31_000;
        Assert.Equal("bob · friend", (await rows.ListAsync(Alice)).Single().Title);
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
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob), true, "ABCD2345");
        string id = (await rows.ListAsync(Alice)).First(row => row.Kind == FriendRowKind.FriendSession).Id;

        RowActionResult result = play ? await rows.PlayAsync(Alice, id) : await rows.TapBuildAsync(Alice, id);

        Assert.Equal(RowActionKind.Join, result.Kind);
        Assert.Equal("i-1", result.Instance?.InstanceId);
    }

    [Fact]
    public async Task ASessionRowStopsJoiningOnceTheFriendHidesSessionsOrTheFriendshipEnds()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob), true, "ABCD2345");
        string id = (await rows.ListAsync(Alice)).First(row => row.Kind == FriendRowKind.FriendSession).Id;

        await friends.SetHideSessionsAsync(Bob, true);
        Assert.DoesNotContain(await rows.ListAsync(Alice), row => row.Kind == FriendRowKind.FriendSession);
        Assert.Equal(RowActionKind.NotFound, (await rows.PlayAsync(Alice, id)).Kind);

        await friends.SetHideSessionsAsync(Bob, false);
        Assert.Equal(RowActionKind.Join, (await rows.PlayAsync(Alice, id)).Kind);

        await friends.RemoveAsync(Bob, Alice);
        Assert.Equal(RowActionKind.NotFound, (await rows.PlayAsync(Alice, id)).Kind);
    }

    [Fact]
    public async Task ARowIdOfAnotherViewerOrUnknownIdResolvesToNothing()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        string aliceRow = (await rows.ListAsync(Alice)).Single().Id;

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
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob), true, "ABCD2345");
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
        Assert.Empty(await rows.ListAsync(Alice));

        await friends.TouchAsync(Bob);
        Assert.Single(await rows.ListAsync(Alice));
    }

    [Fact]
    public async Task VirtualRowsSerializeToTheDocumentedBuildplateShape()
    {
        (FriendsService friends, FriendRows rows) = Create();
        await Befriend(friends, Alice, Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob), true, "ABCD2345");
        FriendRow row = (await rows.ListAsync(Alice)).First();

        string json = Apace.Common.Json.Serialize(FriendRows.ToOwnedBuildplate(row, 0, "", _now));

        using JsonDocument document = JsonDocument.Parse(json);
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
}
