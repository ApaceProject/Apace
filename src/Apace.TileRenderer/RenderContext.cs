using System.Runtime.InteropServices;

namespace Apace.TileRenderer;

public readonly struct RenderContext
{
    private readonly List<string> _tags;
    private readonly Dictionary<string, Dictionary<string, RenderLayer>> _tagsMap;

    // Last-resort defaults for road classes: a tag map that lacks a road class
    // (and no "*" either) once dropped it to no layer at all, and the game
    // showed grass where a road runs. A real tag map entry — or its "*" —
    // always wins; these only catch the fall-through. The layers mirror the
    // canonical road vocabulary of tagMap1.json (the PostGIS source map),
    // under both tag names: the OSM "highway" key (planet_osm_line) and the
    // MapTiler "transportation" class (the vector-tile source).
    private static readonly Dictionary<string, Dictionary<string, RenderLayer>> BuiltinRoadFallbacks =
        new(StringComparer.Ordinal)
        {
            // The OSM tag name (planet_osm_line, the database source)...
            ["highway"] = new(StringComparer.Ordinal)
            {
                ["motorway"] = RenderLayer.LAYER_HIGHWAY_MAJOR,
                ["motorway_link"] = RenderLayer.LAYER_HIGHWAY_MAJOR,
                ["trunk"] = RenderLayer.LAYER_HIGHWAY_MAJOR,
                ["trunk_link"] = RenderLayer.LAYER_HIGHWAY_MAJOR,
                ["primary"] = RenderLayer.LAYER_HIGHWAY_MAJOR,
                ["primary_link"] = RenderLayer.LAYER_HIGHWAY_MAJOR,
                ["secondary"] = RenderLayer.LAYER_HIGHWAY_MAJOR,
                ["secondary_link"] = RenderLayer.LAYER_HIGHWAY_MAJOR,
                ["tertiary"] = RenderLayer.LAYER_HIGHWAY_MINOR,
                ["tertiary_link"] = RenderLayer.LAYER_HIGHWAY_MINOR,
                ["unclassified"] = RenderLayer.LAYER_HIGHWAY_SERVICE,
                ["residential"] = RenderLayer.LAYER_HIGHWAY_SERVICE,
                ["footway"] = RenderLayer.LAYER_FOOTPATH,
                ["bridleway"] = RenderLayer.LAYER_CYCLE_PATH,
                ["path"] = RenderLayer.LAYER_FOOTPATH,
                ["cycleway"] = RenderLayer.LAYER_CYCLE_PATH,
            },
            // ...and the MapTiler layer name (the "transportation" class source).
            ["transportation"] = new(StringComparer.Ordinal)
            {
                ["motorway"] = RenderLayer.LAYER_HIGHWAY_MAJOR,
                ["motorway_link"] = RenderLayer.LAYER_HIGHWAY_MAJOR,
                ["trunk"] = RenderLayer.LAYER_HIGHWAY_MAJOR,
                ["trunk_link"] = RenderLayer.LAYER_HIGHWAY_MAJOR,
                ["primary"] = RenderLayer.LAYER_HIGHWAY_MAJOR,
                ["primary_link"] = RenderLayer.LAYER_HIGHWAY_MAJOR,
                ["secondary"] = RenderLayer.LAYER_HIGHWAY_MAJOR,
                ["secondary_link"] = RenderLayer.LAYER_HIGHWAY_MAJOR,
                ["tertiary"] = RenderLayer.LAYER_HIGHWAY_MINOR,
                ["tertiary_link"] = RenderLayer.LAYER_HIGHWAY_MINOR,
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
