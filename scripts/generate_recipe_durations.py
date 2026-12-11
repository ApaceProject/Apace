#!/usr/bin/env python3
"""Generate staticdata-extras/catalog/recipeDurations.json.

The recipes in the staticdata submodule are the 0.33.0 capture, where every
crafting recipe takes 5 seconds and every smelting recipe needs 625 heat
(5 seconds on coal). Before 0.33.0 the times ran from 30 seconds to 8 hours.
Only a few of those values are documented: SCREENSHOT holds what a screenshot
of the game shows, WIKI and SMELTING_WIKI what the wiki says. Every other
recipe gets a value from the rules in this file and is written with
"source": "guess".

Smelting has no time of its own. A recipe needs heat and the fuel gives heat
per second, so the values here are seconds on coal times coal's 125 heat per
second. More heat also means more fuel.

To use a real value, add it to one of the tables and run the script again.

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

# seconds per round, keyed by output item name and aux
SCREENSHOT = {
    "stonebrick:3": (570, "wiki screenshot Crafting grid recipe.png (2019-11-08): 30 for 04h 45m, shown as Rare"),
}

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

# seconds per round where the rarity gives a time that makes no sense, keyed by output item name
CRAFTING_SECONDS = {
    "redstone_torch": (600, "a stick and one redstone, same as rare like the redstone itself"),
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

COAL_HEAT_PER_SECOND = 125

# seconds on coal, keyed by output item name
SMELTING_WIKI = {
    "diamond": (3600, "minecraft.wiki Earth:Diamond, smelting time before 0.33.0; fuel not given, coal assumed"),
}

# seconds on coal by the rarity of the smelted item
SMELTING_RARITY_SECONDS = {
    "COMMON": 30,
    "UNCOMMON": 120,
    "RARE": 600,
    "EPIC": 3600,
}

# seconds on coal where the rarity gives a time that makes no sense, keyed by output item name
SMELTING_SECONDS = {
    "baked_potato": (30, "food, same as the common foods"),
    "iron_nugget": (60, "worn tool to one nugget, a ninth of an ingot"),
    "gold_nugget": (60, "worn tool to one nugget, a ninth of an ingot"),
    "quartz_block": (600, "second firing of a finished block, same as rare"),
}

GLAZED = re.compile(r"_glazed_terracotta$")
GLAZED_SECONDS = (600, "second firing of terracotta, same as terracotta")


def main():
    staticdata = sys.argv[1] if len(sys.argv) > 1 else os.path.join(REPO, "staticdata")
    with open(os.path.join(staticdata, "catalog/items.json"), encoding="utf-8") as f:
        items = {item["id"]: item for item in json.load(f)}
    with open(os.path.join(staticdata, "catalog/recipes.json"), encoding="utf-8") as f:
        catalog = json.load(f)

    crafting = {}
    for recipe in catalog["crafting"]:
        output = items[recipe["output"]["itemId"]]
        name = output["name"]
        tool = TOOL.match(name)
        if f"{name}:{output['aux']}" in SCREENSHOT:
            seconds, basis = SCREENSHOT[f"{name}:{output['aux']}"]
            source = "screenshot"
        elif name == "planks" and output["rarity"] != "COMMON":
            seconds = WIKI["planks"][0]
            basis = "same as the common planks; the wiki does not name the wood"
            source = "guess"
        elif name in WIKI:
            seconds, basis = WIKI[name]
            source = "wiki"
        elif name in CRAFTING_SECONDS:
            seconds, basis = CRAFTING_SECONDS[name]
            source = "guess"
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

    smelting = {}
    for recipe in catalog["smelting"]:
        source_item = items[recipe["input"]]
        output = items[recipe["output"]]
        name = output["name"]
        if name in SMELTING_WIKI:
            seconds, basis = SMELTING_WIKI[name]
            source = "wiki"
        elif name in SMELTING_SECONDS or GLAZED.search(name):
            seconds, basis = SMELTING_SECONDS.get(name, GLAZED_SECONDS)
            seconds = round(seconds * SCALE)
            source = "guess"
        else:
            seconds = round(SMELTING_RARITY_SECONDS[output["rarity"]] * SCALE)
            basis = f"rarity {output['rarity'].lower()}"
            source = "guess"

        seconds = max(1, seconds)
        smelting[recipe["id"]] = {
            "item": f"{name}:{output['aux']}",
            "from": f"{source_item['name']}:{source_item['aux']}",
            "heatRequired": seconds * COAL_HEAT_PER_SECOND,
            "secondsOnCoal": seconds,
            "source": source,
            "basis": basis,
        }

    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8", newline="\n") as f:
        json.dump({"crafting": crafting, "smelting": smelting}, f, indent=2)
        f.write("\n")

    for kind, entries in (("crafting", crafting), ("smelting", smelting)):
        guesses = sum(1 for entry in entries.values() if entry["source"] == "guess")
        print(f"{kind}: {len(entries)} recipes, {len(entries) - guesses} documented, {guesses} guessed")
    print(OUT)


if __name__ == "__main__":
    main()
