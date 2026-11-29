using System.Security.Cryptography;
using Apace.DB;
using Apace.DB.Models.Global;
using Microsoft.Data.Sqlite;
using Serilog;
using FriendsData = Apace.DB.Models.Player.Friends;
using static Apace.ApiServer.Utils.BuildplateInstancesManager;

namespace Apace.ApiServer.Services;

public sealed record FriendsLimits(
    int MaxFriends = 200,
    int MaxIncomingRequests = 50,
    int MaxOutgoingRequests = 50,
    int MaxSearchResults = 20,
    int MinSearchLength = 2,
    long ActivePlayerWindowMs = 30L * 24 * 60 * 60 * 1000,
    long LastSeenRefreshMs = 10L * 60 * 1000,
    int MaxPlayerScan = 200,
    long DeclineSuppressMs = 7L * 24 * 60 * 60 * 1000,
    int DeclinesBeforeBlock = 2);

public enum FriendOutcome
{
    Ok,
    AutoAccepted,
    AlreadyFriends,
    AlreadyRequested,
    NoSuchPlayer,
    Blocked,
    NoSuchRequest,
    NotFriends,
    Self,
    YourFriendsFull,
    TheirFriendsFull,
    TooManyOutgoing,
    TheirInboxFull,
}

public enum FriendRelation
{
    None,
    Friend,
    RequestSent,
    RequestReceived,
}

public sealed record SearchResult(string PlayerId, string DisplayName, FriendRelation Relation);

public sealed record FriendSession(
    string FriendId,
    string InstanceId,
    InstanceType InstanceType,
    FriendSessionKind Kind,
    bool Ready,
    string BuildplateId,
    string? EncounterId);

public sealed record FriendInfo(string PlayerId, string DisplayName, long Since, bool Active, IReadOnlyList<FriendSession> Sessions);

public sealed record FriendRequestInfo(string PlayerId, string DisplayName, long Sent);

public sealed record FriendsOverview(
    IReadOnlyList<FriendInfo> Friends,
    IReadOnlyList<FriendRequestInfo> Incoming,
    IReadOnlyList<FriendRequestInfo> Outgoing);

public static class FriendCodes
{
    public const string Prefix = "FR-";
    private const int BodyLength = 8;
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static string Generate()
        => Prefix + string.Create(BodyLength, 0, (span, _) =>
        {
            for (int i = 0; i < span.Length; i++)
            {
                span[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
            }
        });

    public static bool TryNormalize(string? text, out string code)
    {
        code = "";
        if (text is null)
        {
            return false;
        }

        string normalized = text.Trim().ToUpperInvariant();
        if (normalized.Length != Prefix.Length + BodyLength || !normalized.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        foreach (char c in normalized.AsSpan(Prefix.Length))
        {
            if (!Alphabet.Contains(c))
            {
                return false;
            }
        }

        code = normalized;
        return true;
    }
}

public sealed class FriendsService : IDisposable
{
    private const string FriendsType = "friends";
    private const string FriendCodesType = "friendCodes";
    private const int MaxAttempts = 3;

    private readonly EarthDB _db;
    private readonly IPlayerDirectory _directory;
    private readonly IFriendSessionSource _sessions;
    private readonly FriendsLimits _limits;
    private readonly Func<long> _clock;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public FriendsService(EarthDB db, IPlayerDirectory directory, IFriendSessionSource sessions, FriendsLimits? limits = null, Func<long>? clock = null)
    {
        _db = db;
        _directory = directory;
        _sessions = sessions;
        _limits = limits ?? new FriendsLimits();
        _clock = clock ?? (() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    public async Task<IReadOnlyList<SearchResult>> SearchAsync(string playerId, string? query, int? limit = null, CancellationToken cancellationToken = default)
    {
        string prefix = (query ?? "").Trim();
        if (prefix.Length < _limits.MinSearchLength)
        {
            return [];
        }

        int take = Math.Clamp(limit ?? _limits.MaxSearchResults, 1, _limits.MaxSearchResults);
        IReadOnlyList<PlayerName> found = await _directory.SearchByPrefixAsync(prefix, take, playerId, cancellationToken);
        FriendsData mine = await ReadAsync(playerId, cancellationToken);

        List<PlayerName> visible = [];
        foreach (PlayerName player in found.Where(player => player.PlayerId != playerId))
        {
            if (!mine.HasBlocked(player.PlayerId) && !(await ReadAsync(player.PlayerId, cancellationToken)).HasBlocked(playerId))
            {
                visible.Add(player);
            }
        }

        return [.. visible
            .Take(take)
            .Select(player => new SearchResult(
                player.PlayerId,
                player.DisplayName,
                mine.IsFriend(player.PlayerId) ? FriendRelation.Friend
                    : mine.HasOutgoing(player.PlayerId) ? FriendRelation.RequestSent
                    : mine.HasIncoming(player.PlayerId) ? FriendRelation.RequestReceived
                    : FriendRelation.None))];
    }

    public int MinSearchLength => _limits.MinSearchLength;

    public async Task<IReadOnlyList<PlayerName>> RemoveBlockedAsync(string playerId, IReadOnlyList<PlayerName> players, CancellationToken cancellationToken = default)
    {
        FriendsData mine = await ReadAsync(playerId, cancellationToken);
        List<PlayerName> visible = [];
        foreach (PlayerName player in players)
        {
            if (!mine.HasBlocked(player.PlayerId) && !(await ReadAsync(player.PlayerId, cancellationToken)).HasBlocked(playerId))
            {
                visible.Add(player);
            }
        }

        return visible;
    }

    public async Task<IReadOnlyList<PlayerName>> SearchFragmentAsync(string playerId, string fragment, int limit, CancellationToken cancellationToken = default)
    {
        if (fragment.Count(c => c != '-') < _limits.MinSearchLength)
        {
            return [];
        }

        int take = Math.Clamp(limit, 1, _limits.MaxSearchResults);
        IReadOnlyList<PlayerName> found = await _directory.SearchByFragmentAsync(fragment, take * 2, playerId, cancellationToken);
        FriendsData mine = await ReadAsync(playerId, cancellationToken);

        List<PlayerName> visible = [];
        foreach (PlayerName player in found.Where(player => player.PlayerId != playerId))
        {
            if (!mine.HasBlocked(player.PlayerId) && !(await ReadAsync(player.PlayerId, cancellationToken)).HasBlocked(playerId))
            {
                visible.Add(player);
                if (visible.Count == take)
                {
                    break;
                }
            }
        }

        return visible;
    }

    public async Task<FriendOutcome> SendRequestAsync(string playerId, string targetId, CancellationToken cancellationToken = default)
    {
        if (playerId == targetId)
        {
            return FriendOutcome.Self;
        }

        if (!(await _directory.GetNamesAsync([targetId], cancellationToken)).ContainsKey(targetId))
        {
            return FriendOutcome.NoSuchPlayer;
        }

        return await MutatePairAsync(playerId, targetId, (me, them, now) =>
        {
            if (me.HasBlocked(targetId) || them.HasBlocked(playerId))
            {
                return (FriendOutcome.Blocked, false);
            }

            if (me.IsFriend(targetId))
            {
                return (FriendOutcome.AlreadyFriends, false);
            }

            if (me.HasIncoming(targetId) || them.HasOutgoing(playerId))
            {
                return Befriend(me, them, playerId, targetId, now, FriendOutcome.AutoAccepted);
            }

            if (me.HasOutgoing(targetId))
            {
                if (them.HasIncoming(playerId) || IsSuppressed(them, playerId, now))
                {
                    return (FriendOutcome.AlreadyRequested, false);
                }

                me.Outgoing.RemoveAll(entry => entry.PlayerId == targetId);
            }

            if (me.Members.Count >= _limits.MaxFriends)
            {
                return (FriendOutcome.YourFriendsFull, false);
            }

            if (me.Outgoing.Count >= _limits.MaxOutgoingRequests)
            {
                return (FriendOutcome.TooManyOutgoing, false);
            }

            if (IsSuppressed(them, playerId, now))
            {
                me.Outgoing.Add(new FriendsData.FriendRequestEntry { PlayerId = targetId, Sent = now });
                return (FriendOutcome.Ok, true);
            }

            if (them.Incoming.Count >= _limits.MaxIncomingRequests)
            {
                return (FriendOutcome.TheirInboxFull, false);
            }

            me.Outgoing.Add(new FriendsData.FriendRequestEntry { PlayerId = targetId, Sent = now });
            them.Incoming.Add(new FriendsData.FriendRequestEntry { PlayerId = playerId, Sent = now });
            return (FriendOutcome.Ok, true);
        }, cancellationToken);
    }

    public async Task<(FriendOutcome Outcome, string? TargetId)> SendRequestByCodeAsync(string playerId, string? code, CancellationToken cancellationToken = default)
    {
        string? ownerId = await FindFriendCodeOwnerAsync(code, cancellationToken);
        if (ownerId is null)
        {
            return (FriendOutcome.NoSuchPlayer, null);
        }

        return (await SendRequestAsync(playerId, ownerId, cancellationToken), ownerId);
    }

    public Task<FriendOutcome> AcceptAsync(string playerId, string requesterId, CancellationToken cancellationToken = default)
        => MutatePairAsync(playerId, requesterId, (me, them, now) =>
        {
            if (me.IsFriend(requesterId))
            {
                ClearRequests(me, them, playerId, requesterId);
                return (FriendOutcome.AlreadyFriends, true);
            }

            if (!me.HasIncoming(requesterId))
            {
                return (FriendOutcome.NoSuchRequest, false);
            }

            (FriendOutcome outcome, bool changed) = Befriend(me, them, playerId, requesterId, now, FriendOutcome.Ok);
            if (changed)
            {
                me.Declines.RemoveAll(decline => decline.PlayerId == requesterId);
            }

            return (outcome, changed);
        }, cancellationToken);

    public Task<FriendOutcome> DeclineAsync(string playerId, string requesterId, CancellationToken cancellationToken = default)
        => MutatePairAsync(playerId, requesterId, (me, them, now) =>
        {
            if (!me.HasIncoming(requesterId) && !them.HasOutgoing(playerId))
            {
                return (FriendOutcome.NoSuchRequest, false);
            }

            ClearRequests(me, them, playerId, requesterId);

            FriendsData.DeclineEntry? previous = me.Declines.Find(decline => decline.PlayerId == requesterId);
            if (previous is null)
            {
                me.Declines.Add(new FriendsData.DeclineEntry { PlayerId = requesterId, At = now, Count = 1 });
                if (me.Declines.Count > 200)
                {
                    me.Declines.RemoveAt(0);
                }
            }
            else
            {
                previous.Count++;
                previous.At = now;
                if (previous.Count >= _limits.DeclinesBeforeBlock && !me.HasBlocked(requesterId))
                {
                    me.Blocked.Add(requesterId);
                    me.Members.RemoveAll(entry => entry.PlayerId == requesterId);
                    them.Members.RemoveAll(entry => entry.PlayerId == playerId);
                }
            }

            return (FriendOutcome.Ok, true);
        }, cancellationToken);

    public Task<FriendOutcome> CancelAsync(string playerId, string targetId, CancellationToken cancellationToken = default)
        => MutatePairAsync(playerId, targetId, (me, them, _) =>
        {
            if (!me.HasOutgoing(targetId) && !them.HasIncoming(playerId))
            {
                return (FriendOutcome.NoSuchRequest, false);
            }

            ClearRequests(me, them, playerId, targetId);
            return (FriendOutcome.Ok, true);
        }, cancellationToken);

    public Task<FriendOutcome> RemoveAsync(string playerId, string friendId, CancellationToken cancellationToken = default)
        => MutatePairAsync(playerId, friendId, (me, them, _) =>
        {
            if (!me.IsFriend(friendId) && !them.IsFriend(playerId))
            {
                return (FriendOutcome.NotFriends, false);
            }

            me.Members.RemoveAll(entry => entry.PlayerId == friendId);
            them.Members.RemoveAll(entry => entry.PlayerId == playerId);
            return (FriendOutcome.Ok, true);
        }, cancellationToken);

    public async Task<FriendsOverview> GetOverviewAsync(string playerId, CancellationToken cancellationToken = default)
    {
        FriendsData mine = await ReadAsync(playerId, cancellationToken);
        IReadOnlyDictionary<string, string> names = await _directory.GetNamesAsync(
            mine.Members.Select(entry => entry.PlayerId).Concat(mine.Incoming.Select(entry => entry.PlayerId)).Concat(mine.Outgoing.Select(entry => entry.PlayerId)),
            cancellationToken);

        Dictionary<string, List<FriendSession>> sessionsByFriend = await SessionsOfAsync([.. mine.Members.Select(entry => entry.PlayerId)], cancellationToken);

        return new FriendsOverview(
            [.. mine.Members
                .Where(entry => names.ContainsKey(entry.PlayerId))
                .Select(entry =>
                {
                    List<FriendSession> sessions = sessionsByFriend.GetValueOrDefault(entry.PlayerId) ?? [];
                    return new FriendInfo(entry.PlayerId, names[entry.PlayerId], entry.Since, sessions.Count > 0, sessions);
                })
                .OrderByDescending(friend => friend.Active)
                .ThenBy(friend => friend.DisplayName, StringComparer.InvariantCultureIgnoreCase)],
            ToRequestInfo(mine.Incoming, names),
            ToRequestInfo(mine.Outgoing, names));
    }

    public async Task<IReadOnlyList<string>> GetFriendIdsAsync(string playerId, CancellationToken cancellationToken = default)
        => [.. (await ReadAsync(playerId, cancellationToken)).Members.Select(entry => entry.PlayerId)];

    public async Task<IReadOnlyList<FriendSession>> GetFriendSessionsAsync(string playerId, CancellationToken cancellationToken = default)
    {
        FriendsData mine = await ReadAsync(playerId, cancellationToken);
        return [.. (await SessionsOfAsync([.. mine.Members.Select(entry => entry.PlayerId)], cancellationToken)).Values.SelectMany(sessions => sessions)];
    }

    public async Task<InstanceInfo?> ResolveJoinTargetAsync(string requesterId, string friendId, string? instanceId = null, CancellationToken cancellationToken = default)
    {
        if (requesterId == friendId)
        {
            return null;
        }

        FriendsData theirs = await ReadAsync(friendId, cancellationToken);
        if (!theirs.IsFriend(requesterId) || theirs.HideSessions || theirs.HasBlocked(requesterId))
        {
            return null;
        }

        return FriendSessionRules.Order(_sessions.GetSessionsOf([friendId])
                .Where(session => session.PlayerId == friendId && (instanceId is null || session.Instance.InstanceId == instanceId)))
            .FirstOrDefault()?.Instance;
    }

    public async Task<IReadOnlyList<PlayerName>> FindActivePlayersAsync(string playerId, int limit, CancellationToken cancellationToken = default)
    {
        FriendsData mine = await ReadAsync(playerId, cancellationToken);
        long oldest = _clock() - _limits.ActivePlayerWindowMs;
        List<string> recent = [.. (await _db.ListObjectIdsByNumberAsync(FriendsType, "$.lastSeen", oldest, _limits.MaxPlayerScan, cancellationToken))
            .Select(entry => entry.Id)
            .Where(id => id != playerId && !mine.IsFriend(id) && !mine.HasIncoming(id) && !mine.HasOutgoing(id) && !mine.HasBlocked(id))];
        IReadOnlyDictionary<string, string> names = await _directory.GetListedNamesAsync(recent, cancellationToken);
        List<PlayerName> found = [];

        foreach (string id in recent.Where(names.ContainsKey))
        {
            if (found.Count >= limit)
            {
                break;
            }

            if (!(await ReadAsync(id, cancellationToken)).HasBlocked(playerId))
            {
                found.Add(new PlayerName(id, names[id]));
            }
        }

        return found;
    }

    public void Dispose()
        => _writeLock.Dispose();

    public void QueueTouch(string playerId)
        => _ = Task.Run(async () =>
        {
            try
            {
                await TouchAsync(playerId);
            }
            catch (Exception exception)
            {
                Log.Warning(exception, "Could not update the last seen time of player {PlayerId}", playerId);
            }
        });

    public async Task TouchAsync(string playerId, CancellationToken cancellationToken = default)
    {
        long now = _clock();
        if (now - (await ReadAsync(playerId, cancellationToken)).LastSeen < _limits.LastSeenRefreshMs)
        {
            return;
        }

        await WithRetryAsync(async () =>
        {
            await new EarthDB.Query(true)
                .Get(FriendsType, playerId, typeof(FriendsData))
                .Then(results =>
                {
                    FriendsData mine = results.Get<FriendsData>(FriendsType);
                    mine.LastSeen = now;
                    return new EarthDB.Query(true).Update(FriendsType, playerId, mine);
                })
                .ExecuteAsync(_db, cancellationToken);
            return true;
        }, cancellationToken);
    }

    public Task SetHideSessionsAsync(string playerId, bool hide, CancellationToken cancellationToken = default)
        => WithRetryAsync(async () =>
        {
            await new EarthDB.Query(true)
                .Get(FriendsType, playerId, typeof(FriendsData))
                .Then(results =>
                {
                    FriendsData mine = results.Get<FriendsData>(FriendsType);
                    mine.HideSessions = hide;
                    return new EarthDB.Query(true).Update(FriendsType, playerId, mine);
                })
                .ExecuteAsync(_db, cancellationToken);
            return true;
        }, cancellationToken);

    public Task<FriendOutcome> BlockAsync(string playerId, string targetId, CancellationToken cancellationToken = default)
        => MutatePairAsync(playerId, targetId, (me, them, _) =>
        {
            if (!me.HasBlocked(targetId))
            {
                me.Blocked.Add(targetId);
            }

            ClearRequests(me, them, playerId, targetId);
            me.Members.RemoveAll(entry => entry.PlayerId == targetId);
            them.Members.RemoveAll(entry => entry.PlayerId == playerId);
            return (FriendOutcome.Ok, true);
        }, cancellationToken);

    public Task<FriendOutcome> UnblockAsync(string playerId, string targetId, CancellationToken cancellationToken = default)
        => MutatePairAsync(playerId, targetId, (me, _, _) => me.Blocked.RemoveAll(id => id == targetId) > 0
            ? (FriendOutcome.Ok, true)
            : (FriendOutcome.NoSuchPlayer, false), cancellationToken);

    public async Task<InstanceInfo?> ResolveFriendCodeJoinAsync(string requesterId, string? code, CancellationToken cancellationToken = default)
    {
        string? ownerId = await FindFriendCodeOwnerAsync(code, cancellationToken);
        return ownerId is null ? null : await ResolveJoinTargetAsync(requesterId, ownerId, null, cancellationToken);
    }

    public Task<string> GetFriendCodeAsync(string playerId, CancellationToken cancellationToken = default)
        => IssueFriendCodeAsync(playerId, rotate: false, cancellationToken);

    public Task<string> RotateFriendCodeAsync(string playerId, CancellationToken cancellationToken = default)
        => IssueFriendCodeAsync(playerId, rotate: true, cancellationToken);

    private async Task<string?> FindFriendCodeOwnerAsync(string? code, CancellationToken cancellationToken)
    {
        if (!FriendCodes.TryNormalize(code, out string normalized))
        {
            return null;
        }

        FriendCodeOwner owner = (await new EarthDB.Query(false)
            .Get(FriendCodesType, normalized, typeof(FriendCodeOwner))
            .ExecuteAsync(_db, cancellationToken)).Get<FriendCodeOwner>(FriendCodesType);
        return owner.PlayerId;
    }

    private Task<string> IssueFriendCodeAsync(string playerId, bool rotate, CancellationToken cancellationToken)
        => WithRetryAsync(async () =>
        {
            string result = "";
            string candidate = FriendCodes.Generate();

            await new EarthDB.Query(true)
                .Get(FriendsType, playerId, typeof(FriendsData))
                .Then(results =>
                {
                    FriendsData mine = results.Get<FriendsData>(FriendsType);
                    if (mine.FriendCode is not null && !rotate)
                    {
                        result = mine.FriendCode;
                        return null;
                    }

                    string? oldCode = mine.FriendCode;
                    return new EarthDB.Query(true)
                        .Get(FriendCodesType, candidate, typeof(FriendCodeOwner))
                        .Then(taken =>
                        {
                            if (taken.Get<FriendCodeOwner>(FriendCodesType).PlayerId is not null)
                            {
                                return null;
                            }

                            mine.FriendCode = candidate;
                            result = candidate;
                            var write = new EarthDB.Query(true)
                                .Update(FriendsType, playerId, mine)
                                .Update(FriendCodesType, candidate, new FriendCodeOwner { PlayerId = playerId });
                            if (oldCode is not null)
                            {
                                write.Update(FriendCodesType, oldCode, new FriendCodeOwner());
                            }

                            return write;
                        });
                })
                .ExecuteAsync(_db, cancellationToken);

            return result.Length == 0 ? throw new RetryException() : result;
        }, cancellationToken);

    private async Task<Dictionary<string, List<FriendSession>>> SessionsOfAsync(IReadOnlyCollection<string> friendIds, CancellationToken cancellationToken)
    {
        if (friendIds.Count == 0)
        {
            return [];
        }

        List<PlayerSession> sessions = [.. FriendSessionRules.Order(_sessions.GetSessionsOf(friendIds))];
        HashSet<string> hidden = [];
        foreach (string hostId in sessions.Select(session => session.PlayerId).Distinct())
        {
            if ((await ReadAsync(hostId, cancellationToken)).HideSessions)
            {
                hidden.Add(hostId);
            }
        }

        return sessions
            .Where(session => !hidden.Contains(session.PlayerId))
            .Select(session => new FriendSession(
                session.PlayerId,
                session.Instance.InstanceId,
                session.Instance.Type,
                FriendSessionRules.KindOf(session.Instance.Type),
                session.Instance.Ready,
                session.Instance.BuildplateId,
                session.Instance.EncounterId))
            .GroupBy(session => session.FriendId)
            .ToDictionary(group => group.Key, group => group.ToList());
    }

    private static List<FriendRequestInfo> ToRequestInfo(List<FriendsData.FriendRequestEntry> entries, IReadOnlyDictionary<string, string> names)
        => [.. entries
            .Where(entry => names.ContainsKey(entry.PlayerId))
            .OrderBy(entry => entry.Sent)
            .Select(entry => new FriendRequestInfo(entry.PlayerId, names[entry.PlayerId], entry.Sent))];

    private bool IsSuppressed(FriendsData decliner, string senderId, long now)
        => decliner.Declines.Any(decline => decline.PlayerId == senderId && now - decline.At < _limits.DeclineSuppressMs);

    private (FriendOutcome, bool) Befriend(FriendsData me, FriendsData them, string playerId, string otherId, long now, FriendOutcome success)
    {
        if (me.Members.Count >= _limits.MaxFriends)
        {
            return (FriendOutcome.YourFriendsFull, false);
        }

        if (them.Members.Count >= _limits.MaxFriends)
        {
            return (FriendOutcome.TheirFriendsFull, false);
        }

        ClearRequests(me, them, playerId, otherId);
        me.Members.Add(new FriendsData.FriendEntry { PlayerId = otherId, Since = now });
        them.Members.Add(new FriendsData.FriendEntry { PlayerId = playerId, Since = now });
        return (success, true);
    }

    private static void ClearRequests(FriendsData me, FriendsData them, string playerId, string otherId)
    {
        me.Incoming.RemoveAll(entry => entry.PlayerId == otherId);
        me.Outgoing.RemoveAll(entry => entry.PlayerId == otherId);
        them.Incoming.RemoveAll(entry => entry.PlayerId == playerId);
        them.Outgoing.RemoveAll(entry => entry.PlayerId == playerId);
    }

    private async Task<FriendsData> ReadAsync(string playerId, CancellationToken cancellationToken)
        => (await new EarthDB.Query(false).Get(FriendsType, playerId, typeof(FriendsData)).ExecuteAsync(_db, cancellationToken)).Get<FriendsData>(FriendsType);

    private Task<FriendOutcome> MutatePairAsync(string playerId, string otherId, Func<FriendsData, FriendsData, long, (FriendOutcome Outcome, bool Changed)> mutate, CancellationToken cancellationToken)
    {
        if (playerId == otherId)
        {
            return Task.FromResult(FriendOutcome.Self);
        }

        return WithRetryAsync(async () =>
        {
            FriendOutcome outcome = FriendOutcome.Ok;
            long now = _clock();

            await new EarthDB.Query(true)
                .Get(FriendsType, playerId, typeof(FriendsData))
                .Then(first =>
                {
                    FriendsData me = first.Get<FriendsData>(FriendsType);
                    return new EarthDB.Query(true)
                        .Get(FriendsType, otherId, typeof(FriendsData))
                        .Then(second =>
                        {
                            FriendsData them = second.Get<FriendsData>(FriendsType);
                            (FriendOutcome result, bool changed) = mutate(me, them, now);
                            outcome = result;
                            if (!changed)
                            {
                                return null;
                            }

                            return new EarthDB.Query(true)
                                .Update(FriendsType, playerId, me)
                                .Update(FriendsType, otherId, them);
                        });
                })
                .ExecuteAsync(_db, cancellationToken);

            return outcome;
        }, cancellationToken);
    }

    private sealed class RetryException : Exception
    {
    }

    private async Task<T> WithRetryAsync<T>(Func<Task<T>> attempt, CancellationToken cancellationToken)
    {
        for (int tries = 1; ; tries++)
        {
            await _writeLock.WaitAsync(cancellationToken);
            try
            {
                return await attempt();
            }
            catch (Exception exception) when (tries < MaxAttempts && IsTransient(exception))
            {
            }
            finally
            {
                _writeLock.Release();
            }

            await Task.Delay(Random.Shared.Next(5, 25), cancellationToken);
        }
    }

    private static bool IsTransient(Exception exception)
        => exception is RetryException
            || (exception is EarthDB.DatabaseException { InnerException: SqliteException { SqliteErrorCode: 5 or 6 } });
}
