<h1 align="center">PoE2 Map Radar — Overlay Edition</h1>

<p align="center">
  The area map, monsters and exits drawn over Path of Exile 2's own map,<br>
  with a redesigned settings window, custom enemy health bars,<br>
  and optional game visual settings: camera zoom hack, live brightness and player light.
</p>

<p align="center">
  <img alt="License: AGPL-3.0" src="https://img.shields.io/badge/license-AGPL--3.0-2ea44f">
  <img alt="Windows x64" src="https://img.shields.io/badge/Windows-x64-0078d4">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512bd4">
</p>

> A fork of [**Afk-hideout/PoE2-MapRadar**](https://github.com/Afk-hideout/PoE2-MapRadar) (from v1.0.7). The radar itself, the atlas tools, loot prices and league mechanics are their work; see [Credits](#-credits).

<p align="center">
  <a href="docs/screenshots/overlay.jpg"><img alt="With the map closed: paths on the ground, edge markers and the minimap overlay in Path of Exile 2" src="docs/screenshots/overlay.jpg" width="100%"></a>
</p>

> [!WARNING]
> **You can be banned for using this.** Third-party tools may break the game's Terms of Service, and that includes the standard build. Its radar only reads memory and draws over the game, but **Game visuals** edits the game's files and **Live light** writes into its memory, which are bigger risks. **Auto flask is a much bigger risk:** it presses keys for you, which is automation. Use either build entirely at your own risk.

## ⬇️ Download

Both are on the [latest release](../../releases/latest). Unzip anywhere and run `BunuYazanTosun.exe`.

| Build | What you get | Sends input to the game |
|---|---|---|
| **Standard** (`...-standard.zip`) | Everything listed below, including Game visuals. | No |
| **Auto flask** (`...-autoflask.zip`) | The radar plus auto flask. Does **not** have Game visuals. | **Yes**, flask keys. **You can be banned for this.** |

### Auto flask (auto flask build only)

Presses your life or mana flask key when it drops below the number set for the low life and mana warning, with a short prediction so a fast drop is caught early. It is off until you tick **Press flasks** under **Health & Flasks** (or press **F8**). Keys, cooldown and prediction can be changed there. It only acts while the game has focus; turn it off before typing in chat.

<a href="docs/screenshots/settings-health-flasks.png"><img alt="Health and Flasks settings in the auto flask build" src="docs/screenshots/settings-health-flasks.png" width="560"></a>

<sub>Shown with auto flask switched on. It is off when you first run it, and using it can get you banned.</sub>

## 🎨 Visuals (standard build)

For more speed, a clearer screen and a wider view. Both parts are on the **Visuals** settings page.

### Live light

| Slider | What it does |
|---|---|
| **Brightness** (100 to 500) | Lifts the area's ambient light, and the sun a quarter as much. |
| **Player light** (100 to 500) | Makes the light around your character stronger (not wider). |

Both change while you play: no files, no restart. 100 is the game's own. A new area can take a few seconds to brighten.

If the sliders do nothing, Windows is not letting the radar write to the game (usual when the game runs under another account). The page then shows **Restart as administrator**.

> [!CAUTION]
> Live light **writes into the game's memory**. The radar only reads it. **You can be banned for this.** It finds the values by a pattern in memory, so a game patch can stop it working.

### Game visuals and camera zoom

These edit the game's files. Nothing is changed until you press **Apply**.

<a href="docs/screenshots/settings-game-visuals.png"><img alt="The Visuals page: live light sliders, effect checkboxes, camera zoom, Apply and Restore original" src="docs/screenshots/settings-game-visuals.png" width="560"></a>

| Setting | What it does |
|---|---|
| **Remove fog** | No distance or screen fog. |
| **Remove weather** | No rain, snow or ash. |
| **Remove shadows** | No sunlight shadows. |
| **Remove bloom** | No glow effect. |
| **Remove ambient effects and particles** | No decorative dust, embers, smoke or mist in areas. |
| **Remove colour grading and depth of field** | No area colour filter or blur. |
| **Camera zoom (zoom hack)** | From 1.0 (the game's own) to 3.0, with one-click 1.3, 1.6, 1.9, 2.2 and 2.5. The game's scripted camera moves are removed, so the zoom stays put. |

1. Close Path of Exile 2.
2. Tick what you want, pick a zoom and press **Apply**.
3. Start the game. To undo, close it and press **Restore original**.

> [!CAUTION]
> This **edits the game's files**, unlike the radar, and a zoom hack is an advantage the game does not offer. **You can be banned for it.** A game patch undoes the changes, so apply again afterwards. If anything goes wrong, use Steam's *Verify integrity of game files*.

Steam copies only. It needs the Oodle library (`oo2core`): a copy from an installed game is used if there is one, otherwise it is downloaded once from the [LibGGPK3 release](https://github.com/aianlinb/LibGGPK3/releases/tag/v2.7.5) and checked against a fixed fingerprint. It is not part of this project.

### Note: terrain disappearing when zoomed out

**Symptom.** With the camera zoomed out far, parts of the ground stopped being drawn.

**Cause.** Each area sets how far the camera draws, `far_plane` in `metadata/environmentsettings/*.env` (3,400 to 8,000 in the ones most common). The zoom moves the camera further back but leaves that limit where it was, so the far ground falls beyond it.

```json
"camera": { "exposure": 2.0, "far_plane": 3100.0, "near_plane": 200.0 }
```

**Fix.** When zoom is above 1.0, `far_plane` and `far_plane_zoomed` are multiplied by the zoom and by 1.3 for margin. At 2.5 the 3100 above becomes 10075. **Restore original** puts the old values back. The code is `DrawFurther` in [`MapOverlay/GameFiles.cs`](MapOverlay/GameFiles.cs).

**Limits.** Areas whose file sets no `far_plane` are left alone and may still cut off. The new values were checked in the edited files, not yet in every area in game. It is in the standard download from `v1.0.9-overlay`.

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
| **Edge markers** | Off-screen exits, quest objects, mechanics and unique monsters are pointed to from the screen edge; markers keep their order and slide smoothly, and same-named ones pointing the same way share one (×3). Once something is on screen, a name and small arrow mark it instead (can be turned off). |
| **Health bars** | Drawn over every enemy, styled like the game's. Colour, size, opacity and position per rarity. |
| **Health numbers** | Health left and in full inside the bar, once an enemy is hurt; always for unique enemies. |
| **Low life and mana warning** | A glow at the screen edges, with an optional sound. Nothing is pressed for you. |
| **Boss attack warnings** | *Experimental.* Marks where a unique enemy's attack is aimed. Shapes and sizes are estimates, and some attacks land elsewhere. |

### Settings

| | |
|---|---|
| **New settings window** | Compact WPF window with dark and light themes. |
| **Player marker** | Choose its shape (reticle, ring, dot, square, diamond, triangle, star or cross), colour and size. |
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

With the map open:

<a href="docs/screenshots/map-open.jpg"><img alt="The large map overlay with routes to each exit" src="docs/screenshots/map-open.jpg" width="100%"></a>

<sub>Settings pages of the standard build:</sub>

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

The downloads above need only Windows 10 or later (x64) and Path of Exile 2. To build the standard version yourself you also need the [.NET 10 SDK](https://dotnet.microsoft.com/); the auto flask code is not in this repository.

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
- **[PoeFree](https://github.com/irandsj/PoeFree)** (AGPL-3.0): the file edits behind Game visuals follow its approach.
- **[LibGGPK3](https://github.com/aianlinb/LibGGPK3)** by aianlinb (AGPL-3.0): reads and writes the game's files.
- **[GameHelper2](https://github.com/Gordin/GameHelper2)** by Gordin and Lafko: the exit list, downloaded at start ([details](data/README.md)).

## ⚠️ Disclaimer

An independent, unofficial project, **not** affiliated with or endorsed by Grinding Gear Games. Third-party tools may be against the game's Terms of Service and **can get your account banned**. Automation such as auto flask, or anything similar, carries a much higher risk. Use at your own risk. Provided "as is", without warranty.

## 📄 License

[AGPL-3.0](LICENSE), because Game visuals uses AGPL code. The original radar by Afk-hideout is MIT licensed; its notice is kept in [LICENSE-MIT](LICENSE-MIT).
