using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;
using System.Security.Claims;
using Serilog;
using Apace.ApiServer.Exceptions;
using Apace.ApiServer.Utils;
using Apace.Common;
using Apace.Common.Utils;
using Apace.DB;
using Apace.DB.Models.Player;

namespace Apace.ApiServer.Controllers.EarthApi;

[Authorize]
[ApiVersion("1.1")]
[Route("1/api/v{version:apiVersion}/player/journal")]
internal sealed class JournalController : ControllerBase
{
    private static EarthDB earthDB => Program.DB;

    [HttpGet]
    public async Task<Results<ContentHttpResult, BadRequest>> Get(CancellationToken cancellationToken)
    {
        string? playerId = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(playerId))
        {
            return TypedResults.BadRequest();
        }

        Journal journalModel;
        ActivityLog activityLogModel;
        try
        {
            EarthDB.Results results = await new EarthDB.Query(false)
                .Get("journal", playerId, typeof(Journal))
                .Get("activityLog", playerId, typeof(ActivityLog))
                .ExecuteAsync(earthDB, cancellationToken);

            journalModel = results.Get<Journal>("journal");
            activityLogModel = results.Get<ActivityLog>("activityLog");
        }
        catch (EarthDB.DatabaseException exception)
        {
            throw new ServerErrorException(exception);
        }

        Dictionary<string, Types.Journal.JournalRecord.InventoryJournalEntry> inventoryJournal = [];
        journalModel.Items.ForEach((uuid, itemJournalEntry) => inventoryJournal[uuid] = new Types.Journal.JournalRecord.InventoryJournalEntry(
            TimeFormatter.FormatTime(itemJournalEntry.FirstSeen),
            TimeFormatter.FormatTime(itemJournalEntry.LastSeen),
            itemJournalEntry.AmountCollected
        ));

        Types.Journal.JournalRecord.ActivityLogEntry[] activityLog = [.. activityLogModel.Entries
            .Select(ActivityLogEntryToApiResponse)
            .OfType<Types.Journal.JournalRecord.ActivityLogEntry>()
            .Reverse()];

        string resp = Json.Serialize(new EarthApiResponse(new Types.Journal.JournalRecord(inventoryJournal, activityLog)));
        return TypedResults.Content(resp, "application/json");
    }

    internal static Types.Journal.JournalRecord.ActivityLogEntry? ActivityLogEntryToApiResponse(ActivityLog.Entry entry)
    {
        Rewards? rewards = entry switch
        {
            ActivityLog.LevelUpEntry levelUp => new Rewards().SetLevel(levelUp.Level),
            ActivityLog.TappableEntry tappable => Rewards.FromDBRewardsModel(tappable.Rewards),
            ActivityLog.JournalItemUnlockedEntry journalItemUnlocked => new Rewards().AddItem(journalItemUnlocked.ItemId, 0),
            ActivityLog.CraftingCompletedEntry craftingCompleted => Rewards.FromDBRewardsModel(craftingCompleted.Rewards),
            ActivityLog.SmeltingCompletedEntry smeltingCompleted => Rewards.FromDBRewardsModel(smeltingCompleted.Rewards),
            ActivityLog.BoostActivatedEntry => new Rewards(),
            ActivityLog.ChallengeCompletedEntry challengeCompleted => Rewards.FromDBRewardsModel(challengeCompleted.Rewards),
            ActivityLog.AdventurePlayedEntry adventurePlayed => Rewards.FromDBRewardsModel(adventurePlayed.Rewards),
            ActivityLog.PlayerDiedEntry => new Rewards(),
            _ => null,
        };

        if (rewards is null)
        {
            Log.Warning("Skipping activity log entry of unknown type {EntryType}", entry?.GetType().Name ?? "null");
            return null;
        }

        Dictionary<string, string> properties = [];
        switch (entry)
        {
            case ActivityLog.BoostActivatedEntry boostActivated:
                {
                    properties["boostId"] = boostActivated.ItemId;
                }

                break;
            case ActivityLog.ChallengeCompletedEntry challengeCompleted:
                {
                    properties["duration"] = challengeCompleted.Duration;
                    properties["referenceId"] = challengeCompleted.ReferenceId;
                    if (challengeCompleted.Duration == "Season")
                    {
                        properties["order"] = challengeCompleted.Order.ToString(CultureInfo.InvariantCulture);
                        if (challengeCompleted.IsFinalSeasonChallenge)
                        {
                            properties["isFinalSeasonChallenge"] = "true";
                        }
                    }
                }

                break;
            case ActivityLog.AdventurePlayedEntry adventurePlayed:
                {
                    properties["gameplayMode"] = adventurePlayed.GameplayMode;
                }

                break;
        }

        return new Types.Journal.JournalRecord.ActivityLogEntry(
            Enum.Parse<Types.Journal.JournalRecord.ActivityLogEntry.Type>(entry.Type.ToString()),
            TimeFormatter.FormatTime(entry.Timestamp),
            rewards.ToApiResponse(),
            properties
        );
    }
}
