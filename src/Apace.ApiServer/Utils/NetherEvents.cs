// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using Serilog;
using Apace.Common;
using Apace.EventBus.Client;
using Apace.StaticData;

namespace Apace.ApiServer.Utils;

/// <summary>
/// The nether event's activation, shared by the two entry points that can
/// open the window: the crystal's use through the adventure-scrolls
/// endpoint (the client's Adventures tab flow - the only path the stock
/// 0.33 client can drive) and the bare <c>adventures/nether</c> endpoint
/// (operators and tests). Consuming the nether crystal announces a
/// fifteen-minute global window on the event bus - the tappables generator
/// hears it, opens the lava terrain gate for the nether pool and swaps the
/// served map palette for the nether look, reverting when the window ends.
/// </summary>
public static class NetherEvents
{
    /// <summary>The catalog id of the nether crystal (ContentInjector.ItemUuid).</summary>
    public const string CrystalItemId = "01ffa323-8f35-56c8-a9c6-f8bb88b44a88";

    /// <summary>The nether crystal's catalog item name (the vanilla bare crystal shape).</summary>
    public const string CrystalName = "adventure_crystal_nether";

    /// <summary>The event window length: fifteen minutes.</summary>
    public const long WindowMs = 15 * 60 * 1000;

    private static readonly Lazy<Task<Publisher>> Publisher = new(async () =>
        await Program.eventBus.AddPublisherAsync());

    /// <summary>
    /// Opens the nether window: announces it on the event bus so the
    /// running tappables generator opens the lava gate and paints the map,
    /// and returns the window's end timestamp.
    /// </summary>
    public static async Task<long> OpenWindow(long now)
    {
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

        return end;
    }

    /// <summary>
    /// The adventure the nether crystal spawns beside opening the window:
    /// a common template (the leftover-crystal pool), so the client's
    /// crystal flow - which expects an adventure to hunt at the reported
    /// location - gets a well-formed one while the nether spectacle runs
    /// on the map around it.
    /// </summary>
    public static TutorialCrystal.Activation? ResolveCompanionAdventure(StaticData.StaticData staticData, Random random)
        => staticData.AdventuresConfig.TryPickTemplateForCrystalItem("adventure_crystal_common", random) is { } templateId
            ? new TutorialCrystal.Activation(templateId, "COMMON")
            : null;

    private sealed record NetherEventWindow(long Start, long End);
}
