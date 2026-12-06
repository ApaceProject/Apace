using Apace.StaticData;

namespace Apace.ApiServer.Utils;

public static class TutorialCrystal
{
    public sealed record Activation(string TemplateId, string Rarity);

    private const string LeftoverCrystalName = "adventure_crystal_common";

    public static bool IsTutorialCrystal(Catalog.ItemsCatalogR.Item item)
        => AdventureCrystals.IsCrystal(item) && item.Rarity == Catalog.ItemsCatalogR.Item.RarityE.OOBE;

    public static Activation? Resolve(Catalog.ItemsCatalogR.Item item, bool tutorialEnabled, StaticData.StaticData staticData, Random random, bool tutorialAdventurePending = true)
    {
        string rarity = item.Rarity.ToString();
        if (tutorialEnabled && IsTutorialCrystal(item) && !tutorialAdventurePending)
        {
            return staticData.AdventuresConfig.TryPickTemplateForCrystalItem(LeftoverCrystalName, random) is { } commonTemplate
                ? new Activation(commonTemplate, Catalog.ItemsCatalogR.Item.RarityE.COMMON.ToString())
                : null;
        }

        if (!tutorialEnabled || !IsTutorialCrystal(item))
        {
            return staticData.AdventuresConfig.TryPickTemplateForCrystalItem(item.Name, random) is { } templateId
                ? new Activation(templateId, rarity)
                : null;
        }

        OobeTokens.CrystalAdventureEntry? config = staticData.OobeTokens.CrystalAdventure;
        AdventuresConfig adventures = staticData.AdventuresConfig;
        string? template = config?.TemplateId is { } configured && adventures.TemplateIds.Contains(configured)
            ? configured
            : adventures.PickTemplateForFolder(config?.Folder ?? "common", random)
                ?? adventures.TryPickTemplateForCrystalItem(item.Name, random);
        if (template is null)
        {
            return null;
        }

        if (config?.Rarity is { } configuredRarity && Enum.TryParse(configuredRarity, true, out TappablesManager.Adventure.RarityE parsed))
        {
            rarity = parsed.ToString();
        }

        return new Activation(template, rarity);
    }
}
