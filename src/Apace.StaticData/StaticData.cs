using System.Collections.Frozen;

namespace Apace.StaticData;

public sealed class StaticData
{
    public readonly string Directory;

    private Catalog? _catalog;
    private PlayerLevels? _levels;
    private TappablesConfig? _tappablesConfig;
    private EncountersConfig? _encountersConfig;
    private AdventuresConfig? _adventuresConfig;
    private AdventureChestBlocks? _adventureChestBlocks;
    private AdventureLoot? _adventureLoot;
    private AdventureFootprints? _adventureFootprints;
    private OobeTokens? _oobeTokens;
    private TileRenderer? _tileRenderer;
    private Buildplates? _buildplates;
    private Playfab? _playfab;

    private readonly bool _recipeDurations;
    private readonly bool _workshopBoosts;

    public StaticData(string dir, bool recipeDurations = false, bool workshopBoosts = false)
    {
        Directory = Path.GetFullPath(dir);
        _recipeDurations = recipeDurations;
        _workshopBoosts = workshopBoosts;
    }

    public Catalog Catalog => _catalog ??= new Catalog(Path.Combine(Directory, "catalog"), _recipeDurations);

    public PlayerLevels Levels => _levels ??= new PlayerLevels(Path.Combine(Directory, "levels"));

    public TappablesConfig TappablesConfig => _tappablesConfig ??= new TappablesConfig(Path.Combine(Directory, "tappables"), _workshopBoosts);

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
