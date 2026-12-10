# Changelog

## 1.2.4

- **Fixed:** With Vibrant Pastoral Recolor and Stardew Valley Expanded, the edges of SVE's fountain square in town
  (and the other grass edges of the town's paving) no longer stay snowy in tile-shaped squares while the snow around
  them melts in late winter, or turns up early in early winter (thanks rlathdy!). Vibrant Pastoral redraws Harvey's
  clinic for winter only, and Gradual Seasons keeps a building redrawn like that as it is until the season changes, so
  its two drawings never mix in patches. It also kept the snowy paving-edge tiles that sit right under the clinic in
  the tile sheet, as if they were part of it. Now a redrawn building only takes along tiles that its drawing carries
  on into, or that the mod doesn't paint for every season itself.
- **Fixed:** On Fall 1, a thin strip of a summer beach towel no longer lingers on the sand north of the pier (thanks
  3572!). The towels are drawn into the beach's summer ground, and the season patches cut them like any other art, so
  the end of one stayed behind the next season. Decorations drawn on the ground in one season only, like the towels
  (and the bunting in the Cindersap Forest), now come and go whole on day 1 with the map's own art, while the sand or
  grass around them still changes gradually. Gradual Seasons finds them by itself on any map, including other mods'
  maps and recolours: pixels that change in a way seldom seen elsewhere on that map's ground, to colours the ground
  doesn't have, in a solid shape. Grass tufts and pebbles drawn differently each season still change in patches.
- **Fixed:** If config.json can't be read (like after a typo while editing it), a copy is now kept as
  config.json.broken. Gradual Seasons uses the default settings until the file is fixed, and saving the settings
  later (from the settings menu, or by answering the first-spring question in a new game) used to write a new file
  over it, so your own settings were lost.
- **Fixed:** When a mod changes the size of a map in a save that already has paths worn into its snow (like adding
  Stardew Valley Expanded, whose town is bigger), those paths now start over. They used to stay as they were, lying
  across the new layout, and the new part of the map never got any paths while you kept walking the old ones.

## 1.2.3

- **New:** `gs_find_lines` console command. Type it in the SMAPI console while snow is coming or going, and it looks
  over the whole place you're in for snow that stops in a perfectly straight line along the map's tile grid: lines
  (marked in red) and squares (marked in yellow) for 30 seconds, with their tile positions listed in the console.
  Handy for reporting a spot that looks wrong. `gs_find_lines all` checks every outdoor place in the game, including
  other mods' towns and areas. It works a little each frame, so the game keeps running while it looks. You can also set a key for it under
  Controls in Generic Mod Config Menu ("Check for straight snow lines", `FindLinesKey`): it says what it found on
  screen, and saves a report to paste into a bug report (`line-report.txt` in the mod's folder, also copied to the
  clipboard).
- **Improved:** Arriving somewhere is much smoother. While the screen is still dark after a warp, the changes on screen
  are prepared a little each frame and shown once they're ready, so the fade-in never stalls on one long frame (in a
  130-mod pack the worst first frame went from about 220 ms to 80 ms, and most from about 57 ms to 14 ms). The work each place needs for the day (reading the tile sheets of
  each season, finding which art other mods changed, finding the small things drawn on the map) is now done while the
  day loads, for the farm, the town and the places around them, instead of the first time you walk in. Going back to a
  place you just left shows its changes at once instead of working them all out again. The tiles just off screen are
  prepared a little each frame, so walking into a new part of the map no longer prepares a whole strip of tiles at
  once. Preparing a tile is about twice as fast, and when another mod reloads one tile sheet (Content Patcher does
  this as you move around) only that sheet is read again, not all of them. On days when no leaves or petals fall,
  arriving somewhere no longer scans the place for trees (it took up to about 25 ms the first time in town).
- **Improved:** Less work every frame, so walking around stays smoother, most of all at high refresh rates. New tiles
  are sent to the graphics card without making the game wait for the graphics card to finish everything else first
  (the game's own way of sending them waits every time; it's only used if a quick test at start-up shows the faster
  way works on your system). The changes on the ground are drawn with a few draw calls instead of one for nearly every
  tile, and the worn paths in the snow are worked out a tile at a time instead of pixel by pixel.
- **Improved:** Walking into a new part of the map is smoother, with fewer stutters: the season patches are worked out
  ahead of time on a spare core of your processor, and only the newly changed tiles are sent to your graphics card,
  once a frame (it used to send a whole strip of them for each map layer).
- **New:** A catch-all for recolours and other mods' tile sheets. Gradual Seasons tells water and snow apart by colour,
  tuned to the game's own colours; now it also checks what each pixel is in the other seasons' versions of the same tile
  sheet and in the game's own art, so water a recolour or a mod's own tile sheet paints in other colours still fades evenly
  all at once, and snow a recolour tints still gets its pale blue edge in the thaw.
- **New:** A safety net for straight edges. Wherever a patch would still stop in a straight line exactly on a tile
  edge, next to a tile that could change there but doesn't (for whatever reason, like another mod's art that stays
  until the season changes), the patch now pulls back from the tile edge in a natural wobble of a few pixels, so the
  leftover snow or grass looks like it's lying there instead of cut out along the map's grid. A tile hemmed in on three
  sides pulls back further, and one hemmed in all round keeps the look around it, so there are no tile-shaped holes (like
  on Willy's roof when another mod's snowy roof tiles stay until the season changes). It works across map layers, and on
  flipped or turned tiles from mod maps.
- **New:** "Winter in the first spring" setting (`WinterInFirstSpring`, off by default). A new game starts in spring
  with no winter before it, so its first days have no leftover snow or cold snaps; turn this on to have winter linger
  into year 1's first spring too, like every later spring. A new game asks you on its first morning, once the intro
  is over.
- **Fixed:** The pale blue outline along the snow is no longer drawn across art that looks the same in both seasons,
  like Ridgeside Village's sky over its cliff, where it showed as thin dark lines in winter.
- **Fixed:** In late winter, the melting snow no longer stops in perfectly straight lines along some tile edges (and
  the odd square, like on a cliff top in the Cindersap Forest): the snow's pale blue edge now follows a patch into the
  next tile instead of stopping at the tile edge.
- **Fixed:** With a recolour whose water is greyer in one season (like DaisyNiko's Earthy Recolour's spring water),
  ponds, rivers and lakes no longer change colour in blotchy patches: the water fades evenly all at once, like with the
  game's own water.
- **Fixed:** With a recolour that covers every season but leaves a few tiles as the game's own in one of them (like
  DaisyNiko's Earthy Recolour, which recolours some winter snow and rock but not their spring versions), those tiles now
  change with the season like the rest, so a map like the Mountain no longer waits for day 1 instead of changing
  gradually. Water on another mod's art that's held until the season changes also fades evenly with the pond, so a lake
  never shows square blocks.
- **Fixed:** Stone paths and roads no longer show blocky, tile-shaped patches while the seasons change: the tire
  tracks on the Backwoods road now change along with the rest of the road, and stepping stones (like in front of the
  Saloon and Marnie's ranch) change with the ground they lie on instead of as squares. They still clear of snow a
  little later, like paths. Where a path meets a bridge or a paved square, each pixel now changes with what it belongs
  to, the paving or the ground around it, so the ends of bridges no longer change as square blocks and paved squares
  no longer show a straight line along their edges.
- **Fixed:** With Stardew Valley Expanded, the town's roofs (Harvey's clinic, Pierre's, the Saloon, the houses) no
  longer show red squares and leftover autumn leaves on the snow in late fall: SVE paints fallen leaves on its autumn
  roofs, which Gradual Seasons mistook for another mod's art for that season only and kept, tile by tile. Small
  details spread over a roof now change with the season like the rest of it.
- **Fixed:** Snow on the basic Coop, Big Coop, Barn and Big Barn now covers their whole roof. They borrow the upgraded
  building's roof outline, which doesn't quite fit: the snow ended in a straight line across the Coop's roof and
  spilled onto its pen, and missed the bottom of the barns' roofs.
- **Fixed:** A "Broke loop while loading" warning in the SMAPI log for buildings with their own paint mask (like SVE's
  Premium Coop).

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
