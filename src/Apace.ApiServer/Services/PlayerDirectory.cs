using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Apace.ApiServer.Services;

public sealed record PlayerName(string PlayerId, string DisplayName);

public interface IPlayerDirectory
{
    Task<IReadOnlyList<PlayerName>> SearchByPrefixAsync(string prefix, int limit, string? excludePlayerId, CancellationToken cancellationToken = default);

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

    public static string? ListedName(string? firstName)
        => string.IsNullOrWhiteSpace(firstName) ? null : firstName.Trim();

    public async Task<IReadOnlyList<PlayerName>> SearchByPrefixAsync(string prefix, int limit, string? excludePlayerId, CancellationToken cancellationToken = default)
    {
        using IServiceScope scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LiveDbContext>();
        var accounts = await db.Accounts.AsNoTracking()
            .Where(account => account.FirstName != null && account.FirstName != "")
            .Select(account => new { account.Id, account.FirstName })
            .ToListAsync(cancellationToken);

        return [.. accounts
            .Where(account => account.Id != excludePlayerId)
            .Select(account => new PlayerName(account.Id, ListedName(account.FirstName) ?? ""))
            .Where(player => player.DisplayName.StartsWith(prefix, StringComparison.InvariantCultureIgnoreCase))
            .OrderBy(player => player.DisplayName, StringComparer.InvariantCultureIgnoreCase)
            .ThenBy(player => player.PlayerId, StringComparer.Ordinal)
            .Take(limit)];
    }

    public async Task<IReadOnlyDictionary<string, string>> GetNamesAsync(IEnumerable<string> playerIds, CancellationToken cancellationToken = default)
    {
        var accounts = await QueryAsync(playerIds, cancellationToken);
        return accounts.ToDictionary(account => account.Id, account => ListedName(account.FirstName) ?? account.Username);
    }

    public async Task<IReadOnlyDictionary<string, string>> GetListedNamesAsync(IEnumerable<string> playerIds, CancellationToken cancellationToken = default)
    {
        var accounts = await QueryAsync(playerIds, cancellationToken);
        return accounts
            .Where(account => ListedName(account.FirstName) is not null)
            .ToDictionary(account => account.Id, account => ListedName(account.FirstName)!);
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
