using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Apace.ApiServer.Services;

public sealed record PlayerName(string PlayerId, string DisplayName);

public interface IPlayerDirectory
{
    Task<IReadOnlyList<PlayerName>> SearchByPrefixAsync(string prefix, int limit, string? excludePlayerId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PlayerName>> SearchByFragmentAsync(string fragment, int limit, string? excludePlayerId, CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, string>> GetNamesAsync(IEnumerable<string> playerIds, CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, string>> GetListedNamesAsync(IEnumerable<string> playerIds, CancellationToken cancellationToken = default);
}

public sealed class AccountPlayerDirectory : IPlayerDirectory
{
    private readonly IServiceScopeFactory _scopeFactory;

    public AccountPlayerDirectory(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public const string UnnamedPlayer = "Player";

    public static string? ListedName(string? firstName)
        => string.IsNullOrWhiteSpace(firstName) ? null : firstName.Trim();

    public static string? DisplayName(string? firstName, string? username)
        => ListedName(firstName) ?? ListedName(username);

    public async Task<IReadOnlyList<PlayerName>> SearchByPrefixAsync(string prefix, int limit, string? excludePlayerId, CancellationToken cancellationToken = default)
    {
        using IServiceScope scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LiveDbContext>();
        var accounts = await db.Accounts.AsNoTracking()
            .Select(account => new { account.Id, account.FirstName, account.Username })
            .ToListAsync(cancellationToken);

        return [.. accounts
            .Where(account => account.Id != excludePlayerId)
            .Select(account => new PlayerName(account.Id, DisplayName(account.FirstName, account.Username) ?? ""))
            .Where(player => player.DisplayName.Length > 0)
            .Where(player => player.DisplayName.StartsWith(prefix, StringComparison.InvariantCultureIgnoreCase))
            .OrderBy(player => player.DisplayName, StringComparer.InvariantCultureIgnoreCase)
            .ThenBy(player => player.PlayerId, StringComparer.Ordinal)
            .Take(limit)];
    }

    public const int MaxFragmentScan = 500;

    public static Regex FragmentPattern(string fragment)
        => new(string.Concat(fragment.Select(c => c == '-' ? "." : Regex.Escape(c.ToString()))), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static IReadOnlyList<PlayerName> RankByFragment(IEnumerable<PlayerName> players, string fragment, int limit)
    {
        Regex pattern = FragmentPattern(fragment);
        return [.. players
            .Select(player => (Player: player, Match: pattern.Match(player.DisplayName)))
            .Where(entry => entry.Match.Success)
            .OrderBy(entry => entry.Match.Index == 0 ? 0 : 1)
            .ThenBy(entry => entry.Player.DisplayName, StringComparer.InvariantCultureIgnoreCase)
            .ThenBy(entry => entry.Player.PlayerId, StringComparer.Ordinal)
            .Take(limit)
            .Select(entry => entry.Player)];
    }

    public async Task<IReadOnlyList<PlayerName>> SearchByFragmentAsync(string fragment, int limit, string? excludePlayerId, CancellationToken cancellationToken = default)
    {
        if (fragment.Length == 0 || fragment.Any(c => c is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '-')))
        {
            return [];
        }

        string like = "%" + fragment.Replace('-', '_') + "%";
        using IServiceScope scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LiveDbContext>();
        var accounts = await db.Accounts.AsNoTracking()
            .Where(account => account.Id != excludePlayerId && ((account.FirstName != null && EF.Functions.Like(account.FirstName, like)) || EF.Functions.Like(account.Username, like)))
            .OrderBy(account => account.FirstName)
            .ThenBy(account => account.Id)
            .Select(account => new { account.Id, account.FirstName, account.Username })
            .Take(MaxFragmentScan)
            .ToListAsync(cancellationToken);

        return RankByFragment(accounts
            .Select(account => new PlayerName(account.Id, DisplayName(account.FirstName, account.Username) ?? ""))
            .Where(player => player.DisplayName.Length > 0), fragment, limit);
    }

    public async Task<IReadOnlyDictionary<string, string>> GetNamesAsync(IEnumerable<string> playerIds, CancellationToken cancellationToken = default)
    {
        var accounts = await QueryAsync(playerIds, cancellationToken);
        return accounts.ToDictionary(account => account.Id, account => DisplayName(account.FirstName, account.Username) ?? UnnamedPlayer);
    }

    public async Task<IReadOnlyDictionary<string, string>> GetListedNamesAsync(IEnumerable<string> playerIds, CancellationToken cancellationToken = default)
    {
        var accounts = await QueryAsync(playerIds, cancellationToken);
        return accounts
            .Where(account => DisplayName(account.FirstName, account.Username) is not null)
            .ToDictionary(account => account.Id, account => DisplayName(account.FirstName, account.Username)!);
    }

    private async Task<List<(string Id, string Username, string? FirstName)>> QueryAsync(IEnumerable<string> playerIds, CancellationToken cancellationToken)
    {
        List<string> ids = [.. playerIds.Distinct()];
        if (ids.Count == 0)
        {
            return [];
        }

        using IServiceScope scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LiveDbContext>();
        var rows = await db.Accounts.AsNoTracking()
            .Where(account => ids.Contains(account.Id))
            .Select(account => new { account.Id, account.Username, account.FirstName })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(row => (row.Id, row.Username, row.FirstName))];
    }
}
