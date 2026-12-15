// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.Security.Claims;
using System.Text.Json;
using Asp.Versioning;
using Apace.ApiServer.Utils;
using Apace.Common;
using Apace.Common.Utils;
using Apace.DB;
using Apace.DB.Models.Player;
using Apace.EventBus.Client;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Serilog;

namespace Apace.ApiServer.Controllers.EarthApi;

/// <summary>
/// The NE wave's nether event: using the nether crystal (the adventure_crystal_nether
/// item) consumes it and opens a fifteen-minute global nether window. The
/// tappables generator hears the announcement on the event bus and opens the
/// lava terrain gate - the piglins, the hoglins, the strider, the gold blocks
/// and the purpled nether chests spawn on the overworld until the window ends.
/// </summary>
[Authorize]
[ApiVersion("1.1")]
[Route("1/api/v{version:apiVersion}")]
internal sealed class NetherEventController : ApaceControllerBase
{
    private static EarthDB earthDB => Program.DB;

    private static readonly Lazy<Task<Publisher>> Publisher = new(async () =>
        await Program.eventBus.AddPublisherAsync());

    /// <summary>The catalog id of the nether crystal (ContentInjector.ItemUuid).</summary>
    private const string NetherCrystalItemId = "01ffa323-8f35-56c8-a9c6-f8bb88b44a88";

    /// <summary>The event window length: fifteen minutes.</summary>
    private const long WindowMs = 15 * 60 * 1000;

    [HttpPost("adventures/nether")]
    public async Task<Results<ContentHttpResult, BadRequest>> UseNetherCrystal(CancellationToken cancellationToken)
    {
        string? playerId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(playerId))
        {
            return TypedResults.BadRequest();
        }

        long now = HttpContext.GetTimestamp();

        try
        {
            EarthDB.Results results = await new EarthDB.Query(true)
                .Get("inventory", playerId, typeof(Inventory))
                .ExecuteAsync(earthDB, cancellationToken);

            Inventory inventory = results.Get<Inventory>("inventory");
            if (!inventory.TakeItems(NetherCrystalItemId, 1))
            {
                return TypedResults.BadRequest();
            }

            // announce the window on the bus - the tappables generator opens
            // the lava gate for every spawn until the window ends
            long end = now + WindowMs;
            try
            {
                Publisher publisher = await Publisher.Value;
                await publisher.PublishAsync("nether-event", "nether-event", Json.Serialize(new NetherEventWindow(now, end)));
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Could not announce the nether event window on the event bus - the window state may not reach the generator");
            }

            var query = new EarthDB.Query(true)
                .Update("inventory", playerId, inventory)
                .Extra("activeUntil", end)
                .Extra("success", true);
            await query.ExecuteAsync(earthDB, cancellationToken);

            return EarthJson(new Dictionary<string, object?>
            {
                { "activeUntil", end },
                { "success", true },
            });
        }
        catch (EarthDB.DatabaseException ex)
        {
            throw new Exceptions.ServerErrorException(ex);
        }
    }

    private sealed record NetherEventWindow(long Start, long End);
}
