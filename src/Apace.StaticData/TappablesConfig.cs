using System.Collections.Immutable;
using System.Diagnostics;
using Apace.Common;

namespace Apace.StaticData;

public sealed class TappablesConfig
{
    public readonly ImmutableArray<TappableConfig> Tappables;

    internal TappablesConfig(string dir, bool workshopBoosts)
    {
        try
        {
            Dictionary<string, Additions> additions = workshopBoosts ? LoadAdditions(Path.Combine(dir, "workshop_boosts")) : [];
            LinkedList<TappableConfig> tappables = [];
            foreach (string file in Directory.EnumerateFiles(dir))
            {
                if (Path.GetExtension(file) != ".json")
                {
                    continue;
                }

                using (var stream = File.OpenRead(file))
                {
                    var tappable = Json.Deserialize<TappableConfig>(stream);

                    Debug.Assert(tappable is not null);

                    if (additions.Remove(Path.GetFileName(file), out Additions? addition))
                    {
                        tappable = tappable with
                        {
                            DropSets = [.. tappable.DropSets, .. addition.DropSets],
                            ItemCounts = new(tappable.ItemCounts.Concat(addition.ItemCounts)),
                        };
                    }

                    tappables.AddLast(tappable);
                }
            }

            if (additions.Count > 0)
            {
                throw new StaticDataException($"No tappable config for {string.Join(", ", additions.Keys)} in {dir}");
            }

            Tappables = [.. tappables];

            foreach (TappableConfig tappableConfig in Tappables)

            {
                foreach (TappableConfig.DropSetR dropSet in tappableConfig.DropSets)
                {
                    foreach (string itemId in dropSet.Items)
                    {
                        if (!tappableConfig.ItemCounts.ContainsKey(itemId))
                        {
                            throw new StaticDataException($"Tappable config {tappableConfig.Icon} has no item count for item {itemId}");
                        }
                    }
                }
            }
        }
        catch (StaticDataException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new StaticDataException(null, exception);
        }
    }

    private static Dictionary<string, Additions> LoadAdditions(string dir)
    {
        Dictionary<string, Additions> additions = [];
        if (!Directory.Exists(dir))
        {
            return additions;
        }

        foreach (string file in Directory.EnumerateFiles(dir, "*.json"))
        {
            using (var stream = File.OpenRead(file))
            {
                var addition = Json.Deserialize<Additions>(stream);

                Debug.Assert(addition is not null);

                additions[Path.GetFileName(file)] = addition;
            }
        }

        return additions;
    }

    private sealed record Additions(
        TappableConfig.DropSetR[] DropSets,
        Dictionary<string, TappableConfig.ItemCount> ItemCounts
    );

    public record TappableConfig(
        string Icon,
        TappableConfig.DropSetR[] DropSets,
        Dictionary<string, TappableConfig.ItemCount> ItemCounts
    )
    {
        public record DropSetR(
            string[] Items,
            int Chance
        );

        public record ItemCount(
            int Min,
            int Max
        );
    }
}
