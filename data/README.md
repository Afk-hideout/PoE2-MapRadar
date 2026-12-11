# data/

Far-away exits, and their names, can come from an optional list, `important_tgt_files.txt`, made by the
community Radar plugin. It is **not** included in this repository: it has no license that allows redistribution.

## Without the list

The radar runs, but exit routes are limited to doors the game has already loaded into memory. That is
normally just the door you came in by; the other exits get a route once you are close enough for the game
to load them. They are labelled by the door's own name.

## With the list

The floor tiles of the whole area are matched against the list, so every exit it covers gets a route and a
destination name as soon as the area loads, however far away it is.

Put a copy next to `BunuYazanTosun.exe` (it is read when the first map loads, so restart the radar after adding
it), or in this `data/` folder before building: the build copies it next to the executable. The
`RADAR_TGT_FILE` environment variable is only read by the `MapScan tiles` diagnostic, not by the radar.

The expected format is JSON:

```json
{
  "AreaKey": { "TileKey": "Destination Name" }
}
```
