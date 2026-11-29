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
- 🚪 **Exit paths** — a coloured route from you to the exits it can find, with a label at the end. Far-away exits need an optional list ([`data/README.md`](data/README.md)); without it you get the doors the game has already loaded, usually just the one you came in by.
- ⚡ **Quick** — a new area is picked up in about 0.1–0.2 s.
- 🔄 **Kept current** — updated quickly, especially at league starts and after game updates; it offers each new version itself when you start it.
- 🔒 **Read-only** — it only reads game memory. It does not modify the game, inject code or send input.

## 🚀 Quick start

1. Download the latest zip from **Releases** and unzip it (no .NET install needed), or build it yourself (see below).
2. Start Path of Exile 2 and enter an area.
3. Run `MapOverlay.exe` — a tray icon appears.
4. Press **Tab** to open the game's large map. The radar opens and closes with Tab, and only draws while the game is in front.
5. Tray icon → **Settings** for line colour, thickness and the monster icons.
6. When a new version is out, the radar asks at start and updates itself if you say yes (switch it off in **Settings** → *Check for updates at start*).

> Every release lists the SHA-256 of its zip in the release notes, so you can check a download (or scan it) yourself.

> The radar cannot see whether the game's map is open, so it follows your Tab presses. If the two ever get out of step, press **Flip radar** in **Settings** (also in the tray menu) once.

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

Far-away exits, and their names, come from an optional list that is not shipped here, see [`data/README.md`](data/README.md). The radar runs without it, but then only doors the game has already loaded get a route (usually just the one you came in by); the others appear once you get close to them, labelled by the door's own name.

## ⚠️ Disclaimer

An independent, unofficial project — **not** affiliated with or endorsed by Grinding Gear Games. It reads game memory to render a map, and third-party tools may be against the game's Terms of Service. Use it at your own risk. Provided "as is", without warranty.

## 📄 License

[MIT](LICENSE)
