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
| Map            | :white_check_mark: | Tiles render in parallel and are cached on disk; backs off when MapTiler rate-limits |
| Profile       | :white_check_mark: | Activity log, settings, player statistics — play time, crafted, smelted, blocks placed, tools broken, mobs killed, deaths, adventures |
| Dressing Room  | :white_check_mark: | Pack-gated marketplace pieces, skin packs, custom cosmetics — [docs/marketplace-management.md](docs/marketplace-management.md) |
| Journal       | :white_check_mark: | Challenge, adventure and death entries in the activity log |
| Activity Log   | :white_check_mark: |                                                                                           |
| Inventory      | :white_check_mark: |                                                                                           |
| Crafting       | :white_check_mark: | Crafting times per recipe; finishing a job early costs rubies by the time left |
| Smelting       | :white_check_mark: | Smelting heat per recipe |
| Boosts         | :white_check_mark: |                                                                                           |
| Boost Minis    | :white_check_mark: | NFC minifig activation with Mattel tag decoding                                           |
| Tappables      | :white_check_mark: |                                                                                           |
| Mobs           | :white_check_mark: | Earth mobs including the muddy pig and mud, moobloom, moolip, jolly llama and bone spider |
| Buildplates   | :white_check_mark: | Life-size by default; `.buildplate` import from the [Apace Creator Mod](https://github.com/ApaceProject/Apace-Creator-Mod) |
| Multiplayer    | :white_check_mark: | Shared buildplates via QR join codes; remote players render as AR nametags; arm swings and critical hits are shown; quick rejoin after leaving |
| Friends        | :white_check_mark: | Friend codes, requests and search; live shared buildplate sessions with friends; a friends page in patched clients |
| Store         | :white_check_mark: | Tab titles do not load; panel-imported buildplates purchasable with a settable price |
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
* **Friends screens** — with **Friends: separate screens** on, clients patched with **Friends screens** get a friends button under the map compass, a friends page with invites, players you have met and player search, and **Friends online** in the adventure menu. The patcher turns it on in Auto and Simple when the server has the setting on; Android players get the screens as a content update at their next start, and switch back the same way when the setting is turned off.
* **Adventure experience** — mob-kill experience and encounter experience for items collected in adventures, with adventure experience totals; adventure crystals capped at three per type: rewards past three are dropped, and stacks players already hold are kept.
* **Buildplate import** — `.buildplate` files from the [Apace Creator Mod](https://github.com/ApaceProject/Apace-Creator-Mod) import via **Admin → Import Buildplate**: fully passive (starts nothing, applies on server start), stores only the clean plate, and imported buildplates are visible in the panel and can be sold at a settable price.
* **Creator Mod adventures run** — a `.buildplate`'s embedded `adventure.json` reaches the game: the launcher publishes each adventure plate's rules to the adventure-chests config when its instance starts, so plates authored in the Creator Mod play with their triggers and chest.
* **Life-size buildplates** — buildplates play at life size by default; a player's login routes to the new instance they were given.
* **Patcher fixes** — AR session exit on Android, 60&nbsp;FPS on the map with Battery Saver off, sunset popup and Sunset Information buttons removed (checkboxes in Advanced, on by default; on Android the server option **Remove the sunset information buttons on Android** hides the ones that come from the server's pack), five crystal slots, crafting and smelting boosts in the boost menu.
* **Tutorial** — new accounts get the client's tutorial with the tutorial adventure, starter kit, crystal and challenges steps; the panel can give it again from a chosen step.
* **Adventures together** — tapping a map adventure another player is in joins the running instance; chest loot is shared, visited adventures show as explored, and players lose their items when they die. Adventures appear less often on the map.
* **Earth mobs** — the remaining Earth mobs are shown, the muddy pig looks for mud and rolls in it, the jolly llama eats ferns and prances, the bone spider spits bone shards, and glow squids drop ink sacs.
* **Mining and sounds** — block cracks show while mining and stay until the block breaks; more block and mob sounds, including buttons, pressure plates, doors and fence gates.
* **TNT, witches and mob indicators** — TNT and creepers show and sound their explosion and TNT stays on the ground, poison and weakness from witches show with a timer, and nearby hostile mobs get their icon at the edge of the screen.
* **Skeletons, hotbar and logins** — skeletons and strays raise their bow while they attack, hotbar items with no Java counterpart stay in the inventory instead of being removed, and a login that sends many packets at once is no longer blocked by the bridge's packet limit.
* **Workshop** — crafting times and smelting heat per recipe; long jobs cost fewer rubies per minute to finish early.
* **Stability** — components are supervised without the status page open, large responses are streamed, inventory responses are built once per catalog state, and map tiles render in parallel with a disk cache; the event bus keeps parallel requests apart, and a tile renderer that loses the event bus exits so the launcher restarts it.
* **Play mode** — pickups in Play mode stay out of the real inventory.
* **Bridge and Fabric jars** — rebuilt from ApaceProject dev.
* **Adventure chests mod** — the server-side adventure chests Fabric mod is bundled at 0.9.2.

See the [Apace site](https://apaceproject.github.io/) for the project's pages.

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
