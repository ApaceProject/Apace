using System.Runtime.InteropServices;

namespace Apace.TileRenderer;

public readonly struct RenderContext
{
    private readonly List<string> _tags;
    private readonly Dictionary<string, Dictionary<string, RenderLayer>> _tagsMap;

    // Last-resort defaults for the biggest roads: a tag map that lacks the
    // motorway/trunk class (and no "*" either) once dropped them to no layer
    // at all, and the game showed grass where an autostrada runs. A real tag
    // map entry — or its "*" — always wins; these only catch the fall-through.
    private static readonly Dictionary<string, Dictionary<string, RenderLayer>> BuiltinRoadFallbacks =
        new(StringComparer.Ordinal)
        {
            // The OSM tag name (planet_osm_line, the database source)...
            ["highway"] = new(StringComparer.Ordinal)
            {
                ["motorway"] = RenderLayer.LAYER_HIGHWAY_MAJOR,
                ["trunk"] = RenderLayer.LAYER_HIGHWAY_MAJOR,
            },
            // ...and the MapTiler layer name (the "transportation" class source).
            ["transportation"] = new(StringComparer.Ordinal)
            {
                ["motorway"] = RenderLayer.LAYER_HIGHWAY_MAJOR,
                ["trunk"] = RenderLayer.LAYER_HIGHWAY_MAJOR,
            },
        };

    public RenderContext(List<string> tags, Dictionary<string, Dictionary<string, RenderLayer>> tagsMap)
    {
        _tags = tags;
        _tagsMap = tagsMap;
    }

    public readonly ReadOnlySpan<string> Tags => CollectionsMarshal.AsSpan(_tags);

    public bool TryGetLayer(string tagName, string tagValue, out RenderLayer targetLayer)
    {
        if (_tagsMap.TryGetValue(tagName, out var valMap))
        {
            if (valMap.TryGetValue(tagValue, out var layer))
            {
                targetLayer = layer;
                return true;
            }
            else if (valMap.TryGetValue("*", out var defaultLayer))
            {
                targetLayer = defaultLayer;
                return true;
            }
        }

        if (BuiltinRoadFallbacks.TryGetValue(tagName, out var fallbacks)
            && fallbacks.TryGetValue(tagValue, out var roadLayer))
        {
            targetLayer = roadLayer;
            return true;
        }

        targetLayer = default;
        return false;
    }
}
