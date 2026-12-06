![Gradual Seasons](docs/images/banner.png)

# Gradual Seasons

**A Stardew Valley 1.6 mod (SMAPI) that blends the seasons into each other.**

In vanilla Stardew Valley the whole valley flips to the next season overnight on day 1. With Gradual Seasons the
next season creeps in during the last week of the old one, and a little of the old season lingers into the new one.
Snow settles on the map, the trees and the roofs bit by bit through late fall. Fall colours spread through late
summer. In late winter the thaw shows spring grass through the snow, and the weather follows along.

- **Download:** [Nexus Mods](https://www.nexusmods.com/stardewvalley/mods/55595)
- **Requires:** Stardew Valley 1.6 and [SMAPI](https://smapi.io) 4.0 or later
- **Optional:** [Generic Mod Config Menu](https://www.nexusmods.com/stardewvalley/mods/5098), for an in-game settings page

![Snow arriving gradually: fall 22, fall 25, fall 28 and winter 2](docs/images/snow-arrives-gradually.png)

## What it does

- **The map changes gradually.** The game's own next-season tiles (snowy ground, icy pond banks, frosted cliffs,
  snowy town roofs, bare map trees, spring grass...) appear in natural, soft-edged patches that grow every day.
  Ponds and rivers slowly take on their next-season colour. By fall 28 most of the map already looks like winter,
  so winter 1 isn't a sudden white map, and the snow melts away the same way in early spring.
- **Trees and buildings change too.** Wild trees turn orange and red through late summer, thin out and catch snow
  through late fall, and bud through late winter. Snow builds up on the farmhouse and farm building roofs in late
  fall and melts in early spring.
- **Falling particles.** Snow flurries, sleet, falling leaves and cherry petals, more each day, following each
  area's own weather and lit by the game's own light (darker at night and in the rain). Leaves and petals come
  from the trees, so they're thick in a wood and sparse on the beach.
- **The weather follows (host only).** Rainy days near winter can turn into snow days, storms calm down as fall
  arrives, and the thaw brings rain. The forecast is changed the same way the vanilla Rain Totem does it, so the
  TV forecast stays right and multiplayer stays in sync.
- **Footprints and worn paths in the snow.** Everyone walking on snow leaves footprints that fade over a few hours,
  and the ways people and animals keep walking wear into trodden paths in the light blue of the game's own snowy
  paths, while places nobody walks keep their fresh snow.
- **Nothing in your game files changes.** Everything is drawn on top of the map or edited in memory through SMAPI's
  content API, and the only thing kept in your save is where paths are worn into the snow. Turn an option off, or
  remove the mod, and everything goes back to normal. No Harmony, no reflection.

![Late winter: spring showing through the snow](docs/images/the-thaw.png)

## Compatibility

- **Expansions and map mods** (Stardew Valley Expanded, Ridgeside Village, Sunberry Village, East Scarp, custom
  farms...): their maps change gradually too, as long as their tile sheets come in seasonal versions
  (`spring_...`, `winter_...`), which is how the game itself swaps them on day 1.
- **Seasons of Stardew:** detected automatically. The next season only creeps in at the end of the third month.
- **Recolours** that cover every season change gradually in their own colours.
- **Retextures that only change the current season** (Content Patcher's `{{season}}` token, like a seasonal
  special order board, **Way Back Pelican Town** or **Elle's Town Buildings**): their art is kept exactly as it is
  until day 1 instead of being painted over with the plain game's art, even with a recolour or another building
  mod (like Elle's Seasonal Vanilla Buildings) installed too. The ground around it still changes gradually.
- **Elle's Seasonal Vanilla Buildings** and SVE's winter snow on buildings melt and settle gradually like the
  game's own snow.
- **Dynamic Shader:** works with its 3D Perspective turned off (F8 by default). To keep 3D Perspective on, turn off
  `EnableMapBuildingsAndTrees`: the ground still changes gradually, and buildings, cliffs and map trees switch on
  day 1 like in the base game. Its 3D view redraws those with its own camera and has no way yet for other mods to
  place their drawings in it, so it can't show the gradual changes on them.
- **SDV-Radiance:** works with all its effects. Its SheetUpscale option keeps a smoothed copy of every texture, so the
  textures this mod keeps changing (the season patches, the worn paths) are render targets, which it draws as they are.
- **Multiplayer:** every player who wants to see the effects needs the mod; only the host's copy changes the
  weather.

![The town on fall 28, with and without the mod](docs/images/town-with-and-without.png)

## Settings

Edit `Mods/GradualSeasons/config.json` (created the first time you start the game), or use Generic Mod Config Menu.

| Setting | Default | What it does |
|---|---|---|
| `EnableSpringToSummer`, `EnableSummerToFall`, `EnableFallToWinter`, `EnableWinterToSpring` | `true` | Blend that season change (off: it switches on day 1 like the base game). |
| `EnableWeatherChanges` | `true` | Let transitions change tomorrow's forecast (host only). |
| `EnableSpringSnowfall` | `true` | Snow can still fall in the first days of spring: light flurries on dry days, and cold snaps turning rain into a snow day (off: no snow falls in spring, while the last snow on the ground still melts gradually). |
| `WinterInFirstSpring` | `false` | Winter lingers into a new save's first spring too, like every later spring (off: year 1 starts clean, since there was no winter before it). A new game asks on its first morning and saves the answer here. |
| `WeatherSnowInLateFall`, `WeatherThawAndColdSnaps`, `WeatherStorms` | `true` | Each kind of weather change (need `EnableWeatherChanges`). |
| `EnableParticles` | `true` | Draw the snow, sleet, leaf and petal particles. |
| `EnableFallingSnow`, `EnableFallingLeaves`, `EnableFallingPetals` | `true` | Each kind of falling particle (needs `EnableParticles`). |
| `EnableMapChanges` | `true` | Turn the map into the next season gradually, plus fallen leaves, petals and flowers. |
| `EnableWaterChanges`, `EnableFallenLeaves`, `EnableSummerFlowers` | `true` | Water colour changes, fallen leaves and petals, and summer flowers (need `EnableMapChanges`). |
| `EnableMapBuildingsAndTrees` | `true` | The things standing on the map (the town's buildings and roofs, cliffs, fences, map trees, signs, stalls) change gradually too (off: only the ground does, and those switch on day 1; for Dynamic Shader's 3D Perspective). Needs `EnableMapChanges`. |
| `ChangeObjectsBitByBit` | `true` | Trees and small things drawn on the map (bushes, market stalls, signs, rocks) change bit by bit in leaf-sized clumps, like the game's own trees, instead of a patch edge cutting through them (needs `EnableMapChanges`). |
| `EnableFarmChanges` | `true` | The farm changes too. |
| `SkipLocations` | `""` | Places to leave alone, as location names separated by commas. |
| `EnableTreeAndBuildingChanges` | `true` | Blend trees (and buildings with their own seasonal look) toward the next season. |
| `EnableRoofSnow` | `true` | Snow on the farmhouse and farm building roofs in late fall and winter. |
| `LessSnowyWinter` | `false` | Keep patches of bare ground clear of snow all winter (off: the game's all-white winter). |
| `WinterSnowCover` | `0.7` | How much of the ground snow covers in a less snowy winter (0–1). |
| `BareGround` | `DeadGrass` | How the bare ground looks in a less snowy winter: `DeadGrass`, `GreenGrass` or `Autumn`. |
| `EnableFootprints` | `true` | Footprints in the snow (yours, other players', villagers', pets' and farm animals'), fading over a few hours. |
| `EnableSnowPaths` | `true` | Worn paths in the snow where people and animals keep walking, building up over the days and fading a little each night (a lot under fresh snow). |
| `SnowDusting` | `false` | The bare ground keeps a light dusting of snow instead of being fully bare. |
| `RampDays` | `7` | Days at the end of each season when the next one creeps in (0–14). |
| `LingerDays` | `3` | Days at the start of each season when the old one lingers (0–7). |
| `RampDaysByChange`, `LingerDaysByChange` | `{}` | Different days for some season changes, like `{ "FallToWinter": 10 }`. |
| `HideChangesKey` | `""` | Hold to hide the changes and compare with the plain game. |
| `FindLinesKey` | `""` | Check the place you're in for straight snow lines: marks them, says what it found, and saves a report to paste into a bug report (`line-report.txt`, also copied to the clipboard). |
| `Strength` | `1.0` | Multiplies every chance, particle count and how fast things change (0–2). |
| `MaxParticles` | `150` | Most particles of one kind on screen. |
| `ShowDuringFestivals` | `false` | Also show particles and map changes during festivals. |
| `DebugLogging` | `false` | Show each weather decision in the SMAPI console. |

### Console commands

Type these in the SMAPI console while a save is loaded:

- `gs_status`: the date, today's and tomorrow's transition intensity, tomorrow's forecast, and what the mod changed.
- `gs_preview <season> <day>` (for example `gs_preview fall 26`): preview another date's particles and map change
  without changing the date. `gs_preview off` stops it.
- `gs_find_lines`: looks over the place you're in for snow that stops in a perfectly straight line along the tile grid
  (while snow is coming or going), marks the spots for 30 seconds and lists their tile positions. `gs_find_lines all`
  checks every outdoor place in the game, including other mods' towns and areas.

SMAPI's own `world_setseason` and `world_setday` commands work too: the map, trees and buildings follow the new
date within a second.

## How it works

The code is in [`GradualSeasons/`](GradualSeasons). The main ideas:

| File | What it does |
|---|---|
| `ModEntry.cs` | Entry point: hooks SMAPI's events, the console commands and the config menu. |
| `TransitionSchedule.cs` | Works out how far into a transition any date is (and reads Seasons of Stardew's months). |
| `WeatherNudger.cs` | Host only: may change tomorrow's forecast, using a chance table seeded from the save and the day. |
| `ParticleLayer.cs` | Draws the falling snow, sleet, leaves and petals. |
| `SeasonTileLayer.cs` | The map change. For every map tile it draws the other season's version of that tile, but only where a smooth noise pattern says that spot has turned. The pattern is computed per pixel across the whole map, so the patches have natural edges that don't follow the tile grid, and every map layer turns together. Trees and small things drawn on the map (whole pieces of tile sheet art placed as they are) change bit by bit in leaf-sized clumps instead, timed by where the patches are. |
| `VanillaArt.cs` | Reads the game's own images straight from its Content folder and compares them with the images the game is actually using, to find art that another mod changed for the current season only. That art is kept until day 1 instead of being painted over (see below). |
| `GroundLayer.cs` | Fallen leaves, fallen petals and summer wildflowers. |
| `SnowPaths.cs` | Worn paths in the snow: every footprint wears down a grid of 4-pixel cells a little, which fades each night (a lot after fresh snow) and is saved with the game. Worn snow is drawn a whole shade or two darker along the game's own snow colours (white snow turns the light cyan of its snowy paths), with a scattered-pixel edge, only where the ground is snow (not on floors, tilled soil or where a building is drawn). They're drawn right on the ground, under fallen leaves and footprints. |
| `FootprintLayer.cs` | Footprints in the snow: follows everyone walking in the current place, drops a print every few steps where the ground looks snowy (the same patches as the map change), and fades them. |
| `TextureBlender.cs` | Blends tree and building textures toward the next season in leaf-sized clumps (in memory, through SMAPI's content API). |
| `RoofSnow.cs` | Snow on farm building roofs, using the game's paint masks to find exactly which pixels are roof. |
| `SpriteFactory.cs` | The mod's own pixel art (particles, flowers) as text grids, plus loading the PNGs. |
| `IGenericModConfigMenuApi.cs` | The optional Generic Mod Config Menu API. |

**Keeping other mods' art intact.** Some mods only change the current season's tile sheets. When the mod blends
in the next season's sheet, that sheet doesn't have their art yet. `VanillaArt.cs` finds that art in four steps:

1. **Pixels a mod changed this season but not in the other season.** Each season's sheet is compared with the
   game's own copy.
2. **Tiles a mod redrew.** A recolour gives every pixel of one of the game's colours the same new colour, whatever
   its palette. Redrawn art doesn't follow the game's art at all. So each 16×16 tile is checked for whether it is
   still "a colour swap of the game's tile". This works even when a recolour has changed every season's sheet. A
   tile only counts if no other season's version of it is redrawn too, so a recolour painted by hand (with its
   own shading in every season) isn't mistaken for one.
3. **Tiles drawn unlike the other season.** When another mod changes the other season's sheet too (like Elle's
   Town Buildings, which only changes the current season, with Elle's Seasonal Vanilla Buildings' snowy winter
   town), the other season can't vouch for redrawn art. So a redrawn tile is also kept when the other season's
   version of it is a different drawing (by more than the game's own two versions differ, leaving out snow and
   ice), and the redrawn tiles next to a kept one join it, like a roof edge that's all snow in the other season.
4. **Holes.** Tiles closed in by kept tiles (like a flat snowy part of a redrawn roof) are kept too, so the game's
   own version of a building never shows through it.

Snow and ice that mods add to the winter sheets for good (like Elle's frozen fountain) are recognised and still
melt gradually; a redrawn building's own snow stays until day 1, since under it the other season has another
drawing.

## Building from source

You need:

- Stardew Valley 1.6 with [SMAPI](https://smapi.io) installed.
- The [.NET 6 SDK](https://dotnet.microsoft.com/download/dotnet/6.0) (newer SDKs work too; the project targets
  .NET 6 like the game).

Then, in this folder:

```
dotnet build
```

The build uses [Pathoschild.Stardew.ModBuildConfig](https://www.nuget.org/packages/Pathoschild.Stardew.ModBuildConfig),
which finds your game folder, references the game's DLLs and copies the finished mod into your `Mods` folder.
`dotnet build -c Release` also makes a ready-to-share zip in a `release` folder here.

If your game isn't in a standard Steam or GOG folder, set its path in `GradualSeasons/GradualSeasons.csproj`
(the `<GamePath>` property), or see
[ModBuildConfig's docs](https://github.com/Pathoschild/SMAPI/blob/develop/docs/technical/mod-package.md) for other
ways.

The mod's own pixel art lives in `GradualSeasons/SpriteFactory.cs` as text grids.
`python tools/generate_sprites.py` turns those grids into `GradualSeasons/assets/*.png` and
`preview/particles_preview.png` (it needs Pillow: `python -m pip install pillow`).

### Tests

```
dotnet build tools/harness/Harness.csproj -c Release
```

Then run the `Harness` program it builds (in `tools/harness/bin/Release/net6.0/`). It should end with every
check passed (like `339/339 checks passed`; the number grows as checks are added). If your game isn't at `E:\steam\steamapps\common\Stardew Valley`, add
`-p:GamePath="<your game folder>"` to the build. `gsdump` and `gsplaytool` are small SMAPI mods for testing in the
game; build them the same way and copy them into `Mods` only while testing.

### Project layout

```
GradualSeasons.sln               solution (open in Visual Studio or Rider, or just use dotnet build)
GradualSeasons/                  the mod
├── GradualSeasons.csproj
├── manifest.json                SMAPI manifest
├── *.cs                         the code (see "How it works")
└── assets/                      particles.png, ground.png
tools/generate_sprites.py        rebuilds the PNGs from SpriteFactory.cs
tools/harness/                   checks on the mod's own code, no game needed
tools/gsdump/                    test helper mod: sleeps a save copy to set dates, takes pictures, runs gs_find_lines
tools/gsplaytool/                test helper mod: keys to change the date, weather and time, and a god mode
preview/particles_preview.png    enlarged preview of the sprites
docs/images/                     screenshots for this page
CHANGELOG.md                     what changed in each version
```

## Bug reports and ideas

Please report bugs on the [Nexus page](https://www.nexusmods.com/stardewvalley/mods/55595) (Posts or Bugs tab),
or open an issue here. A screenshot and your SMAPI log ([smapi.io/log](https://smapi.io/log)) help a lot. If you
spot a mod that doesn't play nicely with this one, tell me which one!

Pull requests are welcome too.

## License and credits

The code is released under the [MIT License](LICENSE).

- Stardew Valley is by ConcernedApe. The snowy ground, roofs and other seasonal tiles you see during a transition
  are the game's own art (or your installed mods'), read from the game at runtime. None of it is included here.
- [SMAPI](https://smapi.io) and ModBuildConfig are by Pathoschild.
- `IGenericModConfigMenuApi.cs` is the API interface published by
  [Generic Mod Config Menu](https://github.com/spacechase0/StardewValleyMods) (spacechase0), for mods to copy.

---

### A note from me

I'm a novice coder, and I couldn't have made this on my own. I built Gradual Seasons with a lot of help from an AI
(Claude, by Anthropic). I came up with the idea and tested it in my own game, and the AI helped me write, understand
and debug the code. If something in here looks odd, that's probably why! Feel free to open an issue or suggest a
fix, and please be kind. Thanks for playing!
