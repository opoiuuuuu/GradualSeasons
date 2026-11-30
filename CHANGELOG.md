# Changelog

## 1.2.2

- **New:** "Snowfall in early spring" setting (`EnableSpringSnowfall`, on by default). Turn it off and no snow falls
  in spring (no light flurries and no cold snaps turning rain into a snow day), while the last of winter's snow on the
  ground still melts away gradually.
- **Fixed:** With SDV-Radiance's SheetUpscale option on, the season patches (and the worn paths in the snow) no longer
  show as broken or missing squares of tiles until Radiance is turned off and on again (F7).

## 1.2.1

- **New:** Worn paths in the snow. The ways you, other players, villagers, pets and farm animals keep walking wear
  into trodden paths, in the light blue of the game's own snowy paths, with boot dents where they're busiest, while
  places nobody walks keep their fresh snow. Paths build up over the days, fade a little each night and mostly
  disappear under fresh snow, and the host's are kept in the save. They form in the place you're in. Turn them off
  with "Worn paths in the snow" (`EnableSnowPaths`).
- **New:** "Buildings, cliffs and map trees" setting (`EnableMapBuildingsAndTrees`, on by default). Turn it off so
  only the ground changes gradually, while the town's buildings and roofs, cliffs, fences and the big trees drawn on
  the map switch on day 1 like in the plain game. Use it with Dynamic Shader's 3D Perspective, which can't show the
  changes on those.
- **Fixed:** The edges of the season patches no longer run as long, nearly straight lines in some places (like down
  the middle of the grass bed by the town square in late spring, where the spring and summer grass met in a line):
  every edge now wanders like real grass and snow.
- **Fixed:** Buildings from a retexture that only changes the current season (like Elle's Town Buildings) no longer
  show another building through them near the end of a season when another mod changes the next season's look too
  (like the snowy winter town of Elle's Seasonal Vanilla Buildings, or a second building retexture). They keep their
  look until the season changes, while the ground around them still changes gradually.
- **Fixed:** In late winter, the snowy look of those retextured buildings no longer melts away into the plain game's
  spring buildings: it changes on day 1 with the rest of the building. Snow that mods add to the game's own buildings
  (like Elle's Seasonal Vanilla Buildings') still melts gradually.
- **Fixed:** Decorations drawn into the maps that are a different thing each season (like the flower bed by the town
  square, which holds pumpkins and hay bales in fall and a decorated tree in winter, or the crops in the town's garden
  plots) now switch as a whole on the first day of the season, like in the plain game, while the ground around them
  still changes gradually. Before, the next season's decoration arrived half at a time.
- **Fixed:** With Elle's Town Buildings and Elle's Seasonal Vanilla Buildings together, the frozen town fountain no
  longer thaws into square blocks of ice in late winter.
- **Fixed:** A new game no longer starts with winter's snow lingering on the ground in its first days of spring, or
  with early-spring cold snaps that first spring (there was no winter before it).

## 1.2.0

- **New:** "Less snowy winter" setting (`LessSnowyWinter`, off by default, so winter stays the game's normal all-white
  winter). Turn it on to keep patches of bare ground clear of snow all winter, and choose how much snow covers the rest
  with "Snow cover" (`WinterSnowCover`, 70% by default; lower leaves more bare ground). Choose how the bare ground
  looks with "Bare ground" (`BareGround`): dead grass (`DeadGrass`, the default: dull dry winter grass, fading in from
  autumn orange over the first days of winter), green grass (`GreenGrass`) or the autumn ground (`Autumn`). "Light snow
  on bare ground" (`SnowDusting`, off by default) keeps a light dusting of snow on it. The bare patches shrink on snowy
  days and turn green first when the thaw comes. Roofs, trees, rocks, cliffs and the ice on ponds keep their
  snow, and small things drawn on the map, like rocks and market stalls, keep their winter look as a whole.
- **New:** Footprints in the snow (`EnableFootprints`, on by default). You, other players, villagers, pets and farm
  animals leave footprints wherever the ground is snowy (all winter, and on the snow patches as the snow comes and
  goes). They fade over a few hours, faster while it's snowing, and are gone by the next morning.
- **New:** More settings to turn things on and off (in `config.json` and Generic Mod Config Menu): each season change
  on its own (`EnableSpringToSummer`, `EnableSummerToFall`, `EnableFallToWinter`, `EnableWinterToSpring`), falling
  snow, leaves and petals (`EnableFallingSnow`, `EnableFallingLeaves`, `EnableFallingPetals`), water colour changes
  (`EnableWaterChanges`), fallen leaves and petals (`EnableFallenLeaves`) and summer flowers (`EnableSummerFlowers`).
  Everything is on by default.
- **New:** The weather changes can be turned off by kind: snow in late fall (`WeatherSnowInLateFall`; snow doesn't
  water crops), the thaw and early-spring cold snaps (`WeatherThawAndColdSnaps`), and storms (`WeatherStorms`).
- **New:** "Change the farm" (`EnableFarmChanges`) and "Skip these places" (`SkipLocations`, location names separated
  by commas; `gs_status` shows the name of the place you're in).
- **New:** A key to hold to hide the changes and compare with the plain game (`HideChangesKey`, not set by default).
- **New:** Different ramp and linger days for one season change, like a longer autumn (`RampDaysByChange` and
  `LingerDaysByChange` in `config.json`, like `{ "FallToWinter": 10 }`).
- **Improved:** Fallen and falling leaves and petals now come from the trees. They gather under and around trees,
  bushes and hedges (including the big trees drawn into the maps), and only a few blow onto open places like the
  beach.
- **Improved:** The seasons now change in soft, whole patches: no thin white strips of snow between bare patches or
  stray flecks, at any point of a season change. The snow along each patch's edge gets a pale blue outline like the
  game's own snow.
- **Improved:** Trees and small things drawn into the maps (like the big trees in town, bushes, market stalls, signs
  and rocks) now change bit by bit all over, in small leaf-sized clumps like the game's own trees, instead of a patch
  edge cutting straight through them (half snowy, half autumn). The ground around them still changes in patches, and
  cliffs, banks, walls, fences and buildings change with it (`ChangeObjectsBitByBit`, on by default).
- **Fixed:** Falling snow, leaves and petals are now lit like the rest of the world, so rain, storms and night darken
  them too. They no longer stay bright in a storm.
- **Fixed:** Hard square edges on paths and ground (like at the Bus Stop) with tile sheet mods whose seasons differ
  by only a shade.
- **Fixed:** Ponds, rivers and lakes no longer change inside a hard-edged rim. The water itself still changes colour
  all at once, but the banks around it now change in the same soft patches as the ground beside them.
- **Fixed:** The town fountain no longer shows square blocks of water while it freezes over in late fall (or thaws in
  early spring).
- **Fixed:** Paved squares and stone paths no longer change in stain-like patches when a mod makes the paving look very
  different between seasons (like a town square that's much lighter in winter). The paving changes evenly, while snow
  and grass on it still come and go in patches.

## 1.1.1

- **Fixed:** With Way Back Pelican Town (and other retextures that redraw buildings for the current season only),
  buildings, fences and trees no longer turn half into the plain game's look during a transition, especially with
  a recolour installed. They now keep their look until the season changes, while the ground around them still
  changes gradually.
- **Fixed:** Small bits of the game's own roofs no longer show through snowy roofs from those retextures.

## 1.1.0

- **New:** Works with Seasons of Stardew (detected automatically). Seasons now blend at the end of the third month,
  and snow days are only added in winter.
- **New:** Works with expansion mods like SVE, Ridgeside Village, Sunberry Village and East Scarp. Their maps
  change gradually too.
- **New:** Art another mod shows only in the current season (like a seasonal special order board) is no longer
  painted over.
- **Improved:** Stone paths and town squares no longer melt as squares.
- **Improved:** Snow drifts against trees, fences and cliffs now melt in soft patches.
- **Improved:** Snow and ice from mods like Elle's Seasonal Vanilla Buildings and SVE now melt gradually too.
- **Improved:** Buildings another mod already makes snowy don't get extra roof snow.
- **Improved:** Falling snow, leaves and petals follow each area's own weather.
- **Fixed:** Straight edges where another mod edits a map (like Beach Minecart).
- **Fixed:** Thin dark lines on sand and dirt.
- **Fixed:** Flowers and grass growing on beach sand and paths.
- **Fixed:** White squares on the town fountain with Elle's Seasonal Vanilla Buildings.
- **Fixed:** Another mod's old art sometimes showing for the rest of the day after it changed.
- **Fixed:** Parts of the change missing from whole-map screenshots of big maps.

## 1.0.0

- First release.
