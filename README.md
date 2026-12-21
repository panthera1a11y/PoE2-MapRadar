<h1 align="center">PoE2 Map Radar — Overlay Edition</h1>

<p align="center">
  The area map, monsters and exits drawn over Path of Exile 2's own map,<br>
  with a redesigned settings window and custom enemy health bars.
</p>

<p align="center">
  <img alt="License: MIT" src="https://img.shields.io/badge/license-MIT-2ea44f">
  <img alt="Windows x64" src="https://img.shields.io/badge/Windows-x64-0078d4">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512bd4">
  <img alt="Read-only" src="https://img.shields.io/badge/memory-read--only-555">
</p>

> A fork of [**Afk-hideout/PoE2-MapRadar**](https://github.com/Afk-hideout/PoE2-MapRadar) (from v1.0.7). The radar itself, the atlas tools, loot prices and league mechanics are their work; see [Credits](#-credits).

<p align="center">
  <a href="docs/screenshots/overlay.jpg"><img alt="The radar running over Path of Exile 2 with its settings window open" src="docs/screenshots/overlay.jpg" width="100%"></a>
</p>

## 🆕 What this fork changes

### On the map

| | |
|---|---|
| **Follows the game's map** | The large radar shows only while the game has focus and its large map is open, follows arrow-key panning, and hides behind game windows and loading screens. |
| **Closer alignment** | Map lines sit on the game's own, with antialiasing and a steady player marker. Redraws are timed to the game's own frames. |
| **Minimap** | Optionally draws the map, exits, monsters and mechanics on the game's minimap as well. |
| **Real names** | Quest objects, people and glyphs are labelled by their own names, without covering the game's icons. Characters who are not there (a town keeps a copy for every stage of the story) are left out. |
| **Better exits** | Doors are named after the area they lead to and remembered once seen. Boss arenas are marked at their middle and follow the boss. Duplicate paths to the same place are merged. |

### In the world, with the map closed

| | |
|---|---|
| **Paths on the ground** | Optional dashed lines along the floor to exits and bosses. |
| **Edge markers** | Off-screen exits, quest objects, mechanics and unique monsters are pointed to from the screen edge. Once something is on screen, a name and small arrow mark it instead (can be turned off). |
| **Health bars** | Drawn over every enemy, styled like the game's. Colour, size, opacity and position per rarity. |
| **Health numbers** | Health left and in full inside the bar, once an enemy is hurt; always for unique enemies. |
| **Low life and mana warning** | A glow at the screen edges, with an optional sound. Nothing is pressed for you. |
| **Boss attack warnings** | *Experimental.* Marks where a unique enemy's attack is aimed. Shapes and sizes are estimates, and some attacks land elsewhere. |

### Settings

| | |
|---|---|
| **New settings window** | Compact WPF window with dark and light themes. |
| **Per-layer switches and opacity** | Map lines, exit lines, exit icons, edge markers, monster icons, map icons and the player marker can each be turned off or faded. |
| **Saved between versions** | Settings live in `%LOCALAPPDATA%\poe2-map`, outside the program folder. |

## ✨ Also included (from the original)

- 🗺️ **Whole map on entry**, explored and unexplored.
- 👹 **Monsters by rarity**, each switchable and resizable.
- 🚪 **Exit paths**, including boss arenas.
- 🧭 **Atlas tools**: biome colours, search, routes to several maps, map alerts.
- 💰 **Loot prices** from [poe.ninja](https://poe.ninja).
- ✨ **League mechanics** marked on the radar, and Conquerors of Wraeclast support.

## 📸 Screenshots

<sub>Some settings pages have gained options since these were taken.</sub>

| Radar | Health bars |
|---|---|
| <a href="docs/screenshots/settings-radar.png"><img alt="Radar settings" src="docs/screenshots/settings-radar.png"></a> | <a href="docs/screenshots/settings-health-bars.png"><img alt="Health bars settings" src="docs/screenshots/settings-health-bars.png"></a> |

| Paths | Mechanics |
|---|---|
| <a href="docs/screenshots/settings-paths.png"><img alt="Paths settings" src="docs/screenshots/settings-paths.png"></a> | <a href="docs/screenshots/settings-mechanics.png"><img alt="Mechanics settings" src="docs/screenshots/settings-mechanics.png"></a> |

| Atlas | Loot |
|---|---|
| <a href="docs/screenshots/settings-atlas.png"><img alt="Atlas settings" src="docs/screenshots/settings-atlas.png"></a> | <a href="docs/screenshots/settings-loot.png"><img alt="Loot settings" src="docs/screenshots/settings-loot.png"></a> |

## ⌨️ Controls

| Key | What it does |
|---|---|
| **Insert** | Show **and hide** the settings panel |
| **F9** | Hide or show the radar |
| **F7** | With the atlas open: show league nodes only |

Insert and F9 can be changed on the Radar page, F7 on the Atlas page. The tray icon also opens the settings.

## 🚀 Getting started

You need Windows 10 or later (x64), Path of Exile 2 and the [.NET 10 SDK](https://dotnet.microsoft.com/) to build.

```bash
git clone <this repository>
cd PoE2-MapRadar
dotnet publish MapOverlay/MapOverlay.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

1. Start the game and enter an area.
2. Run `publish/BunuYazanTosun.exe`; a tray icon appears.
3. Open the game's large map.
4. Press **Insert** to show the settings panel, and **Insert** again to hide it. Press **F9** to hide or show the radar.

To use the custom health bars, turn the game's own off in its options.

A program left running from before an update keeps the old version until restarted: choose **Restart** from the tray icon.

## 📦 Repository layout

| Folder | What it is |
|---|---|
| `MapOverlay` | The tray app |
| `MapView` | The overlay drawing, and a calibration tool |
| `MapScan` | Memory diagnostics |

## 🙏 Credits

- **[Afk-hideout](https://github.com/Afk-hideout)**: the original [PoE2-MapRadar](https://github.com/Afk-hideout/PoE2-MapRadar) this is built on. If the radar helps you, you can support them on [Patreon](https://www.patreon.com/c/afkhideout).
- **[GameHelper2](https://github.com/Gordin/GameHelper2)** by Gordin and Lafko: the exit list, downloaded at start ([details](data/README.md)).

## ⚠️ Disclaimer

An independent, unofficial project, **not** affiliated with or endorsed by Grinding Gear Games. Third-party tools may be against the game's Terms of Service and can put your account at risk. Use at your own risk. Provided "as is", without warranty.

## 📄 License

[MIT](LICENSE). Original copyright © 2026 Afk-hideout.
