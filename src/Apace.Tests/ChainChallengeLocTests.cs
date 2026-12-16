// -----------------------------------------------------------------------------
// Apace Content Update License - see LICENSE-CONTENT-UPDATE.md.
// Proprietary: no copying, no derivative works, no reimplementation,
// no AI training. Do not use this file as a basis for other software.
// -----------------------------------------------------------------------------

using System.Text.Json.Nodes;
using Apace.ApiServer.Utils;

namespace Apace.Tests;

/// <summary>
/// The chain challenges' display contract: every step's reference id is one
/// of the vanilla daily-challenge templates the 0.33 client carries
/// baked-in names and icons for, distinct per step, and the served
/// master_loc_contents.json covers each of them with a title and a
/// description - the client renders challenge_&lt;uuid&gt;.title/.desc
/// entries, and a reference id without a client-side template renders the
/// card as unresolvable key gibberish (the field report's
/// "challenge_jdjirkvnlalvjd").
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
    public void EveryChainStepCarriesADistinctGuidReferenceId()
    {
        foreach ((string key, string referenceId) in ChallengeChains.AllSteps.Select(step => (step.Key, step.ReferenceId)))
        {
            Assert.True(Guid.TryParse(referenceId, out Guid _), $"the step {key} has no GUID reference id");
        }

        Assert.Equal(8, ChallengeChains.AllSteps.Select(step => step.ReferenceId).Distinct().Count());
    }

    [Fact]
    public void EveryChainStepsTitleAndDescriptionResolveInTheMasterLoc()
    {
        JsonNode loc = JsonNode.Parse(File.ReadAllText(MasterLocPath))!;

        foreach (ChallengeChains.ChainStep step in ChallengeChains.AllSteps)
        {
            JsonNode? title = loc[$"challenge_{step.ReferenceId}.title"];
            Assert.NotNull(title);
            Assert.False(string.IsNullOrWhiteSpace(title!["neutral"]!.GetValue<string>()));

            JsonNode? single = loc[$"challenge_{step.ReferenceId}.desc.single"];
            Assert.NotNull(single);
            Assert.False(string.IsNullOrWhiteSpace(single!["neutral"]!.GetValue<string>()));
        }
    }

    [Fact]
    public void TheChainReferenceIdsAreTheVanillaDailyChallengeTemplates()
    {
        // the fourteen reference ids the vanilla daily-challenge pool uses -
        // the set the 0.33 client baked its own names and icons for. Every
        // chain step must stay inside this set (the client has no template
        // for a custom UUID and the card renders as key gibberish).
        string[] vanillaDailyPool =
        [
            "2619913d-6504-4c74-9fc9-e03649a70efc",
            "2b64c950-f80b-4491-b81d-bf90cee88db1",
            "06eb0e50-b18d-43e8-9aad-422203ffdf28",
            "bd9d3fd7-12ef-49e0-91fa-c971795f8e35",
            "14e99996-0b42-4d2d-ad84-4ff279827ea6",
            "170b8a07-e781-4509-8de9-ddcc0beb88ba",
            "1d981b84-a03a-451d-82a6-9bfe0fc885fb",
            "252bb18b-5a96-4ac5-bca0-45c1a0d51269",
            "61e55110-e206-4752-95a3-aeb2b98ad6ad",
            "6b0655aa-cc63-4876-a1e1-afb319403c1c",
            "6d01c0d0-2ac9-4549-be82-acd7f5631950",
            "d5cbfe47-504a-4e8a-a7b8-481de901c20f",
            "e7b9715a-6c27-4708-bab6-ca4c80397625",
            "2425a33a-8c73-48d9-9de9-2f11d66c8016",
        ];

        foreach (ChallengeChains.ChainStep step in ChallengeChains.AllSteps)
        {
            Assert.Contains(step.ReferenceId, vanillaDailyPool);
        }
    }
}
