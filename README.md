<h1 align="center">PoE2 Map Radar Helper</h1>

<p align="center">
  The whole area map, every monster and the way out,<br>
  drawn right on top of the game's own map.
</p>

<p align="center">
  <img alt="License: MIT" src="https://img.shields.io/badge/license-MIT-2ea44f">
  <img alt="Windows x64" src="https://img.shields.io/badge/Windows-x64-0078d4">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512bd4">
</p>

---

## ✨ What you get

- 🗺️ **Whole map on entry** — the explored *and* unexplored layout, lined up with the game's own large map as you zoom and pan.
- 👹 **Monsters by rarity** — 🔴 normal · 🔵 magic · 🟡 rare · 🟤 unique. Each rarity can be switched off or resized.
- 🚪 **Exit paths** — a coloured route from you to every exit, with its name at the end, as soon as you enter an area — however far away they are. Boss arenas get a route too, labelled "Boss". The exit list comes from the community GameHelper2 Radar plugin and is downloaded at start ([`data/README.md`](data/README.md)).
- 🗂️ **Paths tab** — search an exit by its name and untick it to remove its route, marker and label.
- 🧭 **Atlas** — maps on the atlas ringed and named in their biome's colour (colours are yours to pick), search by map or biome name, and shortest routes to several maps at once, each in its own colour, with the number of maps before it. A map you are looking for that is off screen gets an arrow at the screen edge pointing the way, even when it is far outside the part of the atlas the game has loaded. Type map names in the **Atlas** tab and a popup tells you when one shows up on your atlas and how far away it is. Open the atlas once in game; it covers the maps you have looked at. The flip key (**F9**) hides and shows the atlas drawing while the atlas is open. Player Hideouts show their reward (e.g. *10x Divine Orb*) and its poe.ninja price right on the atlas, without hovering them.
- 💰 **Loot prices** — valuable items on the ground are shown with their [poe.ninja](https://poe.ninja) price; pick the league, the minimum value and the currency in the **Loot** tab. Labels of items lying close together are stacked so every price stays readable.
- ✨ **League mechanics** — Breach, Essence, Ritual, Strongbox, Shrine, Expedition and more marked on the radar with their names; choose which ones in the **Mechanics** tab. Ritual altars and Incursion sites show up as soon as you enter the map and disappear once done. Expedition stones show their socket count (e.g. *Expedition 4*) from the moment you enter and vanish once used; when you open one, every offered Runeshape reward gets its poe.ninja price and the most valuable one is marked.
- ⚔️ **Conquerors of Wraeclast** — castles (with the missions left before the siege), missions and recruitment outposts are marked on the atlas; press **F7** while the atlas is open to see only league nodes. Maps *Abundant with War Supplies* get a ring, Supply Chests are marked inside maps (most of them as soon as you enter), and your Supplies total and what the last map gave are shown above the atlas. Tray menu → **Castle war** draws the castle war map from GGG's public castle data, with the weakest enemy castles next to your faction.
- 🆕 **Path of Exile 2 1.0** — updated for the 1.0 release (tested on the Steam client).
- ⚡ **Quick and light** — a new area is picked up in about 0.1–0.2 s. The overlay is drawn by the graphics card: while you walk the map slides instead of being redrawn, and only the parts that changed are sent to the screen.
- 🌫️ **Transparency** — fade the whole overlay from 0 to 80 % in **Settings** → **Radar**.
- 🧪 **Flasks (optional, off by default)** — press a key of your choice when Life or Energy Shield drops below a percentage you set, only while the game is in front. It cannot see whether the chat box is open. Automated key presses may be against the game's Terms of Service and can put your account at risk.
- 🔄 **Kept current** — updated quickly, especially at league starts and after game updates; it offers each new version itself when you start it.
- 🔒 **Reads only, unless you turn on Flasks** — it only reads game memory. It does not modify the game or inject code, and it sends no input unless you turn on the optional **Flasks** keys. To check that the overlay really shows, it compares up to ten pixels it has drawn itself with the screen; no picture is saved or sent. Online it only fetches poe.ninja prices, the exit list from GameHelper2's GitHub repository and GGG's public castle data (for the Castle war window), and checks GitHub for updates.

## 🚀 Quick start

1. Download the latest zip from **Releases** and unzip it (no .NET install needed), or build it yourself (see below).
2. Start Path of Exile 2 and enter an area.
3. Run `BunuYazanTosun.exe` — a tray icon appears.
4. Press **Tab** to open the game's large map. The radar opens and closes with Tab, and only draws while the game is in front.
5. Tray icon → **Settings** for line colour, thickness, transparency and the monster icons, plus the **Atlas**, **Paths**, **Mechanics**, **Loot** and **Flasks** tabs.
6. When a new version is out, the radar asks at start and updates itself if you say yes (switch it off in **Settings** → *Check for updates at start*).

> Overlay invisible or flickering on your PC? Tick **Settings** → **Radar** → *Old drawing*. Game not smooth on a slower PC? Lower *Max updates per second* on the same tab.

> Every release lists the SHA-256 of its zip in the release notes, so you can check a download (or scan it) yourself.

> The radar cannot see whether the game's map is open, so it follows your Tab presses. If the two ever get out of step, press the flip key once (**F9** by default; any key or mouse button can be set in **Settings** → *Flip radar key*), or use **Flip radar** in **Settings** or the tray menu.

> The memory layout it reads belongs to one game build. After a patch the constants may need re-deriving — the `MapScan` tools are there for that.

## 🧰 Requirements

- Windows 10 or later (x64)
- Path of Exile 2
- To build from source: [.NET 10 SDK](https://dotnet.microsoft.com/)

## 🔧 Build from source

```bash
dotnet build MapOverlay/MapOverlay.csproj -c Release
```

## 📦 In this repo

- **MapOverlay** — the tray app, the product
- **MapView** — development / calibration tool
- **MapScan** — memory diagnostics used to find the offsets

Far-away exits, and their names, come from the `important_tgt_files.txt` list of the Radar plugin in [GameHelper2](https://github.com/Gordin/GameHelper2) (by Gordin and Lafko). It is not stored in this repository: the radar downloads it from there at start, see [`data/README.md`](data/README.md).

## 🙏 Credits

- Exit list (`important_tgt_files.txt`): the Radar plugin of [GameHelper2](https://github.com/Gordin/GameHelper2) by Gordin and Lafko.

## ❤️ Support

The radar stays free. If it helps you, you can support its updates on [Patreon](https://www.patreon.com/c/afkhideout) (also linked in **Settings**).

## ⚠️ Disclaimer

An independent, unofficial project — **not** affiliated with or endorsed by Grinding Gear Games. It reads game memory to render a map, and third-party tools may be against the game's Terms of Service. Use it at your own risk. Provided "as is", without warranty.

## 📄 License

[MIT](LICENSE)
