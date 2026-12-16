// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.Security.Claims;
using Asp.Versioning;
using Apace.ApiServer.Utils;
using Apace.Common;
using Apace.DB;
using Apace.DB.Models.Player;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Serilog;

namespace Apace.ApiServer.Controllers.EarthApi;

/// <summary>
/// The NE wave's nether event: using the nether crystal (the adventure_crystal_nether
/// item) consumes it and opens a fifteen-minute global nether window. The
/// tappables generator hears the announcement on the event bus and opens
/// the lava terrain gate - the piglins, the hoglins, the strider, the gold
/// blocks and the purpled nether chests spawn on the overworld until the
/// window ends. The stock client drives the crystal through the
/// adventure-scrolls endpoint (the Adventures tab - see
/// <see cref="NetherEvents"/>); this bare endpoint stays as the operator
/// and test trigger.
/// </summary>
[Authorize]
[ApiVersion("1.1")]
[Route("1/api/v{version:apiVersion}")]
internal sealed class NetherEventController : ApaceControllerBase
{
    private static EarthDB earthDB => Program.DB;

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
            if (!inventory.TakeItems(NetherEvents.CrystalItemId, 1))
            {
                return TypedResults.BadRequest();
            }

            // announce the window on the bus - the tappables generator opens
            // the lava gate for every spawn until the window ends
            long end = await NetherEvents.OpenWindow(now);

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
}
