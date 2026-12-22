<h1 align="center">PoE2 Map Radar — Overlay Edition</h1>

<p align="center">
  The area map, monsters and exits drawn over Path of Exile 2's own map,<br>
  with enemy health bars and optional visual tweaks.
</p>

<p align="center">
  <img alt="License: AGPL-3.0" src="https://img.shields.io/badge/license-AGPL--3.0-2ea44f">
  <img alt="Windows x64" src="https://img.shields.io/badge/Windows-x64-0078d4">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512bd4">
</p>

> A fork of [**Afk-hideout/PoE2-MapRadar**](https://github.com/Afk-hideout/PoE2-MapRadar) (from v1.0.7). The radar, atlas tools, loot prices and league mechanics are their work; see [Credits](#-credits).

<p align="center">
  <a href="docs/screenshots/overlay.jpg"><img alt="Paths on the ground, edge markers and the minimap overlay" src="docs/screenshots/overlay.jpg" width="100%"></a>
</p>

> [!WARNING]
> **You can be banned for using this.** Third-party tools may break the game's Terms of Service. The standard build only reads memory and draws over the game, but **Game visuals** edits the game's files and **Live light** writes into its memory, which are bigger risks. **Auto flask is a much bigger risk:** it presses keys for you. Use entirely at your own risk.

## ⬇️ Download

From the [latest release](../../releases/latest). Unzip anywhere and run `BunuYazanTosun.exe`.

| Build | What you get | Sends input |
|---|---|---|
| **Standard** | The radar and the **Visuals** page. | No |
| **Auto flask** | The radar plus auto flask. No Visuals page. | **Yes**, flask keys |

## 🆕 What this fork adds

- **Overlay that follows the game's map.** Shows only while the game has focus and its large map is open; follows arrow-key panning; hides behind game windows and loading screens. Lines sit on the game's own, antialiased.
- **Minimap overlay.** The map, exits, monsters and mechanics on the game's minimap too.
- **With the map closed:** dashed paths on the ground to exits and bosses, edge markers pointing to off-screen exits, quest objects, mechanics and unique monsters, and names over things on screen.
- **Enemy health bars** styled like the game's, with health numbers. Colour, size, opacity and position per rarity.
- **Low life and mana warning:** a glow at the screen edges, with an optional sound.
- **Boss attack warnings** (experimental): marks where a unique enemy's attack is aimed.
- **Better names:** quest objects, people and doors are labelled by name; doors by the area they lead to.
- **New settings window** with dark and light themes, a choice of player marker, and per-layer switches and opacity. Settings are kept in `%LOCALAPPDATA%\poe2-map`, so they survive updates.

From the original: the whole map on entry, monsters by rarity, exit paths, atlas tools (biome colours, search, routes, alerts), [poe.ninja](https://poe.ninja) loot prices and league mechanics.

### Visuals (standard build)

- **Live light:** brightness and player light sliders (100 to 500) that change while you play. If they do nothing, the page offers **Restart as administrator**. They write into the game's memory by a pattern, so a patch can stop them working.
- **Game visuals:** remove fog, weather, shadows, bloom, ambient effects and colour grading, and set the **camera zoom** (1.0 to 3.0). This edits the game's files: close the game, press **Apply**; **Restore original** undoes it. Apply again after a game patch. Steam copies only. It needs the Oodle library (`oo2core`), taken from an installed game or downloaded once from the [LibGGPK3 release](https://github.com/aianlinb/LibGGPK3/releases/tag/v2.7.5) and checked against a fixed fingerprint.

### Auto flask (auto flask build)

Presses your life or mana flask key when it drops below the low life and mana warning number, with a short prediction. Off until you tick **Press flasks** under **Health & Flasks** (or press **F8**). It only acts while the game has focus; turn it off before typing in chat.

## 📸 Screenshots

<a href="docs/screenshots/map-open.jpg"><img alt="The large map overlay with routes to each exit" src="docs/screenshots/map-open.jpg" width="100%"></a>

| | | |
|---|---|---|
| <a href="docs/screenshots/settings-radar.png"><img alt="Radar settings" src="docs/screenshots/settings-radar.png"></a> | <a href="docs/screenshots/settings-health-bars.png"><img alt="Health bars settings" src="docs/screenshots/settings-health-bars.png"></a> | <a href="docs/screenshots/settings-game-visuals.png"><img alt="Visuals settings" src="docs/screenshots/settings-game-visuals.png"></a> |
| <a href="docs/screenshots/settings-paths.png"><img alt="Paths settings" src="docs/screenshots/settings-paths.png"></a> | <a href="docs/screenshots/settings-mechanics.png"><img alt="Mechanics settings" src="docs/screenshots/settings-mechanics.png"></a> | <a href="docs/screenshots/settings-atlas.png"><img alt="Atlas settings" src="docs/screenshots/settings-atlas.png"></a> |

## ⌨️ Controls and setup

| Key | What it does |
|---|---|
| **Insert** | Show and hide the settings panel |
| **F9** | Hide or show the radar |
| **F7** | With the atlas open: league nodes only |

The keys can be changed in settings, and the tray icon also opens them. Needs Windows 10 or later (x64). Start the game, run the exe, open the game's large map. To use the custom health bars, turn the game's own off in its options. After an update, choose **Restart** from the tray icon.

To build the standard version: install the [.NET 10 SDK](https://dotnet.microsoft.com/), then run `dotnet publish MapOverlay/MapOverlay.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish`. The auto flask code is not in this repository.

## 🙏 Credits

- **[Afk-hideout](https://github.com/Afk-hideout)**: the original [PoE2-MapRadar](https://github.com/Afk-hideout/PoE2-MapRadar). If the radar helps you, you can support them on [Patreon](https://www.patreon.com/c/afkhideout).
- **[PoeFree](https://github.com/irandsj/PoeFree)** (AGPL-3.0): Game visuals follows its approach.
- **[LibGGPK3](https://github.com/aianlinb/LibGGPK3)** by aianlinb (AGPL-3.0): reads and writes the game's files.
- **[GameHelper2](https://github.com/Gordin/GameHelper2)** by Gordin and Lafko: the exit list, downloaded at start ([details](data/README.md)).

## ⚠️ Disclaimer and license

An independent, unofficial project, **not** affiliated with or endorsed by Grinding Gear Games. Third-party tools may be against the game's Terms of Service and can get your account banned. Provided "as is", without warranty.

[AGPL-3.0](LICENSE), because Game visuals uses AGPL code. The original radar is MIT licensed; its notice is kept in [LICENSE-MIT](LICENSE-MIT).
