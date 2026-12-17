// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.Security.Cryptography;
using System.Text;
using Apace.StaticData;
using Serilog;
using CItem = Apace.StaticData.Playfab.Item;

namespace Apace.ApiServer.Services;

/// <summary>
/// The NE wave's rotating shop: a premium offer of six content items per
/// day - sherds, discs, crystals, mob items, materials - sold in rubies,
/// deterministic per UTC date so every player sees the same offer on the
/// same day and it changes at UTC midnight. The offers ride the existing
/// store machinery as InventoryItemOffer catalog items (the same shape the
/// workshop boosts use): the Home L1 manifest's queries that accept
/// InventoryItemOffer gain the day's offer ids, the cards land in the
/// boosts tab, and purchases grant the content item straight into the
/// inventory (the same path the boost purchase takes). Items the server's
/// catalog does not carry (the content pipeline has not run yet) are
/// skipped with a single log line per day, so the rotation never offers
/// something the game cannot deliver.
/// </summary>
internal static class DailyRotationShop
{
    /// <summary>How many offers the day carries.</summary>
    internal const int OffersPerDay = 6;

    /// <summary>One curated pool entry: the content item, its price and its flavor.</summary>
    internal sealed record RotationOffer(string ItemId, string Title, string Description, int Cost, CItem.Rarity Rarity, int Amount);

    // the curated pool the day's offers rotate through. Every item id is
    // the deterministic catalog id of the content item (UUID v5 of the
    // item name under the content namespace - the derivation
    // ContentInjector.ItemUuid, pinned here so the ids cannot silently
    // drift). Items resolve only when the server's catalog carries the
    // content pipeline's items_content.json; the filter below skips the
    // rest, so a pre-content server shows a shorter rotation, not broken
    // offers.
    private static readonly RotationOffer[] Pool =
    [
        new("01ffa323-8f35-56c8-a9c6-f8bb88b44a88", "Nether Crystal", "Opens the nether event: fifteen minutes of piglins, hoglins, striders, gold blocks and nether chests around you.", 75, CItem.Rarity.Legendary, 1),
        new("c8ed755f-962a-5681-bab6-982a73ac3fc7", "Netherite Ingot", "The final word in toolmaking.", 60, CItem.Rarity.Legendary, 1),
        new("e7dcfd2b-c479-5a44-b885-6899a6ce6f76", "Netherite Scrap", "Nether scrap, straight from ancient debris.", 40, CItem.Rarity.Epic, 2),
        new("74742eec-8464-59b6-964c-3431f80a5451", "Music Disc - Relic", "A disc the brush uncovers, not the jukebox.", 50, CItem.Rarity.Epic, 1),
        new("2baaa9e9-7194-5901-91b5-bd34bfcad0cd", "Music Disc - Pigstep", "Lena Raine's step.", 50, CItem.Rarity.Epic, 1),
        new("61239231-1ca6-521a-b343-416fdb2b2c06", "Music Disc - Otherside", "A side you have not heard.", 50, CItem.Rarity.Epic, 1),
        new("70837bdd-a104-599e-a8a1-cd8d39ccff69", "Music Disc - 5", "Samuel Aberg's mood.", 50, CItem.Rarity.Epic, 1),
        new("a6f0f902-81d1-5c65-9158-f6ce6e1c6c11", "Recovery Compass", "Points at where you last fell.", 30, CItem.Rarity.Rare, 1),
        new("89ccf208-4cc2-5d99-8cfd-f6c9ad373c29", "Goat Horn", "One toot, eight flavors.", 25, CItem.Rarity.Rare, 1),
        new("bfbd146d-74c0-55b6-87e6-0e7dd5d42c30", "Echo Shard", "It hums about a lost city.", 25, CItem.Rarity.Rare, 2),
        new("67ad33ed-970e-57c8-bff0-174c03346700", "Brush", "Three brushes with archaeology in one.", 20, CItem.Rarity.Uncommon, 1),
        new("957ed6b5-06c1-5753-999a-8721dfbde25f", "Amethyst Shard", "Four shards, one chorus.", 15, CItem.Rarity.Uncommon, 4),
        new("4ba593e3-9a6b-5afb-9082-d97a35139044", "Glow Berries", "Sweet, luminous, vine-friendly.", 10, CItem.Rarity.Common, 8),
        new("d63d43d4-494f-5cd4-b442-e5e28d2b53cd", "Torchflower Seeds", "Plant the orange.", 12, CItem.Rarity.Uncommon, 4),
        new("e5dd2afd-bf6d-5541-b6a8-59f989eb7ebf", "Pitcher Pod", "Two pods for a prehistoric flower.", 25, CItem.Rarity.Rare, 2),
        new("dd997d31-578d-58f7-9f45-98fdd8a4cb25", "Glow Ink Sac", "Signs that shine in the dark.", 15, CItem.Rarity.Uncommon, 4),
        new("a156ad98-26fe-5f08-b554-91ac255be6b8", "Angler Pottery Sherd", "Fish on clay.", 15, CItem.Rarity.Rare, 1),
        new("bea5f037-98d5-5341-b66d-949a7a5d915d", "Archer Pottery Sherd", "Drawn on clay.", 15, CItem.Rarity.Rare, 1),
        new("e2be409d-e853-5bbf-b90b-87726ed80368", "Blade Pottery Sherd", "Sharp, in clay form.", 15, CItem.Rarity.Rare, 1),
        new("21d27a44-6dbe-53e6-8561-7253cae249ae", "Danger Pottery Sherd", "It warns, in clay.", 15, CItem.Rarity.Rare, 1),
        new("bf76df20-d05f-5aa2-8649-c3eefd1ce451", "Explorer Pottery Sherd", "The map, on clay.", 15, CItem.Rarity.Rare, 1),
        new("34cad477-d7b5-5c42-980e-1cee10da1b82", "Howl Pottery Sherd", "The wolf, on clay.", 15, CItem.Rarity.Rare, 1),
        new("99c79a79-c467-5930-9bb8-7fe6d21e530f", "Skull Pottery Sherd", "A head, on clay.", 15, CItem.Rarity.Rare, 1),
        new("fe24e916-9808-5fc5-bdea-647fa3bdc3bd", "Snort Pottery Sherd", "The pig, on clay.", 15, CItem.Rarity.Rare, 1),
        new("8b9234a1-7855-5240-ab62-c6af119aa9de", "Allay Egg", "The collector sprite, in an egg.", 45, CItem.Rarity.Rare, 1),
        new("8fe97d0e-bfff-52a4-bb43-a39357ed7198", "Sniffer Egg", "The ancient sniffer, in an egg.", 45, CItem.Rarity.Rare, 1),
        new("dbf2dccb-1fe6-5027-bc05-bd96ad55f734", "Camel Egg", "The desert cruiser, in an egg.", 40, CItem.Rarity.Rare, 1),
        new("f449fc40-0f3f-504c-87b5-185146536b1c", "Goat Egg", "The headbutter, in an egg.", 30, CItem.Rarity.Rare, 1),
        new("d8596c21-2b34-5bb7-bd6a-c23258c9e575", "Frog Egg", "The pond hopper, in an egg.", 35, CItem.Rarity.Rare, 1),
        new("063d50cb-b7a4-5768-816c-9c091c5fd194", "Axolotl Egg", "The pond cutie, in an egg.", 35, CItem.Rarity.Rare, 1),
    ];

    /// <summary>The nether crystal's catalog item id - the pinned door to the
    /// nether event ("no field for the crystal anywhere" - 17.12 field report:
    /// the broken searches hid it, and on most days the shuffle would bury
    /// it anyway; now the store always carries the crystal card).</summary>
    internal const string NetherCrystalItemId = "01ffa323-8f35-56c8-a9c6-f8bb88b44a88";

    /// <summary>
    /// The day's offers: a seeded shuffle of the pool - the same six for
    /// every player that UTC day, a different six the next - with the
    /// nether crystal PINNED: the day always carries the event's entry
    /// door, the shuffle fills the remaining slots.
    /// </summary>
    internal static IReadOnlyList<RotationOffer> ForDate(DateOnly utcDate)
    {
        Random random = new(utcDate.DayNumber);
        RotationOffer[] shuffled = [.. Pool];
        for (int i = shuffled.Length - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            (shuffled[i], shuffled[j]) = (shuffled[j], shuffled[i]);
        }

        RotationOffer[] day = [.. shuffled.Take(OffersPerDay)];
        if (day.Any(offer => offer.ItemId == NetherCrystalItemId))
        {
            return day;
        }

        // the crystal did not surface in the day's shuffle: pin it over the
        // last slot (deterministic per day - only WHICH entry it displaces
        // changes, never the crystal's presence)
        day[^1] = Pool[0];
        return day;
    }

    /// <summary>
    /// The catalog identity of one day's offer: deterministic per
    /// (day, item), a v5-shaped UUID so the client's product ids are
    /// stable across restarts.
    /// </summary>
    internal static Guid OfferId(DateOnly utcDate, string itemId)
    {
        byte[] hash = SHA1.HashData(Encoding.UTF8.GetBytes($"rotation:{utcDate.DayNumber}:{itemId}"));
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        Array.Reverse(hash, 0, 4);
        Array.Reverse(hash, 4, 2);
        Array.Reverse(hash, 6, 2);
        return new Guid(hash.AsSpan(0, 16));
    }

    /// <summary>The playfab catalog item the offer serves as (the boost offer shape).</summary>
    internal static CItem ToCatalogItem(RotationOffer offer, DateOnly utcDate)
    {
        Guid itemId = Guid.Parse(offer.ItemId);
        return new CItem(
            true,
            new CItem.InventoryItemData(itemId, offer.Cost, offer.Amount, offer.Rarity, "1.0.0"),
            offer.Title,
            offer.Description,
            null,
            new(2026, 12, 16, 0, 0, 0, 0, DateTimeKind.Utc),
            DateTime.UtcNow.Date,
            new(2019, 10, 14, 17, 0, 0, 0, DateTimeKind.Utc),
            OfferId(utcDate, offer.ItemId),
            null,
            "B63A0803D3653643",
            "301F443CE3B6300A",
            [offer.ItemId, "rotation", "1P"],
            new Dictionary<string, CItem.KeywordValues>(),
            [],
            [new CItem.ItemReference(itemId, offer.Amount)],
            // translations carry ONLY the locale keys the base map does not add
            // itself - CIItemToItem appends NEUTRAL + neutral, so a "neutral"
            // entry here duplicated the key and killed every store search
            // (17.12 field report: ArgumentException mid-composition, the
            // store/dressing-room/seasons screens hung on the empty catalog)
            new Dictionary<string, string>
            {
                ["en-US"] = offer.Title,
            },
            new Dictionary<string, string>
            {
                ["en-US"] = offer.Description,
            });
    }

    // ------------------------------------------------------------------
    // today's items, filtered against the server's catalog and cached per
    // UTC day (the catalog itself is loaded once at boot)

    private static readonly object CacheLock = new();
    private static DateOnly _cachedDay;
    private static CItem[] _cachedItems = [];
    private static IReadOnlyList<RotationOffer>? _cachedOffers;

    /// <summary>
    /// Today's rotation as playfab catalog items, filtered against the
    /// catalog: an offer whose content item the server does not carry (the
    /// content pipeline has not injected items_content.json yet) is skipped
    /// - never offered, never purchasable, logged once per day.
    /// </summary>
    internal static CItem[] TodayItems(out IReadOnlyList<RotationOffer> offers)
    {
        DateOnly today = DateOnly.FromDateTime(DateTime.UtcNow);
        lock (CacheLock)
        {
            if (_cachedDay == today && _cachedOffers is not null)
            {
                offers = _cachedOffers;
                return _cachedItems;
            }
        }

        IReadOnlyList<RotationOffer> dayOffers = ForDate(today);
        List<CItem> items = [];
        List<RotationOffer> skipped = [];
        foreach (RotationOffer offer in dayOffers)
        {
            if (Program.staticData.Catalog.ItemsCatalog.GetItem(offer.ItemId) is null)
            {
                skipped.Add(offer);
                continue;
            }

            items.Add(ToCatalogItem(offer, today));
        }

        if (skipped.Count > 0)
        {
            Log.Information("The daily shop rotation skips {Count} offer(s) whose items the catalog does not carry: {Titles}",
                skipped.Count, string.Join(", ", skipped.Select(offer => offer.Title)));
        }

        lock (CacheLock)
        {
            _cachedDay = today;
            _cachedOffers = dayOffers;
            _cachedItems = [.. items];
            offers = dayOffers;
            return _cachedItems;
        }
    }

    /// <summary>
    /// The purchase fallback: the catalog item of a rotation offer id for
    /// today (the client can only buy what the catalog served today, so
    /// yesterday's offer ids no longer resolve - exactly the rotation).
    /// </summary>
    internal static CItem? TryFindOffer(Guid offerId)
    {
        DateOnly today = DateOnly.FromDateTime(DateTime.UtcNow);
        foreach (RotationOffer offer in ForDate(today))
        {
            if (OfferId(today, offer.ItemId) == offerId)
            {
                // the offer only sells when the server's catalog carries the
                // item - the same gate the catalog side applies
                return Program.staticData.Catalog.ItemsCatalog.GetItem(offer.ItemId) is null
                    ? null
                    : ToCatalogItem(offer, today);
            }
        }

        return null;
    }
}
