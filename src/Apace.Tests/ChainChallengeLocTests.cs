// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Apace.ApiServer.Utils;

namespace Apace.Tests;

/// <summary>
/// The chain challenges' localization contract: every step's reference id
/// is a real UUID whose title and description entries exist in
/// master_loc_contents.json - the client renders
/// challenge_&lt;uuid&gt;.title/.desc.single/.desc.multiple, and a missing
/// entry shows the raw key (the field report's "challenge_00000000-...").
/// </summary>
public sealed class ChainChallengeLocTests
{
    private static string MasterLocPath
    {
        get
        {
            DirectoryInfo? dir = new(AppContext.BaseDirectory);
            while (dir is not null && !dir.GetFiles("Apace.slnx").Any())
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            return Path.Combine(dir!.FullName, "src", "Apace.ApiServer", "wwwroot", "playfab", "master_loc_contents.json");
        }
    }

    [Fact]
    public void EveryChainStepCarriesALocalizableReferenceId()
    {
        // the loc ids are real UUIDs, distinct per step
        foreach ((string key, string locId) in ChallengeChains.AllSteps.Select(step => (step.Key, step.LocId)))
        {
            Assert.True(Guid.TryParse(locId, out Guid _), $"the step {key} has no loc UUID");
        }

        Assert.Equal(8, ChallengeChains.AllSteps.Select(step => step.LocId).Distinct().Count());
    }

    [Fact]
    public void EveryChainStepsTitleAndDescriptionsResolveInTheMasterLoc()
    {
        JsonNode loc = JsonNode.Parse(File.ReadAllText(MasterLocPath))!;

        foreach (ChallengeChains.ChainStep step in ChallengeChains.AllSteps)
        {
            JsonNode? title = loc[$"challenge_{step.LocId}.title"];
            Assert.NotNull(title);
            Assert.False(string.IsNullOrWhiteSpace(title!["neutral"]!.GetValue<string>()));

            JsonNode? single = loc[$"challenge_{step.LocId}.desc.single"];
            Assert.NotNull(single);
            Assert.False(string.IsNullOrWhiteSpace(single!["neutral"]!.GetValue<string>()));

            JsonNode? multiple = loc[$"challenge_{step.LocId}.desc.multiple"];
            Assert.NotNull(multiple);
            Assert.False(string.IsNullOrWhiteSpace(multiple!["neutral"]!.GetValue<string>()));

            // the Polish text is there for the Polish operator's players
            Assert.False(string.IsNullOrWhiteSpace(title!["pl_PL"]!.GetValue<string>()));
        }
    }
}
