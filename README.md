<p align="center">
  <img src="images/Apace_Branding.png" alt="Apace" width="80%">
</p>

<p align="center">
  <a href="./LICENSE"><img src="https://img.shields.io/badge/license-MIT-green?style=flat-square" alt="License"></a>
  <img src="https://img.shields.io/github/stars/ApaceProject/Apace?style=flat-square" alt="GitHub Stars">
  <img src="https://img.shields.io/github/downloads/ApaceProject/Apace/total?style=flat-square" alt="GitHub Downloads">
  <a href="https://discord.gg/5K8HJukMSX"><img src="https://img.shields.io/badge/Discord-join_us-5865F2?logo=discord&logoColor=white&style=flat-square" alt="Discord"></a>
</p>

The easiest and fastest way to play Minecraft Earth™ again — a Minecraft Earth revival project. Run the whole server on your phone with the [mobile launcher](https://github.com/ApaceProject/Apace-Launcher), or self-host on a PC or Raspberry Pi.

> [!NOTE]
> **Actively developed.** Per-feature status: the table below.

## Disclaimer

**Apace** is an independent, community-driven project and is **not affiliated with, authorized, maintained, endorsed, or sponsored** by Microsoft Corporation, Mojang Studios, or any of their affiliates or subsidiaries.

* *Minecraft Earth™* is a trademark of Microsoft Corporation. All trademarks and registered trademarks are the property of their respective owners.
* No game assets, proprietary binaries or resource packs are distributed here — users provide their own legally obtained assets. The panel syncs the still-live Minecraft marketplace (creator pieces, thumbnails) at runtime — see [docs/live-persona-catalog.md](docs/live-persona-catalog.md); the repo carries only a manifest of facts (source URLs, sha256).
* This software is provided solely for educational, research, and archival purposes to restore functionality to a discontinued service.
* This project is provided "as-is" without any warranty of any kind, express or implied. In no event shall the authors be held liable for any claim, damages, or other liability.

## Features

| Feature        | Status             | Notes                                                                                     |
|----------------|--------------------|-------------------------------------------------------------------------------------------|
| Map            | :white_check_mark: | Tiles render in parallel and are cached on disk; backs off when MapTiler rate-limits. Biome palette themes ship with the pack — winter covers the tiles in snow (the December default), the nether event turns them crimson |
| Profile       | :white_check_mark: | Activity log, settings, player statistics — play time, crafted, smelted, blocks placed, tools broken, mobs killed, deaths, adventures |
| Dressing Room  | :white_check_mark: | Pack-gated marketplace pieces, skin packs, custom cosmetics — [docs/marketplace-management.md](docs/marketplace-management.md) |
| Journal       | :white_check_mark: | Challenge, adventure and death entries in the activity log |
| Activity Log   | :white_check_mark: |                                                                                           |
| Inventory      | :white_check_mark: |                                                                                           |
| Crafting       | :white_check_mark: | Crafting times per recipe; finishing a job early costs rubies by the time left |
| Smelting       | :white_check_mark: | Smelting heat per recipe |
| Boosts         | :white_check_mark: |                                                                                           |
| Boost Minis    | :white_check_mark: | NFC minifig activation with Mattel tag decoding                                           |
| Tappables      | :white_check_mark: | Terrain-aware spawns — water mobs on water, land mobs off roads and water, the suspicious sand on sand; the golden variants (a rare gilded pin with jackpot loot) ride the pool |
| Mobs           | :white_check_mark: | Earth mobs including the muddy pig and mud, moobloom, moolip, jolly llama and bone spider — plus the 1.20.4 waves below (sniffer, camel, goat, allay that flies, frog, axolotl, strider, piglins…) |
| Content Update | :white_check_mark: | The 1.20.4 content channel — waves 1→NE shipped, see [the content update section](#the-1204-content-update-this-branch): modern mobs as tappables, ~50 items, archaeology, the golden variants, challenge chains, the nether event with its GPS visuals, the shop rotation |
| Buildplates   | :white_check_mark: | Life-size by default; `.buildplate` import from the [Apace Creator Mod](https://github.com/ApaceProject/Apace-Creator-Mod) |
| Multiplayer    | :white_check_mark: | Shared buildplates via QR join codes; remote players render as AR nametags; arm swings and critical hits are shown; quick rejoin after leaving |
| Friends        | :white_check_mark: | Friend codes, requests and search; live shared buildplate sessions with friends |
| Store         | :white_check_mark: | Panel-imported buildplates purchasable with a settable price; the daily rotation sells six premium 1.20.4 offers in rubies, changing at UTC midnight |
| iOS Sign-in    | :white_check_mark: | XAL sisu flow served; confirmed working on patched installs                                |
| Challenges     | :construction:     | Season 17 progress, challenge events and daily challenges with progress, claims and rewards; rare and epic mobs, bone spiders and flint and steel on creepers count; encounter-based objectives not yet |
| Seasons        | :construction:     | Stub season endpoints (single tier, no rewards); active challenge selection persists      |
| Adventures     | :construction:     | Adventure worlds, chests, loot, map adventures and experience; play map adventures together with shared chest loot; players lose their items when they die; adventure crystals held at three per type; adventures authored in the [Apace Creator Mod](https://github.com/ApaceProject/Apace-Creator-Mod) work — their `adventure.json` travels inside the `.buildplate` and the launcher publishes it to the adventure-chests config when the instance starts; persistent encounter state not emulated, AR shared anchors only relayed with `FOUNTAIN_RELAY_SHARE_ANCHOR` |
| Daily Rewards | :white_check_mark: | Per-day login rewards with streak tracking and sign-in day challenges |
| Tokens         | :white_check_mark: | Token claim/redeem system                                                                 |
| Tutorial       | :white_check_mark: | New accounts get the client's tutorial (on by default); the tutorial world is a reconstruction |

:white_check_mark: - Complete
:construction: - Under Development
:x: - Not Working
:grey_question: - Unclear

Remaining work lives in [TODO.md](TODO.md).

### Recently landed

On `main` since the latest release:

* **Friends** — friend codes, requests and search; friends online with live buildplate sessions (play or build together), block-head avatars built from persona colors, deliverable invites and admin-set display names.
* **Adventure experience** — mob-kill experience and encounter experience for items collected in adventures, with adventure experience totals; adventure crystals capped at three per type: rewards past three are dropped, and stacks players already hold are kept.
* **Buildplate import** — `.buildplate` files from the [Apace Creator Mod](https://github.com/ApaceProject/Apace-Creator-Mod) import via **Admin → Import Buildplate**: fully passive (starts nothing, applies on server start), stores only the clean plate, and imported buildplates are visible in the panel and can be sold at a settable price.
* **Creator Mod adventures run** — a `.buildplate`'s embedded `adventure.json` reaches the game: the launcher publishes each adventure plate's rules to the adventure-chests config when its instance starts, so plates authored in the Creator Mod play with their triggers and chest.
* **Life-size buildplates** — buildplates play at life size by default; a player's login routes to the new instance they were given.
* **Patcher fixes** — AR session exit on Android, 60&nbsp;FPS on the map with Battery Saver off, sunset popup skipped, five crystal slots, crafting and smelting boosts in the boost menu.
* **Tutorial** — new accounts get the client's tutorial with the tutorial adventure, starter kit, crystal and challenges steps; the panel can give it again from a chosen step.
* **Adventures together** — tapping a map adventure another player is in joins the running instance; chest loot is shared, visited adventures show as explored, and players lose their items when they die. Adventures appear less often on the map.
* **Earth mobs** — the remaining Earth mobs are shown, the muddy pig looks for mud and rolls in it, the jolly llama eats ferns and prances, the bone spider spits bone shards, and glow squids drop ink sacs.
* **Mining and sounds** — block cracks show while mining and stay until the block breaks; more block and mob sounds, including buttons, pressure plates, doors and fence gates.
* **TNT, witches and mob indicators** — TNT and creepers show and sound their explosion and TNT stays on the ground, poison and weakness from witches show with a timer, and nearby hostile mobs get their icon at the edge of the screen.
* **Workshop** — crafting times and smelting heat per recipe; long jobs cost fewer rubies per minute to finish early.
* **Stability** — components are supervised without the status page open, large responses are streamed, inventory responses are built once per catalog state, and map tiles render in parallel with a disk cache.
* **Play mode** — pickups in Play mode stay out of the real inventory.
* **Bridge and Fabric jars** — rebuilt from ApaceProject dev.
* **Adventure chests mod** — the server-side adventure chests Fabric mod is bundled at 0.9.2.

See the [Apace site](https://apaceproject.github.io/) for the project's pages.

## The 1.20.4 content update (this branch)

This branch (`feat/mce-1.20.4`, the `apace:content` image) carries the custom 1.20.4 content update — every mob, item and tappable below rides the vanilla 0.33 client through the served resource pack and the server-side registries. Run it with the content channel:

```
docker compose -f docker-compose.content.yml up -d
```

That is the whole step: the rebuilt bridge jar ships in the image, the content self-heals (the pack stamps its pipeline version and definition hash — anything stale re-injects at the next generator start; a stored `content-update.json` heals against the built-in defaults), and the panel's **Content Update** page applies, edits and pushes the definition to every client. Mojang assets (bedrock-samples v1.20.40.1) are fetched at runtime, never committed.

| Wave | Content |
|------|---------|
| 1 — foundation | The content pipeline itself: `content-update.json` → the served pack + the registries + the pool; the sniffer and the camel |
| 2 — mobs | The frog, the axolotl and the strider join the tappable pool |
| 2.5 — terrain | Terrain-aware spawns: water mobs on water, land mobs off roads and water, the suspicious sand on sand pixels (a renderer outage degrades to free placement) |
| 3 — items + archaeology | ~50 items of 1.20 (pottery sherds, music discs, goat horn, echo shard, netherite…), the craftable brush, the suspicious sand tappable with the brush gate (three digs per brush, sherds only from archaeology) |
| 3.5 — collection | Tapping a mob drops its mob-item with a spawn egg (place the camel, not a cactus); the golden tappables (a rare gilded pin with jackpot loot); the daily and weekly challenge chains with premium rewards |
| NE — the nether event | The nether crystal item opens a 15-minute window: the nether pool spawns (piglins, hoglin, strider on lava, gold blocks, purpled nether chests), the GPS map palette turns nether for the window and back; the "Adventures — Nether" category (empty pool, waiting for content); the shop rotation — six premium offers per day in rubies, deterministic per UTC date |
| B — seasons + spawn weights | The map follows the calendar ("seasonal": snow December–February, gold September–November, the pack's green the rest of the year); spawn weights bias the pool — the sniffer in forests and spring, the camel on sand and summer, the goat on mountains and winter; a tapped mob drops its own egg at ~1/8 (the collection's core loop) |
| END — the end wave | The enderman, the endermite and the shulker (THE_END, hostile) and the ender crystal — a map actor that floats a block up and spins on its own animation; the end loot chain (pearls, eyes, chorus, shulker shells) plus the end adventure crystal; the golden jackpot shares the end's loot |
| port 2 — the port wave | The 1.21+ mobs as tappables (bogged, copper_golem beside armadillo, breeze, creaking, happy_ghast) on the current asset set (bedrock-samples v1.26.70.3) |
| port 3 — the 26.3 server *(in flight)* | The buildplate Fabric server on 26.3 Wilderness Bound (fabric-api 0.169.4+26.3, openjdk-25, the mojmap-native adventure-chests 0.11.0, the bridge translator carrying the six port mobs); the connector plugin (private source) is the remaining piece |
| 4 — blocks *(planned)* | The 1.16→1.20.4 blocks via substitutions (deepslate, copper, amethyst, sculk, cherry, bamboo…) |
| 5–7 *(planned)* | True block textures, the warden boss, sounds |

Map themes: `"MapBiome": "seasonal"` (the default) follows the real month — December–February snow, September–November the autumn gold, the rest of the year the pack's own green — `"winter"`, `"autumn"`, `"nether"` and `"plains"` pin a look; a content-update.json that pins a concrete theme wins over the calendar, and the nether event overrides everything while its window runs. The allay flies (`"Fly": 2`) — bedrock animation positions are in pixels (1/16 block), the hover scales the block height ×16 on the way in, so it actually hangs two blocks up and bobs; the ender crystal rides the same hover at one block. "The Sift" (the announced 2027 dimension) ships no assets yet — a `sift` map theme lands when its real assets do.

All new code on this branch is under [LICENSE-CONTENT-UPDATE.md](LICENSE-CONTENT-UPDATE.md) (no copying, no derivative works, no AI training) — not the repo's MIT license.

## Apace v0.1 vs the previous architecture

The v0.1 **persistent-server architecture**: one Fabric server hosts every buildplate as an on-demand dimension on a single shared Bedrock port, with the client patcher built into the panel.

|                                        | Previous architecture                              | Apace v0.1/solace                                                       |
|----------------------------------------|----------------------------------------------------|------------------------------------------------------------------|
| Buildplate instance creation           | Boots a whole new server (JVM pair) per buildplate | Dynamically registered dimension, created in **~1 s**            |
| Buildplate load                        | Wait for a full server boot                        | **3471% faster** — wait time reduced by **97.2%**                |
| RAM                                    | **1.6 GB per buildplate** (a full JVM each)        | **~1.5 GB total + ~30 MB** per additional concurrent buildplate  |
| 15 concurrent buildplates              | **24 GB**                                          | **~1.9 GB** (≈92% less)                                          |
| Boot worldgen ("Preparing spawn area") | Minutes                                            | **Seconds** (air overworld, no Nether/End)                       |

*Measured against v0.0.3 (the previous architecture) — see [CHANGELOG.md](CHANGELOG.md).*

## Quick Start

**Linux/macOS:**
```bash
curl -sSL https://raw.githubusercontent.com/ApaceProject/Apace/main/install.sh | bash
```

**Windows (PowerShell as Administrator):**
```powershell
iwr https://raw.githubusercontent.com/ApaceProject/Apace/main/install.ps1 | iex
```

Then:

1. Open the panel at http://localhost:5000 and create an account.
2. **Server Options** → set your IP address.
3. **Server Status** → click **Start All**.
4. Accept the Minecraft EULA when prompted.

To start the server again later, run `run.sh` (Linux/macOS) or `run.ps1` (Windows) from the `~/apace` directory.

## Guides

* **Updating** — one command keeps an existing install current (data preserved, backups rotated, `--rollback` on request):
Linux (Bash):
  ```bash
  curl -sSL https://raw.githubusercontent.com/ApaceProject/Apace/main/scripts/update.sh | bash -s -- --yes
  ```

  Windows (PowerShell):
  ```powershell
  irm https://raw.githubusercontent.com/ApaceProject/Apace/main/scripts/update.ps1 | iex
  ```

  Flags, backup rotation and rollback details: [QUICKINSTALL.md → Updating](QUICKINSTALL.md#updating).
* **Mobile launcher (Android)** — the whole stack on the phone, no PC needed: [ApaceProject/Apace-Launcher](https://github.com/ApaceProject/Apace-Launcher) hosts the ApiServer, panel and Fabric server on-device, patches the client APK/IPA and tracks dev-channel updates — grab the APK from [releases](https://github.com/ApaceProject/Apace-Launcher/releases). Needs an ARM64 phone with Android 8.0+, 4 GB of RAM (6 GB or more recommended) and ~3.5 GB of free space.
* **Termux (Android)** — host the server on an Android phone straight from [Termux](https://f-droid.org/packages/com.termux/); no Docker needed, the installer sets up a minimal Ubuntu via proot-distro:

  ```bash
  curl -sSL https://raw.githubusercontent.com/ApaceProject/Apace/main/install-termux.sh | bash
  ```

  Requirements and first run: [QUICKINSTALL-TERMUX.md](QUICKINSTALL-TERMUX.md).
* **No Docker / building from source** — full manual instructions: [Installation.md](Installation.md).
* **Play away from home** — no router ports needed, via Tailscale: [docs/tailscale.md](docs/tailscale.md).

## Community

Questions, setup help, and development news — join the Discord: **https://discord.gg/5K8HJukMSX**
