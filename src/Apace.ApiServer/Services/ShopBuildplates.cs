using Serilog;
using Apace.Buildplate.Model;
using Apace.Common;
using Apace.DB.Models.Global;

namespace Apace.ApiServer.Services;

/// <summary>One panel-priced shop buildplate: a TemplateBuildplate row whose
/// ShopPrice is not null (set from the panel's Buildplates page). Shaped into a
/// BuildplateOffer catalog item by CatalogController and purchased through
/// commerce/purchase like any staticdata buildplate. The description and the
/// recommended items travel from the imported .buildplate's metadata into the
/// catalog item — the fields the game's plate details render.</summary>
public sealed record ShopBuildplateOffer(
    string Id,
    string Name,
    int Price,
    int Size,
    int Scale,
    bool Night,
    string? Description = null,
    IReadOnlyList<RecommendedItemR>? RecommendedItems = null);

// Panel-priced shop buildplates (the shop side of TemplateBuildplate.ShopPrice).
//
// The in-game shop's buildplate offers normally come from the staticdata playfab
// item JSONs (staticdata/playfab/items with Data.Type "Buildplate") — a list
// frozen at ApiServer startup. Panel-imported templates have no such item, which
// is why they never surfaced in the shop and could not be bought. This service
// closes that gap: it scans the EarthDB buildplates table for templates with a
// ShopPrice and exposes them as offer records for CatalogController (catalog
// search + shop tab manifest) and ShopController (purchase resolution).
//
// Hot reload: the panel writes ShopPrice straight to the DB, so the list is
// TTL-cached (re-queried at most once per TTL) rather than read per request —
// a price edit shows up in the client's next store surf without a restart.
// Read errors degrade to an empty list: the shop then serves exactly the
// staticdata offers, i.e. the pre-change behavior.
public static class ShopBuildplates
{
    private const int CacheTtlSeconds = 10;

    private static readonly object StateLock = new();
    private static List<ShopBuildplateOffer> _offers = [];
    private static long _loadedAtTicks;

    public static IReadOnlyList<ShopBuildplateOffer> Offers
    {
        get
        {
            lock (StateLock)
            {
                long nowTicks = DateTime.UtcNow.Ticks;
                if (_loadedAtTicks == 0 || nowTicks - _loadedAtTicks > TimeSpan.FromSeconds(CacheTtlSeconds).Ticks)
                {
                    List<ShopBuildplateOffer> offers = LoadOffers();
                    _offers = offers;
                    _loadedAtTicks = nowTicks;
                    Log.Debug("Shop buildplate offers refreshed: {Count} panel-priced template(s)", offers.Count);
                }

                return _offers;
            }
        }
    }

    public static bool TryGet(Guid itemId, out ShopBuildplateOffer offer)
    {
        offer = Offers.FirstOrDefault(candidate => candidate.Id.Equals(itemId.ToString(), StringComparison.OrdinalIgnoreCase))!;
        return offer is not null;
    }

    private static List<ShopBuildplateOffer> LoadOffers()
    {
        var offers = new List<ShopBuildplateOffer>();
        try
        {
            using var connection = Program.DB.OpenConnection(false);
            using var command = connection.CreateCommand();

            // same scan pattern as Importer.RemoveTemplateFromDatabaseAsync — the
            // templates table stores the serialized TemplateBuildplate JSON
            command.CommandText = """
                SELECT id, value FROM buildplates
                WHERE json_extract(value, '$.shopPrice') IS NOT NULL
                """;

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                string? id = reader.IsDBNull(0) ? null : reader.GetString(0);
                string? json = reader.IsDBNull(1) ? null : reader.GetString(1);
                if (id is null || json is null)
                {
                    continue;
                }

                try
                {
                    TemplateBuildplate? template = Json.Deserialize<TemplateBuildplate>(json);
                    if (template?.ShopPrice is not { } price || !Guid.TryParse(id, out _))
                    {
                        continue;
                    }

                    offers.Add(new ShopBuildplateOffer(id, template.Name, price, template.Size, template.Scale, template.Night,
                        template.Description, template.RecommendedItems));
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "Could not parse template buildplate {Id} for the shop offer list", id);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Could not load panel-priced shop buildplates — the shop serves staticdata offers only");
            return [];
        }

        return offers;
    }
}
