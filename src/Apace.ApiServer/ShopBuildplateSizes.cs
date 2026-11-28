using Serilog;
using Apace.BuildplateImporter;
using Apace.DB;
using Buildplates = Apace.DB.Models.Player.Buildplates;
using Apace.StaticData;

namespace Apace.ApiServer;

internal static class ShopBuildplateSizes
{
    internal const int Small = 8;
    internal const int Medium = 16;
    internal const int Large = 32;

    internal static int SizeFor(Playfab.Item.BuidplateSize sizeClass)
        => sizeClass switch
        {
            Playfab.Item.BuidplateSize.Small => Small,
            Playfab.Item.BuidplateSize.Medium => Medium,
            Playfab.Item.BuidplateSize.Large => Large,
            _ => throw new ArgumentOutOfRangeException(nameof(sizeClass)),
        };

    internal static Dictionary<string, int> FromCatalog(IEnumerable<Playfab.Item> items, IEnumerable<string> shopIds)
    {
        HashSet<string> ids = new(shopIds, StringComparer.OrdinalIgnoreCase);
        Dictionary<string, int> sizes = new(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if (item.Data is Playfab.Item.BuildplateData data && ids.Contains(data.Id.ToString()))
            {
                sizes[data.Id.ToString()] = SizeFor(data.Size);
            }
        }

        return sizes;
    }

    private static int ScaleAfterResize(int currentSize, int currentScale, int newSize)
        => currentScale == Importer.ScaleFor(currentSize) ? Importer.ScaleFor(newSize) : currentScale;

    internal static async Task<(int Templates, int PlayerBuildplates)> MigrateAsync(EarthDB db, IReadOnlyDictionary<string, int> classSizes, Serilog.ILogger log, CancellationToken cancellationToken = default)
    {
        int templatesFixed = 0;
        foreach (var (id, size) in classSizes)
        {
            try
            {
                var results = await new EarthDB.ObjectQuery(true)
                    .GetBuildplate(id)
                    .ExecuteAsync(db, cancellationToken);

                var template = results.GetBuildplate(id);
                if (template is null)
                {
                    continue;
                }

                int scale = ScaleAfterResize(template.Size, template.Scale, size);
                if (template.Size == size && template.Scale == scale)
                {
                    continue;
                }

                await new EarthDB.ObjectQuery(true)
                    .UpdateBuildplate(id, template with { Size = size, Scale = scale })
                    .ExecuteAsync(db, cancellationToken);
                templatesFixed++;
            }
            catch (EarthDB.DatabaseException ex)
            {
                log.Error($"Failed to correct shop template {id}: {ex.Message}");
            }
        }

        int playerCopiesFixed = 0;
        foreach (string playerId in await db.ListObjectIdsAsync("buildplates", cancellationToken))
        {
            int fixedHere = 0;
            try
            {
                await new EarthDB.Query(true)
                    .Get("buildplates", playerId, typeof(Buildplates))
                    .Then(results =>
                    {
                        var buildplates = results.Get<Buildplates>("buildplates");
                        foreach (var entry in buildplates.GetBuildplates().ToList())
                        {
                            if (!classSizes.TryGetValue(entry.Buildplate.TemplateId, out int size))
                            {
                                continue;
                            }

                            int scale = ScaleAfterResize(entry.Buildplate.Size, entry.Buildplate.Scale, size);
                            if (entry.Buildplate.Size == size && entry.Buildplate.Scale == scale)
                            {
                                continue;
                            }

                            buildplates.AddBuildplate(entry.Id, entry.Buildplate with { Size = size, Scale = scale });
                            fixedHere++;
                        }

                        return fixedHere == 0
                            ? null
                            : new EarthDB.Query(true).Update("buildplates", playerId, buildplates);
                    })
                    .ExecuteAsync(db, cancellationToken);
                playerCopiesFixed += fixedHere;
            }
            catch (EarthDB.DatabaseException ex)
            {
                log.Error($"Failed to correct shop buildplates of player {playerId}: {ex.Message}");
            }
        }

        if (templatesFixed > 0 || playerCopiesFixed > 0)
        {
            log.Information($"Corrected shop buildplate sizes: {templatesFixed} templates, {playerCopiesFixed} player buildplates");
        }

        return (templatesFixed, playerCopiesFixed);
    }
}
