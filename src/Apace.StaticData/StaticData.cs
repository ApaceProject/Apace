using System.Collections.Frozen;

namespace Apace.StaticData;

public sealed class StaticData
{
    public readonly string Directory;

    private Catalog? _catalog;
    private string? _catalogStamp;

    /// <summary>
    /// The catalog the servers serve, rebuilt when the content-update files
    /// change underneath a running process: the panel's Apply (and the
    /// generator's definition refresh) write items_content.json and friends
    /// while the ApiServer keeps running, and a process that stays on its
    /// pre-Apply catalog serves stale item definitions - a tapped drop the
    /// catalog does not know then fails the redeem outright. The stamp is
    /// the mtimes of the catalog's merge inputs; a rebuild is cheap and
    /// races benignly (the loser's instance is garbage-collected).
    /// </summary>
    public Catalog Catalog
    {
        get
        {
            string stamp = CatalogStamp();
            if (_catalog is null || _catalogStamp != stamp)
            {
                _catalog = new Catalog(Path.Combine(Directory, "catalog"));
                _catalogStamp = stamp;
            }

            return _catalog;
        }
    }

    private string CatalogStamp()
    {
        string dir = Path.Combine(Directory, "catalog");
        string stamp = "";
        foreach (string file in new[]
                 {
                     "items.json", "items_content.json", "itemEfficiencyCategories.json", "itemJournalGroups.json",
                     "itemJournalGroups_content.json", "recipes.json", "recipes_content.json", "recipeDurations.json", "nfc.json",
                 })
        {
            stamp += file + ":" + (File.Exists(Path.Combine(dir, file)) ? File.GetLastWriteTimeUtc(Path.Combine(dir, file)).Ticks : 0) + ";";
        }

        return stamp;
    }

    private PlayerLevels? _levels;
    private TappablesConfig? _tappablesConfig;
    private string? _tappablesConfigStamp;
    private EncountersConfig? _encountersConfig;
    private AdventuresConfig? _adventuresConfig;
    private AdventureChestBlocks? _adventureChestBlocks;
    private AdventureLoot? _adventureLoot;
    private AdventureFootprints? _adventureFootprints;
    private OobeTokens? _oobeTokens;
    private TileRenderer? _tileRenderer;
    private Buildplates? _buildplates;
    private Playfab? _playfab;

    private readonly bool _workshopBoosts;
    private readonly bool _modernMobs;

    public StaticData(string dir, bool workshopBoosts = false, bool modernMobs = false)
    {
        Directory = Path.GetFullPath(dir);
        _workshopBoosts = workshopBoosts;
        _modernMobs = modernMobs;
    }

    public PlayerLevels Levels => _levels ??= new PlayerLevels(Path.Combine(Directory, "levels"));

    /// <summary>
    /// The tappables pool, reloaded when the pool files change underneath a
    /// running process: the panel's Apply (and the generator's own definition
    /// refresh) rewrite tappables/modern/* and golden_tappable_map.json
    /// while the TappablesGenerator keeps running, and a generator that stays
    /// on its boot-time snapshot keeps rolling the pre-Apply drop sets - the
    /// exact "tadpoles do not drop tadpoles" class of bug. The stamp is the
    /// mtimes of every pool json, recursive; a rebuild is cheap and races
    /// benignly (the loser's instance is garbage-collected).
    /// </summary>
    public TappablesConfig TappablesConfig
    {
        get
        {
            string stamp = TappablesConfigStamp();
            if (_tappablesConfig is null || _tappablesConfigStamp != stamp)
            {
                _tappablesConfig = new TappablesConfig(Path.Combine(Directory, "tappables"), _workshopBoosts, _modernMobs);
                _tappablesConfigStamp = stamp;
            }

            return _tappablesConfig;
        }
    }

    private string TappablesConfigStamp()
    {
        string dir = Path.Combine(Directory, "tappables");
        string stamp = "";
        try
        {
            foreach (string file in System.IO.Directory.EnumerateFiles(dir, "*.json", SearchOption.AllDirectories)
                         .OrderBy(file => file, StringComparer.Ordinal))
            {
                stamp += file + ":" + File.GetLastWriteTimeUtc(file).Ticks + ";";
            }
        }
        catch (DirectoryNotFoundException)
        {
            // no pool directory at all: the config then reports the classic
            // pool's absence the same way its constructor does
        }

        return stamp;
    }

    public EncountersConfig EncountersConfig => _encountersConfig ??= new EncountersConfig(Path.Combine(Directory, "encounters"));

    public AdventuresConfig AdventuresConfig => _adventuresConfig ??= new AdventuresConfig(Path.Combine(Directory, "adventures"));

    public AdventureChestBlocks AdventureChestBlocks => _adventureChestBlocks ??= new AdventureChestBlocks(Path.Combine(Directory, "adventures"));

    public AdventureFootprints AdventureFootprints => _adventureFootprints ??= new AdventureFootprints(Path.Combine(Directory, "adventures"));

    public AdventureLoot AdventureLoot => _adventureLoot ??= new AdventureLoot(Path.Combine(Directory, "adventures"), _workshopBoosts ? FrozenSet<string>.Empty : WorkshopBoosts.ItemIds);

    public OobeTokens OobeTokens => _oobeTokens ??= new OobeTokens(Path.Combine(Directory, "oobe"));

    public TileRenderer TileRenderer => _tileRenderer ??= new TileRenderer(Path.Combine(Directory, "tile_renderer"));

    public Buildplates Buildplates => _buildplates ??= new Buildplates(Path.Combine(Directory, "buildplates"));

    public Playfab Playfab => _playfab ??= new Playfab(Path.Combine(Directory, "playfab"), _workshopBoosts);

    public bool IsStocked(Playfab.Item item)
        => item.Data is not Playfab.Item.BuildplateData data || Buildplates.HasShopBuildplate(data.Id);

    public IEnumerable<string> StockedProductIds(IEnumerable<string> productIds)
        => productIds.Where(id => !Guid.TryParse(id, out var guid) || !Playfab.Items.TryGetValue(guid, out var item) || IsStocked(item));
}
