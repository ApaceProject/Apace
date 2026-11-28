using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Apace.ApiServer.Services;

public sealed record PlayerName(string PlayerId, string DisplayName);

public interface IPlayerDirectory
{
    Task<IReadOnlyList<PlayerName>> SearchByPrefixAsync(string prefix, int limit, string? excludePlayerId, CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<string, string>> GetNamesAsync(IEnumerable<string> playerIds, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PlayerName>> ListAsync(string? excludePlayerId, int limit, CancellationToken cancellationToken = default);
}

public sealed class AccountPlayerDirectory : IPlayerDirectory
{
    private readonly IServiceScopeFactory _scopeFactory;

    public AccountPlayerDirectory(IServiceScopeFactory scopeFactory)
    {
        _scopeFactory = scopeFactory;
    }

    public async Task<IReadOnlyList<PlayerName>> SearchByPrefixAsync(string prefix, int limit, string? excludePlayerId, CancellationToken cancellationToken = default)
    {
        using IServiceScope scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LiveDbContext>();
        var accounts = await db.Accounts.AsNoTracking()
            .Select(account => new { account.Id, account.Username })
            .ToListAsync(cancellationToken);

        return [.. accounts
            .Where(account => account.Id != excludePlayerId && account.Username.StartsWith(prefix, StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(account => account.Username, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(account => account.Id, StringComparer.Ordinal)
            .Take(limit)
            .Select(account => new PlayerName(account.Id, account.Username))];
    }

    public async Task<IReadOnlyList<PlayerName>> ListAsync(string? excludePlayerId, int limit, CancellationToken cancellationToken = default)
    {
        using IServiceScope scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LiveDbContext>();
        var accounts = await db.Accounts.AsNoTracking()
            .Where(account => account.Id != excludePlayerId)
            .Select(account => new { account.Id, account.Username })
            .ToListAsync(cancellationToken);

        return [.. accounts
            .OrderBy(account => account.Username, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(account => account.Id, StringComparer.Ordinal)
            .Take(limit)
            .Select(account => new PlayerName(account.Id, account.Username))];
    }

    public async Task<IReadOnlyDictionary<string, string>> GetNamesAsync(IEnumerable<string> playerIds, CancellationToken cancellationToken = default)
    {
        List<string> ids = [.. playerIds.Distinct()];
        if (ids.Count == 0)
        {
            return new Dictionary<string, string>();
        }

        using IServiceScope scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LiveDbContext>();
        return await db.Accounts.AsNoTracking()
            .Where(account => ids.Contains(account.Id))
            .ToDictionaryAsync(account => account.Id, account => account.Username, cancellationToken);
    }
}
