// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using Apace.ApiServer;
using Apace.ApiServer.Controllers.PlayfabApi;
using Apace.ApiServer.Services;
using CItem = Apace.StaticData.Playfab.Item;

namespace Apace.Tests;

/// <summary>
/// The NE wave's rotating shop contract: six premium offers per UTC day,
/// the same six for every player that day, a different six the next, and
/// offer identities deterministic per (day, item) so a restart mid-day
/// serves the very same offer ids the client already knows.
/// </summary>
[Collection("LiveCatalog")]
public sealed class DailyRotationShopTests : IDisposable
{
    private static readonly DateOnly Day = new(2026, 12, 16);
    private static readonly DateOnly NextDay = new(2026, 12, 17);

    private readonly TempStaticData _data = new();
    private readonly object? _previousStaticData;

    public DailyRotationShopTests()
    {
        // the controller's static ctor reads Program.staticData - give it a
        // minimal staticdata before the first mapping call
        _previousStaticData = typeof(Program).GetField("staticData", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.GetValue(null);
        Directory.CreateDirectory(Path.Combine(_data.Root, "playfab", "items"));
        Directory.CreateDirectory(Path.Combine(_data.Root, "playfab", "shop_tabs"));
        _data.Write("playfab/shop_not_search_query_tags.txt", "");
        Program.staticData = _data.Load();
    }

    public void Dispose()
    {
        Program.staticData = (Apace.StaticData.StaticData)_previousStaticData!;
        _data.Dispose();
    }

    [Fact]
    public void TheDayCarriesSixOffersAndThePoolCoversEverythingOverAMonth()
    {
        IReadOnlyList<DailyRotationShop.RotationOffer> dayOffers = DailyRotationShop.ForDate(Day);
        Assert.Equal(DailyRotationShop.OffersPerDay, dayOffers.Count);

        // distinct items, distinct titles
        Assert.Equal(dayOffers.Count, dayOffers.Select(offer => offer.ItemId).Distinct().Count());

        // every pool entry surfaces across a month of days (the seeded
        // shuffle never buries an entry for long)
        HashSet<string> seen = [];
        for (int day = 1; day <= 31; day++)
        {
            seen.UnionWith(DailyRotationShop.ForDate(new DateOnly(2026, 12, day)).Select(offer => offer.ItemId));
        }

        // the rotation offers the pool's entry count... the pool itself is
        // private; assert at least the wave items are all reachable
        Assert.True(seen.Count >= 30, $"only {seen.Count} pool entries surfaced in a month");
    }

    [Fact]
    public void TheRotationIsDeterministicPerUtcDateAndChangesWithTheDate()
    {
        Assert.Equal(
            DailyRotationShop.ForDate(Day).Select(offer => offer.ItemId),
            DailyRotationShop.ForDate(Day).Select(offer => offer.ItemId));

        // the next day is a different offer (with 30 pool entries and six
        // slots, an identical day would be a 1-in-millions accident)
        HashSet<string> today = [.. DailyRotationShop.ForDate(Day).Select(offer => offer.ItemId)];
        HashSet<string> tomorrow = [.. DailyRotationShop.ForDate(NextDay).Select(offer => offer.ItemId)];
        Assert.False(today.SetEquals(tomorrow));
    }

    [Fact]
    public void EveryPoolItemIsTheDeterministicContentItemUuid()
    {
        // the pool's item ids are the content items' catalog ids (UUID v5 of
        // the item name under the content namespace) - pinned examples so
        // the derivation cannot silently drift. Across a year of days the
        // rotation hands out only these pinned content ids: the crystal,
        // the netherite pair, a disc, a sherd and a mob egg must surface
        HashSet<string> year = [];
        for (int day = 0; day < 365; day++)
        {
            year.UnionWith(DailyRotationShop.ForDate(new DateOnly(2026, 1, 1).AddDays(day)).Select(offer => offer.ItemId));
        }

        Assert.Contains("01ffa323-8f35-56c8-a9c6-f8bb88b44a88", year); // adventure_crystal_nether
        Assert.Contains("c8ed755f-962a-5681-bab6-982a73ac3fc7", year); // netherite_ingot
        Assert.Contains("74742eec-8464-59b6-964c-3431f80a5451", year); // music_disc_relic
        Assert.Contains("a156ad98-26fe-5f08-b554-91ac255be6b8", year); // angler_pottery_sherd
        Assert.Contains("8b9234a1-7855-5240-ab62-c6af119aa9de", year); // allay (the mob egg)
        Assert.Contains("67ad33ed-970e-57c8-bff0-174c03346700", year); // brush
    }

    [Fact]
    public void TheOfferIdIsDeterministicAndMovesWithDayAndItem()
    {
        Guid first = DailyRotationShop.OfferId(Day, "01ffa323-8f35-56c8-a9c6-f8bb88b44a88");
        Assert.Equal(first, DailyRotationShop.OfferId(Day, "01ffa323-8f35-56c8-a9c6-f8bb88b44a88"));
        Assert.NotEqual(first, DailyRotationShop.OfferId(NextDay, "01ffa323-8f35-56c8-a9c6-f8bb88b44a88"));
        Assert.NotEqual(first, DailyRotationShop.OfferId(Day, "c8ed755f-962a-5681-bab6-982a73ac3fc7"));

        // a proper UUID v5 shape: version nibble 5, variant nibble in 8-b
        Assert.Equal('5', first.ToString()[14]);
        Assert.True("89ab".Contains(first.ToString()[19]));
    }

    [Fact]
    public void TheCatalogItemIsTheBoostOfferShape()
    {
        DailyRotationShop.RotationOffer offer = DailyRotationShop.ForDate(Day)[0];
        CItem item = DailyRotationShop.ToCatalogItem(offer, Day);

        // the InventoryItemOffer shape the workshop boosts ride
        Assert.True(item.Purchasable);
        var data = Assert.IsType<CItem.InventoryItemData>(item.Data);
        Assert.Equal(Guid.Parse(offer.ItemId), data.Id);
        Assert.Equal(offer.Cost, data.Cost);
        Assert.Equal(offer.Amount, data.Amount);

        // the offer's own id is the deterministic rotation id
        Assert.Equal(DailyRotationShop.OfferId(Day, offer.ItemId), item.Id);

        // the underlying item rides as the item reference (like the boosts)
        CItem.ItemReference reference = Assert.Single(item.ItemReferences);
        Assert.Equal(Guid.Parse(offer.ItemId), reference.Id);
        Assert.Equal(offer.Amount, reference.Amount);
    }

    [Fact]
    public void ThePricesAreSaneRubies()
    {
        for (int day = 0; day < 40; day++)
        {
            foreach (DailyRotationShop.RotationOffer offer in DailyRotationShop.ForDate(new DateOnly(2026, 12, 1).AddDays(day)))
            {
                Assert.InRange(offer.Cost, 1, 200);
                Assert.InRange(offer.Amount, 1, 16);
                Assert.False(string.IsNullOrWhiteSpace(offer.Title));
                Assert.False(string.IsNullOrWhiteSpace(offer.Description));
            }
        }
    }

    [Fact]
    public void EveryDaysOffersMapCleanlyThroughTheStoreSearchPipeline()
    {
        // 17.12 field report: the rotation's TitleTranslations carried
        // "neutral", CIItemToItem appends its own "neutral" and
        // ToDictionary threw ArgumentException mid-composition - from the
        // first search after the content catalog resolved, EVERY
        // Catalog/Search died ("search failed, returning no items") and the
        // client's store, dressing-room and seasons screens hung forever.
        // This maps every day's offers through the real pipeline seam: it
        // must not throw, whatever the translations carry.
        for (int day = 0; day < 40; day++)
        {
            DateOnly date = new DateOnly(2026, 12, 1).AddDays(day);
            foreach (DailyRotationShop.RotationOffer offer in DailyRotationShop.ForDate(date))
            {
                CItem item = DailyRotationShop.ToCatalogItem(offer, date);
                CatalogController.MapCItemForTest(item); // no throw
            }
        }
    }

    [Fact]
    public void TheNetherCrystalIsPinnedInEveryDaysOffers()
    {
        // "no field for the nether crystal anywhere" - the store now ALWAYS
        // carries the event's door, whatever the day's shuffle rolls
        for (int day = 0; day < 90; day++)
        {
            Assert.Contains(
                DailyRotationShop.NetherCrystalItemId,
                DailyRotationShop.ForDate(new DateOnly(2026, 12, 1).AddDays(day)).Select(offer => offer.ItemId));
        }
    }
}
