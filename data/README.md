# data/

Far-away exits, and their names, come from `important_tgt_files.txt`, the list of the Radar plugin in
[GameHelper2](https://github.com/Gordin/GameHelper2) by Gordin and Lafko. The file is **not** stored in this
repository: at start the radar downloads it from GameHelper2's GitHub repository
(`Plugins/Radar/important_tgt_files.txt`) and keeps a copy in `%LOCALAPPDATA%\poe2-map`. The copy is refreshed
at most every 12 hours, so updates to the list reach the radar by themselves.

## How it is used

The floor tiles of the whole area are matched against the list, so every exit it covers gets a route and a
destination name as soon as the area loads, however far away it is.

If the download fails and there is no saved copy, the radar still runs, but exit routes are limited to doors
the game has already loaded into memory: normally just the door you came in by. The other exits get a route
once you are close enough for the game to load them, labelled by the door's own name.

## Your own copy

A copy next to `BunuYazanTosun.exe` takes priority, and then nothing is downloaded. It is read when the first
map loads, so restart the radar after adding it. A copy in this `data/` folder is placed next to the
executable by the build. The `RADAR_TGT_FILE` environment variable is only read by the `MapScan tiles`
diagnostic, not by the radar.

The expected format is JSON:

```json
{
  "AreaKey": { "TileKey": "Destination Name" }
}
```
