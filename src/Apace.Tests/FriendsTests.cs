using Apace.ApiServer.Services;
using Apace.DB;
using Microsoft.Data.Sqlite;
using static Apace.ApiServer.Utils.BuildplateInstancesManager;

namespace Apace.Tests;

[Collection("Database")]
public sealed class FriendsTests : IDisposable
{
    private const string Alice = "a000000000000001";
    private const string Bob = "b000000000000002";
    private const string Carol = "c000000000000003";
    private const string Dave = "d000000000000004";
    private const string Erin = "e000000000000006";

    private const long Day = 24L * 60 * 60 * 1000;
    private long _clock = 100 * Day;

    private readonly TempStaticData _data = new();
    private readonly FakeDirectory _directory = new();
    private readonly FakeSessions _sessions = new();
    private EarthDB? _earthDB;

    public FriendsTests()
    {
        _directory.Add(Alice, "Alice");
        _directory.Add(Bob, "bobby");
        _directory.Add(Carol, "Bobsled");
        _directory.Add(Dave, "Dave");
    }

    public void Dispose()
    {
        _earthDB?.Dispose();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        SqliteConnection.ClearAllPools();
        _data.Dispose();
    }

    private FriendsService Create(FriendsLimits? limits = null)
    {
        _earthDB ??= EarthDB.Open(Path.Combine(_data.Root, "earth.db"));
        return new FriendsService(_earthDB, _directory, _sessions, limits, () => _clock);
    }

    private static async Task Befriend(FriendsService service, string a, string b)
    {
        await service.SendRequestAsync(a, b);
        await service.AcceptAsync(b, a);
    }

    [Fact]
    public async Task ARequestIsAcceptedAndBothSidesBecomeFriends()
    {
        FriendsService service = Create();

        Assert.Equal(FriendOutcome.Ok, await service.SendRequestAsync(Alice, Bob));

        FriendsOverview bobBefore = await service.GetOverviewAsync(Bob);
        Assert.Equal(Alice, Assert.Single(bobBefore.Incoming).PlayerId);
        Assert.Equal(Bob, Assert.Single((await service.GetOverviewAsync(Alice)).Outgoing).PlayerId);
        Assert.Empty(bobBefore.Friends);

        Assert.Equal(FriendOutcome.Ok, await service.AcceptAsync(Bob, Alice));

        FriendsOverview alice = await service.GetOverviewAsync(Alice);
        FriendsOverview bob = await service.GetOverviewAsync(Bob);
        Assert.Equal(Bob, Assert.Single(alice.Friends).PlayerId);
        Assert.Equal(Alice, Assert.Single(bob.Friends).PlayerId);
        Assert.Empty(alice.Outgoing);
        Assert.Empty(bob.Incoming);
    }

    [Fact]
    public async Task DecliningDropsTheRequestWithoutFriendship()
    {
        FriendsService service = Create();
        await service.SendRequestAsync(Alice, Bob);

        Assert.Equal(FriendOutcome.Ok, await service.DeclineAsync(Bob, Alice));

        Assert.Empty((await service.GetOverviewAsync(Bob)).Incoming);
        Assert.Empty((await service.GetOverviewAsync(Alice)).Outgoing);
        Assert.Empty((await service.GetOverviewAsync(Alice)).Friends);
        Assert.Equal(FriendOutcome.NoSuchRequest, await service.DeclineAsync(Bob, Alice));
    }

    [Fact]
    public async Task CancellingDropsTheOutgoingRequest()
    {
        FriendsService service = Create();
        await service.SendRequestAsync(Alice, Bob);

        Assert.Equal(FriendOutcome.Ok, await service.CancelAsync(Alice, Bob));

        Assert.Empty((await service.GetOverviewAsync(Bob)).Incoming);
        Assert.Equal(FriendOutcome.NoSuchRequest, await service.AcceptAsync(Bob, Alice));
    }

    [Fact]
    public async Task ARequestToSomeoneWhoAlreadyRequestedYouAutoAccepts()
    {
        FriendsService service = Create();
        await service.SendRequestAsync(Alice, Bob);

        Assert.Equal(FriendOutcome.AutoAccepted, await service.SendRequestAsync(Bob, Alice));

        FriendsOverview alice = await service.GetOverviewAsync(Alice);
        Assert.Equal(Bob, Assert.Single(alice.Friends).PlayerId);
        Assert.Empty(alice.Outgoing);
        Assert.Empty(alice.Incoming);
        Assert.Equal(Alice, Assert.Single((await service.GetOverviewAsync(Bob)).Friends).PlayerId);
    }

    [Fact]
    public async Task DuplicateAndInvalidRequestsAreRejected()
    {
        FriendsService service = Create();

        Assert.Equal(FriendOutcome.Self, await service.SendRequestAsync(Alice, Alice));
        Assert.Equal(FriendOutcome.NoSuchPlayer, await service.SendRequestAsync(Alice, "e000000000000005"));
        Assert.Equal(FriendOutcome.Ok, await service.SendRequestAsync(Alice, Bob));
        Assert.Equal(FriendOutcome.AlreadyRequested, await service.SendRequestAsync(Alice, Bob));
        Assert.Single((await service.GetOverviewAsync(Bob)).Incoming);

        await service.AcceptAsync(Bob, Alice);
        Assert.Equal(FriendOutcome.AlreadyFriends, await service.SendRequestAsync(Alice, Bob));
        Assert.Equal(FriendOutcome.AlreadyFriends, await service.SendRequestAsync(Bob, Alice));
        Assert.Single((await service.GetOverviewAsync(Alice)).Friends);
    }

    [Fact]
    public async Task RemovingAFriendRemovesBothSides()
    {
        FriendsService service = Create();
        await Befriend(service, Alice, Bob);

        Assert.Equal(FriendOutcome.Ok, await service.RemoveAsync(Bob, Alice));

        Assert.Empty((await service.GetOverviewAsync(Alice)).Friends);
        Assert.Empty((await service.GetOverviewAsync(Bob)).Friends);
        Assert.Equal(FriendOutcome.NotFriends, await service.RemoveAsync(Bob, Alice));
    }

    [Fact]
    public async Task TheFriendLimitBlocksNewRequestsAndAcceptance()
    {
        FriendsService service = Create(new FriendsLimits(MaxFriends: 1));
        await Befriend(service, Alice, Bob);

        Assert.Equal(FriendOutcome.YourFriendsFull, await service.SendRequestAsync(Alice, Carol));

        Assert.Equal(FriendOutcome.Ok, await service.SendRequestAsync(Dave, Alice));
        Assert.Equal(FriendOutcome.YourFriendsFull, await service.AcceptAsync(Alice, Dave));
        Assert.Single((await service.GetOverviewAsync(Alice)).Friends);
        Assert.Single((await service.GetOverviewAsync(Alice)).Incoming);
    }

    [Fact]
    public async Task AcceptingFailsWhenTheRequesterHasFilledUpMeanwhile()
    {
        _directory.Add(Erin, "Erin");
        FriendsService service = Create(new FriendsLimits(MaxFriends: 1));
        await service.SendRequestAsync(Carol, Dave);
        await Befriend(service, Carol, Erin);

        Assert.Equal(FriendOutcome.TheirFriendsFull, await service.AcceptAsync(Dave, Carol));
        Assert.Empty((await service.GetOverviewAsync(Dave)).Friends);
    }

    [Fact]
    public async Task PendingRequestLimitsApplyToBothMailboxes()
    {
        FriendsService service = Create(new FriendsLimits(MaxOutgoingRequests: 1, MaxIncomingRequests: 1));

        Assert.Equal(FriendOutcome.Ok, await service.SendRequestAsync(Alice, Bob));
        Assert.Equal(FriendOutcome.TooManyOutgoing, await service.SendRequestAsync(Alice, Carol));
        Assert.Equal(FriendOutcome.TheirInboxFull, await service.SendRequestAsync(Dave, Bob));
        Assert.Equal(FriendOutcome.Ok, await service.CancelAsync(Alice, Bob));
        Assert.Equal(FriendOutcome.Ok, await service.SendRequestAsync(Dave, Bob));
    }

    [Fact]
    public async Task ConcurrentRequestsToOnePlayerAreAllRecorded()
    {
        FriendsService service = Create();
        var senders = Enumerable.Range(0, 12).Select(i => $"f{i:D15}").ToList();
        senders.ForEach(id => _directory.Add(id, $"sender{id}"));
        _directory.Add(Bob, "bobby");

        FriendOutcome[] outcomes = await Task.WhenAll(senders.Select(id => Task.Run(() => service.SendRequestAsync(id, Bob))));

        Assert.All(outcomes, outcome => Assert.Equal(FriendOutcome.Ok, outcome));
        FriendsOverview bob = await service.GetOverviewAsync(Bob);
        Assert.Equal(senders.Count, bob.Incoming.Count);
        Assert.Equal(senders.Count, bob.Incoming.Select(request => request.PlayerId).Distinct().Count());
        foreach (string id in senders)
        {
            Assert.Equal(Bob, Assert.Single((await service.GetOverviewAsync(id)).Outgoing).PlayerId);
        }
    }

    [Fact]
    public async Task CrossRequestsAtTheSameTimeEndUpAsOneFriendship()
    {
        FriendsService service = Create();

        FriendOutcome[] outcomes = await Task.WhenAll(
            Task.Run(() => service.SendRequestAsync(Alice, Bob)),
            Task.Run(() => service.SendRequestAsync(Bob, Alice)));

        Assert.Contains(FriendOutcome.AutoAccepted, outcomes);
        FriendsOverview alice = await service.GetOverviewAsync(Alice);
        Assert.Equal(Bob, Assert.Single(alice.Friends).PlayerId);
        Assert.Empty(alice.Incoming);
        Assert.Empty(alice.Outgoing);
        FriendsOverview bob = await service.GetOverviewAsync(Bob);
        Assert.Equal(Alice, Assert.Single(bob.Friends).PlayerId);
        Assert.Empty(bob.Incoming);
        Assert.Empty(bob.Outgoing);
    }

    [Fact]
    public async Task SearchMatchesDisplayNamePrefixesIgnoringCase()
    {
        FriendsService service = Create();

        IReadOnlyList<SearchResult> results = await service.SearchAsync(Alice, "BOB");

        Assert.Equal(["bobby", "Bobsled"], results.Select(result => result.DisplayName));
        Assert.DoesNotContain(results, result => result.PlayerId == Alice);
    }

    [Fact]
    public async Task SearchExcludesSelfCapsResultsAndNeedsALongEnoughQuery()
    {
        for (int i = 0; i < 30; i++)
        {
            _directory.Add($"9{i:D15}", $"Bot{i:D2}");
        }

        FriendsService service = Create(new FriendsLimits(MaxSearchResults: 5));

        Assert.Equal(5, (await service.SearchAsync(Alice, "bot")).Count);
        Assert.Equal(3, (await service.SearchAsync(Alice, "bot", 3)).Count);
        Assert.Empty(await service.SearchAsync(Alice, "b"));
        Assert.Empty(await service.SearchAsync(Alice, "  "));
        Assert.Empty(await service.SearchAsync(Alice, null));
        Assert.Empty(await service.SearchAsync(Alice, "alice"));
    }

    [Fact]
    public async Task SearchShowsOnlyTheNameAndYourRelationToThePlayer()
    {
        FriendsService service = Create();
        await service.SendRequestAsync(Alice, Bob);
        await service.SendRequestAsync(Carol, Alice);

        IReadOnlyList<SearchResult> results = await service.SearchAsync(Alice, "bob");

        Assert.Equal(FriendRelation.RequestSent, results.Single(result => result.PlayerId == Bob).Relation);
        Assert.Equal(FriendRelation.RequestReceived, results.Single(result => result.PlayerId == Carol).Relation);
        Assert.Equal(["PlayerId", "DisplayName", "Relation"], typeof(SearchResult).GetProperties().Select(property => property.Name).Take(3));
    }

    [Fact]
    public async Task FriendsSeeEachOthersSessionsAndNobodyElseDoes()
    {
        FriendsService service = Create();
        await Befriend(service, Alice, Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob));

        FriendsOverview alice = await service.GetOverviewAsync(Alice);
        FriendInfo bob = Assert.Single(alice.Friends);
        Assert.True(bob.Active);
        FriendSession session = Assert.Single(bob.Sessions);
        Assert.Equal("i-1", session.InstanceId);
        Assert.Equal(FriendSessionKind.Buildplate, session.Kind);

        Assert.Empty(await service.GetFriendSessionsAsync(Carol));
        await service.SendRequestAsync(Carol, Bob);
        Assert.Empty(await service.GetFriendSessionsAsync(Carol));
        Assert.Empty(await service.GetFriendSessionsAsync(Bob));
        Assert.Single(await service.GetFriendSessionsAsync(Alice));
    }

    [Fact]
    public async Task OnlyJoinableLiveSessionsAreListed()
    {
        FriendsService service = Create();
        await Befriend(service, Alice, Bob);
        _sessions.Add(Bob, Instance("shared", InstanceType.SHARED_PLAY, Bob));
        _sessions.Add(Bob, Instance("stopping", InstanceType.BUILD, Bob, shuttingDown: true));
        _sessions.Add(Bob, Instance("adv", InstanceType.PLAYER_ADVENTURE, Bob, encounterId: "e1"));

        IReadOnlyList<FriendSession> sessions = await service.GetFriendSessionsAsync(Alice);

        FriendSession session = Assert.Single(sessions);
        Assert.Equal("adv", session.InstanceId);
        Assert.Equal(FriendSessionKind.Adventure, session.Kind);
        Assert.Equal("e1", session.EncounterId);
    }

    [Fact]
    public void SessionCollectionOnlyFindsJoinableInstancesTheFriendHosts()
    {
        List<InstanceInfo> instances =
        [
            Instance("own", InstanceType.BUILD, Bob),
            Instance("other", InstanceType.PLAY, Carol),
            Instance("gone", InstanceType.PLAY, Bob, shuttingDown: true),
            Instance("shared", InstanceType.SHARED_BUILD, Bob),
            Instance("unowned", InstanceType.ENCOUNTER, null),
        ];

        var sessions = FriendSessionRules.Collect(instances, new HashSet<string> { Bob, Dave }, (_, _) => true);

        Assert.Equal("own", Assert.Single(sessions).Instance.InstanceId);
    }

    [Fact]
    public void AFriendsTutorialAdventureIsNotListed()
    {
        List<InstanceInfo> instances =
        [
            Instance("tutorial", InstanceType.PLAYER_ADVENTURE, Bob),
            Instance("adventure", InstanceType.PLAYER_ADVENTURE, Carol),
        ];

        var sessions = FriendSessionRules.Collect(instances, new HashSet<string> { Bob, Carol }, (_, _) => true, instance => instance.InstanceId == "tutorial");

        Assert.Equal("adventure", Assert.Single(sessions).Instance.InstanceId);
    }

    [Fact]
    public async Task AHostWhoLeftIsNotListedWhileTheInstanceKeepsRunning()
    {
        FriendsService service = Create();
        await Befriend(service, Alice, Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob));
        Assert.Single(await service.GetFriendSessionsAsync(Alice));

        _sessions.Disconnect("i-1", Bob);

        Assert.Empty(await service.GetFriendSessionsAsync(Alice));
        Assert.False((await service.GetOverviewAsync(Alice)).Friends.Single().Active);

        _sessions.Connect("i-1", Bob);
        Assert.Single(await service.GetFriendSessionsAsync(Alice));
    }

    [Fact]
    public async Task AHostWhoNeverConnectedIsNotListed()
    {
        FriendsService service = Create();
        await Befriend(service, Alice, Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob), connected: false);

        Assert.Empty(await service.GetFriendSessionsAsync(Alice));
        Assert.Null(await service.ResolveJoinTargetAsync(Alice, Bob));
    }

    [Fact]
    public async Task JoiningIsRefusedAfterTheHostLeavesEvenThroughAFriendCode()
    {
        FriendsService service = Create();
        string code = await service.GetFriendCodeAsync(Bob);
        await Befriend(service, Alice, Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob));
        Assert.Equal("i-1", (await service.ResolveJoinTargetAsync(Alice, Bob, "i-1"))?.InstanceId);

        _sessions.Disconnect("i-1", Bob);

        Assert.Null(await service.ResolveJoinTargetAsync(Alice, Bob, "i-1"));
        Assert.Null(await service.ResolveFriendCodeJoinAsync(Alice, code));
    }

    [Fact]
    public void AnotherPlayerBeingInsideDoesNotCountAsTheHostBeingPresent()
    {
        var presence = new Apace.ApiServer.Utils.PlayerStatsSessions();
        presence.Open("i-1", Carol, 0);

        Assert.Empty(FriendSessionRules.Collect([Instance("i-1", InstanceType.BUILD, Bob)], new HashSet<string> { Bob }, presence.IsOpen));
        presence.Open("i-1", Bob, 0);
        Assert.Single(FriendSessionRules.Collect([Instance("i-1", InstanceType.BUILD, Bob)], new HashSet<string> { Bob }, presence.IsOpen));
        presence.CloseInstance("i-1");
        Assert.Empty(FriendSessionRules.Collect([Instance("i-1", InstanceType.BUILD, Bob)], new HashSet<string> { Bob }, presence.IsOpen));
    }

    [Fact]
    public async Task AFriendWhoOnlyJoinedAnotherSessionShowsNoSession()
    {
        FriendsService service = Create();
        await Befriend(service, Alice, Bob);
        var hosted = FriendSessionRules.Collect([Instance("carols", InstanceType.BUILD, Carol)], new HashSet<string> { Bob }, (_, _) => true);

        Assert.Empty(hosted);
        Assert.Empty(await service.GetFriendSessionsAsync(Alice));
        Assert.Null(await service.ResolveJoinTargetAsync(Alice, Bob));
    }

    [Fact]
    public async Task ADeclinedPlayerCannotReinviteForAWeekAndSeesNothingDifferent()
    {
        FriendsService service = Create();
        await service.SendRequestAsync(Alice, Bob);
        await service.DeclineAsync(Bob, Alice);

        _clock += 3 * Day;
        Assert.Equal(FriendOutcome.Ok, await service.SendRequestAsync(Alice, Bob));
        Assert.Empty((await service.GetOverviewAsync(Bob)).Incoming);
        Assert.Single((await service.GetOverviewAsync(Alice)).Outgoing);

        await service.CancelAsync(Alice, Bob);
        _clock += 5 * Day;
        Assert.Equal(FriendOutcome.Ok, await service.SendRequestAsync(Alice, Bob));
        Assert.Single((await service.GetOverviewAsync(Bob)).Incoming);
    }

    [Fact]
    public async Task ASuppressedInviteIsDeliveredOnceTheWindowHasPassed()
    {
        FriendsService service = Create();
        await service.SendRequestAsync(Alice, Bob);
        await service.DeclineAsync(Bob, Alice);
        _clock += 3 * Day;
        await service.SendRequestAsync(Alice, Bob);

        _clock += Day;
        Assert.Equal(FriendOutcome.AlreadyRequested, await service.SendRequestAsync(Alice, Bob));
        Assert.Empty((await service.GetOverviewAsync(Bob)).Incoming);

        _clock += 5 * Day;
        Assert.Equal(FriendOutcome.Ok, await service.SendRequestAsync(Alice, Bob));
        Assert.Equal(Alice, Assert.Single((await service.GetOverviewAsync(Bob)).Incoming).PlayerId);
        Assert.Equal(Bob, Assert.Single((await service.GetOverviewAsync(Alice)).Outgoing).PlayerId);
        Assert.Equal(FriendOutcome.AlreadyRequested, await service.SendRequestAsync(Alice, Bob));
    }

    [Fact]
    public async Task TheDeclinerInvitingTheSenderCollapsesIntoAFriendship()
    {
        FriendsService service = Create();
        await service.SendRequestAsync(Alice, Bob);
        await service.DeclineAsync(Bob, Alice);
        _clock += Day;
        await service.SendRequestAsync(Alice, Bob);

        Assert.Equal(FriendOutcome.AutoAccepted, await service.SendRequestAsync(Bob, Alice));

        FriendsOverview alice = await service.GetOverviewAsync(Alice);
        FriendsOverview bob = await service.GetOverviewAsync(Bob);
        Assert.Equal(Bob, Assert.Single(alice.Friends).PlayerId);
        Assert.Equal(Alice, Assert.Single(bob.Friends).PlayerId);
        Assert.Empty(alice.Outgoing);
        Assert.Empty(alice.Incoming);
        Assert.Empty(bob.Outgoing);
        Assert.Empty(bob.Incoming);
    }

    [Theory]
    [InlineData("  Alice  ", "Alice", true)]
    [InlineData("", null, true)]
    [InlineData("   ", null, true)]
    [InlineData(null, null, true)]
    [InlineData("A", null, false)]
    [InlineData(" B ", null, false)]
    public void DisplayNamesAreTrimmedAndCheckedLikeRegistration(string? input, string? expected, bool valid)
    {
        Assert.Equal(valid, Apace.Common.Constants.AccountConstants.TryNormalizeName(input, out string? name, out string? error));
        Assert.Equal(expected, name);
        Assert.Equal(valid, error is null);
    }

    [Fact]
    public void DisplayNamesLongerThanTheRegistrationLimitAreRejected()
    {
        Assert.True(Apace.Common.Constants.AccountConstants.TryNormalizeName(new string('x', 100), out _, out _));
        Assert.False(Apace.Common.Constants.AccountConstants.TryNormalizeName(new string('x', 101), out _, out string? error));
        Assert.Contains("2-100", error);
    }

    [Fact]
    public async Task ASecondDeclineBlocksThePlayer()
    {
        FriendsService service = Create();
        await service.SendRequestAsync(Alice, Bob);
        await service.DeclineAsync(Bob, Alice);
        _clock += 8 * Day;
        await service.SendRequestAsync(Alice, Bob);

        Assert.Equal(FriendOutcome.Ok, await service.DeclineAsync(Bob, Alice));

        Assert.Equal(FriendOutcome.Blocked, await service.SendRequestAsync(Alice, Bob));
        Assert.Equal(FriendOutcome.Blocked, await service.SendRequestAsync(Bob, Alice));
    }

    [Fact]
    public async Task AcceptingAfterAnEarlierDeclineForgetsTheDecline()
    {
        FriendsService service = Create();
        await service.SendRequestAsync(Alice, Bob);
        await service.DeclineAsync(Bob, Alice);
        _clock += 8 * Day;
        await service.SendRequestAsync(Alice, Bob);
        await service.AcceptAsync(Bob, Alice);
        await service.RemoveAsync(Bob, Alice);
        await service.SendRequestAsync(Alice, Bob);

        Assert.Equal(FriendOutcome.Ok, await service.DeclineAsync(Bob, Alice));
        Assert.Equal(FriendOutcome.Ok, await service.SendRequestAsync(Alice, Bob));
    }

    [Fact]
    public void TheDefaultLimitsAreTheDocumentedOnes()
    {
        var limits = new FriendsLimits();

        Assert.Equal(200, limits.MaxFriends);
        Assert.Equal(50, limits.MaxIncomingRequests);
        Assert.Equal(50, limits.MaxOutgoingRequests);
    }

    [Fact]
    public async Task OnlyPlayersWithAListedNameAreSearchableOrOfferedAndTheMostRecentComeFirst()
    {
        _directory.Add("a000000000000009", "Hidden", listed: false);
        FriendsService service = Create();
        await service.TouchAsync("a000000000000009");
        _clock += Day;
        await service.TouchAsync(Dave);
        _clock += Day;
        await service.TouchAsync(Carol);
        _clock += Day;
        await service.TouchAsync(Bob);

        Assert.Empty(await service.SearchAsync(Alice, "hid"));
        Assert.Equal([Bob, Carol, Dave], (await service.FindActivePlayersAsync(Alice, 10)).Select(player => player.PlayerId));
        Assert.Equal([Bob, Carol], (await service.FindActivePlayersAsync(Alice, 2)).Select(player => player.PlayerId));
    }

    [Fact]
    public async Task OldPlayersFallOutOfTheActiveWindowBeforeTheScanLimit()
    {
        FriendsService service = Create(new FriendsLimits(MaxPlayerScan: 2));
        await service.TouchAsync(Dave);
        _clock += Day;
        await service.TouchAsync(Carol);
        _clock += Day;
        await service.TouchAsync(Bob);

        Assert.Equal([Bob, Carol], (await service.FindActivePlayersAsync(Alice, 10)).Select(player => player.PlayerId));
        _clock += 40 * Day;
        Assert.Empty(await service.FindActivePlayersAsync(Alice, 10));
    }

    [Fact]
    public async Task FriendCodeIsStableUniqueAndRotatable()
    {
        FriendsService service = Create();

        string first = await service.GetFriendCodeAsync(Alice);
        Assert.True(FriendCodes.TryNormalize(first, out _));
        Assert.Equal(first, await service.GetFriendCodeAsync(Alice));
        Assert.NotEqual(first, await service.GetFriendCodeAsync(Bob));

        string rotated = await service.RotateFriendCodeAsync(Alice);
        Assert.NotEqual(first, rotated);
        Assert.Equal(rotated, await service.GetFriendCodeAsync(Alice));
        Assert.Null(await service.ResolveFriendCodeJoinAsync(Bob, first));
        Assert.Equal(FriendOutcome.NoSuchPlayer, (await service.SendRequestByCodeAsync(Bob, first)).Outcome);
    }

    [Fact]
    public async Task AFriendCodeJoinsTheOwnersCurrentSessionForFriendsOnly()
    {
        FriendsService service = Create();
        string code = await service.GetFriendCodeAsync(Bob);
        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob));

        Assert.Null(await service.ResolveFriendCodeJoinAsync(Alice, code));

        await Befriend(service, Alice, Bob);

        InstanceInfo? target = await service.ResolveFriendCodeJoinAsync(Alice, code.ToLowerInvariant());
        Assert.Equal("i-1", target?.InstanceId);
        Assert.Null(await service.ResolveFriendCodeJoinAsync(Carol, code));
        Assert.Null(await service.ResolveFriendCodeJoinAsync(Bob, code));
    }

    [Fact]
    public async Task AFriendCodeWithoutALiveSessionResolvesToNothing()
    {
        FriendsService service = Create();
        string code = await service.GetFriendCodeAsync(Bob);
        await Befriend(service, Alice, Bob);

        Assert.Null(await service.ResolveFriendCodeJoinAsync(Alice, code));

        _sessions.Add(Bob, Instance("i-1", InstanceType.BUILD, Bob, shuttingDown: true));
        Assert.Null(await service.ResolveFriendCodeJoinAsync(Alice, code));
    }

    [Fact]
    public async Task AFriendCodeCanSendARequest()
    {
        FriendsService service = Create();
        string code = await service.GetFriendCodeAsync(Bob);

        (FriendOutcome outcome, string? targetId) = await service.SendRequestByCodeAsync(Alice, code);

        Assert.Equal(FriendOutcome.Ok, outcome);
        Assert.Equal(Bob, targetId);
        Assert.Equal(Alice, Assert.Single((await service.GetOverviewAsync(Bob)).Incoming).PlayerId);
    }

    [Theory]
    [InlineData("ABCD2345")]
    [InlineData("FR-")]
    [InlineData("FR-ABCD234")]
    [InlineData("FR-ABCD23456")]
    [InlineData("FR-ABCD2IO0")]
    [InlineData("")]
    [InlineData(null)]
    public void OrdinaryJoinCodesAndMalformedTextAreNotFriendCodes(string? text)
        => Assert.False(FriendCodes.TryNormalize(text, out _));

    [Fact]
    public void GeneratedFriendCodesNeverLookLikeJoinCodes()
    {
        for (int i = 0; i < 50; i++)
        {
            string code = FriendCodes.Generate();
            Assert.Contains('-', code);
            Assert.True(FriendCodes.TryNormalize($" {code.ToLowerInvariant()} ", out string normalized));
            Assert.Equal(code, normalized);
        }
    }

    private static InstanceInfo Instance(string id, InstanceType type, string? owner, bool shuttingDown = false, string? encounterId = null)
        => new(type, id, owner, encounterId, "template", "localhost", 19132, true, shuttingDown);

    internal sealed class FakeDirectory : IPlayerDirectory
    {
        private readonly Dictionary<string, string> _names = [];

        private readonly HashSet<string> _unlisted = [];

        public void Add(string id, string name, bool listed = true)
        {
            _names[id] = name;
            if (!listed)
            {
                _unlisted.Add(id);
            }
        }

        public Task<IReadOnlyList<PlayerName>> SearchByPrefixAsync(string prefix, int limit, string? excludePlayerId, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<PlayerName>>([.. _names
                .Where(entry => entry.Key != excludePlayerId && !_unlisted.Contains(entry.Key) && entry.Value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .OrderBy(entry => entry.Value, StringComparer.OrdinalIgnoreCase)
                .Take(limit)
                .Select(entry => new PlayerName(entry.Key, entry.Value))]);

        public Task<IReadOnlyList<PlayerName>> SearchByFragmentAsync(string fragment, int limit, string? excludePlayerId, CancellationToken cancellationToken = default)
            => Task.FromResult(AccountPlayerDirectory.RankByFragment(_names
                .Where(entry => entry.Key != excludePlayerId && !_unlisted.Contains(entry.Key))
                .Select(entry => new PlayerName(entry.Key, entry.Value)), fragment, limit));

        public Task<IReadOnlyDictionary<string, string>> GetNamesAsync(IEnumerable<string> playerIds, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyDictionary<string, string>>(playerIds.Distinct().Where(_names.ContainsKey).ToDictionary(id => id, id => _names[id]));

        public int ListedLookups { get; private set; }

        public Action? OnListedLookup { get; set; }

        public Task<IReadOnlyDictionary<string, string>> GetListedNamesAsync(IEnumerable<string> playerIds, CancellationToken cancellationToken = default)
        {
            ListedLookups++;
            OnListedLookup?.Invoke();
            return Task.FromResult<IReadOnlyDictionary<string, string>>(playerIds.Distinct().Where(id => _names.ContainsKey(id) && !_unlisted.Contains(id)).ToDictionary(id => id, id => _names[id]));
        }
    }

    internal sealed class FakeSessions : IFriendSessionSource
    {
        private readonly List<InstanceInfo> _instances = [];
        private readonly Apace.ApiServer.Utils.PlayerStatsSessions _presence = new();

        public void Add(string playerId, InstanceInfo instance, bool connected = true)
        {
            _instances.Add(instance);
            if (connected)
            {
                Connect(instance.InstanceId, playerId);
            }
        }

        public void Connect(string instanceId, string playerId)
            => _presence.Open(instanceId, playerId, 0);

        public void Disconnect(string instanceId, string playerId)
            => _presence.Close(instanceId, playerId, 0);

        public IReadOnlyList<PlayerSession> GetSessionsOf(IReadOnlyCollection<string> playerIds)
            => FriendSessionRules.Collect(_instances, playerIds, _presence.IsOpen);
    }
}
