#!/usr/bin/env python3
"""Generate staticdata-extras/catalog/recipeDurations.json.

The recipes in the staticdata submodule are the 0.33.0 capture, where every
crafting recipe takes 5 seconds. Before 0.33.0 the times ran from 30 seconds
to 8 hours. Only a few of those values are documented, all of them on the
wiki; they are listed in WIKI below. Every other recipe gets a time from the
rules in this file and is written with "source": "guess".

To use a real value, add it to WIKI (or a new table with its own source name)
and run the script again.

Usage:
    python3 scripts/generate_recipe_durations.py [staticdata dir]
"""
import json
import os
import re
import sys

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
OUT = os.path.join(REPO, "staticdata-extras/catalog/recipeDurations.json")

SCALE = 1.0

WIKI_RANGE = "minecraft.wiki Earth:Make Stuff, revision 1504002 (2020-02-18)"
WIKI_DIAMOND = "minecraft.wiki Earth:Diamond, crafting time before 0.33.0"

# seconds per round, keyed by output item name
WIKI = {
    "planks": (30, WIKI_RANGE),
    "stick": (30, WIKI_RANGE),
    "diamond_block": (3600, WIKI_DIAMOND),
    "diamond": (3600, WIKI_DIAMOND),
    "diamond_shovel": (9600, WIKI_DIAMOND),
    "diamond_sword": (19200, WIKI_DIAMOND),
    "diamond_hoe": (19200, WIKI_DIAMOND),
    "diamond_axe": (28800, WIKI_DIAMOND),
    "diamond_pickaxe": (28800, WIKI_DIAMOND),
}

# seconds per round by the rarity of the crafted item
RARITY_SECONDS = {
    "COMMON": 30,
    "UNCOMMON": 120,
    "RARE": 600,
    "EPIC": 3600,
    "LEGENDARY": 3600,
}

# seconds per piece of the tool's material
TOOL_UNIT_SECONDS = {
    "wooden": 20,
    "stone": 80,
    "iron": 900,
    "golden": 900,
}

EVIDENCE = {
    "stone_pickaxe": "wiki screenshot Finish crafting now.jpg (2020-02-18) shows 3m 53s left",
}

TOOL = re.compile(r"^(wooden|stone|iron|golden)_(pickaxe|axe|shovel|sword|hoe)$")


def main():
    staticdata = sys.argv[1] if len(sys.argv) > 1 else os.path.join(REPO, "staticdata")
    with open(os.path.join(staticdata, "catalog/items.json"), encoding="utf-8") as f:
        items = {item["id"]: item for item in json.load(f)}
    with open(os.path.join(staticdata, "catalog/recipes.json"), encoding="utf-8") as f:
        recipes = json.load(f)["crafting"]

    crafting = {}
    for recipe in recipes:
        output = items[recipe["output"]["itemId"]]
        name = output["name"]
        tool = TOOL.match(name)
        if name == "planks" and output["rarity"] != "COMMON":
            seconds = WIKI["planks"][0]
            basis = "same as the common planks; the wiki does not name the wood"
            source = "guess"
        elif name in WIKI:
            seconds, basis = WIKI[name]
            source = "wiki"
        elif tool:
            pieces = sum(
                ingredient["count"]
                for ingredient in recipe["ingredients"]
                if items[ingredient["possibleItemIds"][0]]["name"] != "stick"
            )
            seconds = round(TOOL_UNIT_SECONDS[tool.group(1)] * pieces * SCALE)
            basis = f"tool, {pieces} x {TOOL_UNIT_SECONDS[tool.group(1)]} s"
            if name in EVIDENCE:
                basis += "; " + EVIDENCE[name]
            source = "guess"
        else:
            seconds = round(RARITY_SECONDS[output["rarity"]] * SCALE)
            basis = f"rarity {output['rarity'].lower()}"
            source = "guess"

        crafting[recipe["id"]] = {
            "item": f"{name}:{output['aux']} x{recipe['output']['count']}",
            "duration": max(1, seconds),
            "source": source,
            "basis": basis,
        }

    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        json.dump({"crafting": crafting}, f, indent=2)
        f.write("\n")

    guesses = sum(1 for entry in crafting.values() if entry["source"] == "guess")
    print(f"{len(crafting)} recipes, {len(crafting) - guesses} from the wiki, {guesses} guessed -> {OUT}")


if __name__ == "__main__":
    main()
