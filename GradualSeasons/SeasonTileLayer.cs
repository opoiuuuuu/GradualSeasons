using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using xTile;
using xTile.Layers;
using xTile.ObjectModel;
using xTile.Tiles;

namespace GradualSeasons
{
    /// <summary>Which other season's map tiles to show, and how much.</summary>
    internal readonly struct SeasonTileTarget
    {
        /// <summary>Nothing to show.</summary>
        public static readonly SeasonTileTarget None = default;

        /// <summary>Whether anything is shown.</summary>
        public bool Active { get; }

        /// <summary>The season whose tiles are shown on top of the current map.</summary>
        public Season OverlaySeason { get; }

        /// <summary>Whether this is the end of a season (the next season's tiles appear) rather than the start (the previous season's tiles fade).</summary>
        public bool Ramp { get; }

        /// <summary>How much of the map has turned to the next season, from 0 to 1. The same spots turn first, across the season change.</summary>
        public float NextShare { get; }

        /// <summary>How much later (positive) or earlier (negative) stone paths change than the ground around them.</summary>
        public float PathBias { get; }

        /// <summary>Whether to scatter single specks of the overlay (a light dusting of frost or snow).</summary>
        public bool Speckles { get; }

        /// <summary>How much of the map shows the overlay season, from 0 to 1.</summary>
        public float OverlayShare => this.Ramp ? this.NextShare : 1f - this.NextShare;

        /// <summary>The share of the ground kept clear of snow all winter (the spots that would get snow last; see <see cref="ModConfig.WinterSnowCover"/>), or 0 for none. Where the overlay is snow, those spots never show it; where it's another season over the winter map, they always do.</summary>
        public float BareShare { get; }

        /// <summary>Whether only the ground layers show the overlay (the bare patches in the middle of winter: roofs, trees and cliffs keep their snow).</summary>
        public bool GroundOnly { get; }

        /// <summary>Whether the next season starts from the other end of the patch pattern: in the thaw with bare winter patches, spring starts at the bare patches (the spots that never got snow) and the last snow is where it fell first, instead of the snow ending up as thin bands between spring's patches and the bare ones.</summary>
        public bool FromHighEnd { get; }

        /// <summary>Whether ponds, rivers and the sea change colour (see <see cref="ModConfig.EnableWaterChanges"/>); if not, the water keeps this season's colour and only its banks change.</summary>
        public bool WaterChanges { get; }

        /// <summary>How far the autumn ground showing over the winter map has faded to dry winter grass, from 0 (the game's autumn colours) to 1 (see <see cref="ModConfig.BareGround"/>).</summary>
        public float DryGrass { get; }

        /// <summary>The season whose ground the bare winter patches show (fall, or spring for green grass; see <see cref="ModConfig.BareGround"/>).</summary>
        public Season BareSeason { get; }

        /// <summary>Whether the bare winter patches show green grass, a little muted for winter.</summary>
        public bool GreenGrass { get; }

        /// <summary>Whether the bare winter patches keep a light dusting of snow (see <see cref="ModConfig.SnowDusting"/>).</summary>
        public bool Dusting { get; }

        /// <summary>Whether <see cref="DryGrass"/> only applies to the bare patches (in the thaw, where the overlay is spring's ground, not the autumn ground).</summary>
        public bool DryGrassBareOnly => this.OverlaySeason != Season.Fall;

        /// <summary>Whether small things drawn on the map (trees, bushes, stalls, signs, rocks) change bit by bit all over in leaf-sized clumps (see <see cref="ModConfig.ChangeObjectsBitByBit"/>), instead of a patch edge cutting through them.</summary>
        public bool ObjectClumps { get; }

        /// <summary>Whether the things standing on the map (on its Buildings, Front and AlwaysFront layers: buildings and roofs, cliffs, fences, map trees, signs, stalls) change too, rather than only the ground (see <see cref="ModConfig.EnableMapBuildingsAndTrees"/>).</summary>
        public bool StandingChanges { get; }

        /// <summary>Construct an instance.</summary>
        public SeasonTileTarget(Season overlaySeason, bool ramp, float nextShare, float pathBias, bool speckles, float bareShare = 0f, bool groundOnly = false, bool fromHighEnd = false, bool waterChanges = true, float dryGrass = 0f, bool greenGrass = false, bool dusting = false, bool objectClumps = false, bool standingChanges = true)
        {
            this.StandingChanges = standingChanges;
            this.ObjectClumps = objectClumps && !groundOnly;
            this.DryGrass = dryGrass;
            this.GreenGrass = greenGrass && bareShare > 0f;
            this.BareSeason = this.GreenGrass ? Season.Spring : overlaySeason;
            this.Dusting = dusting && bareShare > 0f;
            this.Active = true;
            this.OverlaySeason = overlaySeason;
            this.Ramp = ramp;
            this.NextShare = nextShare;
            this.PathBias = pathBias;
            this.Speckles = speckles;
            this.BareShare = bareShare;
            this.GroundOnly = groundOnly;
            this.FromHighEnd = fromHighEnd;
            this.WaterChanges = waterChanges;
        }
    }

    /// <summary>The part of the game's world drawing that's running for the current screen.</summary>
    internal enum WorldDrawStep
    {
        /// <summary>Not drawing the world, or there's nothing to show.</summary>
        None,

        /// <summary>The ground layers (Back, Back2...). The game sorts these by texture and starts a new batch for each one.</summary>
        Background,

        /// <summary>The Buildings layers, drawn in order.</summary>
        Buildings,

        /// <summary>The sorted world, including the Front layers (sorted by depth).</summary>
        Sorted,

        /// <summary>The AlwaysFront layers. The game sorts these by texture and starts a new batch for each one.</summary>
        AlwaysFront
    }

    /// <summary>Gradually turns the map into the next season by showing the game's own tiles for that season in natural patches.</summary>
    /// <remarks>
    /// Stardew Valley has a version of every outdoor tile sheet for each season, and swaps them on day 1. During a transition this
    /// draws the other season's version of each map tile right after the game draws that tile's layer, but only where a smooth noise
    /// pattern says that spot has turned. The pattern is worked out per pixel across the whole map and shared by every layer, so the
    /// patches have natural edges that don't follow the tile grid, cliffs and banks turn together with the ground around them, and the
    /// same spots keep their new look as the patches grow. Water is the exception: the whole pond or river slowly takes on its next-season
    /// colour together, under the game's moving water. Because these are the game's own tiles, by the end of the season the map looks
    /// almost exactly like the next season's map, so day 1 is a small step instead of a jump. The game's textures aren't changed; this
    /// only draws on top, so it's cosmetic and local.
    /// </remarks>
    internal sealed partial class SeasonTileLayer
    {
        /*********
        ** Fields
        *********/
        /// <summary>The size of one map tile in its tile sheet, in pixels.</summary>
        private const int TileSize = 16;

        /// <summary>The width of a tile's mask, which has a one-pixel border so patch edges can be found.</summary>
        private const int MaskSpan = TileSize + 2;

        /// <summary>The atlas width and height in pixels.</summary>
        private const int AtlasSize = 2048;

        /// <summary>The number of cells in one atlas row.</summary>
        private const int CellsPerRow = AtlasSize / TileSize;

        /// <summary>The number of cells one atlas page can hold.</summary>
        private const int AtlasCapacity = CellsPerRow * CellsPerRow;

        /// <summary>The most atlas pages a screen uses. One page is plenty for a normal view; more are only made when a lot of the map is drawn at once (zoomed far out on a big screen, or the game's whole-map screenshots), so no part of it is left unchanged for lack of room.</summary>
        private const int MaxAtlasPages = 4;

        /// <summary>The most map tiles whose snow is kept in <see cref="SnowTiles"/> before it starts over.</summary>
        private const int MaxSnowTiles = 1024;

        /// <summary>How many places left earlier today keep their built tiles, so going back there shows them at once (see <see cref="ScreenState.StartFor"/>).</summary>
        private const int MaxSavedPlaces = 4;

        /// <summary>How many tiles beyond the screen are built ahead of time (see <see cref="PrepareCells"/>).</summary>
        private const int AheadTiles = 2;

        /// <summary>The most time a frame spends building tiles, after which it stops building the ones off screen ahead of time (see <see cref="PrepareCells"/>). A frame lasts 6.9 ms at 144 Hz.</summary>
        private const double AheadBudgetMs = 1.0;

        /// <summary>The number of cells all atlas pages can hold.</summary>
        private const int TotalAtlasCapacity = AtlasCapacity * MaxAtlasPages;

        /// <summary>The largest total difference across a pixel's colour channels (0 to 1020) for a stone path pixel's change to count as the paving's colour shifting (faded evenly, so there are no stains). A bigger change, like snow, frost or grass covering it, comes and goes in patches like the ground around it. Measured on the game's own paving: between seasons without snow 94-97% of its pixels change by less than this, while snow changes them by 75-400.</summary>
        private const int PavingShiftTolerance = 75;

        /// <summary>A ground tile that's part of a paved area: its colour change fades evenly, and snow comes a little later (see <see cref="FindPavedAreas"/>).</summary>
        internal const byte PavedTile = 2;

        /// <summary>A path tile on its own or in a small group: snow comes a little later, but its colour follows the patches (see <see cref="FindPavedAreas"/>).</summary>
        internal const byte PathTile = 1;

        /// <summary>The fewest touching tiles that make a paved area, whose colour fades evenly (see <see cref="FindPavedAreas"/>). Fewer stone tiles on their own follow the patches like the ground around them.</summary>
        private const int MinPavedArea = 8;

        /// <summary>The longest run of untyped tiles between paving, along a row or a column, that counts as part of the paving (like tire tracks on a road; see <see cref="FindPavedAreas"/>).</summary>
        private const int MaxEnclosedRun = 6;

        /// <summary>How much darker the edge of a patch is drawn, so it reads as lying on top of the ground.</summary>
        private const float EdgeShade = 0.84f;

        /// <summary>The fewest pixels in a row along a tile line where one tile's change stops exactly on the line next to a tile that could change but doesn't, for the change to be held back from it (see <see cref="FindSeams"/>); a patch's own edge crosses a tile line in a pixel or two.</summary>
        private const int MinSeamRun = 5;

        /// <summary>How dark the screen must still be after a warp for the tiles on screen to be built a little each frame, with the changes drawn once they're all ready (see <see cref="PrepareCells"/>).</summary>
        private const float DarkFadeAlpha = 0.5f;

        /// <summary>How long the tiles on screen are built each frame while the screen is dark after a warp, in milliseconds.</summary>
        private const double DarkBuildBudgetMs = 6;

        /// <summary>How solid a pixel must be to hide what the layers under it draw (see <see cref="Border.Covers"/>).</summary>
        private const byte CoverAlpha = 128;

        /// <summary>The least a tile's change is held back from a seam along a tile line, in pixels.</summary>
        private const int MinSeamDepth = 1;

        /// <summary>The most a tile's change is held back from a seam along a tile line, in pixels.</summary>
        private const int MaxSeamDepth = 5;

        /// <summary>How many pixels along a tile line the held-back edge takes to wobble from one depth to the next.</summary>
        private const int SeamWobble = 5;

        /// <summary>How much of the red the pale blue outline keeps along the snow at the edge of a patch of another season over the winter map (see <see cref="ComposeTile"/>).</summary>
        private const float SnowRimRed = 0.80f;

        /// <summary>How much of the green that outline keeps (blue is kept as it is).</summary>
        private const float SnowRimGreen = 0.89f;

        /// <summary>The share of the bare winter ground that keeps snow with a light dusting (see <see cref="ModConfig.SnowDusting"/>).</summary>
        private const float DustingShare = 0.3f;

        /// <summary>How much of its saturation green grass keeps in the bare winter patches (see <see cref="ModConfig.GreenGrass"/>).</summary>
        private const float WinterGreenSaturation = 0.8f;

        /// <summary>How much of its brightness green grass keeps in the bare winter patches.</summary>
        private const float WinterGreenValue = 0.88f;

        /// <summary>The largest total difference across a pixel's colour channels (0 to 1020) for the two seasons to count as looking the same there.</summary>
        private const int SameColorTolerance = 24;

        /// <summary>How far stone paths follow the ground's change when snow comes and goes (they're kept clear, so they stay a bit behind).</summary>
        private const float PathSnowShare = 0.8f;

        /// <summary>The share of a tile's pixels that must look like snow for it to count as snow-covered (see <see cref="IsMostlySnow"/>).</summary>
        private const float MostlySnowShare = 0.35f;

        /// <summary>The share of a tile's pixels that must be another mod's art for this season only (see <see cref="KeptPixels"/>) for the whole tile to stay as it is.</summary>
        internal const float MostlyKeptShare = 0.5f;

        /// <summary>The share of the pixels a tile loses in the other season that must look like snow for it to melt away in patches (see <see cref="TakesAwaySnow"/>).</summary>
        private const float MeltingSnowShare = 0.5f;

        /// <summary>The share of a map's seasonal ground tiles that must be mostly another mod's art for this season only for the whole map to wait for day 1 (like a recolour that only covers the current season: changing the rest of the ground around it would look patchy).</summary>
        private const float MapKeptShare = 0.05f;

        /// <summary>How far above a Front tile its overlay is sorted, so it's drawn right on top of that tile and nothing else.</summary>
        private const float FrontDepthOffset = 0.000001f;

        /// <summary>Converts a share of the map (0 to 1) into a noise threshold, so a share of 0.3 covers about 30% of it.</summary>
        private static readonly QuantileTable FieldQuantiles = new(PatchField.Sample(0x5EA5u));

        /// <summary>Encapsulates monitoring and logging.</summary>
        private readonly IMonitor Monitor;

        /// <summary>The tiles each map uses as walkable ground on its ground layer (see <see cref="IsGroundTile"/>).</summary>
        private readonly ConditionalWeakTable<Map, HashSet<(TileSheet Sheet, int Index)>> GroundTiles = new();

        /// <summary>The size of the group of touching Buildings-layer tiles each tile of a map belongs to (see <see cref="IsSmallObject"/>).</summary>
        private readonly ConditionalWeakTable<Map, int[]> ObjectSizes = new();

        /// <summary>The most touching Buildings-layer tiles that still count as a small object drawn on the map, like a rock, a stall or a sign (see <see cref="IsSmallObject"/>).</summary>
        private const int SmallObjectTiles = 40;

        /// <summary>The most tiles a small object that changes on its own can reach across or up (see <see cref="TryGetWholeObject"/>), so long fences and walls still change in patches like the ground beside them.</summary>
        private const int MaxObjectSpan = 8;

        /// <summary>How many pixels must touch across a tile's edge for the art to carry on into the next tile (see <see cref="IsWholePiece"/> and <see cref="FindObjects"/>).</summary>
        private const int ArtCarriesOn = 3;

        /// <summary>How much of a season change a small object drawn on the map takes to change, from its first leaf-sized clump to its last, as a share of the map's change (see <see cref="ComposeTile"/>). It's centred on when the patches reach the object's middle.</summary>
        private const float ObjectClumpSpread = 0.4f;

        /// <summary>Mixed into a location's seed for the order of the clumps on small objects drawn on the map.</summary>
        private const uint ObjectClumpSeed = 0x0BCE5u;

        /// <summary>The most of a piece's outline its art can carry on past in its tile sheet, in pixels touching across the edge as a share of the outline, for it to still count as a whole piece of art (see <see cref="IsWholePiece"/>). A map may swap a corner of one tree for a piece of the tree next to it.</summary>
        private const float MaxArtCarriedShare = 0.06f;

        /// <summary>The most of a whole piece's outline whose art can run into pieces cut from bigger art next to it on the map, in pixels touching across the edge as a share of the outline, for it to still count as an object (like a tree whose trunk meets a cliff, but not trunks along the edge of a forest's canopy; see <see cref="FindObjects"/>).</summary>
        private const float MaxOutlineAttachedShare = 0.15f;

        /// <summary>The fewest tiles a whole piece of art needs to still count as an object where its art runs into a piece cut from bigger art next to it on the map, like a tree whose trunk meets a cliff (a smaller piece there is more likely part of that, like a tuft at the edge of a forest's canopy; see <see cref="FindObjects"/>).</summary>
        private const int MinAttachedObjectTiles = 4;

        /// <summary>How thick snow lying on top of an object can be, in pixels, for it to count as part of the object rather than the ground behind it (see <see cref="SortObjectPixels"/>).</summary>
        private const int SnowCapDepth = 3;

        /// <summary>How much of a map tile's art must not follow a colour swap between two of spring, summer and fall for the tile to count as drawn differently in them (see <see cref="IsDrawnDifferently"/>). A tree's leaves in each season are the same drawing in other colours.</summary>
        private const float DrawnDifferentlyShare = 0.3f;

        /// <summary>The share of a small object's tiles that must be drawn differently in spring, summer and fall for it to count as a different thing in each season, which switches as a whole on the first day of the season (see <see cref="ObjectGroup.SwapsWhole"/>). In tests the town's flower bed decoration and seasonal stall scored 71-100%, and trees at most 58% (flowers at their foot change, their leaves don't).</summary>
        private const float SwapTileShare = 0.7f;

        /// <summary>How seldom a pixel's change of colour between the two seasons must be seen on a map's ground, against how often each of its two colours is, for it to be part of a decoration drawn in one season only (see <see cref="FindGroundDecorations"/>). The ground's own changes of colour (sand to sand, grass to grass) are seen far more often.</summary>
        private const float RareChangeShare = 0.05f;

        /// <summary>How far a decoration's colours must be from all of the main colours of the map's ground in its season (the most red, green or blue differs), for it to count (see <see cref="FindGroundDecorations"/>). Grass tufts drawn differently each season are made of the ground's own greens and browns; a towel's blues and reds aren't.</summary>
        private const int ForeignColourDistance = 24;

        /// <summary>The share of a map's ground pixels that its main colours in a season make up (see <see cref="FindGroundDecorations"/>).</summary>
        private const float MainGroundColourShare = 0.95f;

        /// <summary>The fewest pixels a decoration drawn on a ground tile in one season only must have inside it (pixels whose four next pixels are part of it too) to count: a solid shape like a towel, not the specks and thin strokes of a ground texture (see <see cref="FindGroundDecorations"/>). In tests the beach towels had 94-119 and the forest's bunting 29-45, while grass had at most 5.</summary>
        private const int DecorationCore = 16;

        /// <summary>The ground tiles of each map with a decoration drawn in one season only, for the day and season they were found for (see <see cref="GetGroundDecorations"/>).</summary>
        private readonly ConditionalWeakTable<Map, GroundDecorations> GroundDecorationsByMap = new();

        /// <summary>The things drawn on each map over the ground, for the day and seasons they were found for (see <see cref="TryGetWholeObject"/>).</summary>
        private readonly ConditionalWeakTable<Map, MapObjects> MapObjectsByMap = new();

        /// <summary>The distinct visible colours of each ground tile, by tile sheet asset name and tile index (found once per day; see <see cref="GetGroundColours"/>).</summary>
        private readonly Dictionary<(string Path, int Index), Color[]> TileColours = new();

        /// <summary>The colour changes that belong to each map's paving, for the day and season they were found for (see <see cref="GetPavingColours"/>).</summary>
        private readonly ConditionalWeakTable<Map, PavingColours> PavingColoursByMap = new();

        /// <summary>The other season's tile sheets, by asset name (pixels are read once, then reused).</summary>
        private readonly Dictionary<string, SheetData?> Sheets = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The pixels of each tile sheet that another mod changed for this season only, by this season's and the other season's asset names (found once per day).</summary>
        private readonly Dictionary<string, KeptPixels?> Kept = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Which pixels of each tile sheet are water and winter snow (see <see cref="GetPixelKinds"/>), by tile sheet path.</summary>
        private readonly Dictionary<string, PixelKinds> Kinds = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Whether each location's map waits for day 1 today (see <see cref="MapKeptShare"/>), by location name.</summary>
        private readonly Dictionary<string, bool> WaitingMaps = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The state for each split-screen player.</summary>
        private readonly PerScreen<ScreenState> Screens = new(() => new ScreenState());


        /// <summary>Which pixels of recently asked map tiles show light snow on the ground (see <see cref="GetSnowTile"/>), and what they were worked out for.</summary>
        private readonly Dictionary<(int X, int Y), SnowTile> SnowTiles = new();
        private object? SnowTilesFor;

        /// <summary>Which pixels of a map tile show light snow on the ground, and their colours (see <see cref="TryGetSnowyGround"/>).</summary>
        private sealed class SnowTile
        {
            public readonly bool[] Snowy = new bool[TileSize * TileSize];
            public readonly Color[] Colors = new Color[TileSize * TileSize];
        }

        /// <summary>The handler added to each map layer's <c>AfterDraw</c> event.</summary>
        private readonly LayerEventHandler AfterDrawHandler;

        /// <summary>Incremented to make every screen reset on its next frame.</summary>
        private int Generation;

        /// <summary>The date the cached tile sheet pixels were read on.</summary>
        private int SheetsDateKey = -1;

        /// <summary>Whether a drawing error was already logged today (so a broken frame doesn't flood the log).</summary>
        private bool LoggedError;

        /// <summary>Whether the game's sprite batch couldn't be restarted for the texture-sorted layers, so those overlays are skipped.</summary>
        private bool CantRestartBatch;


        /*********
        ** Public methods
        *********/
        /// <summary>Construct an instance.</summary>
        /// <param name="monitor">Encapsulates monitoring and logging.</param>
        public SeasonTileLayer(IMonitor monitor)
        {
            this.Monitor = monitor;
            this.AfterDrawHandler = this.OnLayerAfterDraw;
        }

        /// <summary>Reset every screen and forget all cached pixels (e.g. when returning to the title screen).</summary>
        public void ResetAll()
        {
            this.Generation++;
            this.ClearSheets();
            VanillaArt.ClearCache();
            this.SheetsDateKey = -1;
        }

        /// <summary>Forget the tile sheets another mod just changed, so the overlay is rebuilt from their new art. Call this from <c>Content.AssetsInvalidated</c>.</summary>
        /// <param name="names">The asset names that were reloaded.</param>
        /// <remarks>
        /// For example, Content Patcher moves a <c>{{season}}</c> edit to the new season's tile sheet as the day starts, and some
        /// edits change with the time of day or the weather. The pixels read earlier would no longer match the map.
        /// </remarks>
        public void OnAssetsInvalidated(IEnumerable<IAssetName> names)
        {
            if (this.Sheets.Count == 0)
                return;

            // forget only the tile sheets another mod reloaded and what was worked out from them (mods like Content Patcher
            // reload some tile sheets every time you go somewhere, and forgetting every sheet then made the next place stutter)
            List<string> changed = new();
            foreach (IAssetName name in names)
            {
                foreach (string key in this.Sheets.Keys)
                {
                    if (name.IsEquivalentTo(key))
                        changed.Add(key);
                }
            }
            if (changed.Count == 0)
                return;

            foreach (string path in changed)
            {
                this.Sheets.Remove(path);
                foreach (string key in new List<string>(this.Kept.Keys))
                {
                    // (every season's version counts: the decision also reads the two remaining seasons)
                    if (key.Split('|').SelectMany(SeasonsOf).Any(seasonal => string.Equals(seasonal, path, StringComparison.OrdinalIgnoreCase)))
                        this.Kept.Remove(key);
                }
                foreach (string key in new List<string>(this.Kinds.Keys))
                {
                    if (SeasonsOf(key).Any(seasonal => string.Equals(seasonal, path, StringComparison.OrdinalIgnoreCase)))
                        this.Kinds.Remove(key);
                }
                foreach ((string Path, int Index) key in new List<(string Path, int Index)>(this.TileColours.Keys))
                {
                    if (string.Equals(key.Path, path, StringComparison.OrdinalIgnoreCase))
                        this.TileColours.Remove(key);
                }
            }
            this.WaitingMaps.Clear(); // (quick to work out again from the sheets still read)

            // the tiles built from them are made again: on every screen if the place it shows uses one (any of the four seasons'
            // versions), otherwise only for the places left earlier whose tiles were kept
            bool shown = false;
            foreach (ScreenState state in this.Screens.GetActiveValues().Select(pair => pair.Value))
                shown |= state.UsesAnySheet(changed);
            if (shown)
                this.Generation++;
            else
            {
                foreach (ScreenState state in this.Screens.GetActiveValues().Select(pair => pair.Value))
                    state.ForgetSavedUsing(changed);
            }
        }

        /// <summary>Allow the next drawing error to be logged (called each morning).</summary>
        public void ResetErrorLog()
        {
            this.LoggedError = false;
        }

        /// <summary>Work out which season's tiles to show and how much.</summary>
        /// <param name="info">The transition state to show.</param>
        /// <param name="config">The mod settings.</param>
        /// <param name="weather">The vanilla weather right now.</param>
        public static SeasonTileTarget ComputeTarget(in TransitionInfo info, ModConfig config, in VanillaWeather weather)
        {
            // the patches of bare ground kept clear of snow all winter, if the player wants a less snowy winter
            float bare = GetWinterBareShare(config, weather);

            // how the bare ground looks: where the game's autumn ground shows over the winter map, it fades to dry winter grass over
            // the first days of winter (bright orange grass looks out of place next to snow); or it's the game's green spring grass,
            // a little muted; or it keeps the autumn look. It can also keep a light dusting of snow
            bool green = config.BareGround == ModConfig.GreenGrass;
            float dryGrass = bare > 0f && info.Season == Season.Winter && config.BareGround == ModConfig.DeadGrass ? GetDryGrassShare(info) : 0f;
            bool dusting = config.SnowDusting;

            if (!info.IsActive || config.Strength <= 0f)
            {
                // in the middle of winter only those patches show, as the game's own late-fall ground or spring grass (not roofs,
                // trees or cliffs)
                return bare > 0f && info.Season == Season.Winter
                    ? new SeasonTileTarget(green ? Season.Spring : Season.Fall, ramp: false, nextShare: 1f, pathBias: 0f, speckles: false, bareShare: bare, groundOnly: true, dryGrass: green ? 0f : dryGrass, greenGrass: green, dusting: dusting, standingChanges: config.EnableMapBuildingsAndTrees)
                    : SeasonTileTarget.None;
            }

            // how far the map has turned (rises through the whole window, so there's no jump on day 1)
            bool ramp = info.Phase == TransitionPhase.Ramp;
            float next = TransitionSchedule.GetBlendShare(info, config);
            float nextShare = ramp
                ? next * config.Strength
                : 1f - (1f - next) * config.Strength;

            // snow lies thicker after a snow day and melts a bit in the rain
            bool snowArriving = ramp && info.ToSeason == Season.Winter;
            bool snowLeaving = !ramp && info.FromSeason == Season.Winter;
            if (snowArriving)
            {
                if (weather.Snowing)
                    nextShare += 0.08f;
                else if (weather.Raining)
                    nextShare -= 0.05f;
            }
            else if (snowLeaving)
            {
                if (weather.Raining)
                    nextShare += 0.05f;
                else if (weather.Snowing)
                    nextShare -= 0.08f;
            }
            nextShare = Math.Clamp(nextShare, 0f, 1f);

            Season overlay = ramp ? info.ToSeason : info.FromSeason;
            float overlayShare = ramp ? nextShare : 1f - nextShare;

            // the bare winter patches matter whenever snow is involved: they never get snow (late fall and early spring), and
            // they show the other season over the winter map (early and late winter), so they stay bare the whole way through
            float bareShare = overlay == Season.Winter || info.Season == Season.Winter ? bare : 0f;
            if (overlayShare <= 0.001f && (bareShare <= 0f || overlay == Season.Winter))
                return SeasonTileTarget.None;

            // with bare winter patches, spring starts at them (they're at the other end of the patch pattern from where snow fell
            // first), so the snow melts back toward where it fell first as one area, instead of thin bands between the two
            bool fromHighEnd = bare > 0f && info.FromSeason == Season.Winter;

            // paths stay clear of snow longer, and lose it first
            float pathBias = snowArriving ? 0.08f : snowLeaving ? (fromHighEnd ? 0.08f : -0.08f) : 0f;

            // (the bare ground's look applies where the bare patches show over the winter map: under the last of the autumn ground in
            // early winter, and in the thaw until spring reaches them)
            bool bareShowsOverWinter = bareShare > 0f && overlay != Season.Winter && info.Season == Season.Winter;
            return new SeasonTileTarget(overlay, ramp, nextShare, pathBias, speckles: overlay == Season.Winter, bareShare: bareShare, fromHighEnd: fromHighEnd, waterChanges: config.EnableWaterChanges,
                dryGrass: bareShowsOverWinter ? dryGrass : 0f, greenGrass: green && bareShowsOverWinter, dusting: dusting && bareShowsOverWinter, objectClumps: config.ChangeObjectsBitByBit,
                standingChanges: config.EnableMapBuildingsAndTrees);
        }

        /// <summary>Get how far the autumn ground showing over the winter map has faded to dry winter grass: a quarter more on each of the first four days of winter, then all of it.</summary>
        /// <param name="info">The transition state (in winter).</param>
        internal static float GetDryGrassShare(in TransitionInfo info)
        {
            if (SeasonCalendar.GetMonth() > 1)
                return 1f; // (the second or third month of a Seasons of Stardew winter)
            return Math.Clamp(info.Day / 4f, 0.25f, 1f);
        }

        /// <summary>Get the share of the ground kept clear of snow all winter, from <see cref="ModConfig.LessSnowyWinter"/> and <see cref="ModConfig.WinterSnowCover"/>.</summary>
        /// <param name="config">The mod settings.</param>
        /// <param name="weather">The vanilla weather right now.</param>
        /// <returns>From 0 (the game's normal all-white winter) to 1. Fresh snow covers half of the bare patches while it's snowing.</returns>
        internal static float GetWinterBareShare(ModConfig config, in VanillaWeather weather)
        {
            if (!config.LessSnowyWinter)
                return 0f;
            float cover = float.IsNaN(config.WinterSnowCover) ? 1f : Math.Clamp(config.WinterSnowCover, 0f, 1f);
            float bare = 1f - cover;
            if (bare <= 0.001f)
                return 0f;

            if (weather.Snowing)
                bare *= 0.5f;
            return bare;
        }

        /// <summary>Describe a transition's map change, for the console commands.</summary>
        /// <param name="target">The target to describe.</param>
        public static string Describe(in SeasonTileTarget target)
        {
            if (!target.Active)
                return "normal (no transition)";

            string bare = $"about {Fmt.Percent(target.BareShare)} of the ground stays clear of snow all winter (LessSnowyWinter, WinterSnowCover)"
                + (target.DryGrass > 0f ? $", {Fmt.Percent(target.DryGrass)} faded to dry winter grass" : "");
            if (target.GroundOnly)
                return $"patches of bare ground in the snow: {bare}";

            string what = target.OverlaySeason == Season.Winter
                ? (target.Ramp ? "snow settling" : "the last snow melting")
                : $"{target.OverlaySeason} ground showing through";
            string text = $"{what}: about {Fmt.Percent(target.OverlayShare)} of the map shows its {target.OverlaySeason} look";
            return target.BareShare > 0f ? $"{text}; {bare}" : text;
        }

        /// <summary>Get ready to draw the overlay for this frame. Call this as the game starts drawing the ground (<c>RenderingStep</c> for <c>RenderSteps.World_Background</c>).</summary>
        /// <param name="location">The location being drawn, or <c>null</c> to draw nothing this frame.</param>
        /// <param name="target">What to show.</param>
        public void BeginWorldDraw(GameLocation? location, in SeasonTileTarget target)
        {
            ScreenState state = this.GetState();
            state.Step = WorldDrawStep.None;
            state.FrameLocation = null;

            Map? map = location?.Map;
            if (location is null || map is null || !target.Active)
                return;

            // start over when the location, map, date or amount changes
            int dateKey = this.StartDayIfNeeded();
            if (!state.IsFor(location, map, target, dateKey))
                state.StartFor(location, map, target, dateKey);

            // a map whose ground mostly uses another mod's art for this season only (like a recolour that doesn't cover the
            // other season yet) changes on day 1 as usual, so the two looks don't mix
            if (this.IsWaitingForDayOne(location, map, target))
                return;

            // start the atlas over if its pixels were lost (see CreateLiveTexture)
            if (state.AtlasLostContent())
                state.ResetAtlas();

            // make room for this frame's new tiles now: the atlas can't be cleared once tiles that use it are waiting to be drawn
            // (when zoomed far out, just clear it if it actually ran out of room last frame)
            int room = (Game1.viewport.Width / Game1.tileSize + 2) * (Game1.viewport.Height / Game1.tileSize + 2) * 2;
            if (state.AtlasFull || (room < TotalAtlasCapacity / 2 && state.NextSlot + room > TotalAtlasCapacity))
                state.ClearCells();

            // listen to the map's layers, so each overlay is drawn right after its own layer
            if (!ReferenceEquals(state.AttachedMap, map) || state.AttachedLayerCount != map.Layers.Count)
            {
                this.Attach(map);
                state.AttachedMap = map;
                state.AttachedLayerCount = map.Layers.Count;
            }

            state.FrameLocation = location;
            state.FrameTarget = target;
            state.Step = WorldDrawStep.Background;

            // start building the patch pattern around the screen ahead of time, on another thread
            xTile.Dimensions.Rectangle view = Game1.viewport;
            PatchField.BuildAhead(state.Seed, view.X / Game1.pixelZoom, view.Y / Game1.pixelZoom, (view.X + view.Width) / Game1.pixelZoom, (view.Y + view.Height) / Game1.pixelZoom);

            // build this frame's new tiles for every layer now, and send them to the graphics card in one go
            this.PrepareCells(state, location, map, target);
        }

        /// <summary>Work out ahead of time what a place needs on the day (its tile sheets in each season, which pixels other mods' art keeps, whether it waits for day 1, the small things drawn on its map, its paving's colours and the decorations on its ground), so arriving there later doesn't have to.</summary>
        /// <param name="location">The location.</param>
        /// <param name="target">What the map will show there today.</param>
        /// <remarks>Call this at the start of the day, while the game is still loading it: this work takes from a few milliseconds to a few hundred for the first place of the day (most of it is shared by every place using the same tile sheets), and done on arrival it made the first frame in a new place stutter.</remarks>
        /// <param name="mapReady">Whether the game has already made its changes to the place's map for this session (it does some only when the player first walks in, like the movie theater in town), so what's drawn on the map can be worked out now too; otherwise only its tile sheets are.</param>
        public void WarmUp(GameLocation location, in SeasonTileTarget target, bool mapReady)
        {
            Map? map = location.Map;
            if (map is null || !target.Active)
                return;
            this.StartDayIfNeeded();

            // the tile sheets with their other season's version, and which pixels keep their look (most of it shared by every map)
            if (this.IsWaitingForDayOne(location, map, target))
                return;
            foreach (TileSheet sheet in map.TileSheets)
            {
                if (string.IsNullOrEmpty(sheet.ImageSource) || !this.TryGetOtherSheet(sheet.ImageSource, target.OverlaySeason, out string otherPath, out SheetData? other))
                    continue;
                this.GetKeptPixels(sheet.ImageSource, this.LoadSheet(sheet.ImageSource), otherPath, other);
            }

            if (!mapReady)
                return; // (worked out on arrival, after the game's own changes to the map)

            // the small things drawn on the map that change on their own
            Layer? buildings = map.GetLayer("Buildings");
            if (target.ObjectClumps && target.StandingChanges && buildings != null)
                this.TryGetWholeObject(location, buildings, 0, 0, target.OverlaySeason, out _, out _, out _);
            if (target.BareShare > 0f)
                this.IsSmallObject(location, 0, 0);

            // and the colour changes that belong to its paving (on the finder's state, so the screen's isn't touched), and the
            // decorations drawn on its ground in one season only
            int dateKey = this.StartDayIfNeeded();
            if (!this.FinderState.IsFor(location, map, target, dateKey))
                this.FinderState.StartFor(location, map, target, dateKey);
            this.GetPavingColours(this.FinderState, location, target.OverlaySeason);
            this.GetGroundDecorations(location, target.OverlaySeason);
        }

        /// <summary>Do the one-time setup the first changed tile would otherwise wait for (reading the patch pattern's spread of values, about a fifth of a second, and making this screen's first atlas page). Call this while the day is loading.</summary>
        public void WarmUpScreen()
        {
            FieldQuantiles.Get(0.5f);
            WarmUpDecorationSearch();
            ScreenState state = this.GetState();
            if (state.Atlases.Count == 0)
                state.Atlases.Add(CreateLiveTexture(Game1.graphics.GraphicsDevice, AtlasSize, AtlasSize));
        }

        /// <summary>Run the search for decorations drawn on the ground in one season only (see <see cref="FindGroundDecorations"/>) once on a few made-up tiles, so its code is compiled while the day loads instead of in the first place that needs it (that took about 15 ms of one frame on arrival).</summary>
        private static void WarmUpDecorationSearch()
        {
            if (DecorationSearchReady)
                return;
            DecorationSearchReady = true;

            Color[] Fill(Color colour)
            {
                Color[] tile = new Color[TileSize * TileSize];
                Array.Fill(tile, colour);
                return tile;
            }
            Color sand = new(240, 200, 110);
            Color otherSand = new(230, 180, 140);
            Color[] towel = Fill(sand);
            for (int row = 4; row < 12; row++)
                Array.Fill(towel, new Color(90, 190, 230), row * TileSize + 4, 8);
            FindGroundDecorations(new[] { (Fill(sand), Fill(otherSand), 100), (towel, Fill(otherSand), 1), (Fill(otherSand), towel, 1) });
        }

        /// <summary>Whether <see cref="WarmUpDecorationSearch"/> has run.</summary>
        private static bool DecorationSearchReady;

        /// <summary>Forget the tile sheets read on an earlier day (other mods may edit them daily).</summary>
        /// <returns>Today's date key.</returns>
        private int StartDayIfNeeded()
        {
            int dateKey = Game1.year * WorldDate.DaysPerYear + (int)Game1.season * WorldDate.DaysPerMonth + Game1.dayOfMonth;
            if (dateKey != this.SheetsDateKey)
            {
                this.ClearSheets();
                VanillaArt.StartDay(dateKey);
                this.SheetsDateKey = dateKey;
            }
            return dateKey;
        }

        /// <summary>Note which part of the world the game is drawing now (see <see cref="WorldDrawStep"/>).</summary>
        /// <param name="step">The part being drawn.</param>
        public void SetStep(WorldDrawStep step)
        {
            ScreenState state = this.GetState();
            state.Step = state.FrameLocation is null ? WorldDrawStep.None : step;
        }

        /// <summary>Stop drawing until the next frame. Call this when the game is done drawing the world.</summary>
        public void EndWorldDraw()
        {
            ScreenState state = this.GetState();
            state.Step = WorldDrawStep.None;
            state.FrameLocation = null;
        }

        /// <summary>Get how much of an area is covered for a given share, for tests.</summary>
        /// <param name="share">The share of the map to cover.</param>
        /// <param name="seed">The noise seed.</param>
        internal static float MeasureCoverage(float share, uint seed)
        {
            float threshold = FieldQuantiles.Get(share);
            int covered = 0;
            int total = 0;
            for (int y = 0; y < 2400; y += 9)
            {
                for (int x = 0; x < 2400; x += 9)
                {
                    total++;
                    if (Field(seed, x, y) < threshold)
                        covered++;
                }
            }

            return covered / (float)total;
        }

        /// <summary>Get the noise threshold for a share of the map, for tests and previews.</summary>
        /// <param name="share">The share of the map that has turned, from 0 to 1.</param>
        internal static float GetThreshold(float share)
        {
            return FieldQuantiles.Get(share);
        }

        /// <summary>Get how often a single speck of the overlay is scattered outside the patches.</summary>
        /// <param name="target">What's shown.</param>
        internal static float GetSpeckleRate(in SeasonTileTarget target)
        {
            return target.Speckles ? 0.05f * Math.Min(1f, target.OverlayShare * 4f) : 0f;
        }

        /// <summary>Get whether the ground at a spot looks like snow right now, with the map's seasonal change on top (for footprints, see <see cref="FootprintLayer"/>).</summary>
        /// <param name="location">The location.</param>
        /// <param name="target">What the map shows (see <see cref="ComputeTarget"/>), or <see cref="SeasonTileTarget.None"/> for the plain map.</param>
        /// <param name="pixelX">The X position in game pixels (16 per tile).</param>
        /// <param name="pixelY">The Y position in game pixels.</param>
        /// <remarks>This looks at the topmost ground layer with something at that spot: the game's tile there this season, or the other season's where the patches show it. Snow is the white and light blue of the game's own snow.</remarks>
        public bool IsSnowyGround(GameLocation location, in SeasonTileTarget target, int pixelX, int pixelY)
        {
            return this.TryGetSnowyGround(location, target, pixelX, pixelY, out _);
        }

        /// <summary>Get the colour of the ground at a spot, if it looks like snow right now, with the map's seasonal change on top (for the paths worn into the snow, see <see cref="SnowPaths"/>).</summary>
        /// <param name="location">The location.</param>
        /// <param name="target">What the map shows (see <see cref="ComputeTarget"/>), or <see cref="SeasonTileTarget.None"/> for the plain map.</param>
        /// <param name="pixelX">The X position in game pixels (16 per tile).</param>
        /// <param name="pixelY">The Y position in game pixels.</param>
        /// <param name="snow">The ground's colour there (premultiplied, as in the tile sheet), if it's snow.</param>
        /// <remarks>See <see cref="IsSnowyGround"/>.</remarks>
        public bool TryGetSnowyGround(GameLocation location, in SeasonTileTarget target, int pixelX, int pixelY, out Color snow)
        {
            snow = default;
            Map? map = location.Map;
            if (map is null)
                return false;
            int x = FloorDivide(pixelX, TileSize);
            int y = FloorDivide(pixelY, TileSize);
            int index = (pixelY - y * TileSize) * TileSize + pixelX - x * TileSize;

            // (worked out a whole tile at a time: the worn paths ask for every pixel of the tiles they cover)
            SnowTile tile = this.GetSnowTile(location, map, target, x, y);
            if (!tile.Snowy[index])
                return false;
            snow = tile.Colors[index];
            return true;
        }

        /// <summary>Get which pixels of a map tile show light snow on the ground, and their colours (see <see cref="TryGetSnowyGround"/>), from a small cache.</summary>
        private SnowTile GetSnowTile(GameLocation location, Map map, in SeasonTileTarget target, int x, int y)
        {
            int dateKey = this.StartDayIfNeeded();
            var stamp = (location, map, dateKey, this.Generation, target.Active, target.OverlaySeason, target.NextShare, target.Ramp, target.FromHighEnd, target.BareShare);
            if (!stamp.Equals(this.SnowTilesFor) || this.SnowTiles.Count >= MaxSnowTiles)
            {
                this.SnowTiles.Clear();
                this.SnowTilesFor = stamp;
            }
            if (this.SnowTiles.TryGetValue((x, y), out SnowTile? tile))
                return tile;

            tile = new SnowTile();
            this.SnowTiles[(x, y)] = tile;

            // the ground layers' tiles here, from the top one down
            List<KeyValuePair<Layer, int>> groundLayers = location.backgroundLayers;
            var found = new List<(Color[] Current, int Width, xTile.Dimensions.Rectangle Bounds, int Orientation, Color[]? Other)>();
            bool anyOther = false;
            for (int i = groundLayers.Count - 1; i >= 0; i--)
            {
                Layer layer = groundLayers[i].Key;
                if (x < 0 || y < 0 || x >= layer.LayerWidth || y >= layer.LayerHeight)
                    continue;
                Tile? mapTile = layer.Tiles[x, y];
                TileSheet? sheet = mapTile?.TileSheet;
                if (mapTile is null || sheet is null || string.IsNullOrEmpty(sheet.ImageSource) || !TryGetOrientation(mapTile, out int orientation))
                    continue;

                SheetData? current = this.LoadSheet(sheet.ImageSource);
                xTile.Dimensions.Rectangle bounds = sheet.GetTileImageBounds(mapTile.TileIndex);
                if (current is null || !IsInside(bounds, current))
                    continue;
                Color[]? otherPixels = target.Active && this.TryGetOtherSheet(sheet.ImageSource, target.OverlaySeason, out _, out SheetData? other) && other.Width == current.Width && other.Height == current.Height
                    ? other.Pixels
                    : null;
                anyOther |= otherPixels != null;
                found.Add((current.Pixels, current.Width, bounds, orientation, otherPixels));
            }
            if (found.Count == 0)
                return tile;

            // where the patches show the other season
            Span<float> field = stackalloc float[TileSize * TileSize];
            bool bareHere = false;
            if (anyOther)
            {
                PatchField.GetBlock(GroundLayer.StableHash(location.NameOrUniqueName ?? string.Empty), x * TileSize, y * TileSize, TileSize, field);
                bareHere = location.doesTileHaveProperty(x, y, "Type", "Back") is not ("Stone" or "Wood");
            }

            for (int row = 0; row < TileSize; row++)
            {
                for (int column = 0; column < TileSize; column++)
                {
                    int index = row * TileSize + column;
                    foreach (var layer in found)
                    {
                        GetSpritePixel(layer.Orientation, column, row, out int spriteColumn, out int spriteRow);
                        int pixelIndex = (layer.Bounds.Y + spriteRow) * layer.Width + layer.Bounds.X + spriteColumn;
                        Color pixel = layer.Current[pixelIndex];
                        if (layer.Other != null && IsOverlayShownAt(field[index], target, bareHere))
                            pixel = layer.Other[pixelIndex];

                        if (pixel.A < 128)
                            continue; // (nothing here on this layer: the one underneath shows)
                        if (IsLightSnowPixel(pixel))
                        {
                            tile.Snowy[index] = true;
                            tile.Colors[index] = pixel;
                        }
                        break;
                    }
                }
            }
            return tile;
        }

        /// <summary>Get whether the map's seasonal change shows the other season's ground at a spot (the same patches <see cref="ComposeTile"/> draws, without the single specks).</summary>
        /// <param name="seed">The location's noise seed.</param>
        /// <param name="pixelX">The X position in game pixels (16 per tile).</param>
        /// <param name="pixelY">The Y position in game pixels.</param>
        /// <param name="target">What the map shows.</param>
        /// <param name="bareHere">Whether this spot can be one of the bare winter patches (ground, not a path).</param>
        internal static bool IsOverlayShownAt(uint seed, int pixelX, int pixelY, in SeasonTileTarget target, bool bareHere)
        {
            if (!target.Active)
                return false;
            return IsOverlayShownAt(Field(seed, pixelX, pixelY), target, bareHere);
        }

        /// <summary>Get whether the map's seasonal change shows the other season's ground where the patch pattern has a given value (see <see cref="IsOverlayShownAt(uint, int, int, in SeasonTileTarget, bool)"/>).</summary>
        /// <param name="value">The pattern's value there.</param>
        /// <param name="target">What the map shows.</param>
        /// <param name="bareHere">Whether this spot can be one of the bare winter patches (ground, not a path).</param>
        internal static bool IsOverlayShownAt(float value, in SeasonTileTarget target, bool bareHere)
        {
            if (!target.Active)
                return false;
            float threshold = target.FromHighEnd ? FieldQuantiles.Get(1f - target.NextShare) : FieldQuantiles.Get(target.NextShare);
            bool turned = target.FromHighEnd ? value >= threshold : value < threshold;
            bool show = target.Ramp ? turned : !turned;

            // a bare winter patch never has snow: over the winter map it shows the other season's ground, and snow never settles there
            if (bareHere && target.BareShare > 0f && value >= FieldQuantiles.Get(1f - target.BareShare))
                show = target.OverlaySeason != Season.Winter;
            return show;
        }

        /// <summary>Build the pixels for one partly turned map tile.</summary>
        /// <param name="source">The other season's tile sheet pixels.</param>
        /// <param name="sourceWidth">The tile sheet's width in pixels.</param>
        /// <param name="sourceX">The tile's X pixel position in the tile sheet.</param>
        /// <param name="sourceY">The tile's Y pixel position in the tile sheet.</param>
        /// <param name="current">The current season's tile sheet pixels (the same layout as <paramref name="source"/>), or <c>null</c> if unknown. Pixels that look the same in both seasons are left out, so a patch edge isn't drawn as a dark line across ground that doesn't change.</param>
        /// <param name="keep">Which tile sheet pixels to leave as they are (another mod's art for this season only, see <see cref="KeptPixels"/>), or <c>null</c> for none.</param>
        /// <param name="orientation">How the game draws the tile flipped or turned (see <see cref="TryGetOrientation"/>); the output is built the way round it appears on the map.</param>
        /// <param name="tileX">The tile's X position on the map.</param>
        /// <param name="tileY">The tile's Y position on the map.</param>
        /// <param name="seed">The location's noise seed.</param>
        /// <param name="threshold">The noise threshold for the current share (see <see cref="GetThreshold"/>).</param>
        /// <param name="ramp">Whether the next season is arriving (rather than the previous one fading).</param>
        /// <param name="speckleRate">How often single specks are scattered (see <see cref="GetSpeckleRate"/>).</param>
        /// <param name="pathBias">How much later each of the 3x3 tiles around this one turns (row by row), or <c>null</c> for none.</param>
        /// <param name="mask">A buffer for the mask, <see cref="MaskSpan"/> squared.</param>
        /// <param name="shadeEdges">Whether to draw the edge of each patch a little darker, so it reads as lying on top of the ground. That suits snow; for other changes the darker edge only looks like a dark line.</param>
        /// <param name="output">Receives the tile's pixels; pixels that don't show a change are transparent.</param>
        /// <param name="anyEdge">Whether any pixel was shaded as a patch edge.</param>
        /// <param name="covered">The number of pixels inside the patches (including ones that look the same in both seasons).</param>
        /// <param name="below">What the layers underneath show in the patches (see <see cref="ComposeLayersBelow"/>), drawn where this layer is more see-through in the other season so what it loses disappears too, or <c>null</c> to only draw the other season's pixels.</param>
        /// <param name="bareThreshold">The noise value from which a spot is one of the bare winter patches (see <see cref="SeasonTileTarget.BareShare"/>), or infinity for none.</param>
        /// <param name="bareShows">Whether the bare patches always show the overlay (another season over the winter map) rather than never (snow).</param>
        /// <param name="strictBare">Whether this is a water tile, where the bare patches only clear the snow over what's land the rest of the year (the ice on the water freezes and melts with the pond).</param>
        /// <param name="fromHighEnd">Whether the next season starts from the other end of the patch pattern (see <see cref="SeasonTileTarget.FromHighEnd"/>).</param>
        /// <param name="bareMask">Which of the tile's pixels can join the bare winter patches (like a snow lip, see <see cref="TryGetSnowLipMask"/>), or <c>null</c> for all of them.</param>
        /// <param name="dryGrass">How far the overlay (the autumn ground over the winter map) has faded to dry winter grass, from 0 to 1 (see <see cref="SeasonTileTarget.DryGrass"/>).</param>
        /// <param name="snowRim">Whether the overlay is another season over the winter map: the snow right at the edge of each patch gets the pale blue outline the game draws along its own snow, so it reads as snow lying on the ground rather than cut out.</param>
        /// <param name="bareSource">The tile sheet pixels the bare winter patches show, where that's another season than the overlay (spring's green grass under the last of the autumn ground), or <c>null</c> for the overlay's.</param>
        /// <param name="dryGrassBareOnly">Whether <paramref name="dryGrass"/> only applies to the bare winter patches (in the thaw).</param>
        /// <param name="greenGrass">Whether the bare winter patches show green grass, a little muted for winter.</param>
        /// <param name="dusting">Whether the bare winter patches keep a light dusting of snow.</param>
        /// <param name="objectMask">For a tile of a small object drawn on the map (see <see cref="TryGetWholeObject"/>), which of its pixels are the object itself (row by row, as in the tile sheet; see <see cref="SortObjectPixels"/>), or <c>null</c> if it isn't one. Those pixels change bit by bit in leaf-sized clumps around <paramref name="objectShare"/>, like the game's trees; the ground around the object in the tile keeps following the patches.</param>
        /// <param name="objectShare">How much of the map has turned when the patches reach the middle of the object (see <see cref="ObjectClumpSpread"/>).</param>
        /// <param name="groundBareThreshold">The noise value from which a spot of the ground is one of the bare winter patches, or infinity for none. Where an object loses pixels as it changes, what shows through is the ground the way it looks there now, with or without its own change.</param>
        /// <param name="belowNow">What the layers underneath look like before they change (see <see cref="ComposeLayersBelow"/>), for the pixels an object loses where the ground under them hasn't changed yet, or <c>null</c> to always use <paramref name="below"/>.</param>
        /// <param name="objectStays">Whether the small object is a different thing in each season (see <see cref="ObjectGroup.SwapsWhole"/>), so it keeps its look until the season changes (only the ground around it in its tiles follows the patches).</param>
        /// <param name="rimAcross">For <paramref name="snowRim"/>, which pixels just across each side of the tile change with the patches in the next tile (see <see cref="GetRimAcross"/>), or <c>null</c> to only follow this tile's own patch pixels.</param>
        /// <param name="winterSnow">Which tile sheet pixels are snow in a winter version (see <see cref="GetPixelKinds"/>), or <c>null</c> to go by colour alone.</param>
        /// <param name="retreat">Which of the tile's pixels are held back from a straight seam along a tile line (see <see cref="FindSeams"/>), row by row, or <c>null</c> for none.</param>
        /// <returns>The number of pixels that visibly change.</returns>
        /// <remarks>Every map layer uses the same pattern at the same spot, so a cliff, bank or wall turns together with the ground around it.</remarks>
        internal static int ComposeTile(Color[] source, int sourceWidth, int sourceX, int sourceY, Color[]? current, bool[]? keep, int orientation, int tileX, int tileY, uint seed, float threshold, bool ramp, float speckleRate, float[]? pathBias, bool[] mask, bool shadeEdges, Color[] output, out bool anyEdge, out int covered, Color[]? below = null, float bareThreshold = float.PositiveInfinity, bool bareShows = false, bool strictBare = false, bool fromHighEnd = false, bool[]? bareMask = null, float dryGrass = 0f, bool snowRim = false, Color[]? bareSource = null, bool dryGrassBareOnly = false, bool greenGrass = false, bool dusting = false, bool[]? objectMask = null, float objectShare = 0f, float groundBareThreshold = float.PositiveInfinity, Color[]? belowNow = null, bool objectStays = false, bool[]? rimAcross = null, bool[]? retreat = null, bool[]? winterSnow = null)
        {
            // which pixels show the overlay (with a one-pixel border, so the patch edge can be shaded), and which of those only
            // because they're in a bare winter patch; and for a small object, whether the ground under each pixel shows it
            Span<bool> bareOnly = stackalloc bool[MaskSpan * MaskSpan];
            Span<bool> groundShows = stackalloc bool[TileSize * TileSize];
            Span<float> field = stackalloc float[MaskSpan * MaskSpan];
            PatchField.GetBlock(seed, tileX * TileSize - 1, tileY * TileSize - 1, MaskSpan, field);
            for (int row = -1; row <= TileSize; row++)
            {
                for (int column = -1; column <= TileSize; column++)
                {
                    int pixelX = tileX * TileSize + column;
                    int pixelY = tileY * TileSize + row;
                    float value = field[(row + 1) * MaskSpan + column + 1];
                    if (pathBias != null)
                        value += Bilinear(pathBias, column, row);
                    bool turned = fromHighEnd ? value >= threshold : value < threshold;
                    bool show = ramp ? turned : !turned;
                    if (objectMask != null && row >= 0 && row < TileSize && column >= 0 && column < TileSize)
                        groundShows[row * TileSize + column] = value >= groundBareThreshold ? bareShows : show;
                    if (!show && speckleRate > 0f)
                        show = GroundLayer.ToUnit(GroundLayer.Hash(seed, pixelX, pixelY, 31)) < speckleRate;
                    if (value >= bareThreshold)
                    {
                        // a bare winter patch: never snowy, whatever the season's patches do (decided per pixel below where
                        // only some pixels count: the snow on a winter map, the bright snow on a water tile, or the snow lying
                        // on the ground around a snowy edge or a small object, which change like the rest of the map)
                        if (bareShows)
                        {
                            bareOnly[(row + 1) * MaskSpan + column + 1] = !show;
                            show = true;
                        }
                        else if (strictBare || bareMask != null)
                            bareOnly[(row + 1) * MaskSpan + column + 1] = show;
                        else
                            show = false;
                    }
                    mask[(row + 1) * MaskSpan + column + 1] = show;
                }
            }
            if (retreat != null)
            {
                for (int i = 0; i < TileSize * TileSize; i++)
                {
                    if (retreat[i])
                        mask[(i / TileSize + 1) * MaskSpan + i % TileSize + 1] = false;
                }
            }

            // a small object changes bit by bit all over, in leaf-sized clumps like the game's trees (see TextureBlender), from a little
            // before the patches reach its middle to a little after, so a patch edge never cuts it in two (and no single specks of
            // snow land on it)
            Span<bool> objectShows = stackalloc bool[TileSize * TileSize];
            Span<bool> objectBareOnly = stackalloc bool[TileSize * TileSize];
            if (objectMask != null)
            {
                for (int row = 0; row < TileSize; row++)
                {
                    for (int column = 0; column < TileSize; column++)
                    {
                        int pixelX = tileX * TileSize + column;
                        int pixelY = tileY * TileSize + row;
                        if (objectStays)
                        {
                            objectShows[row * TileSize + column] = false; // (a different thing each season switches on day 1)
                            objectBareOnly[row * TileSize + column] = false;
                            continue;
                        }
                        float rank = TextureBlender.GetPixelRank(seed ^ ObjectClumpSeed, pixelX, pixelY);
                        float value = FieldQuantiles.Get(Math.Clamp(objectShare + (rank - 0.5f) * ObjectClumpSpread, 0f, 1f));
                        bool turned = fromHighEnd ? value >= threshold : value < threshold;
                        bool show = ramp ? turned : !turned;
                        bool onlyBare = false;
                        if (value >= bareThreshold)
                        {
                            if (bareShows)
                            {
                                onlyBare = !show;
                                show = true;
                            }
                            else if (strictBare || bareMask != null)
                                onlyBare = show;
                            else
                                show = false;
                        }
                        objectShows[row * TileSize + column] = show;
                        objectBareOnly[row * TileSize + column] = onlyBare;
                    }
                }
            }

            // compose the tile
            int shown = 0;
            covered = 0;
            anyEdge = false;
            for (int row = 0; row < TileSize; row++)
            {
                for (int column = 0; column < TileSize; column++)
                {
                    int maskIndex = (row + 1) * MaskSpan + column + 1;
                    int spriteColumn = column;
                    int spriteRow = row;
                    if (orientation != 0)
                        GetSpritePixel(orientation, column, row, out spriteColumn, out spriteRow);
                    int sourceIndex = (sourceY + spriteRow) * sourceWidth + sourceX + spriteColumn;
                    bool isObject = objectMask != null && objectMask[spriteRow * TileSize + spriteColumn];

                    if (!(isObject ? objectShows[row * TileSize + column] : mask[maskIndex]))
                    {
                        // the snow along a patch's edge (next to this tile's own patch pixels, or the next tile's where that tile changes
                        // there too, so there's never an outline along a tile's side where the next tile doesn't take part, nor a patch
                        // edge cut straight along the tile line where it doesn't; not on an object, which changes on its own, nor where
                        // both seasons look the same, like a mod's light blue sky, where it would just be a dark line)
                        bool rim = snowRim
                            && !isObject
                            && current != null && sourceIndex < current.Length
                            && !LooksSame(source[sourceIndex], current[sourceIndex])
                            && (keep is null || sourceIndex >= keep.Length || !keep[sourceIndex])
                            && (mask[maskIndex - MaskSpan] && (row > 0 || rimAcross?[2 * TileSize + column] == true)
                                || mask[maskIndex + MaskSpan] && (row < TileSize - 1 || rimAcross?[3 * TileSize + column] == true)
                                || mask[maskIndex - 1] && (column > 0 || rimAcross?[row] == true)
                                || mask[maskIndex + 1] && (column < TileSize - 1 || rimAcross?[TileSize + row] == true))
                            && IsSnowAt(current[sourceIndex], winterSnow, sourceIndex);
                        if (rim)
                        {
                            Color snowPixel = current![sourceIndex];
                            output[row * TileSize + column] = new Color((byte)(snowPixel.R * SnowRimRed), (byte)(snowPixel.G * SnowRimGreen), snowPixel.B, snowPixel.A);
                            shown++;
                            anyEdge = true;
                        }
                        else
                            output[row * TileSize + column] = Color.Transparent;
                        continue;
                    }

                    // a bare winter patch only clears the snow: paving, dirt, winter leaves and everything else keep their winter look
                    // (and on a water tile the snow on the bank and the white snow lying on the water, but not the light blue ice, which
                    // freezes and melts with the pond)
                    bool bare = isObject ? objectBareOnly[row * TileSize + column] : bareOnly[maskIndex];
                    if (bare)
                    {
                        bool draw = bareMask != null
                            ? bareMask[spriteRow * TileSize + spriteColumn] == bareShows // only the snow lip (see TryGetSnowLipMask)
                            : bareShows
                            ? current != null && sourceIndex < current.Length && IsSnowAt(current[sourceIndex], winterSnow, sourceIndex)
                                && (!strictBare || !IsWaterColor(source[sourceIndex]) || RoofSnow.IsSnowColor(current[sourceIndex]))
                            : !(IsSnowAt(source[sourceIndex], winterSnow, sourceIndex) && current != null && sourceIndex < current.Length
                                && (!IsWaterColor(current[sourceIndex]) || RoofSnow.IsSnowColor(source[sourceIndex])));
                        if (!draw)
                        {
                            output[row * TileSize + column] = Color.Transparent;
                            continue;
                        }

                        // a light dusting of snow stays on some of the bare ground
                        if (dusting && bareShows && GroundLayer.ToUnit(GroundLayer.Hash(seed, tileX * TileSize + column, tileY * TileSize + row, 77)) < DustingShare)
                        {
                            output[row * TileSize + column] = Color.Transparent;
                            continue;
                        }
                    }

                    covered++;
                    bool bareGround = bare && bareShows;
                    Color color = bareGround && bareSource != null && sourceIndex < bareSource.Length ? bareSource[sourceIndex] : source[sourceIndex];

                    // another mod's art for this season only stays until the season changes (the other season doesn't have it yet)
                    if (keep != null && sourceIndex < keep.Length && keep[sourceIndex])
                    {
                        output[row * TileSize + column] = Color.Transparent;
                        continue;
                    }

                    // nothing to show where both seasons look the same (an edge there would just be a dark line)
                    if (current != null && sourceIndex < current.Length && LooksSame(color, current[sourceIndex]))
                    {
                        output[row * TileSize + column] = Color.Transparent;
                        continue;
                    }

                    // where this layer has less in the other season (like snow that melts away), what's underneath shows through: in
                    // the patches its other season's look, and where an object changing on its own loses a part (like the leaves of a
                    // bush or the flowers in a pot), the ground under it the way it looks there now
                    if (below != null && current != null && sourceIndex < current.Length && ShowsLess(color, current[sourceIndex]))
                    {
                        int i = row * TileSize + column;
                        color = Over(color, isObject && belowNow != null && !groundShows[i] ? belowNow[i] : below[i]);
                    }

                    // the autumn ground showing over the winter map fades to dry winter grass (in the thaw, only on the bare patches
                    // spring hasn't reached yet), or the bare patches show green grass, a little muted for winter
                    if (dryGrass > 0f && (!dryGrassBareOnly || bareGround))
                        color = ToDryGrass(color, dryGrass);
                    else if (greenGrass && bareGround)
                        color = ToWinterGreen(color);

                    // the edge of a patch is a little darker, so the snow reads as lying on the ground (not on an object that changes on
                    // its own: it keeps its own outline)
                    shown++;
                    bool up = mask[maskIndex - MaskSpan];
                    bool down = mask[maskIndex + MaskSpan];
                    bool left = mask[maskIndex - 1];
                    bool right = mask[maskIndex + 1];
                    bool isolated = !up && !down && !left && !right;
                    if (shadeEdges && !isObject && !isolated && !(up && down && left && right) && color.A > 0)
                    {
                        color = new Color((byte)(color.R * EdgeShade), (byte)(color.G * EdgeShade), (byte)(color.B * EdgeShade), color.A);
                        anyEdge = true;
                    }
                    output[row * TileSize + column] = color;
                }
            }

            return shown;
        }

        /// <summary>On a stone path tile, fade the paving's own colour change evenly toward the other season (over whatever <see cref="ComposeTile"/> drew there), so the paving doesn't change in stain-like patches, however different the seasons' paving is.</summary>
        /// <param name="source">The other season's tile sheet pixels.</param>
        /// <param name="sourceWidth">The tile sheet's width in pixels.</param>
        /// <param name="sourceX">The tile's X pixel position in the tile sheet.</param>
        /// <param name="sourceY">The tile's Y pixel position in the tile sheet.</param>
        /// <param name="current">The current season's tile sheet pixels (the same layout).</param>
        /// <param name="keep">Which tile sheet pixels to leave as they are (see <see cref="KeptPixels"/>), or <c>null</c> for none.</param>
        /// <param name="orientation">How the game draws the tile flipped or turned (see <see cref="TryGetOrientation"/>).</param>
        /// <param name="share">How far the paving has faded, from 0 to 1.</param>
        /// <param name="output">The tile's pixels from <see cref="ComposeTile"/>, updated in place.</param>
        /// <param name="pavingColours">The colour changes that belong to the map's paving (see <see cref="VotePavingColours"/>), or <c>null</c> to fade every pixel of the paving that changes (see <see cref="FadesWithPaving"/>).</param>
        /// <returns>The number of pixels faded.</returns>
        /// <remarks>Snow, frost or grass on the paving (see <see cref="IsOnThePaving"/>) keeps the patches from <see cref="ComposeTile"/>, so it follows the ground around the path instead of making the whole tile stand out as a square. So does the ground drawn on a paved tile (like the earth and pebbles of stepping stones that touch a bridge), whose colour change is seen more on the ground around than on the map's paving.</remarks>
        internal static int FadePavingShift(Color[] source, int sourceWidth, int sourceX, int sourceY, Color[] current, bool[]? keep, int orientation, float share, Color[] output, HashSet<ulong>? pavingColours = null)
        {
            int faded = 0;
            for (int row = 0; row < TileSize; row++)
            {
                for (int column = 0; column < TileSize; column++)
                {
                    int spriteColumn = column;
                    int spriteRow = row;
                    if (orientation != 0)
                        GetSpritePixel(orientation, column, row, out spriteColumn, out spriteRow);
                    int index = (sourceY + spriteRow) * sourceWidth + sourceX + spriteColumn;
                    if (index >= current.Length || (keep != null && index < keep.Length && keep[index]))
                        continue;

                    Color other = source[index];
                    Color now = current[index];
                    if (!FadesWithPaving(other, now, pavingColours))
                        continue; // left to the patches

                    output[row * TileSize + column] = new Color((byte)(other.R * share), (byte)(other.G * share), (byte)(other.B * share), (byte)(other.A * share));
                    faded++;
                }
            }
            return faded;
        }

        /// <summary>Get whether a pixel on or next to a paved area fades evenly with the paving (see <see cref="FadePavingShift"/>), rather than following the patches.</summary>
        /// <param name="other">The other season's pixel.</param>
        /// <param name="now">The current season's pixel.</param>
        /// <param name="pavingColours">The colour changes that belong to the map's paving (see <see cref="VotePavingColours"/>), or <c>null</c> to count every change of the paving itself.</param>
        internal static bool FadesWithPaving(Color other, Color now, HashSet<ulong>? pavingColours)
        {
            // the same in both seasons, or snow, frost or grass on the paving, which follow the patches
            if (!IsPavingShift(other, now) && (LooksSame(other, now) || IsOnThePaving(other) || IsOnThePaving(now)))
                return false;

            // and the ground drawn on the paving's tiles (like the earth between stepping stones that touch a bridge)
            return pavingColours is null || pavingColours.Contains(PackPair(now, other));
        }

        /// <summary>On a water tile, fade the pixels that are water in both seasons evenly toward the other season (over whatever <see cref="ComposeTile"/> drew there), so ponds, rivers and the sea change colour all at once under the game's moving water, while the bank, its snow and grass, and the ice forming at the edge keep the patches.</summary>
        /// <param name="source">The other season's tile sheet pixels.</param>
        /// <param name="sourceWidth">The tile sheet's width in pixels.</param>
        /// <param name="sourceX">The tile's X pixel position in the tile sheet.</param>
        /// <param name="sourceY">The tile's Y pixel position in the tile sheet.</param>
        /// <param name="current">The current season's tile sheet pixels (the same layout).</param>
        /// <param name="orientation">How the game draws the tile flipped or turned (see <see cref="TryGetOrientation"/>).</param>
        /// <param name="share">How far the water has faded, from 0 to 1.</param>
        /// <param name="output">The tile's pixels from <see cref="ComposeTile"/>, updated in place.</param>
        /// <param name="water">Which tile sheet pixels are water (see <see cref="GetPixelKinds"/>), or <c>null</c> to go by colour alone.</param>
        /// <returns>The number of pixels faded.</returns>
        /// <remarks>Fading whole water tiles made the bank at the edge of a pond change in a tile-shaped rim.</remarks>
        internal static int FadeWaterPixels(Color[] source, int sourceWidth, int sourceX, int sourceY, Color[] current, int orientation, float share, Color[] output, bool[]? water = null)
        {
            int faded = 0;
            for (int row = 0; row < TileSize; row++)
            {
                for (int column = 0; column < TileSize; column++)
                {
                    int spriteColumn = column;
                    int spriteRow = row;
                    if (orientation != 0)
                        GetSpritePixel(orientation, column, row, out spriteColumn, out spriteRow);
                    int index = (sourceY + spriteRow) * sourceWidth + sourceX + spriteColumn;
                    if (index >= current.Length)
                        continue;

                    // water in either season (even where another mod's art for this season only is kept: the water changes with the pond) (a recolour's water can be too grey to tell in one of them, like Earthy Recolour's spring
                    // water), but not the bank, or ice or snow on the water: they follow the patches
                    Color other = source[index];
                    Color now = current[index];
                    bool isWater = (water != null && index < water.Length && water[index])
                        || ((IsWaterColor(other) || IsWaterColor(now)) && IsWaterish(other) && IsWaterish(now));
                    if (!isWater || IsBrightPixel(other) || IsBrightPixel(now))
                        continue;

                    output[row * TileSize + column] = LooksSame(other, now) || share <= 0f
                        ? Color.Transparent
                        : new Color((byte)(other.R * share), (byte)(other.G * share), (byte)(other.B * share), (byte)(other.A * share));
                    faded++;
                }
            }
            return faded;
        }

        /// <summary>Get whether a tile pixel is light, like ice or snow (see <see cref="FadeWaterPixels"/>).</summary>
        private static bool IsBrightPixel(Color color)
        {
            float scale = color.A > 0 ? 255f / color.A : 0f;
            return (0.299f * color.R + 0.587f * color.G + 0.114f * color.B) * scale / 255f > 0.62f;
        }

        /// <summary>Get whether a tile pixel is at least a greyish blue or teal (bluer than it is red), so it can be water in a season where it's too grey for <see cref="IsWaterColor"/> (not the browns and greens of a bank).</summary>
        private static bool IsWaterish(Color color)
        {
            return color.A >= 128 && color.B >= color.R + 10 && color.G + 10 >= color.R;
        }

        /// <summary>Get whether a tile pixel is the colour of water: a dark to medium blue or teal (not the light blue of ice and snow, or the greys, browns and greens of a bank).</summary>
        /// <param name="color">The pixel (premultiplied alpha).</param>
        internal static bool IsWaterColor(Color color)
        {
            if (color.A < 128)
                return false;

            float scale = 255f / color.A; // undo premultiplied alpha
            float r = Math.Min(255f, color.R * scale);
            float g = Math.Min(255f, color.G * scale);
            float b = Math.Min(255f, color.B * scale);
            float light = (0.299f * r + 0.587f * g + 0.114f * b) / 255f;
            float spread = Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b));
            return light <= 0.62f && b >= r + 15f && g + 10f >= r && spread >= 25f;
        }

        /// <summary>Get whether a Buildings-layer tile is a snowy edge of the ground (like a ledge, a pond bank or the top of a cliff): mostly bright snow in winter and, over ground, made of that ground's own colours in the other season, so not a roof, a bus or a rock face.</summary>
        /// <param name="winter">The tile sheet's winter pixels.</param>
        /// <param name="notWinter">The tile sheet's pixels in the other season (the same layout).</param>
        /// <param name="sheetWidth">The tile sheet's width in pixels.</param>
        /// <param name="x0">The tile's X pixel position in the tile sheet.</param>
        /// <param name="y0">The tile's Y pixel position in the tile sheet.</param>
        /// <param name="groundPalette">The colours of the ground around it in the other season, or <c>null</c> if it's over water (a roof is never drawn over water).</param>
        internal static bool IsSnowyEdgeTile(Color[] winter, Color[] notWinter, int sheetWidth, int x0, int y0, IReadOnlyList<Color>? groundPalette = null)
        {
            // mostly bright snow in winter
            int opaque = 0;
            int bright = 0;
            for (int row = 0; row < TileSize; row++)
            {
                for (int column = 0; column < TileSize; column++)
                {
                    int index = (y0 + row) * sheetWidth + x0 + column;
                    if (index >= winter.Length || index >= notWinter.Length)
                        return false;
                    if (winter[index].A < 128)
                        continue;
                    opaque++;
                    if (RoofSnow.IsSnowColor(winter[index]))
                        bright++;
                }
            }
            if (opaque < 64 || bright * 5 < opaque * 2)
                return false;
            if (groundPalette is null)
                return true; // a bank over the water

            // over the ground: made of the ground's own colours in the other season (a ledge is grass and dirt, a roof is shingles)
            int total = 0;
            int matched = 0;
            for (int row = 0; row < TileSize; row++)
            {
                for (int column = 0; column < TileSize; column++)
                {
                    Color pixel = notWinter[(y0 + row) * sheetWidth + x0 + column];
                    if (pixel.A < 128)
                        continue;
                    total++;
                    foreach (Color colour in groundPalette)
                    {
                        if (LooksSame(pixel, colour))
                        {
                            matched++;
                            break;
                        }
                    }
                }
            }
            return total == 0 || matched * 5 >= total * 3; // (nothing there in the other season: a snow drift on the ground)
        }

        /// <summary>Get whether a Buildings-layer tile is a snowy edge of the ground that should join the bare winter patches: a bank on or beside the water, an edge over snowy ground made of the ground's own colours (see <see cref="IsSnowyEdgeTile"/>), or the ground itself drawn on the Buildings layer.</summary>
        /// <param name="location">The location.</param>
        /// <param name="tile">The Buildings tile.</param>
        /// <param name="x">The tile's X position.</param>
        /// <param name="y">The tile's Y position.</param>
        /// <param name="target">What's shown.</param>
        /// <param name="other">The other season's tile sheet for the Buildings tile.</param>
        /// <param name="current">This season's pixels of that tile sheet (the same layout).</param>
        /// <param name="bounds">The Buildings tile's area in its tile sheet.</param>
        private bool IsBareEdge(GameLocation location, Tile tile, int x, int y, in SeasonTileTarget target, SheetData other, Color[] current, xTile.Dimensions.Rectangle bounds)
        {
            bool overlayIsWinter = target.OverlaySeason == Season.Winter;
            Color[] winter = overlayIsWinter ? other.Pixels : current;
            Color[] notWinter = overlayIsWinter ? current : other.Pixels;

            // nothing to clear without snow
            if (!HasSomeSnow(winter, other.Width, bounds.X, bounds.Y))
                return false;

            // a bank on or beside the water: any tile with a fair amount of snow (banks are mostly light blue snow and ice, with
            // water in them), unless it's part of a building (like a shop on a pier, whose roof is on the Front layer)
            if (IsWater(location, x, y) || IsWater(location, x, y + 1) || IsWater(location, x, y - 1) || IsWater(location, x - 1, y) || IsWater(location, x + 1, y))
                return !this.IsUnderBuilding(location, x, y, target.OverlaySeason);

            // a small object drawn on the map (a rock, a stall, a sign) keeps its winter look as a whole: only the snow on the ground
            // around it joins the patches (see SortObjectPixels), or a rock would turn brown one tile column at a time
            if (this.IsSmallObject(location, x, y))
                return false;

            // a snowy edge of the ground, like a ledge: the ground underneath has to be snowy in winter, and the edge made of the
            // colours of the ground around it the rest of the year (a ledge's dirt face isn't in the tile right under it, but it is
            // in the ground beside it)
            Layer? back = location.Map?.GetLayer("Back");
            if (back is null)
                return false;
            if (this.TryGetGroundLooks(back, x, y, target.OverlaySeason, out SheetData? groundWinter, out _, out xTile.Dimensions.Rectangle groundBounds)
                && IsMostlySnow(groundWinter.Pixels, groundWinter.Width, groundBounds.X, groundBounds.Y))
            {
                HashSet<Color> palette = new();
                for (int dy = -2; dy <= 2; dy++)
                {
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        if (this.TryGetGroundLooks(back, x + dx, y + dy, target.OverlaySeason, out _, out SheetData? notWinterSheet, out xTile.Dimensions.Rectangle area))
                            AddColours(notWinterSheet, area, palette);
                    }
                }

                if (IsSnowyEdgeTile(winter, notWinter, other.Width, bounds.X, bounds.Y, new List<Color>(palette)))
                    return true;
            }

            // or the ground itself drawn on the Buildings layer (some maps draw grass, a path's edge or the grass beside a cliff there)
            return this.LooksLikeGroundAround(location, tile, x, y, target.OverlaySeason, winter, notWinter, other.Width, bounds);
        }

        /// <summary>Get whether a tile that isn't walkable ground is still snowy ground that should join the bare winter patches, like the lip of a river bank on the Front layer, but not the undergrowth under the trees at a forest's edge (see <see cref="LooksLikeGroundAround"/>).</summary>
        /// <param name="location">The location.</param>
        /// <param name="tile">The tile.</param>
        /// <param name="x">The tile's X position.</param>
        /// <param name="y">The tile's Y position.</param>
        /// <param name="target">What's shown.</param>
        /// <param name="other">The other season's tile sheet for the tile.</param>
        /// <param name="current">This season's pixels of that tile sheet (the same layout).</param>
        /// <param name="bounds">The tile's area in its tile sheet.</param>
        private bool IsSnowyGround(GameLocation location, Tile tile, int x, int y, in SeasonTileTarget target, SheetData other, Color[] current, xTile.Dimensions.Rectangle bounds)
        {
            bool overlayIsWinter = target.OverlaySeason == Season.Winter;
            Color[] winter = overlayIsWinter ? other.Pixels : current;
            Color[] notWinter = overlayIsWinter ? current : other.Pixels;
            return HasSomeSnow(winter, other.Width, bounds.X, bounds.Y)
                && this.LooksLikeGroundAround(location, tile, x, y, target.OverlaySeason, winter, notWinter, other.Width, bounds);
        }

        /// <summary>Get whether a tile looks like the ground around it: one the map uses as walkable ground on its ground layer, or made of the colours of the walkable ground nearby in winter and the rest of the year alike, so not a bush, a tree trunk, a pile of snow, a roof or a rock face.</summary>
        /// <param name="location">The location.</param>
        /// <param name="tile">The tile.</param>
        /// <param name="x">The tile's X position.</param>
        /// <param name="y">The tile's Y position.</param>
        /// <param name="overlaySeason">The season shown on top of the current map.</param>
        /// <param name="winter">The tile sheet's winter pixels.</param>
        /// <param name="notWinter">The tile sheet's pixels in the other season (the same layout).</param>
        /// <param name="sheetWidth">The tile sheet's width in pixels.</param>
        /// <param name="bounds">The tile's area in its tile sheet.</param>
        private bool LooksLikeGroundAround(GameLocation location, Tile tile, int x, int y, Season overlaySeason, Color[] winter, Color[] notWinter, int sheetWidth, xTile.Dimensions.Rectangle bounds)
        {
            Layer? back = location.Map?.GetLayer("Back");
            if (back is null)
                return false;
            if (this.IsGroundTile(location, tile))
                return true;

            // the colours of the ground nearby: walkable ground on the ground layer, and ground drawn over it (some maps draw their
            // grass on the Front layer over dirt)
            Layer? buildings = location.Map!.GetLayer("Buildings");
            Layer? front = location.Map.GetLayer("Front");
            HashSet<Color> winterGround = new();
            HashSet<Color> otherGround = new();
            for (int dy = -2; dy <= 2; dy++)
            {
                for (int dx = -2; dx <= 2; dx++)
                {
                    int groundX = x + dx;
                    int groundY = y + dy;
                    if (groundX < 0 || groundY < 0 || groundX >= back.LayerWidth || groundY >= back.LayerHeight)
                        continue;
                    if (location.doesTileHaveProperty(groundX, groundY, "Type", "Back") is not (null or "Stone" or "Wood") // (not the foot of a cliff, a path or a bridge)
                        && this.TryGetGroundLooks(back, groundX, groundY, overlaySeason, out SheetData? winterSheet, out SheetData? notWinterSheet, out xTile.Dimensions.Rectangle area))
                    {
                        AddColours(winterSheet, area, winterGround);
                        AddColours(notWinterSheet, area, otherGround);
                    }
                    foreach (Layer? upper in new[] { buildings, front })
                    {
                        Tile? upperTile = upper != null && groundX < upper.LayerWidth && groundY < upper.LayerHeight ? upper.Tiles[groundX, groundY] : null;
                        if (upperTile != null && this.IsGroundTile(location, upperTile) && this.TryGetTileLooks(upperTile, overlaySeason, out SheetData? upperWinter, out SheetData? upperNotWinter, out xTile.Dimensions.Rectangle upperArea))
                        {
                            AddColours(upperWinter, upperArea, winterGround);
                            AddColours(upperNotWinter, upperArea, otherGround);
                        }
                    }
                }
            }
            return IsMostlyFrom(winter, sheetWidth, bounds.X, bounds.Y, winterGround)
                && IsMostlyFrom(notWinter, sheetWidth, bounds.X, bounds.Y, otherGround);
        }

        /// <summary>Get whether a map uses a tile as walkable ground on its ground layer (with a footstep type, except paths and bridges), like grass or a path's edge that some maps also draw on the Buildings or Front layer.</summary>
        /// <param name="location">The location.</param>
        /// <param name="tile">The tile.</param>
        private bool IsGroundTile(GameLocation location, Tile tile)
        {
            Map? map = location.Map;
            if (map is null || tile.TileSheet is null)
                return false;

            HashSet<(TileSheet Sheet, int Index)> ground = this.GroundTiles.GetValue(map, _ =>
            {
                HashSet<(TileSheet Sheet, int Index)> found = new();
                Layer? back = map.GetLayer("Back");
                for (int groundY = 0; back != null && groundY < back.LayerHeight; groundY++)
                {
                    for (int groundX = 0; groundX < back.LayerWidth; groundX++)
                    {
                        Tile? groundTile = back.Tiles[groundX, groundY];
                        if (groundTile?.TileSheet != null && location.doesTileHaveProperty(groundX, groundY, "Type", "Back") is not (null or "Stone" or "Wood"))
                            found.Add((groundTile.TileSheet, groundTile.TileIndex));
                    }
                }
                return found;
            });
            return ground.Contains((tile.TileSheet, tile.TileIndex));
        }

        /// <summary>Get whether a Buildings-layer tile is part of a small object drawn on the map, like a rock, a stall or a sign: a group of at most <see cref="SmallObjectTiles"/> touching Buildings tiles that aren't ground (see <see cref="IsGroundTile"/>). Cliffs, walls and buildings are bigger.</summary>
        /// <param name="location">The location.</param>
        /// <param name="x">The tile's X position.</param>
        /// <param name="y">The tile's Y position.</param>
        private bool IsSmallObject(GameLocation location, int x, int y)
        {
            Map? map = location.Map;
            Layer? buildings = map?.GetLayer("Buildings");
            if (map is null || buildings is null || x < 0 || y < 0 || x >= buildings.LayerWidth || y >= buildings.LayerHeight)
                return false;

            int[] sizes = this.ObjectSizes.GetValue(map, _ => this.FindObjectSizes(location, buildings));
            int size = sizes[y * buildings.LayerWidth + x];
            return size > 0 && size <= SmallObjectTiles;
        }

        /// <summary>Find the groups of touching Buildings-layer tiles that aren't ground (see <see cref="IsSmallObject"/>).</summary>
        /// <param name="location">The location.</param>
        /// <param name="buildings">The location's Buildings layer.</param>
        /// <returns>The size of each tile's group (row by row), or 0 for no tile or a ground tile.</returns>
        private int[] FindObjectSizes(GameLocation location, Layer buildings)
        {
            int width = buildings.LayerWidth;
            int height = buildings.LayerHeight;
            bool[] member = new bool[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    Tile? tile = buildings.Tiles[x, y];
                    member[y * width + x] = tile != null && !this.IsGroundTile(location, tile);
                }
            }

            int[] sizes = new int[width * height];
            bool[] seen = new bool[width * height];
            int[] queue = new int[width * height];
            for (int start = 0; start < member.Length; start++)
            {
                if (!member[start] || seen[start])
                    continue;

                // flood the group
                int head = 0;
                int tail = 0;
                queue[tail++] = start;
                seen[start] = true;
                while (head < tail)
                {
                    int index = queue[head++];
                    int x = index % width;
                    int y = index / width;
                    if (x > 0 && member[index - 1] && !seen[index - 1]) { seen[index - 1] = true; queue[tail++] = index - 1; }
                    if (x < width - 1 && member[index + 1] && !seen[index + 1]) { seen[index + 1] = true; queue[tail++] = index + 1; }
                    if (y > 0 && member[index - width] && !seen[index - width]) { seen[index - width] = true; queue[tail++] = index - width; }
                    if (y < height - 1 && member[index + width] && !seen[index + width]) { seen[index + width] = true; queue[tail++] = index + width; }
                }

                for (int i = 0; i < tail; i++)
                    sizes[queue[i]] = tail;
            }
            return sizes;
        }

        /// <summary>Get whether a map tile on a layer drawn over the ground is part of a small object that changes on its own, bit by bit (see <see cref="ModConfig.ChangeObjectsBitByBit"/>), like a tree made of map tiles, a bush, a stall, a sign or a rock (see <see cref="FindObjects"/>).</summary>
        /// <param name="location">The location.</param>
        /// <param name="layer">The tile's layer.</param>
        /// <param name="x">The tile's X position.</param>
        /// <param name="y">The tile's Y position.</param>
        /// <param name="overlaySeason">The season shown on top of the current map.</param>
        /// <param name="centreX">The X pixel position of the object's middle (16 pixels per tile).</param>
        /// <param name="centreY">The Y pixel position of the object's middle.</param>
        /// <param name="swapsWhole">Whether it's a different thing in each season, which switches on the first day of the season (see <see cref="ObjectGroup.SwapsWhole"/>).</param>
        private bool TryGetWholeObject(GameLocation location, Layer layer, int x, int y, Season overlaySeason, out int centreX, out int centreY, out bool swapsWhole)
        {
            centreX = centreY = 0;
            swapsWhole = false;
            Map? map = location.Map;
            if (map is null)
                return false;

            // (found again each day, or when the seasons change: the map or its tile sheets may have changed)
            Season season = location.GetSeason();
            if (!this.MapObjectsByMap.TryGetValue(map, out MapObjects? objects) || objects.DateKey != this.SheetsDateKey || objects.Season != season || objects.OverlaySeason != overlaySeason)
            {
                objects = this.FindObjects(location, map, season, overlaySeason);
                this.MapObjectsByMap.AddOrUpdate(map, objects);
            }

            if (x < 0 || y < 0 || x >= objects.Width || y >= objects.Height || !objects.Cells.TryGetValue(layer, out int[]? cells))
                return false;
            int index = cells[y * objects.Width + x];
            if (index <= 0)
                return false;

            ObjectGroup found = objects.Objects[index - 1];
            centreX = found.CentreX;
            centreY = found.CentreY;
            swapsWhole = found.SwapsWhole;
            return true;
        }

        /// <summary>Find the small objects drawn on a map that change on their own (see <see cref="TryGetWholeObject"/>).</summary>
        /// <param name="location">The location.</param>
        /// <param name="map">The location's map.</param>
        /// <param name="season">The location's season.</param>
        /// <param name="overlaySeason">The season shown on top of the current map.</param>
        /// <remarks>
        /// An object is a whole piece of art from a tile sheet placed on the map as it is: tiles on the Buildings, Front and AlwaysFront
        /// layers whose neighbours on the map are also their neighbours in the tile sheet, where the art doesn't carry on past the
        /// piece's edge in the tile sheet (like a tree, a bench, a sign or a rock), at most <see cref="SmallObjectTiles"/> tiles and
        /// <see cref="MaxObjectSpan"/> tiles across. Whole pieces whose art runs into each other on the map (like two trees side by
        /// side) are one object, and so are a few standing together on their own (like a stall built from two pieces). Cliffs, banks,
        /// walls, fences, roofs and paths are made of pieces cut from bigger art (the art carries on past their edges in the tile
        /// sheet), so they keep changing in patches like the ground beside them, and so does a small piece whose art runs into them
        /// on the map (like a tuft at the edge of a forest's canopy), anything on the water or only along its edge, and animated
        /// tiles.
        /// </remarks>
        private MapObjects FindObjects(GameLocation location, Map map, Season season, Season overlaySeason)
        {
            System.Diagnostics.Stopwatch timer = System.Diagnostics.Stopwatch.StartNew();
            Layer? back = map.GetLayer("Back");
            int width = back?.LayerWidth ?? 0;
            int height = back?.LayerHeight ?? 0;
            MapObjects objects = new(this.SheetsDateKey, season, overlaySeason, width, height);
            if (width <= 0 || height <= 0)
                return objects;

            // the tiles drawn over the ground that aren't ground themselves and show something, by layer (not animated tiles, like
            // the moving edge of the water or a lamp's flame)
            List<Layer> layers = new();
            foreach (List<KeyValuePair<Layer, int>> group in new[] { location.buildingLayers, location.frontLayers, location.alwaysFrontLayers })
            {
                foreach (KeyValuePair<Layer, int> pair in group)
                {
                    if (!layers.Contains(pair.Key))
                        layers.Add(pair.Key);
                }
            }
            int area = width * height;
            Tile?[] tiles = new Tile?[layers.Count * area];
            xTile.Dimensions.Rectangle[] bounds = new xTile.Dimensions.Rectangle[tiles.Length];
            Dictionary<(TileSheet Sheet, int Index), bool> candidates = new(); // (whether a sheet tile can be part of a piece; maps repeat the same tiles a lot)
            for (int slot = 0; slot < layers.Count; slot++)
            {
                Layer layer = layers[slot];
                int layerWidth = Math.Min(width, layer.LayerWidth);
                int layerHeight = Math.Min(height, layer.LayerHeight);
                for (int y = 0; y < layerHeight; y++)
                {
                    for (int x = 0; x < layerWidth; x++)
                    {
                        Tile? tile = layer.Tiles[x, y];
                        if (tile?.TileSheet is null || tile is AnimatedTile || !TryGetOrientation(tile, out int orientation) || orientation != 0)
                            continue;
                        if (!candidates.TryGetValue((tile.TileSheet, tile.TileIndex), out bool candidate))
                            candidates[(tile.TileSheet, tile.TileIndex)] = candidate = !this.IsGroundTile(location, tile) && (this.ShowsAnything(tile) || this.ShowsAnything(tile, overlaySeason));
                        if (!candidate)
                            continue; // (a tile that's empty in one season but not the other, like the top of a winter tree, is part of the piece)
                        int node = slot * area + y * width + x;
                        tiles[node] = tile;
                        bounds[node] = tile.TileSheet.GetTileImageBounds(tile.TileIndex);
                    }
                }
            }

            // link tiles whose neighbours on the map are also their neighbours in the tile sheet: pieces of art placed as they are
            int[] parent = new int[tiles.Length];
            for (int i = 0; i < parent.Length; i++)
                parent[i] = i;
            for (int slot = 0; slot < layers.Count; slot++)
            {
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int node = slot * area + y * width + x;
                        Tile? tile = tiles[node];
                        if (tile is null)
                            continue;
                        xTile.Dimensions.Rectangle here = bounds[node];
                        for (int other = 0; other < layers.Count; other++)
                        {
                            int right = other * area + y * width + x + 1;
                            if (x + 1 < width && tiles[right]?.TileSheet == tile.TileSheet && bounds[right].X == here.X + TileSize && bounds[right].Y == here.Y)
                                Union(parent, node, right);
                            int down = other * area + (y + 1) * width + x;
                            if (y + 1 < height && tiles[down]?.TileSheet == tile.TileSheet && bounds[down].Y == here.Y + TileSize && bounds[down].X == here.X)
                                Union(parent, node, down);
                            int same = other * area + y * width + x;
                            if (other > slot && tiles[same]?.TileSheet == tile.TileSheet && bounds[same].X == here.X && bounds[same].Y == here.Y)
                                Union(parent, node, same);
                        }
                    }
                }
            }
            Dictionary<int, List<int>> pieces = new();
            int[] pieceOf = new int[tiles.Length];
            for (int node = 0; node < tiles.Length; node++)
            {
                if (tiles[node] is null)
                {
                    pieceOf[node] = -1;
                    continue;
                }
                int root = Find(parent, node);
                pieceOf[node] = root;
                if (!pieces.TryGetValue(root, out List<int>? members))
                    pieces[root] = members = new List<int>();
                members.Add(node);
            }

            // which pieces are whole pieces of art (not on the water or only along its edge, like a bank)
            Dictionary<int, bool> whole = new();
            Dictionary<int, ObjectGroup> extents = new();
            foreach ((int root, List<int> members) in pieces)
            {
                ObjectGroup extent = GetExtent(members, area, width);
                extents[root] = extent;
                bool onWater = false;
                bool allByWater = true;
                foreach (int node in members)
                {
                    int x = node % area % width;
                    int y = node % area / width;
                    onWater |= IsWater(location, x, y);
                    allByWater &= IsWater(location, x - 1, y) || IsWater(location, x + 1, y) || IsWater(location, x, y - 1) || IsWater(location, x, y + 1);
                }
                whole[root] = !onWater && !allByWater && this.IsWholePiece(tiles[root]!.TileSheet, members, bounds, overlaySeason, layers, area, width, height);
            }

            // whole pieces whose art runs into each other on the map are one object (like two trees side by side); a small piece
            // whose art runs into a piece cut from bigger art (like a tuft at the edge of a forest's canopy) is part of that instead
            int[] cluster = new int[tiles.Length];
            for (int i = 0; i < cluster.Length; i++)
                cluster[i] = i;
            List<int> attached = new();
            foreach ((int root, List<int> members) in pieces)
            {
                if (!whole[root])
                    continue;

                // (the piece's tiles by map cell, so each edge only looks at the tiles on its own cell: big pieces like a cliff or a
                // building have hundreds of tiles)
                Dictionary<int, List<int>> pieceCells = new();
                foreach (int node in members)
                {
                    if (!pieceCells.TryGetValue(node % area, out List<int>? onCell))
                        pieceCells[node % area] = onCell = new List<int>(1);
                    onCell.Add(node);
                }

                int outline = 0;
                int attachedPixels = 0;
                bool touchesCut = false;
                foreach ((int cell, List<int> cellNodes) in pieceCells)
                {
                    int x = cell % width;
                    int y = cell / width;
                    for (int side = 0; side < 4; side++)
                    {
                        (int dx, int dy) = side switch { 0 => (1, 0), 1 => (-1, 0), 2 => (0, 1), _ => (0, -1) };
                        int nx = x + dx;
                        int ny = y + dy;
                        bool inside = nx >= 0 && ny >= 0 && nx < width && ny < height;
                        if (inside && pieceCells.ContainsKey(ny * width + nx))
                            continue;
                        outline += TileSize;
                        if (!inside)
                            continue;

                        int most = 0;
                        foreach (int node in cellNodes)
                        {
                            for (int other = 0; other < layers.Count; other++)
                            {
                                int next = other * area + ny * width + nx;
                                if (tiles[next] is null || pieceOf[next] == root)
                                    continue;
                                int touching = this.CountTouching(tiles[node]!, bounds[node], tiles[next]!, bounds[next], side);
                                if (touching < ArtCarriesOn)
                                    continue;
                                if (whole[pieceOf[next]])
                                    Union(cluster, root, pieceOf[next]);
                                else
                                {
                                    touchesCut = true;
                                    most = Math.Max(most, touching);
                                }
                            }
                        }
                        attachedPixels += most;
                    }
                }
                if (touchesCut && (extents[root].Tiles < MinAttachedObjectTiles || attachedPixels > outline * MaxOutlineAttachedShare))
                    attached.Add(root);
            }
            foreach (int root in attached)
                whole[root] = false;

            // each cluster of whole pieces is one object if it's small
            Dictionary<int, ObjectGroup> clusterExtents = new();
            foreach ((int root, List<int> members) in pieces)
            {
                if (!whole[root])
                    continue;
                int top = Find(cluster, root);
                ObjectGroup extent = extents[root];
                clusterExtents[top] = clusterExtents.TryGetValue(top, out ObjectGroup sofar) ? sofar.Plus(extent) : extent;
            }
            foreach (int root in pieces.Keys)
            {
                if (whole[root] && !clusterExtents[Find(cluster, root)].IsSmall)
                    whole[root] = false;
            }

            // the groups of touching map tiles (over every layer): a small group made only of whole pieces is one object (like a stall
            // built from two pieces of art standing on its own)
            int[] cellGroup = new int[area];
            List<ObjectGroup> groupInfo = new() { default };
            List<bool> groupWhole = new() { false };
            int[] queue = new int[area];
            for (int start = 0; start < area; start++)
            {
                if (cellGroup[start] != 0 || !HasTile(tiles, layers.Count, area, start))
                    continue;
                int id = groupInfo.Count;
                int head = 0;
                int tail = 0;
                queue[tail++] = start;
                cellGroup[start] = id;
                int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
                while (head < tail)
                {
                    int cell = queue[head++];
                    int x = cell % width;
                    int y = cell / width;
                    minX = Math.Min(minX, x);
                    minY = Math.Min(minY, y);
                    maxX = Math.Max(maxX, x);
                    maxY = Math.Max(maxY, y);
                    for (int side = 0; side < 4; side++)
                    {
                        int next = side switch
                        {
                            0 => x > 0 ? cell - 1 : -1,
                            1 => x < width - 1 ? cell + 1 : -1,
                            2 => y > 0 ? cell - width : -1,
                            _ => y < height - 1 ? cell + width : -1
                        };
                        if (next >= 0 && cellGroup[next] == 0 && HasTile(tiles, layers.Count, area, next))
                        {
                            cellGroup[next] = id;
                            queue[tail++] = next;
                        }
                    }
                }
                ObjectGroup info = new(tail, minX, minY, maxX, maxY);
                groupInfo.Add(info);
                groupWhole.Add(info.IsSmall);
            }
            foreach (int root in pieces.Keys)
            {
                if (!whole[root])
                    groupWhole[cellGroup[root % area]] = false;
            }

            // the objects
            int[] groupObject = new int[groupInfo.Count];
            Dictionary<int, int> clusterObject = new();
            int alone = 0;
            int beside = 0;
            foreach ((int root, List<int> members) in pieces)
            {
                int objectIndex;
                int group = cellGroup[root % area];
                if (groupWhole[group])
                {
                    if (groupObject[group] == 0)
                    {
                        objects.Objects.Add(groupInfo[group]);
                        groupObject[group] = objects.Objects.Count;
                        alone++;
                    }
                    objectIndex = groupObject[group];
                }
                else if (whole[root])
                {
                    int top = Find(cluster, root);
                    if (!clusterObject.TryGetValue(top, out objectIndex))
                    {
                        objects.Objects.Add(clusterExtents[top]);
                        clusterObject[top] = objectIndex = objects.Objects.Count;
                        beside++;
                    }
                }
                else
                    continue;

                foreach (int node in members)
                {
                    Layer layer = layers[node / area];
                    if (!objects.Cells.TryGetValue(layer, out int[]? cells))
                        objects.Cells[layer] = cells = new int[area];
                    cells[node % area] = objectIndex;
                }
            }

            // a small object that's a different thing in each season (like the flower bed decoration in town) switches as a whole on
            // the first day of the season, like the game's own: two different things mixed bit by bit look broken (and the part the
            // new one doesn't cover can't be cleared away on the Front layers without painting over people behind it), while a
            // tree's leaves can fall and grow bit by bit
            int swapped = 0;
            if (objects.Objects.Count > 0)
            {
                int[] counted = new int[objects.Objects.Count];
                int[] differ = new int[objects.Objects.Count];
                KeptPixels.TileScratch scratch = new();
                Dictionary<(TileSheet Sheet, int Index), bool?> drawnDifferently = new(); // (maps repeat the same tiles a lot)
                foreach ((Layer layer, int[] cells) in objects.Cells)
                {
                    for (int cell = 0; cell < cells.Length; cell++)
                    {
                        int index = cells[cell];
                        int x = cell % width;
                        int y = cell / width;
                        if (index <= 0 || x >= layer.LayerWidth || y >= layer.LayerHeight || layer.Tiles[x, y] is not Tile tile || tile.TileSheet is null)
                            continue;
                        if (!drawnDifferently.TryGetValue((tile.TileSheet, tile.TileIndex), out bool? different))
                            drawnDifferently[(tile.TileSheet, tile.TileIndex)] = different = this.IsDrawnDifferently(tile, season, scratch);
                        if (different is null)
                            continue;
                        counted[index - 1]++;
                        if (different.Value)
                            differ[index - 1]++;
                    }
                }
                for (int i = 0; i < counted.Length; i++)
                {
                    if (counted[i] > 0 && differ[i] >= counted[i] * SwapTileShare)
                    {
                        objects.Objects[i] = objects.Objects[i].SwappedWhole();
                        swapped++;
                    }
                }
            }

            this.Monitor.Log($"Found {alone + beside} small things drawn on the map in {location.NameOrUniqueName} that change on their own, bit by bit ({alone} standing on their own, {beside} next to something else; {swapped} are a different thing each season, which switch on day 1) in {timer.Elapsed.TotalMilliseconds:0.0} ms.", LogLevel.Trace);
            return objects;

            static bool HasTile(Tile?[] tiles, int layerCount, int area, int cell)
            {
                for (int slot = 0; slot < layerCount; slot++)
                {
                    if (tiles[slot * area + cell] != null)
                        return true;
                }
                return false;
            }

            static ObjectGroup GetExtent(List<int> members, int area, int width)
            {
                HashSet<int> cells = new();
                int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
                foreach (int node in members)
                {
                    int cell = node % area;
                    cells.Add(cell);
                    minX = Math.Min(minX, cell % width);
                    minY = Math.Min(minY, cell / width);
                    maxX = Math.Max(maxX, cell % width);
                    maxY = Math.Max(maxY, cell / width);
                }
                return new ObjectGroup(cells.Count, minX, minY, maxX, maxY);
            }
        }

        /// <summary>Count how many pixels of a map tile's art touch the art of the tile next to it on the map, across their shared edge.</summary>
        /// <param name="tile">The tile.</param>
        /// <param name="tileBounds">The tile's area in its tile sheet image.</param>
        /// <param name="next">The tile next to it.</param>
        /// <param name="nextBounds">The next tile's area in its tile sheet image.</param>
        /// <param name="side">Which side the next tile is on: 0 right, 1 left, 2 below, 3 above.</param>
        private int CountTouching(Tile tile, xTile.Dimensions.Rectangle tileBounds, Tile next, xTile.Dimensions.Rectangle nextBounds, int side)
        {
            SheetData? a = string.IsNullOrEmpty(tile.TileSheet?.ImageSource) ? null : this.LoadSheet(tile.TileSheet.ImageSource);
            SheetData? b = string.IsNullOrEmpty(next.TileSheet?.ImageSource) ? null : this.LoadSheet(next.TileSheet.ImageSource);
            if (a is null || b is null || !IsInside(tileBounds, a) || !IsInside(nextBounds, b))
                return 0;
            return CountTouching(a, tileBounds.X, tileBounds.Y, b, nextBounds.X, nextBounds.Y, side);
        }

        /// <summary>Count how many pixels of two tiles' art touch across their shared edge.</summary>
        /// <param name="a">The first tile's image.</param>
        /// <param name="ax0">The first tile's X pixel position in its image.</param>
        /// <param name="ay0">The first tile's Y pixel position in its image.</param>
        /// <param name="b">The second tile's image.</param>
        /// <param name="bx0">The second tile's X pixel position in its image.</param>
        /// <param name="by0">The second tile's Y pixel position in its image.</param>
        /// <param name="side">Which side of the first tile the second one is on: 0 right, 1 left, 2 below, 3 above.</param>
        private static int CountTouching(SheetData a, int ax0, int ay0, SheetData b, int bx0, int by0, int side)
        {
            int touching = 0;
            for (int i = 0; i < TileSize; i++)
            {
                (int ax, int ay, int bx, int by) = side switch
                {
                    0 => (TileSize - 1, i, 0, i),
                    1 => (0, i, TileSize - 1, i),
                    2 => (i, TileSize - 1, i, 0),
                    _ => (i, 0, i, TileSize - 1)
                };
                if (a.Pixels[(ay0 + ay) * a.Width + ax0 + ax].A >= 128 && b.Pixels[(by0 + by) * b.Width + bx0 + bx].A >= 128)
                    touching++;
            }
            return touching;
        }

        /// <summary>Get whether the tiles of a piece placed on the map are a whole piece of art in their tile sheet: the art (this season or the other one) hardly carries on past the piece's edges into the tiles next to it in the tile sheet (see <see cref="MaxArtCarriedShare"/>), like a tree, a sign or a bench, rather than a piece cut from a cliff, a bank, a fence or a wall.</summary>
        /// <param name="sheet">The tile sheet.</param>
        /// <param name="members">The piece's tiles (see <see cref="FindObjects"/>).</param>
        /// <param name="bounds">Each tile's area in the tile sheet image.</param>
        /// <param name="overlaySeason">The season shown on top of the current map.</param>
        /// <param name="layers">The map layers drawn over the ground (the members' layer slots index this list).</param>
        /// <param name="area">The number of tiles in a map layer.</param>
        /// <param name="width">The map width in tiles.</param>
        /// <param name="height">The map height in tiles.</param>
        /// <remarks>A piece the map draws nothing around (over the ground, on any side) stands on its own, so it's whole whatever its art does in the tile sheet: like the flower bed decoration in town, whose autumn hay bales carry on in the tile sheet but not on the map, so it changes as a whole instead of its winter tree arriving half at a time. A piece with art next to it (like the end of a fence, or a cliff) is still checked, so it keeps changing in patches with the rest.</remarks>
        private bool IsWholePiece(TileSheet sheet, List<int> members, xTile.Dimensions.Rectangle[] bounds, Season overlaySeason, List<Layer> layers, int area, int width, int height)
        {
            HashSet<(int X, int Y)> footprint = new();
            HashSet<int> cells = new();
            foreach (int node in members)
            {
                footprint.Add((bounds[node].X, bounds[node].Y));
                cells.Add(node % area);
            }

            // a piece standing on its own on the map
            bool alone = true;
            foreach (int cell in cells)
            {
                int x = cell % width;
                int y = cell / width;
                for (int side = 0; side < 4 && alone; side++)
                {
                    (int dx, int dy) = side switch { 0 => (1, 0), 1 => (-1, 0), 2 => (0, 1), _ => (0, -1) };
                    int nx = x + dx;
                    int ny = y + dy;
                    if (nx >= 0 && ny >= 0 && nx < width && ny < height && !cells.Contains(ny * width + nx) && DrawsOverGroundAt(layers, nx, ny, width, height))
                        alone = false;
                }
                if (!alone)
                    break;
            }
            if (alone)
                return true;

            SheetData? now = string.IsNullOrEmpty(sheet.ImageSource) ? null : this.LoadSheet(sheet.ImageSource);
            SheetData? other = now != null && this.TryGetOtherSheet(sheet.ImageSource, overlaySeason, out _, out SheetData? found) ? found : null;
            if (now is null)
                return false;

            foreach (SheetData? data in new[] { now, other })
            {
                if (data is null)
                    continue;

                // how much of the piece's outline the art carries on past, into the tiles next to it in the tile sheet (a little is
                // fine: a map may swap a corner of one tree for a piece of the tree next to it)
                int outline = 0;
                int carried = 0;
                foreach ((int x0, int y0) in footprint)
                {
                    if (x0 < 0 || y0 < 0 || x0 + TileSize > data.Width || y0 + TileSize > data.Height)
                        return false;
                    for (int side = 0; side < 4; side++)
                    {
                        (int dx, int dy) = side switch { 0 => (1, 0), 1 => (-1, 0), 2 => (0, 1), _ => (0, -1) };
                        int nx = x0 + dx * TileSize;
                        int ny = y0 + dy * TileSize;
                        if (footprint.Contains((nx, ny)))
                            continue;
                        outline += TileSize;
                        if (nx < 0 || ny < 0 || nx + TileSize > data.Width || ny + TileSize > data.Height)
                            continue;
                        int touching = CountTouching(data, x0, y0, data, nx, ny, side);
                        if (touching >= ArtCarriesOn)
                            carried += touching;
                    }
                }
                if (carried > outline * MaxArtCarriedShare)
                    return false;
            }
            return true;
        }

        /// <summary>Get whether a map tile's art is a different drawing in spring, summer and fall rather than the same drawing in other colours (see <see cref="DrawnDifferentlyShare"/>), or <c>null</c> if that can't be told (a tile sheet without those seasonal versions, or a tile that's nearly empty in all of them).</summary>
        /// <param name="tile">The map tile.</param>
        /// <param name="currentSeason">The location's season (its own tile sheet is the one loaded now).</param>
        /// <param name="scratch">Reusable buffers.</param>
        /// <remarks>Winter isn't compared: snow and bare branches make a tree look like another drawing, while the decorations that change each season are different things in the other seasons too.</remarks>
        private bool? IsDrawnDifferently(Tile tile, Season currentSeason, KeptPixels.TileScratch scratch)
        {
            TileSheet? sheet = tile.TileSheet;
            if (sheet is null || string.IsNullOrEmpty(sheet.ImageSource))
                return null;
            xTile.Dimensions.Rectangle bounds = sheet.GetTileImageBounds(tile.TileIndex);

            Season[] seasons = { Season.Spring, Season.Summer, Season.Fall };
            SheetData[] versions = new SheetData[seasons.Length];
            for (int i = 0; i < seasons.Length; i++)
            {
                SheetData? data = seasons[i] == currentSeason
                    ? this.LoadSheet(sheet.ImageSource)
                    : this.TryGetOtherSheet(sheet.ImageSource, seasons[i], out _, out SheetData? found) ? found : null;
                if (data is null || !IsInside(bounds, data))
                    return null;
                versions[i] = data;
            }

            int seen = 0;
            bool different = false;
            for (int a = 0; a < versions.Length; a++)
            {
                for (int b = a + 1; b < versions.Length; b++)
                {
                    float one = KeptPixels.GetStructureShare(versions[a].Pixels, versions[a].Width, versions[b].Pixels, versions[b].Width, bounds.X, bounds.Y, skipSnow: false, scratch, out int visible);
                    float two = KeptPixels.GetStructureShare(versions[b].Pixels, versions[b].Width, versions[a].Pixels, versions[a].Width, bounds.X, bounds.Y, skipSnow: false, scratch, out _);
                    seen = Math.Max(seen, visible);
                    different |= Math.Max(one, two) >= DrawnDifferentlyShare;
                }
            }
            return seen >= TileSize ? different : null; // (a tile with fewer than a row's worth of pixels can't be judged)
        }

        /// <summary>Get whether the map draws anything over the ground on a tile (on the Buildings, Front or AlwaysFront layers).</summary>
        /// <param name="layers">The map layers drawn over the ground.</param>
        /// <param name="x">The tile's X position.</param>
        /// <param name="y">The tile's Y position.</param>
        /// <param name="width">The map width in tiles.</param>
        /// <param name="height">The map height in tiles.</param>
        private static bool DrawsOverGroundAt(List<Layer> layers, int x, int y, int width, int height)
        {
            if (x < 0 || y < 0 || x >= width || y >= height)
                return false;
            foreach (Layer layer in layers)
            {
                if (x < layer.LayerWidth && y < layer.LayerHeight && layer.Tiles[x, y] != null)
                    return true;
            }
            return false;
        }

        /// <summary>Find the root of a node in a union-find forest (see <see cref="FindObjects"/>).</summary>
        private static int Find(int[] parent, int node)
        {
            while (parent[node] != node)
            {
                parent[node] = parent[parent[node]];
                node = parent[node];
            }
            return node;
        }

        /// <summary>Join two nodes' sets in a union-find forest.</summary>
        private static void Union(int[] parent, int a, int b)
        {
            int rootA = Find(parent, a);
            int rootB = Find(parent, b);
            if (rootA != rootB)
                parent[rootA] = rootB;
        }

        /// <summary>Get whether a map tile shows anything (some maps put see-through tiles on the Buildings layer just to block the way).</summary>
        /// <param name="tile">The map tile.</param>
        private bool ShowsAnything(Tile tile)
        {
            TileSheet? sheet = tile.TileSheet;
            SheetData? pixels = sheet is null || string.IsNullOrEmpty(sheet.ImageSource) ? null : this.LoadSheet(sheet.ImageSource);
            return this.ShowsAnything(tile, pixels);
        }

        /// <summary>Get whether a map tile shows anything in another season's version of its tile sheet (false if there's none).</summary>
        /// <param name="tile">The map tile.</param>
        /// <param name="season">The season.</param>
        private bool ShowsAnything(Tile tile, Season season)
        {
            TileSheet? sheet = tile.TileSheet;
            if (sheet is null || string.IsNullOrEmpty(sheet.ImageSource) || !this.TryGetOtherSheet(sheet.ImageSource, season, out _, out SheetData? other))
                return false;
            return this.ShowsAnything(tile, other);
        }

        /// <summary>Get whether a map tile shows anything in a version of its tile sheet.</summary>
        /// <param name="tile">The map tile.</param>
        /// <param name="pixels">The tile sheet's pixels, or <c>null</c> if unknown.</param>
        private bool ShowsAnything(Tile tile, SheetData? pixels)
        {
            TileSheet? sheet = tile.TileSheet;
            if (pixels is null)
                return true; // (can't tell)
            xTile.Dimensions.Rectangle bounds = sheet!.GetTileImageBounds(tile.TileIndex);
            if (!IsInside(bounds, pixels))
                return true;

            for (int row = 0; row < TileSize; row++)
            {
                for (int column = 0; column < TileSize; column++)
                {
                    if (pixels.Pixels[(bounds.Y + row) * pixels.Width + bounds.X + column].A >= 128)
                        return true;
                }
            }
            return false;
        }

        /// <summary>Collect the colours of the walkable ground near a map tile (on the ground layer, with a footstep type, except paths and bridges), this season and in the other season.</summary>
        /// <param name="location">The location.</param>
        /// <param name="x">The tile's X position.</param>
        /// <param name="y">The tile's Y position.</param>
        /// <param name="overlaySeason">The season shown on top of the current map.</param>
        /// <param name="now">Receives the colours this season.</param>
        /// <param name="other">Receives the colours in the other season.</param>
        private void GetGroundColours(GameLocation location, int x, int y, Season overlaySeason, HashSet<Color> now, HashSet<Color> other)
        {
            now.Clear();
            other.Clear();
            Layer? back = location.Map?.GetLayer("Back");
            if (back is null)
                return;

            for (int dy = -2; dy <= 2; dy++)
            {
                for (int dx = -2; dx <= 2; dx++)
                {
                    int groundX = x + dx;
                    int groundY = y + dy;
                    if (groundX < 0 || groundY < 0 || groundX >= back.LayerWidth || groundY >= back.LayerHeight)
                        continue;
                    Tile? tile = back.Tiles[groundX, groundY];
                    TileSheet? sheet = tile?.TileSheet;
                    if (tile is null || sheet is null || string.IsNullOrEmpty(sheet.ImageSource)
                        || location.doesTileHaveProperty(groundX, groundY, "Type", "Back") is null or "Stone" or "Wood")
                        continue;

                    foreach (Color colour in this.GetTileColours(sheet.ImageSource, sheet, tile.TileIndex))
                        now.Add(colour);
                    if (this.TryGetOtherSheet(sheet.ImageSource, overlaySeason, out string otherPath, out _))
                    {
                        foreach (Color colour in this.GetTileColours(otherPath, sheet, tile.TileIndex))
                            other.Add(colour);
                    }
                }
            }
        }

        /// <summary>Get the colour changes that belong to a map's paving rather than to the ground around it (see <see cref="VotePavingColours"/>), found once per map, day and season.</summary>
        /// <param name="state">The screen state (for the map's paved areas).</param>
        /// <param name="location">The location.</param>
        /// <param name="overlaySeason">The season shown on top of the current map.</param>
        /// <returns>The colour changes (see <see cref="PackPair"/>), or <c>null</c> if the map has no paved areas.</returns>
        private HashSet<ulong>? GetPavingColours(ScreenState state, GameLocation location, Season overlaySeason)
        {
            Map? map = location.Map;
            Layer? back = map?.GetLayer("Back");
            if (map is null || back is null)
                return null;
            if (this.PavingColoursByMap.TryGetValue(map, out PavingColours? known) && known.DateKey == this.SheetsDateKey && known.OverlaySeason == overlaySeason
                && known.Width == back.LayerWidth && known.Height == back.LayerHeight)
                return known.Pairs;

            // how often each tile is used in a paved area and elsewhere on the map
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            byte[] paving = state.GetPavedTiles();
            Dictionary<(TileSheet Sheet, int Index), (int Paved, int Elsewhere)> uses = new();
            bool anyPaved = false;
            for (int y = 0; y < back.LayerHeight; y++)
            {
                for (int x = 0; x < back.LayerWidth; x++)
                {
                    Tile? tile = back.Tiles[x, y];
                    if (tile?.TileSheet is null)
                        continue;
                    bool paved = paving.Length > 0 && paving[y * back.LayerWidth + x] == PavedTile;
                    anyPaved |= paved;
                    var key = (tile.TileSheet, tile.TileIndex);
                    uses.TryGetValue(key, out var count);
                    uses[key] = paved ? (count.Paved + 1, count.Elsewhere) : (count.Paved, count.Elsewhere + 1);
                }
            }

            // then which of their pixels' colour changes are seen more on the paving
            HashSet<ulong>? pairs = null;
            if (anyPaved)
            {
                List<(Color[] Now, Color[] Other, int Paved, int Elsewhere)> tiles = new();
                foreach (var use in uses)
                {
                    (TileSheet sheet, int index) = use.Key;
                    if (string.IsNullOrEmpty(sheet.ImageSource) || !this.TryGetOtherSheet(sheet.ImageSource, overlaySeason, out _, out SheetData? other))
                        continue;
                    SheetData? current = this.LoadSheet(sheet.ImageSource);
                    xTile.Dimensions.Rectangle bounds = sheet.GetTileImageBounds(index);
                    if (current is null || current.Width != other.Width || current.Height != other.Height || !IsInside(bounds, current))
                        continue;

                    Color[] now = new Color[TileSize * TileSize];
                    Color[] next = new Color[TileSize * TileSize];
                    for (int row = 0; row < TileSize; row++)
                    {
                        Array.Copy(current.Pixels, (bounds.Y + row) * current.Width + bounds.X, now, row * TileSize, TileSize);
                        Array.Copy(other.Pixels, (bounds.Y + row) * other.Width + bounds.X, next, row * TileSize, TileSize);
                    }
                    tiles.Add((now, next, use.Value.Paved, use.Value.Elsewhere));
                }
                pairs = VotePavingColours(tiles);
                double milliseconds = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                this.Monitor.Log($"Found {pairs.Count} paving colours on {location.NameOrUniqueName} ({uses.Count} different ground tiles) in {milliseconds:0.0} ms.", LogLevel.Trace);
            }

            this.PavingColoursByMap.AddOrUpdate(map, new PavingColours(this.SheetsDateKey, overlaySeason, back.LayerWidth, back.LayerHeight, pairs));
            return pairs;
        }

        /// <summary>Work out which colour changes belong to a map's paving: those seen more often on its paved areas than anywhere else on the map.</summary>
        /// <param name="tiles">Each tile used on the map's ground: its pixels this season and in the other season (16x16, row by row), and how many times it's used in a paved area and elsewhere.</param>
        /// <returns>The colour changes that belong to the paving (see <see cref="PackPair"/>).</returns>
        /// <remarks>
        /// Paved areas are found from the map's tile types, a tile at a time, but the art doesn't always line up with them: the
        /// first stepping stones of a path can touch a bridge (so they count as part of it), a stone strip can have the sand
        /// beside it marked as stone too, and a town square's last row of cobbles can be drawn on the tiles around it. Going by
        /// how each pixel changes instead keeps the paving's even fade and the ground's patches apart at the art's own edges, so
        /// neither stops in a straight line along a tile.
        /// </remarks>
        internal static HashSet<ulong> VotePavingColours(IReadOnlyList<(Color[] Now, Color[] Other, int Paved, int Elsewhere)> tiles)
        {
            // the colour changes on paved tiles
            Dictionary<ulong, int> balance = new();
            foreach (var tile in tiles)
            {
                if (tile.Paved <= 0)
                    continue;
                for (int i = 0; i < tile.Now.Length; i++)
                {
                    if (!LooksSame(tile.Other[i], tile.Now[i]))
                        balance[PackPair(tile.Now[i], tile.Other[i])] = 0;
                }
            }

            // how often each is seen on paved tiles, against everywhere else
            foreach (var tile in tiles)
            {
                for (int i = 0; i < tile.Now.Length; i++)
                {
                    ulong pair = PackPair(tile.Now[i], tile.Other[i]);
                    if (balance.TryGetValue(pair, out int votes))
                        balance[pair] = votes + tile.Paved - tile.Elsewhere;
                }
            }

            HashSet<ulong> paving = new();
            foreach (var entry in balance)
            {
                if (entry.Value > 0)
                    paving.Add(entry.Key);
            }
            return paving;
        }

        /// <summary>Get the ground tiles of a map with a decoration drawn in one of the two seasons only (see <see cref="FindGroundDecorations"/>), found once per map, day and season.</summary>
        /// <param name="location">The location.</param>
        /// <param name="overlaySeason">The season shown on top of the current map.</param>
        /// <returns>The tiles by tile sheet and index, or <c>null</c> if there are none. Not when winter is one of the seasons: the snow comes and goes in patches on purpose, and the bare patches and snow rims have their own rules.</returns>
        private Dictionary<(TileSheet Sheet, int Index), GroundDecoration>? GetGroundDecorations(GameLocation location, Season overlaySeason)
        {
            Map? map = location.Map;
            Layer? back = map?.GetLayer("Back");
            if (map is null || back is null || overlaySeason == Season.Winter || location.GetSeason() == Season.Winter)
                return null;
            if (this.GroundDecorationsByMap.TryGetValue(map, out GroundDecorations? known) && known.DateKey == this.SheetsDateKey && known.OverlaySeason == overlaySeason
                && known.Width == back.LayerWidth && known.Height == back.LayerHeight)
                return known.Tiles;

            // how often each tile is used on the ground (not the moving ones, like the water's, which change in their own way)
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            Dictionary<(TileSheet Sheet, int Index), int> uses = new();
            foreach (KeyValuePair<Layer, int> entry in location.backgroundLayers)
            {
                Layer ground = entry.Key;
                for (int y = 0; y < ground.LayerHeight; y++)
                {
                    for (int x = 0; x < ground.LayerWidth; x++)
                    {
                        Tile? tile = ground.Tiles[x, y];
                        if (tile?.TileSheet is null || tile is AnimatedTile)
                            continue;
                        var key = (tile.TileSheet, tile.TileIndex);
                        uses.TryGetValue(key, out int count);
                        uses[key] = count + 1;
                    }
                }
            }

            // their pixels in each season
            List<(TileSheet Sheet, int Index)> keys = new(uses.Count);
            List<(Color[] Now, Color[] Other, int Uses)> tiles = new(uses.Count);
            foreach (var use in uses)
            {
                (TileSheet sheet, int index) = use.Key;
                if (string.IsNullOrEmpty(sheet.ImageSource) || !this.TryGetOtherSheet(sheet.ImageSource, overlaySeason, out _, out SheetData? other))
                    continue;
                SheetData? current = this.LoadSheet(sheet.ImageSource);
                xTile.Dimensions.Rectangle bounds = sheet.GetTileImageBounds(index);
                if (current is null || current.Width != other.Width || current.Height != other.Height || !IsInside(bounds, current))
                    continue;

                Color[] now = new Color[TileSize * TileSize];
                Color[] next = new Color[TileSize * TileSize];
                for (int row = 0; row < TileSize; row++)
                {
                    Array.Copy(current.Pixels, (bounds.Y + row) * current.Width + bounds.X, now, row * TileSize, TileSize);
                    Array.Copy(other.Pixels, (bounds.Y + row) * other.Width + bounds.X, next, row * TileSize, TileSize);
                }
                keys.Add(use.Key);
                tiles.Add((now, next, use.Value));
            }

            Color[]?[] found = FindGroundDecorations(tiles);
            Dictionary<(TileSheet Sheet, int Index), GroundDecoration>? decorations = null;
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] is not Color[] without)
                    continue;
                byte[] side = new byte[without.Length];
                for (int p = 0; p < without.Length; p++)
                    side[p] = without[p] == tiles[i].Other[p] ? (byte)0 : without[p] == tiles[i].Now[p] ? (byte)1 : (byte)2;
                (decorations ??= new())[keys[i]] = new GroundDecoration(side, without);
            }
            double milliseconds = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            this.Monitor.Log($"Found {decorations?.Count ?? 0} ground tiles with a decoration drawn in one season only on {location.NameOrUniqueName} ({tiles.Count} different ground tiles) in {milliseconds:0.0} ms.", LogLevel.Trace);

            this.GroundDecorationsByMap.AddOrUpdate(map, new GroundDecorations(this.SheetsDateKey, overlaySeason, back.LayerWidth, back.LayerHeight, decorations));
            return decorations;
        }

        /// <summary>Get the decoration drawn on a ground tile in one season only, if it has one (see <see cref="GetGroundDecorations"/>). Never on water, which changes in its own way.</summary>
        /// <param name="location">The location.</param>
        /// <param name="overlaySeason">The season shown on top of the current map.</param>
        /// <param name="tile">The tile on one of the map's ground layers.</param>
        /// <param name="x">The tile's X position on the map.</param>
        /// <param name="y">The tile's Y position on the map.</param>
        private GroundDecoration? GetGroundDecoration(GameLocation location, Season overlaySeason, Tile tile, int x, int y)
        {
            return tile.TileSheet != null && !IsWater(location, x, y) && this.GetGroundDecorations(location, overlaySeason) is { } decorations
                && decorations.TryGetValue((tile.TileSheet, tile.TileIndex), out GroundDecoration? decoration)
                ? decoration
                : null;
        }

        /// <summary>Find the ground tiles with a decoration drawn in one of the two seasons only, like the towels on the beach in summer, and get each of them in the other season without it, so the decoration comes and goes whole on day 1 with the map's own art instead of being cut by the patches.</summary>
        /// <param name="tiles">Each tile used on the map's ground: its pixels this season and in the other season (16x16, row by row), and how many times it's used.</param>
        /// <returns>For each tile, its pixels in the other season without the decoration, or <c>null</c> if it has none. A decoration this season shows as it is (it stays until the season changes); one the other season has shows as the ground the other season has there (the colour this tile's ground usually turns), so it only appears on day 1.</returns>
        /// <remarks>
        /// A decoration's pixels change colour in a way seldom seen on the rest of the map's ground (see <see cref="RareChangeShare"/>), to or from
        /// colours unlike the ground's (see <see cref="ForeignColourDistance"/>), in a solid shape (see <see cref="DecorationCore"/>). Grass tufts
        /// and pebbles drawn differently each season don't count: they're made of the ground's own colours, in specks and thin strokes, and a patch
        /// edge through them looks natural. A towel cut by a patch edge left a strip of it on the sand the next season.
        /// </remarks>
        internal static Color[]?[] FindGroundDecorations(IReadOnlyList<(Color[] Now, Color[] Other, int Uses)> tiles)
        {
            Color[]?[] found = new Color[]?[tiles.Count];

            // how often each colour is seen on the ground in each season, and each change of colour between them (a pixel that keeps
            // its colour is only counted as a colour)
            Dictionary<uint, long> nowCounts = new();
            Dictionary<uint, long> otherCounts = new();
            Dictionary<ulong, long> changes = new();
            bool anyChange = false;
            foreach (var tile in tiles)
            {
                if (tile.Now.Length != TileSize * TileSize || tile.Other.Length != TileSize * TileSize)
                    continue;
                for (int i = 0; i < tile.Now.Length; i++)
                {
                    Color now = tile.Now[i];
                    Color other = tile.Other[i];
                    if (now.A < CoverAlpha || other.A < CoverAlpha)
                        continue;
                    CollectionsMarshal.GetValueRefOrAddDefault(nowCounts, now.PackedValue, out _) += tile.Uses;
                    CollectionsMarshal.GetValueRefOrAddDefault(otherCounts, other.PackedValue, out _) += tile.Uses;
                    if (now.PackedValue != other.PackedValue)
                    {
                        CollectionsMarshal.GetValueRefOrAddDefault(changes, PackPair(now, other), out _) += tile.Uses;
                        anyChange = true;
                    }
                }
            }
            if (!anyChange)
                return found;
            List<Color> nowMain = GetMainColours(nowCounts);
            List<Color> otherMain = GetMainColours(otherCounts);
            Dictionary<uint, bool> nowForeign = new();
            Dictionary<uint, bool> otherForeign = new();
            Dictionary<uint, (uint Other, long Count)>? usual = null;

            // which side each pixel's decoration is on: 1 for this season, 2 for the other season
            byte GetSide(Color now, Color other)
            {
                if (now.A < CoverAlpha || other.A < CoverAlpha || LooksSame(now, other))
                    return 0;
                long change = changes[PackPair(now, other)];
                long nowCount = nowCounts[now.PackedValue];
                long otherCount = otherCounts[other.PackedValue];
                if (change >= nowCount * RareChangeShare && change >= otherCount * RareChangeShare)
                    return 0; // (the usual change of one of its colours)
                return nowCount < otherCount ? (byte)1 : (byte)2; // (the decoration's colour is the rarer one)
            }

            byte[] side = new byte[TileSize * TileSize];
            List<int> grown = new();
            for (int t = 0; t < tiles.Count; t++)
            {
                var tile = tiles[t];
                if (tile.Now.Length != side.Length || tile.Other.Length != side.Length)
                    continue;

                // the pixels that change in an unusual way to or from a colour the ground doesn't have
                Array.Clear(side);
                int marked = 0;
                for (int i = 0; i < side.Length; i++)
                {
                    byte s = GetSide(tile.Now[i], tile.Other[i]);
                    if (s == 0)
                        continue;
                    bool inNow = s == 1;
                    if (!IsForeignColour(inNow ? tile.Now[i] : tile.Other[i], inNow ? nowMain : otherMain, inNow ? nowForeign : otherForeign))
                        continue;
                    side[i] = s;
                    marked++;
                }

                // in a solid shape
                if (marked < DecorationCore || CountInside(side) < DecorationCore)
                    continue;

                // with its outline: the pixels next to it that change in an unusual way too, whatever their colour
                for (int pass = 0; pass < 2; pass++)
                {
                    grown.Clear();
                    for (int i = 0; i < side.Length; i++)
                    {
                        if (side[i] == 0 && HasMarkedNeighbour(side, i))
                        {
                            byte s = GetSide(tile.Now[i], tile.Other[i]);
                            if (s != 0)
                                grown.Add(i | s << 16);
                        }
                    }
                    foreach (int entry in grown)
                        side[entry & 0xFFFF] = (byte)(entry >> 16);
                }

                // the tile in the other season without it
                Color[] without = (Color[])tile.Other.Clone();
                for (int i = 0; i < side.Length; i++)
                {
                    if (side[i] == 1)
                        without[i] = tile.Now[i];
                    else if (side[i] == 2)
                    {
                        usual ??= GetUsualChanges(changes, nowCounts);
                        Color now = tile.Now[i];
                        without[i] = usual.TryGetValue(now.PackedValue, out var change) && change.Other != tile.Other[i].PackedValue
                            ? new Color(change.Other)
                            : now; // (a colour seen nowhere else stays as it is)
                    }
                }
                found[t] = without;
            }
            return found;
        }

        /// <summary>Get the colours that most of a map's ground is made of in a season (see <see cref="MainGroundColourShare"/>).</summary>
        /// <param name="counts">How often each colour is seen.</param>
        private static List<Color> GetMainColours(Dictionary<uint, long> counts)
        {
            List<KeyValuePair<uint, long>> sorted = new(counts);
            sorted.Sort((a, b) => b.Value.CompareTo(a.Value));
            long total = 0;
            foreach (var entry in sorted)
                total += entry.Value;

            List<Color> main = new();
            long sum = 0;
            foreach (var entry in sorted)
            {
                if (sum >= total * MainGroundColourShare)
                    break;
                main.Add(new Color(entry.Key));
                sum += entry.Value;
            }
            return main;
        }

        /// <summary>Get whether a colour is unlike all of the main colours of a map's ground (see <see cref="ForeignColourDistance"/>).</summary>
        /// <param name="colour">The colour.</param>
        /// <param name="main">The ground's main colours in the colour's season (see <see cref="GetMainColours"/>).</param>
        /// <param name="known">The colours already checked.</param>
        private static bool IsForeignColour(Color colour, List<Color> main, Dictionary<uint, bool> known)
        {
            if (known.TryGetValue(colour.PackedValue, out bool foreign))
                return foreign;
            foreign = true;
            foreach (Color ground in main)
            {
                if (Math.Max(Math.Abs(colour.R - ground.R), Math.Max(Math.Abs(colour.G - ground.G), Math.Abs(colour.B - ground.B))) <= ForeignColourDistance)
                {
                    foreign = false;
                    break;
                }
            }
            known[colour.PackedValue] = foreign;
            return foreign;
        }

        /// <summary>Get the colour each colour of a map's ground most often has in the other season.</summary>
        /// <param name="changes">How often each change of colour is seen (see <see cref="PackPair"/>).</param>
        /// <param name="nowCounts">How often each colour is seen this season (those not in a change kept their colour).</param>
        private static Dictionary<uint, (uint Other, long Count)> GetUsualChanges(Dictionary<ulong, long> changes, Dictionary<uint, long> nowCounts)
        {
            Dictionary<uint, (uint Other, long Count)> usual = new();
            Dictionary<uint, long> changed = new();
            foreach (var entry in changes)
            {
                uint now = (uint)(entry.Key >> 32);
                CollectionsMarshal.GetValueRefOrAddDefault(changed, now, out _) += entry.Value;
                if (!usual.TryGetValue(now, out var best) || entry.Value > best.Count)
                    usual[now] = ((uint)entry.Key, entry.Value);
            }
            foreach (var entry in changed)
            {
                long kept = nowCounts.GetValueOrDefault(entry.Key) - entry.Value;
                if (kept >= usual[entry.Key].Count)
                    usual[entry.Key] = (entry.Key, kept); // (it usually keeps its colour)
            }
            return usual;
        }

        /// <summary>Count the marked pixels of a 16x16 tile whose four next pixels are all marked too.</summary>
        /// <param name="marks">The marks, row by row (0 for none).</param>
        private static int CountInside(byte[] marks)
        {
            int inside = 0;
            for (int row = 1; row < TileSize - 1; row++)
            {
                for (int column = 1; column < TileSize - 1; column++)
                {
                    int i = row * TileSize + column;
                    if (marks[i] != 0 && marks[i - 1] != 0 && marks[i + 1] != 0 && marks[i - TileSize] != 0 && marks[i + TileSize] != 0)
                        inside++;
                }
            }
            return inside;
        }

        /// <summary>Get whether any of the eight pixels around a pixel of a 16x16 tile is marked.</summary>
        /// <param name="marks">The marks, row by row (0 for none).</param>
        /// <param name="index">The pixel's index.</param>
        private static bool HasMarkedNeighbour(byte[] marks, int index)
        {
            int row = index / TileSize;
            int column = index % TileSize;
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int y = row + dy;
                    int x = column + dx;
                    if ((dx != 0 || dy != 0) && x >= 0 && y >= 0 && x < TileSize && y < TileSize && marks[y * TileSize + x] != 0)
                        return true;
                }
            }
            return false;
        }

        /// <summary>Pack how a pixel changes between the seasons (its colour this season and in the other season) into one number.</summary>
        /// <param name="now">The pixel this season.</param>
        /// <param name="other">The pixel in the other season.</param>
        internal static ulong PackPair(Color now, Color other)
        {
            return ((ulong)now.PackedValue << 32) | other.PackedValue;
        }

        /// <summary>Get the distinct visible colours of one tile in a tile sheet image (found once per day).</summary>
        /// <param name="path">The tile sheet image's asset name.</param>
        /// <param name="sheet">The map's tile sheet (for the tile's area in the image).</param>
        /// <param name="index">The tile index.</param>
        private Color[] GetTileColours(string path, TileSheet sheet, int index)
        {
            if (this.TileColours.TryGetValue((path, index), out Color[]? colours))
                return colours;

            HashSet<Color> found = new();
            SheetData? data = this.LoadSheet(path);
            xTile.Dimensions.Rectangle bounds = sheet.GetTileImageBounds(index);
            if (data != null && IsInside(bounds, data))
                AddColours(data, bounds, found);
            colours = new Color[found.Count];
            found.CopyTo(colours);
            this.TileColours[(path, index)] = colours;
            return colours;
        }

        /// <summary>Sort the pixels of a tile of a small object drawn on the map into the object itself and the ground around it in the tile, so the object can change on its own (see <see cref="TryGetWholeObject"/>) or keep its winter look in a bare winter patch (see <see cref="IsSmallObject"/>) while the ground around it changes like the rest of the map.</summary>
        /// <param name="now">This season's tile sheet pixels.</param>
        /// <param name="other">The other season's tile sheet pixels (the same layout).</param>
        /// <param name="sheetWidth">The tile sheet's width in pixels.</param>
        /// <param name="x0">The tile's X pixel position in the tile sheet.</param>
        /// <param name="y0">The tile's Y pixel position in the tile sheet.</param>
        /// <param name="nowIsWinter">Whether this season is winter.</param>
        /// <param name="otherIsWinter">Whether the other season is winter.</param>
        /// <param name="groundNow">The colours of the walkable ground nearby this season.</param>
        /// <param name="groundOther">The colours of the walkable ground nearby in the other season.</param>
        /// <param name="objectMask">Receives which pixels are the object (row by row, as in the tile sheet).</param>
        /// <param name="groundSnowMask">Receives which pixels are light snow lying on the ground around the object in winter.</param>
        /// <returns>The number of pixels of light snow lying on the ground.</returns>
        /// <remarks>
        /// The ground is what looks like the ground around the object in both seasons: nothing at all (the ground layer shows
        /// through), the ground's own colours (like grass drawn around a tree's roots), or light snow in winter. Everything else is the
        /// object, including snow lying on top of it (a few pixels thick, with the object right under it), so a snow cap never comes
        /// apart from its rock.
        /// </remarks>
        internal static int SortObjectPixels(Color[] now, Color[] other, int sheetWidth, int x0, int y0, bool nowIsWinter, bool otherIsWinter, HashSet<Color> groundNow, HashSet<Color> groundOther, bool[] objectMask, bool[] groundSnowMask)
        {
            Span<bool> ground = stackalloc bool[TileSize * TileSize];
            Span<bool> notWinterGround = stackalloc bool[TileSize * TileSize];
            Span<byte> snowDepth = stackalloc byte[TileSize * TileSize];
            snowDepth.Clear();
            bool snowy = nowIsWinter || otherIsWinter;
            Color[] winter = otherIsWinter ? other : now;

            for (int row = 0; row < TileSize; row++)
            {
                for (int column = 0; column < TileSize; column++)
                {
                    int i = row * TileSize + column;
                    int index = (y0 + row) * sheetWidth + x0 + column;
                    bool nowGround = index < now.Length && IsGroundColour(now[index], nowIsWinter, groundNow);
                    bool otherGround = index < other.Length && IsGroundColour(other[index], otherIsWinter, groundOther);
                    ground[i] = nowGround && otherGround;
                    notWinterGround[i] = otherIsWinter ? nowGround : otherGround;
                }
            }

            // snow lying on top of the object (on a rock, a ledge or a bench) is part of it: snow right over a pixel that's the
            // object the rest of the year, or over more of that snow, up to a few pixels thick (snow on the ground behind a low
            // object, further up in the tile, still goes with the ground)
            if (snowy)
            {
                for (int row = TileSize - 2; row >= 0; row--)
                {
                    for (int column = 0; column < TileSize; column++)
                    {
                        int i = row * TileSize + column;
                        int index = (y0 + row) * sheetWidth + x0 + column;
                        snowDepth[i] = 0;
                        if (!ground[i] || index >= winter.Length || !IsSnowPixel(winter[index]))
                            continue;

                        int below = i + TileSize;
                        int depth = !notWinterGround[below] ? 1 : snowDepth[below] > 0 ? snowDepth[below] + 1 : 0;
                        if (depth > 0 && depth <= SnowCapDepth)
                        {
                            snowDepth[i] = (byte)depth;
                            ground[i] = false;
                        }
                    }
                }
            }

            int groundSnow = 0;
            for (int row = 0; row < TileSize; row++)
            {
                for (int column = 0; column < TileSize; column++)
                {
                    int i = row * TileSize + column;
                    int index = (y0 + row) * sheetWidth + x0 + column;
                    objectMask[i] = !ground[i];
                    bool snowOnGround = snowy && ground[i] && index < winter.Length && IsLightSnowPixel(winter[index]);
                    groundSnowMask[i] = snowOnGround;
                    if (snowOnGround)
                        groundSnow++;
                }
            }
            return groundSnow;
        }

        /// <summary>Get whether a pixel of a small object's tile looks like the ground around it (see <see cref="SortObjectPixels"/>).</summary>
        /// <param name="color">The pixel (premultiplied alpha).</param>
        /// <param name="winter">Whether it's the winter version.</param>
        /// <param name="ground">The colours of the walkable ground nearby in that season.</param>
        private static bool IsGroundColour(Color color, bool winter, HashSet<Color> ground)
        {
            return color.A < 128 || ground.Contains(color) || (winter && IsLightSnowPixel(color));
        }

        /// <summary>Get whether a tile by the water is part of a building, like a shop on a pier: there's a tile on the Front layer at or just above it that isn't a piece of the bank or the water (like a river bank's lip or a waterfall).</summary>
        /// <param name="location">The location.</param>
        /// <param name="x">The tile's X position.</param>
        /// <param name="y">The tile's Y position.</param>
        /// <param name="overlaySeason">The season shown on top of the current map.</param>
        private bool IsUnderBuilding(GameLocation location, int x, int y, Season overlaySeason)
        {
            Layer? front = location.Map?.GetLayer("Front");
            if (front is null)
                return false;

            for (int frontY = y; frontY >= y - 1; frontY--)
            {
                if (x < 0 || frontY < 0 || x >= front.LayerWidth || frontY >= front.LayerHeight)
                    continue;
                Tile? tile = front.Tiles[x, frontY];
                TileSheet? sheet = tile?.TileSheet;
                if (tile is null || sheet is null || string.IsNullOrEmpty(sheet.ImageSource))
                    continue;

                // (if it can't be checked, it might be a building)
                SheetData? now = this.LoadSheet(sheet.ImageSource);
                xTile.Dimensions.Rectangle bounds = sheet.GetTileImageBounds(tile.TileIndex);
                if (now is null || !this.TryGetOtherSheet(sheet.ImageSource, overlaySeason, out _, out SheetData? other)
                    || now.Width != other.Width || now.Height != other.Height || !IsInside(bounds, now) || !IsInside(bounds, other))
                    return true;

                Color[] winter = overlaySeason == Season.Winter ? other.Pixels : now.Pixels;
                Color[] notWinter = overlaySeason == Season.Winter ? now.Pixels : other.Pixels;
                if (!IsMostlyWater(notWinter, other.Width, bounds.X, bounds.Y) && !this.LooksLikeGroundAround(location, tile, x, frontY, overlaySeason, winter, notWinter, other.Width, bounds))
                    return true;
            }
            return false;
        }

        /// <summary>Get whether a path or bridge tile on the ground layer is buried in snow all winter (nothing of the paving or planks shows), so it can join the bare winter patches like the ground around it without looking like a stain.</summary>
        /// <param name="location">The location.</param>
        /// <param name="x">The tile's X position.</param>
        /// <param name="y">The tile's Y position.</param>
        /// <param name="overlaySeason">The season shown on top of the current map.</param>
        private bool IsBuriedPath(GameLocation location, int x, int y, Season overlaySeason)
        {
            Layer? back = location.Map?.GetLayer("Back");
            return back != null
                && this.TryGetGroundLooks(back, x, y, overlaySeason, out SheetData? winter, out _, out xTile.Dimensions.Rectangle bounds)
                && IsAllSnow(winter.Pixels, winter.Width, bounds.X, bounds.Y);
        }

        /// <summary>Get whether a tile is all snow: at least 90% of its visible pixels are snow (see <see cref="IsSnowPixel"/>), and most are bright snow (so not the blue the game tints a bridge's planks in winter).</summary>
        /// <param name="pixels">The tile sheet's winter pixels.</param>
        /// <param name="sheetWidth">The tile sheet's width in pixels.</param>
        /// <param name="x0">The tile's X pixel position in the tile sheet.</param>
        /// <param name="y0">The tile's Y pixel position in the tile sheet.</param>
        internal static bool IsAllSnow(Color[] pixels, int sheetWidth, int x0, int y0)
        {
            int opaque = 0;
            int snow = 0;
            int bright = 0;
            for (int row = 0; row < TileSize; row++)
            {
                for (int column = 0; column < TileSize; column++)
                {
                    int index = (y0 + row) * sheetWidth + x0 + column;
                    if (index >= pixels.Length || pixels[index].A < 128)
                        continue;
                    opaque++;
                    if (RoofSnow.IsSnowColor(pixels[index]))
                    {
                        bright++;
                        snow++;
                    }
                    else if (IsSnowPixel(pixels[index]))
                        snow++;
                }
            }
            return opaque >= 128 && snow * 10 >= opaque * 9 && bright * 5 >= opaque * 3;
        }

        /// <summary>Get whether at least half of a tile's visible pixels are clear snow (see <see cref="IsClearSnowPixel"/>), like a snowy path's border or the foot of a cliff, unlike the teal undergrowth under the trees at a forest's edge.</summary>
        /// <param name="pixels">The tile sheet's winter pixels.</param>
        /// <param name="sheetWidth">The tile sheet's width in pixels.</param>
        /// <param name="x0">The tile's X pixel position in the tile sheet.</param>
        /// <param name="y0">The tile's Y pixel position in the tile sheet.</param>
        internal static bool IsMostlyClearSnow(Color[] pixels, int sheetWidth, int x0, int y0)
        {
            int opaque = 0;
            int snow = 0;
            for (int row = 0; row < TileSize; row++)
            {
                for (int column = 0; column < TileSize; column++)
                {
                    int index = (y0 + row) * sheetWidth + x0 + column;
                    if (index >= pixels.Length || pixels[index].A < 128)
                        continue;
                    opaque++;
                    if (IsClearSnowPixel(pixels[index]))
                        snow++;
                }
            }
            return opaque >= 32 && snow * 2 >= opaque;
        }

        /// <summary>Get whether a pixel of the winter map is clearly snow: white, a light blue, or one of the clearly blue shades the game outlines snow with, not the teal of leaves in winter (see <see cref="IsSnowPixel"/>, which counts both).</summary>
        /// <param name="color">The pixel (premultiplied alpha).</param>
        internal static bool IsClearSnowPixel(Color color)
        {
            if (!IsSnowPixel(color))
                return false;
            if (RoofSnow.IsSnowColor(color))
                return true;

            float scale = 255f / color.A; // undo premultiplied alpha
            float r = Math.Min(255f, color.R * scale);
            float g = Math.Min(255f, color.G * scale);
            float b = Math.Min(255f, color.B * scale);
            float light = (0.299f * r + 0.587f * g + 0.114f * b) / 255f;
            return light >= 0.7f || b >= g + 35f;
        }

        /// <summary>Get whether at least half of a tile's visible pixels are water-coloured (see <see cref="IsWaterColor"/>).</summary>
        /// <param name="pixels">The tile sheet pixels.</param>
        /// <param name="sheetWidth">The tile sheet's width in pixels.</param>
        /// <param name="x0">The tile's X pixel position in the tile sheet.</param>
        /// <param name="y0">The tile's Y pixel position in the tile sheet.</param>
        internal static bool IsMostlyWater(Color[] pixels, int sheetWidth, int x0, int y0)
        {
            int opaque = 0;
            int water = 0;
            for (int row = 0; row < TileSize; row++)
            {
                for (int column = 0; column < TileSize; column++)
                {
                    int index = (y0 + row) * sheetWidth + x0 + column;
                    if (index >= pixels.Length || pixels[index].A < 128)
                        continue;
                    opaque++;
                    if (IsWaterColor(pixels[index]))
                        water++;
                }
            }
            return opaque > 0 && water * 2 >= opaque;
        }

        /// <summary>Add the visible colours of a tile to a set.</summary>
        /// <param name="sheet">The tile sheet.</param>
        /// <param name="area">The tile's area in the tile sheet.</param>
        /// <param name="colours">The set to add to.</param>
        private static void AddColours(SheetData sheet, xTile.Dimensions.Rectangle area, HashSet<Color> colours)
        {
            for (int row = 0; row < TileSize; row++)
            {
                for (int column = 0; column < TileSize; column++)
                {
                    Color pixel = sheet.Pixels[(area.Y + row) * sheet.Width + area.X + column];
                    if (pixel.A >= 128)
                        colours.Add(pixel);
                }
            }
        }

        /// <summary>Get whether at least 60% of a tile's visible pixels are colours from a set (like the colours of the ground around it).</summary>
        /// <param name="pixels">The tile sheet pixels.</param>
        /// <param name="sheetWidth">The tile sheet's width in pixels.</param>
        /// <param name="x0">The tile's X pixel position in the tile sheet.</param>
        /// <param name="y0">The tile's Y pixel position in the tile sheet.</param>
        /// <param name="colours">The colours to look for.</param>
        internal static bool IsMostlyFrom(Color[] pixels, int sheetWidth, int x0, int y0, HashSet<Color> colours)
        {
            if (colours.Count == 0)
                return false;

            int opaque = 0;
            int matched = 0;
            for (int row = 0; row < TileSize; row++)
            {
                for (int column = 0; column < TileSize; column++)
                {
                    int index = (y0 + row) * sheetWidth + x0 + column;
                    if (index >= pixels.Length || pixels[index].A < 128)
                        continue;
                    opaque++;
                    if (colours.Contains(pixels[index]))
                        matched++;
                }
            }
            return opaque >= 32 && matched * 5 >= opaque * 3;
        }

        /// <summary>Get whether at least a quarter of a tile's visible pixels are light snow or ice (see <see cref="IsLightSnowPixel"/>), so not a bush with teal winter leaves or a rock face tinted blue in winter.</summary>
        /// <param name="pixels">The tile sheet's winter pixels.</param>
        /// <param name="sheetWidth">The tile sheet's width in pixels.</param>
        /// <param name="x0">The tile's X pixel position in the tile sheet.</param>
        /// <param name="y0">The tile's Y pixel position in the tile sheet.</param>
        internal static bool HasSomeSnow(Color[] pixels, int sheetWidth, int x0, int y0)
        {
            int opaque = 0;
            int snow = 0;
            for (int row = 0; row < TileSize; row++)
            {
                for (int column = 0; column < TileSize; column++)
                {
                    int index = (y0 + row) * sheetWidth + x0 + column;
                    if (index >= pixels.Length || pixels[index].A < 128)
                        continue;
                    opaque++;
                    if (IsLightSnowPixel(pixels[index]))
                        snow++;
                }
            }
            return opaque >= 32 && snow * 4 >= opaque;
        }

        /// <summary>Get whether a pixel of the winter map is light snow or ice: white or a light blue, not the darker blues the game outlines snow with or tints rock faces with in winter.</summary>
        /// <param name="color">The pixel (premultiplied alpha).</param>
        internal static bool IsLightSnowPixel(Color color)
        {
            if (!IsSnowPixel(color))
                return false;
            float scale = 255f / color.A; // undo premultiplied alpha
            float light = (0.299f * Math.Min(255f, color.R * scale) + 0.587f * Math.Min(255f, color.G * scale) + 0.114f * Math.Min(255f, color.B * scale)) / 255f;
            return light >= 0.6f;
        }

        /// <summary>Get the snow lip of a Buildings-layer tile, if it has one: light snow lying along an edge of the tile that faces open ground you walk on (like the snowy top of a cliff, or the snow along a cliff's side), and not part of a building. The mask covers that snow and the blue outline right next to it, but not the rock face.</summary>
        /// <param name="location">The location.</param>
        /// <param name="x">The tile's X position.</param>
        /// <param name="y">The tile's Y position.</param>
        /// <param name="winter">The tile sheet's winter pixels.</param>
        /// <param name="sheetWidth">The tile sheet's width in pixels.</param>
        /// <param name="bounds">The tile's area in the tile sheet.</param>
        /// <param name="mask">The mask to fill, in tile sheet pixel order (16 per row).</param>
        private bool TryGetSnowLipMask(GameLocation location, int x, int y, Color[] winter, int sheetWidth, xTile.Dimensions.Rectangle bounds, bool[] mask)
        {
            // not part of a building (whose roof is on the Front layer at or just above it)
            Layer? front = location.Map?.GetLayer("Front");
            if (front != null && ((x < front.LayerWidth && y < front.LayerHeight && front.Tiles[x, y] != null) || (y > 0 && x < front.LayerWidth && y - 1 < front.LayerHeight && front.Tiles[x, y - 1] != null)))
                return false;

            // the light snow in the tile
            Span<bool> light = stackalloc bool[TileSize * TileSize];
            int opaque = 0;
            int lightCount = 0;
            for (int row = 0; row < TileSize; row++)
            {
                for (int column = 0; column < TileSize; column++)
                {
                    int index = (bounds.Y + row) * sheetWidth + bounds.X + column;
                    if (index >= winter.Length || winter[index].A < 128)
                        continue;
                    opaque++;
                    if (IsLightSnowPixel(winter[index]))
                    {
                        light[row * TileSize + column] = true;
                        lightCount++;
                    }
                }
            }
            if (opaque < 32 || lightCount * 20 < opaque)
                return false;

            // lying along an edge that faces the open ground
            bool lip = false;
            for (int side = 0; side < 4 && !lip; side++)
            {
                (int dx, int dy) = side switch { 0 => (0, -1), 1 => (0, 1), 2 => (-1, 0), _ => (1, 0) };
                if (!this.IsOpenGround(location, x + dx, y + dy))
                    continue;
                int near = 0;
                for (int row = 0; row < TileSize; row++)
                {
                    for (int column = 0; column < TileSize; column++)
                    {
                        int distance = side switch { 0 => row, 1 => TileSize - 1 - row, 2 => column, _ => TileSize - 1 - column };
                        if (distance < 6 && light[row * TileSize + column])
                            near++;
                    }
                }
                lip = near * 10 >= lightCount * 7;
            }
            if (!lip)
                return false;

            // the snow, and the snow's blue outline right next to it
            for (int row = 0; row < TileSize; row++)
            {
                for (int column = 0; column < TileSize; column++)
                {
                    int i = row * TileSize + column;
                    bool covered = light[i];
                    if (!covered)
                    {
                        int index = (bounds.Y + row) * sheetWidth + bounds.X + column;
                        if (index < winter.Length && IsClearSnowPixel(winter[index]))
                        {
                            for (int ny = Math.Max(0, row - 1); ny <= Math.Min(TileSize - 1, row + 1) && !covered; ny++)
                                for (int nx = Math.Max(0, column - 1); nx <= Math.Min(TileSize - 1, column + 1) && !covered; nx++)
                                    covered = light[ny * TileSize + nx];
                        }
                    }
                    mask[i] = covered;
                }
            }
            return true;
        }

        /// <summary>Get whether a map tile is open ground you walk on: a walkable ground tile (with a footstep type, except paths and bridges) with nothing on the Buildings layer, or only ground drawn there.</summary>
        /// <param name="location">The location.</param>
        /// <param name="x">The tile's X position.</param>
        /// <param name="y">The tile's Y position.</param>
        private bool IsOpenGround(GameLocation location, int x, int y)
        {
            Layer? buildings = location.Map?.GetLayer("Buildings");
            if (buildings is null || x < 0 || y < 0 || x >= buildings.LayerWidth || y >= buildings.LayerHeight)
                return false;
            if (location.doesTileHaveProperty(x, y, "Type", "Back") is null or "Stone" or "Wood")
                return false;

            Tile? tile = buildings.Tiles[x, y];
            if (tile is null || this.IsGroundTile(location, tile))
                return true;

            // an invisible tile that only blocks the way
            TileSheet? sheet = tile.TileSheet;
            SheetData? pixels = sheet is null || string.IsNullOrEmpty(sheet.ImageSource) ? null : this.LoadSheet(sheet.ImageSource);
            if (pixels is null)
                return false;
            xTile.Dimensions.Rectangle bounds = sheet!.GetTileImageBounds(tile.TileIndex);
            if (!IsInside(bounds, pixels))
                return false;
            int opaque = 0;
            for (int row = 0; row < TileSize; row++)
                for (int column = 0; column < TileSize; column++)
                    if (pixels.Pixels[(bounds.Y + row) * pixels.Width + bounds.X + column].A >= 128)
                        opaque++;
            return opaque <= 16;
        }

        /// <summary>Get a ground tile's winter look and its look in the other season.</summary>
        /// <param name="back">The ground layer.</param>
        /// <param name="x">The tile's X position.</param>
        /// <param name="y">The tile's Y position.</param>
        /// <param name="overlaySeason">The season shown on top of the current map.</param>
        /// <param name="winter">The tile sheet in winter.</param>
        /// <param name="notWinter">The tile sheet in the other season.</param>
        /// <param name="bounds">The tile's area in the tile sheet.</param>
        private bool TryGetGroundLooks(Layer back, int x, int y, Season overlaySeason, [NotNullWhen(true)] out SheetData? winter, [NotNullWhen(true)] out SheetData? notWinter, out xTile.Dimensions.Rectangle bounds)
        {
            Tile? tile = x >= 0 && y >= 0 && x < back.LayerWidth && y < back.LayerHeight ? back.Tiles[x, y] : null;
            return this.TryGetTileLooks(tile, overlaySeason, out winter, out notWinter, out bounds);
        }

        /// <summary>Get a map tile's winter look and its look in the other season.</summary>
        /// <param name="tile">The map tile.</param>
        /// <param name="overlaySeason">The season shown on top of the current map.</param>
        /// <param name="winter">The tile sheet in winter.</param>
        /// <param name="notWinter">The tile sheet in the other season.</param>
        /// <param name="bounds">The tile's area in the tile sheet.</param>
        private bool TryGetTileLooks(Tile? tile, Season overlaySeason, [NotNullWhen(true)] out SheetData? winter, [NotNullWhen(true)] out SheetData? notWinter, out xTile.Dimensions.Rectangle bounds)
        {
            winter = notWinter = null;
            bounds = default;
            TileSheet? sheet = tile?.TileSheet;
            if (tile is null || sheet is null || string.IsNullOrEmpty(sheet.ImageSource))
                return false;

            SheetData? now = this.LoadSheet(sheet.ImageSource);
            SheetData? other = this.TryGetOtherSheet(sheet.ImageSource, overlaySeason, out _, out SheetData? found) ? found : null;
            winter = overlaySeason == Season.Winter ? other : now;
            notWinter = overlaySeason == Season.Winter ? now : other;
            bounds = sheet.GetTileImageBounds(tile.TileIndex);
            return winter != null && notWinter != null && IsInside(bounds, winter) && IsInside(bounds, notWinter);
        }

        /// <summary>Get whether a pixel of the winter map is snow: white, or one of the light-to-dark blues the game shades and outlines snow with (not dirt, paving or grass).</summary>
        /// <param name="color">The pixel (premultiplied alpha).</param>
        internal static bool IsSnowPixel(Color color)
        {
            if (color.A < 128)
                return false;
            return RoofSnow.IsSnowColor(color) || (color.B >= color.R + 50 && color.B + 10 >= color.G); // (not the dull blue-grey of stone)
        }

        /// <summary>Get whether a tile is mostly covered in snow (like the winter version of a snowy path).</summary>
        /// <param name="pixels">The tile sheet pixels.</param>
        /// <param name="width">The tile sheet's width in pixels.</param>
        /// <param name="x">The tile's X pixel position in the tile sheet.</param>
        /// <param name="y">The tile's Y pixel position in the tile sheet.</param>
        internal static bool IsMostlySnow(Color[] pixels, int width, int x, int y)
        {
            int solid = 0;
            int snow = 0;
            for (int row = 0; row < TileSize; row++)
            {
                for (int column = 0; column < TileSize; column++)
                {
                    int index = (y + row) * width + x + column;
                    if (index < 0 || index >= pixels.Length || pixels[index].A < 128)
                        continue;
                    solid++;
                    if (RoofSnow.IsSnowColor(pixels[index]))
                        snow++;
                }
            }
            return solid > 0 && snow >= solid * MostlySnowShare;
        }

        /// <summary>Get whether any pixel of a tile differs between the seasons by so little that <see cref="LooksSame"/> counts it as unchanged.</summary>
        /// <param name="source">The other season's tile sheet pixels.</param>
        /// <param name="sourceWidth">The tile sheet's width in pixels.</param>
        /// <param name="sourceX">The tile's X pixel position in the tile sheet.</param>
        /// <param name="sourceY">The tile's Y pixel position in the tile sheet.</param>
        /// <param name="current">The current season's tile sheet pixels (the same layout).</param>
        /// <remarks>
        /// <see cref="ComposeTile"/> leaves those pixels out, so a tile that has any can't be drawn straight from the other season's
        /// tile sheet: the middle of a patch would then show them while its edges don't, and a road or path that a tile sheet pack
        /// shades a little differently each season would change in tile-shaped blocks.
        /// </remarks>
        internal static bool HasSubtleDifferences(Color[] source, int sourceWidth, int sourceX, int sourceY, Color[] current)
        {
            for (int row = 0; row < TileSize; row++)
            {
                for (int column = 0; column < TileSize; column++)
                {
                    int index = (sourceY + row) * sourceWidth + sourceX + column;
                    if (index >= current.Length)
                        return false;
                    Color other = source[index];
                    Color now = current[index];
                    if (other != now && LooksSame(other, now))
                        return true;
                }
            }
            return false;
        }

        /// <summary>Get whether two tile pixels look the same (allowing for tiny differences, like a recolour's dithering).</summary>
        /// <param name="a">One pixel.</param>
        /// <param name="b">The other pixel.</param>
        internal static bool LooksSame(Color a, Color b)
        {
            return Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) + Math.Abs(a.A - b.A) <= SameColorTolerance;
        }

        /// <summary>Get how SMAPI draws a map tile flipped or turned, from its <c>@Flip</c> and <c>@Rotation</c> properties.</summary>
        /// <param name="tile">The map tile.</param>
        /// <param name="orientation">The flip in the lowest two bits (like <see cref="SpriteEffects"/>), and the number of clockwise quarter turns in the next two.</param>
        /// <returns>Whether the tile can be matched pixel for pixel (false if it's turned by an angle that isn't a quarter turn).</returns>
        /// <remarks>
        /// Tiles from .tmx maps (most mod maps and map edits) always have both properties, usually set to 0, so their value matters, not
        /// whether they're there. This reads them the same way as SMAPI's map renderer (<c>SDisplayDevice</c>).
        /// </remarks>
        internal static bool TryGetOrientation(Tile tile, out int orientation)
        {
            orientation = 0;

            if (tile.Properties.TryGetValue("@Flip", out PropertyValue? flipValue) && int.TryParse(flipValue?.ToString(), out int flip))
                orientation = flip & 3; // SpriteEffects.FlipHorizontally | FlipVertically

            if (tile.Properties.TryGetValue("@Rotation", out PropertyValue? rotationValue) && int.TryParse(rotationValue?.ToString(), out int degrees))
            {
                degrees = (degrees % 360 + 360) % 360;
                if (degrees % 90 != 0)
                    return false;
                orientation |= degrees / 90 << 2;
            }

            return true;
        }

        /// <summary>Get which pixel of a tile's sprite the game draws at a pixel of the map tile, for a tile drawn flipped or turned.</summary>
        /// <param name="orientation">How the tile is drawn (see <see cref="TryGetOrientation"/>).</param>
        /// <param name="column">The pixel's column on the map tile.</param>
        /// <param name="row">The pixel's row on the map tile.</param>
        /// <param name="spriteColumn">The column of the sprite pixel drawn there.</param>
        /// <param name="spriteRow">The row of the sprite pixel drawn there.</param>
        /// <remarks>SMAPI flips the sprite, then turns it clockwise around the tile's centre.</remarks>
        internal static void GetSpritePixel(int orientation, int column, int row, out int spriteColumn, out int spriteRow)
        {
            const int Last = TileSize - 1;

            // undo the turn
            int x, y;
            switch (orientation >> 2 & 3)
            {
                case 1: // 90°
                    x = row;
                    y = Last - column;
                    break;

                case 2: // 180°
                    x = Last - column;
                    y = Last - row;
                    break;

                case 3: // 270°
                    x = Last - row;
                    y = column;
                    break;

                default:
                    x = column;
                    y = row;
                    break;
            }

            // then the flip
            spriteColumn = (orientation & 1) != 0 ? Last - x : x;
            spriteRow = (orientation & 2) != 0 ? Last - y : y;
        }


        /*********
        ** Private methods
        *********/
        /// <summary>Get the current screen's state, resetting it if needed.</summary>
        private ScreenState GetState()
        {
            ScreenState state = this.Screens.Value;
            if (state.Generation != this.Generation)
            {
                state.Generation = this.Generation;
                state.Forget();
            }
            return state;
        }

        /// <summary>Listen to every layer the game draws in a map.</summary>
        /// <param name="map">The map.</param>
        private void Attach(Map map)
        {
            // (taking the listener off first leaves exactly one, without remembering which layers have it: a weak table did, and
            // adding to it right after arriving somewhere could wait a fifth of a second for the game to tidy up its memory)
            for (int i = 0; i < map.Layers.Count; i++)
            {
                Layer layer = map.Layers[i];
                layer.AfterDraw -= this.AfterDrawHandler;
                layer.AfterDraw += this.AfterDrawHandler;
            }
        }

        /// <summary>Draw a layer's overlay right after the game draws that layer.</summary>
        /// <param name="sender">The event sender.</param>
        /// <param name="args">The event data.</param>
        private void OnLayerAfterDraw(object sender, LayerEventArgs args)
        {
            try
            {
                ScreenState state = this.GetState();
                GameLocation? location = state.FrameLocation;
                if (state.Step == WorldDrawStep.None || location is null || state.HoldDrawing)
                    return;

                // only the current location's layers, while the game is drawing that group of layers
                Layer layer = args.Layer;
                if (!ReferenceEquals(layer.Map, location.Map) || !FindLayer(location, layer, out WorldDrawStep group, out float sortOffset) || group != state.Step)
                    return;
                if (state.FrameTarget.GroundOnly && group is not (WorldDrawStep.Background or WorldDrawStep.Buildings or WorldDrawStep.Sorted))
                    return; // the bare patches in the middle of winter: the ground and its snowy edges (some on the Front layer, like a river bank's lip), not treetops
                if (!state.FrameTarget.StandingChanges && group is not WorldDrawStep.Background)
                    return; // only the ground (the things standing on it switch on day 1, like in the plain game), e.g. for mods that redraw them in 3D

                SpriteBatch batch = Game1.spriteBatch;
                if (group is WorldDrawStep.Background or WorldDrawStep.AlwaysFront)
                {
                    // the game sorts these layers by texture, which could put the overlay under its tiles, so draw it in order instead
                    if (this.CantRestartBatch)
                        return;
                    try
                    {
                        batch.End();
                    }
                    catch (InvalidOperationException ex)
                    {
                        this.CantRestartBatch = true;
                        this.Monitor.Log($"The map's seasonal change can't be drawn on the ground and treetop layers because another mod changed how the game draws them (cliffs, walls and roofs still change). Technical details:\n{ex}", LogLevel.Warn);
                        return;
                    }

                    batch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp);
                    try
                    {
                        this.DrawLayer(batch, state, location, layer, group, sortOffset, args.Viewport);
                    }
                    finally
                    {
                        batch.End();
                        batch.Begin(SpriteSortMode.Texture, BlendState.AlphaBlend, SamplerState.PointClamp);
                    }
                }
                else
                    this.DrawLayer(batch, state, location, layer, group, sortOffset, args.Viewport);
            }
            catch (Exception ex)
            {
                if (!this.LoggedError)
                {
                    this.LoggedError = true;
                    this.Monitor.Log($"Error while drawing the map's seasonal change (repeats are hidden until tomorrow). Technical details:\n{ex}", LogLevel.Error);
                }
            }
        }

        /// <summary>Build the cells of every visible tile on all the layers drawn this frame, before the game draws any of them, and send the new ones to the graphics card in one go.</summary>
        /// <param name="state">The screen state.</param>
        /// <param name="location">The location being drawn.</param>
        /// <param name="map">The location's map.</param>
        /// <param name="target">What to show this frame.</param>
        /// <remarks>Each send makes the game wait for the graphics card to finish what it's doing (about a millisecond however little is sent), so walking into a new part of the map stuttered when every layer sent its new tiles on its own. Now that's once a frame at most.</remarks>
        private void PrepareCells(ScreenState state, GameLocation location, Map map, in SeasonTileTarget target)
        {
            System.Diagnostics.Stopwatch timer = System.Diagnostics.Stopwatch.StartNew();

            // while the screen is still mostly dark after a warp, the tiles on screen are built a few milliseconds a frame and the
            // changes are only drawn once they're all ready, so arriving somewhere never stalls the fade on one long frame
            bool dark = (Game1.fadeIn || Game1.globalFade) && Game1.fadeToBlackAlpha >= DarkFadeAlpha && !Game1.game1.takingMapScreenshot;
            state.HoldDrawing = false;
            xTile.Dimensions.Rectangle viewport = Game1.viewport;
            int minX = FloorDivide(viewport.X, Game1.tileSize);
            int minY = FloorDivide(viewport.Y, Game1.tileSize);
            int maxX = FloorDivide(viewport.X + viewport.Width - 1, Game1.tileSize);
            int maxY = FloorDivide(viewport.Y + viewport.Height - 1, Game1.tileSize);

            // the tiles on screen
            List<(Layer Layer, WorldDrawStep Group)> layers = state.FrameLayers;
            layers.Clear();
            foreach (Layer layer in map.Layers)
            {
                if (!FindLayer(location, layer, out WorldDrawStep group, out _))
                    continue;
                if (target.GroundOnly && group is not (WorldDrawStep.Background or WorldDrawStep.Buildings or WorldDrawStep.Sorted))
                    continue; // (the same layers OnLayerAfterDraw draws)
                if (!target.StandingChanges && group is not WorldDrawStep.Background)
                    continue;

                layers.Add((layer, group));
                int left = Math.Max(0, minX);
                int top = Math.Max(0, minY);
                int right = Math.Min(layer.LayerWidth - 1, maxX);
                int bottom = Math.Min(layer.LayerHeight - 1, maxY);
                if (right >= left && bottom >= top && !state.HoldDrawing
                    && !this.BuildCells(state, location, layer, IndexOf(map, layer), group, target, left, top, right, bottom, dark ? timer : null, DarkBuildBudgetMs))
                    state.HoldDrawing = true;
            }
            if (state.HoldDrawing)
            {
                state.UploadAtlasRow();
                return;
            }

            // then the tiles just off screen, a little each frame, so walking into a new part of the map finds them ready instead of
            // building a whole strip of tiles in one frame (which made walking stutter, most of all at high refresh rates)
            if (timer.Elapsed.TotalMilliseconds < AheadBudgetMs && !Game1.game1.takingMapScreenshot)
            {
                foreach ((Layer layer, WorldDrawStep group) in layers)
                {
                    if (!this.BuildCellsAround(state, location, layer, IndexOf(map, layer), group, target, minX, minY, maxX, maxY, timer))
                        break;
                }
            }

            // and send the new ones to the graphics card in one go
            state.UploadAtlasRow();
        }

        /// <summary>Build the cells missing in a ring of <see cref="AheadTiles"/> tiles around an area of a layer, until a frame's time for it runs out.</summary>
        /// <returns>Whether there's time left for more.</returns>
        private bool BuildCellsAround(ScreenState state, GameLocation location, Layer layer, int layerIndex, WorldDrawStep group, in SeasonTileTarget target, int minX, int minY, int maxX, int maxY, System.Diagnostics.Stopwatch timer)
        {
            int left = Math.Max(0, minX - AheadTiles);
            int top = Math.Max(0, minY - AheadTiles);
            int right = Math.Min(layer.LayerWidth - 1, maxX + AheadTiles);
            int bottom = Math.Min(layer.LayerHeight - 1, maxY + AheadTiles);
            for (int y = top; y <= bottom; y++)
            {
                bool inside = y >= minY && y <= maxY;
                for (int x = left; x <= right; x++)
                {
                    if (inside && x >= minX && x <= maxX)
                    {
                        x = maxX; // (skip the tiles on screen)
                        continue;
                    }

                    Tile? tile = layer.Tiles[x, y];
                    if (tile is null)
                        continue;
                    CellKey key = new(layerIndex, x, y, tile.TileIndex);
                    if (state.Cells.ContainsKey(key))
                        continue;

                    this.BuildAndStoreCell(state, location, layer, layerIndex, tile, group, x, y, target);
                    if (timer.Elapsed.TotalMilliseconds >= AheadBudgetMs)
                        return false;
                }
            }
            return true;
        }

        /// <summary>Build the cell of every tile in an area of a layer that doesn't have one yet.</summary>
        /// <returns>Whether every tile in the area has its cell (always, unless <paramref name="timer"/> runs past <paramref name="budgetMs"/>).</returns>
        private bool BuildCells(ScreenState state, GameLocation location, Layer layer, int layerIndex, WorldDrawStep group, in SeasonTileTarget target, int minX, int minY, int maxX, int maxY, System.Diagnostics.Stopwatch? timer = null, double budgetMs = 0)
        {
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    Tile? tile = layer.Tiles[x, y];
                    if (tile is null)
                        continue;

                    CellKey key = new(layerIndex, x, y, tile.TileIndex); // animated tiles get a cell per frame
                    if (state.Cells.ContainsKey(key))
                        continue;

                    this.BuildAndStoreCell(state, location, layer, layerIndex, tile, group, x, y, target);
                    if (timer != null && timer.Elapsed.TotalMilliseconds >= budgetMs)
                        return false;
                }
            }
            return true;
        }

        /// <summary>Build a tile's cell and keep it, then make again any next tile made before it that has to hold back its change from a straight seam along their tile line (see <see cref="FindSeams"/>), so it's never drawn with the seam.</summary>
        private void BuildAndStoreCell(ScreenState state, GameLocation location, Layer layer, int layerIndex, Tile tile, WorldDrawStep group, int x, int y, in SeasonTileTarget target)
        {
            Cell cell = this.BuildCell(state, location, layer, layerIndex, tile, group, x, y, target);
            if (cell.Cacheable)
                state.Cells[new CellKey(layerIndex, x, y, tile.TileIndex)] = cell;

            for (int guard = 0; state.StaleNeighbours.Count > 0 && guard < 8; guard++)
            {
                var stale = state.StaleNeighbours[^1];
                state.StaleNeighbours.RemoveAt(state.StaleNeighbours.Count - 1);
                if (stale.Layer.Tiles[stale.X, stale.Y] is not Tile next)
                    continue;
                CellKey key = new(stale.Index, stale.X, stale.Y, next.TileIndex);
                Cell again = this.BuildCell(state, location, stale.Layer, stale.Index, next, stale.Group, stale.X, stale.Y, target);
                if (again.Cacheable)
                    state.Cells[key] = again;
                else
                    state.Cells.Remove(key); // (made again when there's room)
            }
            state.StaleNeighbours.Clear();
        }

        /// <summary>Draw one map layer's overlay.</summary>
        private void DrawLayer(SpriteBatch batch, ScreenState state, GameLocation location, Layer layer, WorldDrawStep group, float sortOffset, xTile.Dimensions.Rectangle viewport)
        {
            SeasonTileTarget target = state.FrameTarget;
            int layerIndex = IndexOf(location.Map, layer);

            // visible tiles
            int minX = Math.Max(0, FloorDivide(viewport.X, Game1.tileSize));
            int minY = Math.Max(0, FloorDivide(viewport.Y, Game1.tileSize));
            int maxX = Math.Min(layer.LayerWidth - 1, FloorDivide(viewport.X + viewport.Width - 1, Game1.tileSize));
            int maxY = Math.Min(layer.LayerHeight - 1, FloorDivide(viewport.Y + viewport.Height - 1, Game1.tileSize));
            if (maxX < minX || maxY < minY)
                return;

            // first make sure every visible tile has its cell (usually done already at the start of the frame, see PrepareCells)
            this.BuildCells(state, location, layer, layerIndex, group, target, minX, minY, maxX, maxY);
            state.UploadAtlasRow();

            // then draw them; in a batch of its own (the ground and treetop layers), the whole tiles from the other season's tile sheet go
            // after the atlas's tiles instead of in between, so the graphics card gets a few draw calls instead of one for nearly every tile
            // (the overlay's tiles never overlap each other, so the order doesn't change what's seen)
            bool groupTextures = group != WorldDrawStep.Sorted;
            List<(Vector2 Position, Cell Cell)> later = state.LaterCells;
            later.Clear();
            for (int y = minY; y <= maxY; y++)
            {
                // Front tiles are sorted with everything else, so draw just above each tile (same depth formula as xTile)
                float layerDepth = group == WorldDrawStep.Sorted
                    ? (y * Game1.tileSize + Game1.tileSize + sortOffset) / 10000f + FrontDepthOffset
                    : 0f;

                for (int x = minX; x <= maxX; x++)
                {
                    Tile? tile = layer.Tiles[x, y];
                    if (tile is null || !state.Cells.TryGetValue(new CellKey(layerIndex, x, y, tile.TileIndex), out Cell cell) || cell.Texture is null)
                        continue;

                    Vector2 position = new(x * Game1.tileSize - viewport.X, y * Game1.tileSize - viewport.Y);
                    if (groupTextures && cell.Texture is not RenderTarget2D)
                    {
                        later.Add((position, cell));
                        continue;
                    }
                    batch.Draw(cell.Texture, position, cell.Source, cell.Tint, 0f, Vector2.Zero, Game1.pixelZoom, SpriteEffects.None, layerDepth);
                }
            }
            foreach ((Vector2 position, Cell cell) in later)
                batch.Draw(cell.Texture, position, cell.Source, cell.Tint, 0f, Vector2.Zero, Game1.pixelZoom, SpriteEffects.None, 0f);
        }

        /// <summary>Build the overlay for one map tile (for an animated tile, its current frame).</summary>
        private Cell BuildCell(ScreenState state, GameLocation location, Layer layer, int layerIndex, Tile tile, WorldDrawStep group, int x, int y, in SeasonTileTarget target)
        {
            // (the tile sheet's TileWidth/TileHeight aren't checked: sheets from .tmx files report 64, but the game always draws a
            // 16x16 area of the image, which GetTileImageBounds gives below)
            TileSheet? sheet = tile.TileSheet;
            if (sheet is null || string.IsNullOrEmpty(sheet.ImageSource))
                return Cell.Empty;

            // SMAPI can draw a tile flipped or turned (map edits and mod maps loaded from .tmx files mark every tile, usually as not
            // turned); the overlay is built the way round the tile appears, so those tiles change like the rest of the map
            if (!TryGetOrientation(tile, out int orientation))
                return Cell.Empty;

            // the other season's version of this tile
            if (!this.TryGetOtherSheet(sheet.ImageSource, target.OverlaySeason, out string otherPath, out SheetData? other))
                return Cell.Empty;
            xTile.Dimensions.Rectangle bounds = sheet.GetTileImageBounds(tile.TileIndex);
            if (!IsInside(bounds, other))
                return Cell.Empty;
            Rectangle source = new(bounds.X, bounds.Y, TileSize, TileSize);

            // another mod's art for this season only (like a Content Patcher edit with the {{season}} token) isn't in the other
            // season's tile sheet yet, so it stays as it is until the season changes instead of being painted over
            SheetData? current = this.LoadSheet(sheet.ImageSource);
            float keptShare = this.GetKeptShare(sheet, tile, bounds, current, otherPath, other, out KeptPixels? kept);

            // (a water tile's water always fades evenly with the pond, whatever art is kept on it, so the lake never shows square
            // blocks; see FadeWaterPixels)
            if (keptShare >= MostlyKeptShare && !(group == WorldDrawStep.Background && IsWater(location, x, y)))
            {
                // (the tiles next to it hold back their change from its sides, see FindSeams)
                if (current is null || current.Width != other.Width || current.Height != other.Height)
                    return Cell.Empty;
                Border keptEdges = GetBorder(null, other.Pixels, other.Width, bounds.X, bounds.Y, current.Pixels, orientation);
                this.FindSeams(state, location, layer, layerIndex, x, y, ref keptEdges, canMend: false); // (so a next tile made earlier holds back from it)
                if (state.Composing)
                    state.ComposedEdges[new CellKey(layerIndex, x, y, tile.TileIndex)] = keptEdges;
                return Cell.Empty.WithEdges(keptEdges);
            }

            // water changes colour all at once, under the game's moving water (patches would look like stains); the bank, ice and
            // snow at its edge change with the ground beside it (below), so a pond or river doesn't change inside a tile-shaped rim
            bool water = group == WorldDrawStep.Background && IsWater(location, x, y);
            if (water && (current is null || current.Width != other.Width || current.Height != other.Height))
                return FadeWholeTile(state, other, source, orientation, keptShare > 0f ? kept : null, target.WaterChanges ? target.OverlayShare : 0f); // can't tell water from bank

            // everything turns in natural patches, wherever the two seasons' tiles actually differ
            float[]? pathBias = target.PathBias != 0f && state.FillPathBias(x, y, target.PathBias)
                ? state.PathBias
                : null;
            Color[]? currentPixels = current != null && current.Width == other.Width && current.Height == other.Height ? current.Pixels : null;
            bool[]? keep = keptShare > 0f ? kept?.Pixels : null;
            PixelKinds? kinds = currentPixels != null ? this.GetPixelKinds(sheet.ImageSource, current!) : null;
            kinds?.Prepare(bounds.X, bounds.Y);
            bool snow = target.OverlaySeason == Season.Winter;

            // a decoration drawn on the ground in one season only (like a towel on the beach in summer) comes and goes whole on day 1 with
            // the map's own art, while the ground around it follows the patches: a patch edge cut it like any other art, and its end stayed
            // behind on the sand the next season. Such a tile is made from its pixels in the other season without the decoration (see
            // FindGroundDecorations), so the patches, the seam mender and the paving fade below all treat the decoration as unchanging
            GroundDecoration? decoration = group == WorldDrawStep.Background && currentPixels != null && keptShare <= 0f
                ? this.GetGroundDecoration(location, target.OverlaySeason, tile, x, y)
                : null;
            decoration?.Fill(currentPixels!, other.Pixels, other.Width, bounds.X, bounds.Y, state.DecorationNow, state.DecorationOther);
            Color[] otherPixels = decoration != null ? state.DecorationOther : other.Pixels;
            int otherWidth = decoration != null ? TileSize : other.Width;
            int sourceX = decoration != null ? 0 : bounds.X;
            int sourceY = decoration != null ? 0 : bounds.Y;
            Color[]? nowPixels = decoration != null ? state.DecorationNow : currentPixels;

            // snow the other season doesn't have on this layer (like a drift piled against a tree, which is gone in spring) melts
            // away in the same patches as the ground: there the overlay shows what the layers underneath look like in the other
            // season, instead of the snow staying as a tile-shaped block until day 1. The same goes for anything a Buildings tile
            // loses in the other season (like the town fountain's moving water, which the winter tile sheet leaves out so the
            // frozen basin underneath shows): people and things are drawn after that layer, so nothing else needs redrawing
            Color[]? below = currentPixels != null
                && !IsWater(location, x, y)
                && (TakesAwaySnow(otherPixels, otherWidth, sourceX, sourceY, nowPixels!, keep)
                    || (group == WorldDrawStep.Buildings && TakesAwayMost(otherPixels, otherWidth, sourceX, sourceY, nowPixels!, keep)))
                && this.ComposeLayersBelow(state, location, layer, x, y, target)
                    ? state.BelowPixels
                    : null;

            // the bare winter patches apply to the ground (walkable ground, the water's edge, and other ground tiles), and to the snowy
            // edges and ground drawn over it on the Buildings and Front layers (ledges, pond and lake banks, cliff tops, path edges, a
            // river bank's lip), so a patch isn't cut off in a straight line by them; roofs, rock faces, trees and the undergrowth at a
            // forest's edge keep their snow, and paths, bridges and tracks keep their look unless they're buried in snow all winter
            // (patches of paving look like stains)
            string? groundType = location.doesTileHaveProperty(x, y, "Type", "Back");
            bool bareHere = target.BareShare > 0f
                && (groundType is not ("Stone" or "Wood") || this.IsBuriedPath(location, x, y, target.OverlaySeason))
                && group switch
                {
                    WorldDrawStep.Background => water || groundType != null || (currentPixels != null && (IsMostlyClearSnow(snow ? other.Pixels : currentPixels, other.Width, bounds.X, bounds.Y) || this.IsSnowyGround(location, tile, x, y, target, other, currentPixels, bounds))),
                    WorldDrawStep.Buildings => currentPixels != null && this.IsBareEdge(location, tile, x, y, target, other, currentPixels, bounds),
                    WorldDrawStep.Sorted => currentPixels != null && layer.Id.StartsWith("Front") && this.IsSnowyGround(location, tile, x, y, target, other, currentPixels, bounds),
                    _ => false
                };

            // a small object drawn on the map (a tree made of map tiles, a bush, a stall, a sign) changes on its own, bit by bit in
            // leaf-sized clumps around when the patches reach its middle, so a patch edge never cuts it in two; the snow and grass
            // lying on the ground around it in its tiles keep following the patches with the ground underneath
            int objectX = 0;
            int objectY = 0;
            bool objectSwapsWhole = false;
            bool wholeObject = target.ObjectClumps && group != WorldDrawStep.Background && currentPixels != null
                && this.TryGetWholeObject(location, layer, x, y, target.OverlaySeason, out objectX, out objectY, out objectSwapsWhole);
            bool smallObject = !bareHere && target.BareShare > 0f && group == WorldDrawStep.Buildings && currentPixels != null && this.IsSmallObject(location, x, y);
            int groundSnow = 0;
            if (wholeObject || smallObject)
            {
                this.GetGroundColours(location, x, y, target.OverlaySeason, state.GroundNow, state.GroundOther);
                groundSnow = SortObjectPixels(currentPixels!, other.Pixels, other.Width, bounds.X, bounds.Y, location.GetSeason() == Season.Winter, snow, state.GroundNow, state.GroundOther, state.ObjectMask, state.LipMask);
            }

            // or a snow lip along an edge that faces the open ground, like the top of a cliff: only its snow joins the bare patches
            // (the rock face keeps its winter look), so a patch on the ground above doesn't stop at a white line along the cliff; and
            // a small object drawn on the map (a rock, a stall, a sign) keeps its winter look as a whole, while the snow lying on the
            // ground around it joins the patches, so it never turns tile by tile into squares or stripes
            bool[]? bareMask = null;
            if (!bareHere && target.BareShare > 0f && group == WorldDrawStep.Buildings && currentPixels != null && groundType is not ("Stone" or "Wood"))
            {
                Color[] winterPixels = snow ? other.Pixels : currentPixels;
                if (smallObject
                    ? groundSnow >= 8 && (snow ? state.GroundNow : state.GroundOther).Count > 0 // (next to walkable ground)
                    : this.TryGetSnowLipMask(location, x, y, winterPixels, other.Width, bounds, state.LipMask))
                {
                    bareHere = true;
                    bareMask = state.LipMask;
                }
            }
            float bareThreshold = bareHere ? FieldQuantiles.Get(1f - target.BareShare) : float.PositiveInfinity;
            bool strictBare = water || (group == WorldDrawStep.Buildings && IsWater(location, x, y));

            // another season over the winter map: the snow along each patch's edge gets a pale blue outline like the game's own snow
            // (not on water, where the ice freezes and melts with the pond)
            bool snowRim = !snow && !strictBare && location.GetSeason() == Season.Winter;
            bool[]? rimAcross = snowRim && group == WorldDrawStep.Background && currentPixels != null && orientation == 0
                ? GetRimAcross(state, location, layer, sheet, x, y, currentPixels, other, kept?.Pixels, kept)
                : null;

            // the bare patches can show another season's ground than the overlay (spring's green grass under the last of the
            // autumn ground in early winter)
            Color[]? bareSource = null;
            if (bareHere && !snow && target.BareSeason != target.OverlaySeason
                && this.TryGetOtherSheet(sheet.ImageSource, target.BareSeason, out _, out SheetData? bareSheet)
                && bareSheet.Width == other.Width && bareSheet.Height == other.Height)
                bareSource = bareSheet.Pixels;

            float threshold = target.FromHighEnd ? FieldQuantiles.Get(1f - target.NextShare) : FieldQuantiles.Get(target.NextShare);
            float groundBareThreshold = target.BareShare > 0f ? FieldQuantiles.Get(1f - target.BareShare) : float.PositiveInfinity;

            // a straight seam along a tile line, whatever its cause: where this tile's change stops exactly on its side next to a tile that
            // could change there but doesn't, this tile's change is held back from the line in a wobbly edge (see FindSeams); not on
            // water, paving or a small object, which change in their own way on purpose (but their sides are noted, so the tiles next
            // to them can hold back from them)
            bool mendable = currentPixels != null && !water && !wholeObject && !smallObject
                && !(group == WorldDrawStep.Background && state.IsStonePath(x, y)); // (the ground on a tile next to paving follows the patches, so it can)
            Border edges = default;
            bool[]? retreat = null;
            int shown;
            bool anyEdge;
            int covered;
            while (true)
            {
                shown = ComposeTile(otherPixels, otherWidth, sourceX, sourceY, nowPixels, keep, orientation, x, y, state.Seed, threshold, target.Ramp, GetSpeckleRate(target), pathBias, state.Mask, shadeEdges: snow, state.CellPixels, out anyEdge, out covered, below, bareThreshold, bareShows: !snow, strictBare: strictBare, fromHighEnd: target.FromHighEnd, bareMask: bareMask, dryGrass: target.DryGrass, snowRim: snowRim,
                    bareSource: bareSource, dryGrassBareOnly: target.DryGrassBareOnly, greenGrass: target.GreenGrass, dusting: target.Dusting,
                    objectMask: wholeObject ? state.ObjectMask : null, objectShare: wholeObject ? FieldQuantiles.GetShare(Field(state.Seed, objectX, objectY)) : 0f, groundBareThreshold: groundBareThreshold, belowNow: below != null ? state.BelowNowPixels : null,
                    objectStays: wholeObject && objectSwapsWhole, rimAcross: rimAcross, retreat: retreat, winterSnow: decoration is null ? kinds?.WinterSnow : null);
                if (currentPixels is null || retreat != null)
                    break;
                edges = GetBorder(state.CellPixels, otherPixels, otherWidth, sourceX, sourceY, nowPixels!, orientation);
                retreat = this.FindSeams(state, location, layer, layerIndex, x, y, ref edges, canMend: mendable);
                if (state.Composing)
                    state.ComposedEdges[new CellKey(layerIndex, x, y, tile.TileIndex)] = edges;
                if (retreat is null)
                    break;
            }

            // (after the water or paving fades below, the sides are noted as they're finally drawn)
            Cell WithFinalEdges(Cell cell)
            {
                edges = GetBorder(state.CellPixels, otherPixels, otherWidth, sourceX, sourceY, nowPixels!, orientation);
                if (state.Composing)
                    state.ComposedEdges[new CellKey(layerIndex, x, y, tile.TileIndex)] = edges;
                return cell.WithEdges(edges);
            }

            // the water itself (and the ice on it) fades evenly over whatever the patches drew, so only the bank follows them
            if (water && currentPixels != null)
            {
                int faded = FadeWaterPixels(other.Pixels, other.Width, bounds.X, bounds.Y, currentPixels, orientation, target.WaterChanges ? target.OverlayShare : 0f, state.CellPixels, kinds?.Water);
                if (shown == 0 && faded == 0)
                    return WithFinalEdges(Cell.Empty);
                return WithFinalEdges(AddToAtlas(state, Color.White));
            }

            // on paved stone paths and squares, the paving's own colour change fades evenly instead, however big (patches of
            // different paving look like stains, like on a town square a recolour makes lighter in winter), a little behind the
            // ground when snow comes (people keep paths clear); snow, frost or grass on the paving still comes and goes in the same
            // patches as the ground around it, so the path never shows as squares. Each pixel goes by whether its colour change
            // belongs to the map's paving (see VotePavingColours), not by its tile: the ground drawn on a paved tile (like the earth
            // and pebbles of stepping stones that touch a bridge) follows the patches, and the paving drawn on a tile next to a paved
            // area (like a town square's last row of cobbles) fades with it, so neither stops in a straight line along a tile edge
            if (group == WorldDrawStep.Background && currentPixels != null)
            {
                bool paved = state.IsStonePath(x, y);
                HashSet<ulong>? pavingColours = paved || state.IsNextToPaving(x, y) ? this.GetPavingColours(state, location, target.OverlaySeason) : null;
                if (paved || pavingColours is { Count: > 0 })
                {
                    float share = target.OverlayShare * (snow ? PathSnowShare : 1f);
                    int faded = FadePavingShift(otherPixels, otherWidth, sourceX, sourceY, nowPixels!, keep, orientation, share, state.CellPixels, pavingColours);
                    if (shown == 0 && faded == 0)
                        return WithFinalEdges(Cell.Empty);
                    if (paved || faded > 0)
                        return WithFinalEdges(AddToAtlas(state, Color.White));
                }
            }

            if (shown == 0)
                return Cell.Empty.WithEdges(edges);

            // a fully turned tile can be drawn straight from the other season's tile sheet, unless some of its pixels differ by too
            // little to count (those are left out above, so drawing them here would turn the middle of every patch into whole tiles
            // a shade off, like on a road a tile sheet pack shades slightly differently each season)
            if (covered == TileSize * TileSize && !anyEdge && orientation == 0 && keptShare <= 0f && decoration is null && below is null && target.DryGrass <= 0f && !target.GreenGrass && bareSource is null && (currentPixels is null || !HasSubtleDifferences(other.Pixels, other.Width, bounds.X, bounds.Y, currentPixels)))
                return new Cell(other.Texture, source, Color.White).WithEdges(edges);

            // otherwise draw it from the atlas
            return AddToAtlas(state, Color.White).WithEdges(edges);
        }

        /// <summary>Get which pixels along a tile's sides visibly change in its overlay, and which could change at all (see <see cref="Border"/>).</summary>
        /// <param name="output">The tile's overlay pixels (see <see cref="ComposeTile"/>), or <c>null</c> if it draws nothing.</param>
        /// <param name="other">The other season's tile sheet pixels, row by row (or the tile's own pixels without a decoration, see <see cref="FindGroundDecorations"/>).</param>
        /// <param name="otherWidth">Their width.</param>
        /// <param name="sourceX">The tile's X pixel position in them.</param>
        /// <param name="sourceY">The tile's Y pixel position in them.</param>
        /// <param name="current">The current season's pixels (the same layout).</param>
        /// <param name="orientation">How the tile is flipped or turned (see <see cref="TryGetOrientation"/>).</param>
        private static Border GetBorder(Color[]? output, Color[] other, int otherWidth, int sourceX, int sourceY, Color[] current, int orientation)
        {
            ulong drawn = 0;
            ulong changeable = 0;
            ulong covers = 0;
            for (int side = 0; side < 4; side++)
            {
                for (int along = 0; along < TileSize; along++)
                {
                    GetSidePixel(side, along, 0, out int column, out int row);
                    GetSpritePixel(orientation, column, row, out int spriteColumn, out int spriteRow);
                    int index = (sourceY + spriteRow) * otherWidth + sourceX + spriteColumn;
                    ulong bit = 1UL << (side * TileSize + along);
                    if (Difference(other[index], current[index]) > LineColourDifference)
                        changeable |= bit;
                    if (output != null && Difference(Over(output[row * TileSize + column], current[index]), current[index]) > LineColourDifference)
                        drawn |= bit;
                    if (current[index].A >= CoverAlpha)
                        covers |= bit;
                }
            }
            return new Border(drawn, changeable, covers);
        }

        /// <summary>Find where a tile's change stops in a straight line exactly on one of its sides, next to a tile that could change there but doesn't (whatever the reason: it keeps another mod's art, isn't in a bare patch, or follows rules of its own), and get which of this tile's pixels to hold back so the edge wobbles away from the tile line instead.</summary>
        /// <param name="state">The screen state.</param>
        /// <param name="location">The location whose map it is.</param>
        /// <param name="layer">The tile's layer.</param>
        /// <param name="layerIndex">The layer's index in the map.</param>
        /// <param name="x">The tile's X position.</param>
        /// <param name="y">The tile's Y position.</param>
        /// <param name="edges">The tile's sides as made (see <see cref="GetBorder"/>); receives the sides held back.</param>
        /// <param name="canMend">Whether this tile can hold its change back (not water, paving or a small object, which change in their own way on purpose); either way, next tiles that have to hold back from it are queued.</param>
        /// <returns>The pixels to hold back (row by row), or <c>null</c> for none. A next tile made earlier that has to hold back its own change along the line is queued in <see cref="ScreenState.StaleNeighbours"/> to make again.</returns>
        /// <remarks>
        /// Each side is compared with what shows just across it: the topmost layer there whose tile covers each pixel, by what each tile's own overlay draws, so this doesn't need to know why a tile doesn't change. Pixels of this tile hidden under a layer drawn over it don't count.
        /// This is the safety net: it only softens a seam, so each cause found so far is also fixed where it starts, and listed here so a new report can be checked against them:
        /// <list type="bullet">
        ///   <item>Another mod's art for this season only, kept until the season changes, next to art that changes (Willy's roof with a snowy roof mod; see <see cref="KeptPixels"/>).</item>
        ///   <item>Snow's pale blue edge stopping at a tile edge instead of following the patch into the next tile (a cliff top in the Cindersap Forest; see <see cref="GetRimAcross"/>).</item>
        ///   <item>Paving that fades evenly next to ground that follows the patches (bridge ends, stepping stones, a town square's last row of cobbles; see <see cref="VotePavingColours"/>).</item>
        ///   <item>A decoration drawn on the ground in one season only, cut by a patch edge on a tile line: the mender could only wobble the edge of the strip left behind (a towel on the beach on Fall 1). It now comes and goes whole on day 1 (see <see cref="FindGroundDecorations"/>).</item>
        ///   <item>Another mod's art for this season only spreading from a redrawn building to unrelated art next to it in the tile sheet, which then stays whole until the season changes: a ring of snow around SVE's town fountain square with Vibrant Pastoral, whose winter-only Harvey's clinic sits over the square's edge tiles in the tile sheet; the mender could only wobble its edge. It now only spreads where the drawing carries on across the tile edge, or to art the mod doesn't paint for every season (see <see cref="KeptPixels"/>).</item>
        /// </list>
        /// </remarks>
        private bool[]? FindSeams(ScreenState state, GameLocation location, Layer layer, int layerIndex, int x, int y, ref Border edges, bool canMend)
        {
            List<(Layer Layer, int Index, WorldDrawStep Group)> order = this.GetDrawOrder(state, location);
            int own = order.FindIndex(entry => ReferenceEquals(entry.Layer, layer));
            if (own < 0)
                return null;

            Span<int> seams = stackalloc int[4];
            byte mended = 0;
            var owners = state.SeamOwners;
            for (int side = 0; side < 4; side++)
            {
                int nextX = x + (side == 0 ? -1 : side == 1 ? 1 : 0);
                int nextY = y + (side == 2 ? -1 : side == 3 ? 1 : 0);
                if (nextX < 0 || nextY < 0 || nextX >= layer.LayerWidth || nextY >= layer.LayerHeight)
                    continue;
                int facing = side ^ 1;

                // this tile's pixels along the side that show (not under a layer drawn over it)
                int hidden = 0;
                for (int i = own + 1; i < order.Count && hidden != 0xFFFF; i++)
                {
                    (Layer above, int aboveIndex, _) = order[i];
                    if (x < above.LayerWidth && y < above.LayerHeight && above.Tiles[x, y] is Tile over)
                        hidden |= this.TryGetEdges(state, new CellKey(aboveIndex, x, y, over.TileIndex), out Border overEdges) ? overEdges.CoversOn(side) : this.GetCover(over, side);
                }
                int shows = ~hidden & edges.ChangeableOn(side) & 0xFFFF;
                if (shows == 0)
                    continue;

                // what shows just across the side: the topmost tile there covering each pixel
                int known = 0;
                int nextDrawn = 0;
                int nextChangeable = 0;
                int remaining = 0xFFFF;
                owners.Clear();
                for (int i = order.Count - 1; i >= 0 && remaining != 0; i--)
                {
                    (Layer other, int otherIndex, WorldDrawStep otherGroup) = order[i];
                    if (nextX >= other.LayerWidth || nextY >= other.LayerHeight || other.Tiles[nextX, nextY] is not Tile next)
                        continue;
                    if (!this.TryGetEdges(state, new CellKey(otherIndex, nextX, nextY, next.TileIndex), out Border nextEdges))
                    {
                        remaining &= ~this.GetCover(next, facing); // (a tile that changes in its own way, or not at all, or isn't made yet: nothing to compare with)
                        continue;
                    }
                    int visible = nextEdges.CoversOn(facing) & remaining;
                    remaining &= ~visible;
                    known |= visible;
                    nextDrawn |= nextEdges.DrawnOn(facing) & visible;
                    nextChangeable |= nextEdges.ChangeableOn(facing) & visible;
                    if (visible != 0)
                        owners.Add((other, otherIndex, otherGroup, visible, nextEdges.Mended));
                }

                // a next tile made earlier that has to hold its change back from this one is made again (see BuildAndStoreCell)
                int theirs = GetSeamRuns(shows & ~edges.DrawnOn(side) & known & nextDrawn & nextChangeable);
                if (theirs != 0 && !state.Composing)
                {
                    foreach (var owner in owners)
                    {
                        if ((theirs & owner.Mask) != 0 && (owner.Mended & (1 << facing)) == 0)
                            state.StaleNeighbours.Add((owner.Layer, owner.Index, owner.Group, nextX, nextY));
                    }
                }

                // this tile holds its change back where it stops exactly on the side (the side is noted either way, so the next tile
                // doesn't ask for this one to be made again)
                int ours = GetSeamRuns(shows & edges.DrawnOn(side) & known & ~nextDrawn & nextChangeable);
                if (ours == 0)
                    continue;
                mended |= (byte)(1 << side);
                if (canMend)
                    seams[side] = ours;
            }
            edges = edges.WithMended(mended);

            // hold the change back from each seam in a wobble, deeper the more sides it has (a tile hemmed in on three sides keeps only
            // a tongue of its change joined to the open side, and one hemmed in all round keeps the look of everything around it, so
            // it's never a square hole or island)
            int seamSides = (seams[0] != 0 ? 1 : 0) + (seams[1] != 0 ? 1 : 0) + (seams[2] != 0 ? 1 : 0) + (seams[3] != 0 ? 1 : 0);
            if (seamSides == 0)
                return null;
            bool[] retreat = state.Retreat;
            Array.Clear(retreat);
            if (seamSides == 4)
            {
                Array.Fill(retreat, true);
                return retreat;
            }
            for (int side = 0; side < 4; side++)
            {
                for (int along = 0; along < TileSize; along++)
                {
                    if ((seams[side] & (1 << along)) == 0)
                        continue;
                    int depth = GetSeamDepth(state.Seed, side, x, y, along, seamSides);
                    for (int inward = 0; inward < depth; inward++)
                    {
                        GetSidePixel(side, along, inward, out int column, out int row);
                        retreat[row * TileSize + column] = true;
                    }
                }
            }
            return retreat;
        }

        /// <summary>Get a made tile's sides (see <see cref="Border"/>), if known.</summary>
        private bool TryGetEdges(ScreenState state, CellKey key, out Border edges)
        {
            edges = state.Cells.TryGetValue(key, out Cell cell) ? cell.Edges : default;
            if (!edges.Known && state.Composing)
                state.ComposedEdges.TryGetValue(key, out edges);
            return edges.Known;
        }

        /// <summary>Get which pixels along one side of a tile are solid in this season's look (see <see cref="Border.Covers"/>), straight from its tile sheet.</summary>
        private int GetCover(Tile tile, int side)
        {
            if (tile.TileSheet is not TileSheet sheet || string.IsNullOrEmpty(sheet.ImageSource) || !TryGetOrientation(tile, out int orientation) || this.LoadSheet(sheet.ImageSource) is not SheetData current)
                return 0;
            xTile.Dimensions.Rectangle bounds = sheet.GetTileImageBounds(tile.TileIndex);
            if (!IsInside(bounds, current))
                return 0;
            int cover = 0;
            for (int along = 0; along < TileSize; along++)
            {
                GetSidePixel(side, along, 0, out int column, out int row);
                GetSpritePixel(orientation, column, row, out int spriteColumn, out int spriteRow);
                if (current.Pixels[(bounds.Y + spriteRow) * current.Width + bounds.X + spriteColumn].A >= CoverAlpha)
                    cover |= 1 << along;
            }
            return cover;
        }

        /// <summary>Get the map's layers in the order the game draws them, with each one's index in the map and its group.</summary>
        private List<(Layer Layer, int Index, WorldDrawStep Group)> GetDrawOrder(ScreenState state, GameLocation location)
        {
            if (state.DrawOrder is { } known)
                return known;
            Map map = location.Map;
            List<(Layer Layer, int Index, WorldDrawStep Group)> order = new();
            void Add(List<KeyValuePair<Layer, int>> layers, WorldDrawStep group)
            {
                foreach (KeyValuePair<Layer, int> pair in layers)
                    order.Add((pair.Key, IndexOf(map, pair.Key), group));
            }
            Add(location.backgroundLayers, WorldDrawStep.Background);
            Add(location.buildingLayers, WorldDrawStep.Buildings);
            Add(location.frontLayers, WorldDrawStep.Sorted);
            Add(location.alwaysFrontLayers, WorldDrawStep.AlwaysFront);
            return state.DrawOrder = order;
        }

        /// <summary>Get the pixels of a tile side's seam that are in a straight run of at least <see cref="MinSeamRun"/> (single pixels are just a patch edge crossing the tile line).</summary>
        /// <param name="seam">The seam's pixels along the side (bit by bit).</param>
        internal static int GetSeamRuns(int seam)
        {
            int starts = seam;
            for (int i = 1; i < MinSeamRun; i++)
                starts &= seam >> i;
            int runs = 0;
            for (int i = 0; i < MinSeamRun; i++)
                runs |= starts << i;
            return runs & 0xFFFF;
        }

        /// <summary>Get how far a tile's change is held back from a seam at a pixel along one of its sides, a smooth wobble along the tile line in map pixels (so the tiles on both sides of a corner agree): 1 to 5 pixels, 2 to 8 for a tile with seams on two sides, 4 to 12 on three.</summary>
        internal static int GetSeamDepth(uint seed, int side, int tileX, int tileY, int along, int seamSides = 1)
        {
            int least = seamSides switch { 1 => MinSeamDepth, 2 => MinSeamDepth + 1, _ => MinSeamDepth + 3 };
            int most = seamSides switch { 1 => MaxSeamDepth, 2 => MaxSeamDepth + 3, _ => MaxSeamDepth + 7 };
            int line = side switch { 0 => tileX, 1 => tileX + 1, 2 => tileY, _ => tileY + 1 };
            int position = (side < 2 ? tileY : tileX) * TileSize + along;
            int step = FloorDivide(position, SeamWobble);
            float between = (position - step * SeamWobble) / (float)SeamWobble;
            int salt = side < 2 ? 61 : 62;
            float start = GroundLayer.ToUnit(GroundLayer.Hash(seed, line, step, salt));
            float end = GroundLayer.ToUnit(GroundLayer.Hash(seed, line, step + 1, salt));
            float value = start + (end - start) * between * between * (3f - 2f * between);
            return Math.Clamp(least + (int)(value * (most - least + 1)), least, most);
        }

        /// <summary>Get the pixel a given depth into a tile from one of its sides (left, right, top, bottom).</summary>
        private static void GetSidePixel(int side, int along, int depth, out int column, out int row)
        {
            column = side switch { 0 => depth, 1 => TileSize - 1 - depth, _ => along };
            row = side switch { 2 => depth, 3 => TileSize - 1 - depth, _ => along };
        }

        /// <summary>Get how different two colours look (the sum of the red, green and blue differences).</summary>
        private static int Difference(Color a, Color b)
        {
            return Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
        }

        /// <summary>Get which pixels just across each side of a ground tile change with the patches in the next tile, so the snow rim (see <see cref="ComposeTile"/>) can follow a patch across the tile line instead of stopping there and leaving the patch's edge straight along it.</summary>
        /// <returns>The pixels side by side (left and right by row, then up and down by column; <see cref="TileSize"/> each), or <c>null</c> if none change. Only a next tile from the same tile sheet, the right way round, and not water or a path counts (those change differently, so the rim would outline the tile's side).</returns>
        private static bool[]? GetRimAcross(ScreenState state, GameLocation location, Layer layer, TileSheet sheet, int x, int y, Color[] current, SheetData other, bool[]? keep, KeptPixels? kept)
        {
            bool[] across = state.RimAcross;
            bool any = false;
            for (int side = 0; side < 4; side++)
            {
                int nextX = x + (side == 0 ? -1 : side == 1 ? 1 : 0);
                int nextY = y + (side == 2 ? -1 : side == 3 ? 1 : 0);
                Tile? next = nextX >= 0 && nextY >= 0 && nextX < layer.LayerWidth && nextY < layer.LayerHeight ? layer.Tiles[nextX, nextY] : null;
                xTile.Dimensions.Rectangle bounds = default;
                bool takesPart = next != null && next.TileSheet == sheet && TryGetOrientation(next, out int orientation) && orientation == 0
                    && !IsWater(location, nextX, nextY) && !state.IsPathOrPaving(nextX, nextY) && !state.IsNextToPaving(nextX, nextY);
                if (takesPart)
                {
                    bounds = sheet.GetTileImageBounds(next!.TileIndex);
                    takesPart = IsInside(bounds, other) && (kept is null || kept.GetTileShare(bounds.X, bounds.Y, current) < MostlyKeptShare);
                }
                for (int i = 0; i < TileSize; i++)
                {
                    bool changes = false;
                    if (takesPart)
                    {
                        int pixelX = bounds.X + (side == 0 ? TileSize - 1 : side == 1 ? 0 : i);
                        int pixelY = bounds.Y + (side == 2 ? TileSize - 1 : side == 3 ? 0 : i);
                        int index = pixelY * other.Width + pixelX;
                        changes = !LooksSame(other.Pixels[index], current[index]) && (keep is null || !keep[index]);
                    }
                    across[side * TileSize + i] = changes;
                    any |= changes;
                }
            }
            return any ? across : null;
        }

        /// <summary>Get whether the other season's version of a tile leaves out most of what this season's version shows (like the town fountain's moving water, which the winter tile sheet leaves out so the frozen basin underneath shows), so the overlay has to show what's underneath for it to go in patches.</summary>
        /// <param name="source">The other season's tile sheet pixels.</param>
        /// <param name="sourceWidth">The tile sheet's width in pixels.</param>
        /// <param name="sourceX">The tile's X pixel position in the tile sheet.</param>
        /// <param name="sourceY">The tile's Y pixel position in the tile sheet.</param>
        /// <param name="current">The current season's tile sheet pixels (the same layout).</param>
        /// <param name="keep">Which tile sheet pixels to leave as they are, or <c>null</c> for none.</param>
        /// <remarks>Only for the Buildings layer: the people and things drawn in front of it come after it anyway. On the Front layers they'd be hidden behind what the overlay draws (see <see cref="TakesAwaySnow"/>).</remarks>
        internal static bool TakesAwayMost(Color[] source, int sourceWidth, int sourceX, int sourceY, Color[] current, bool[]? keep)
        {
            int removed = 0;
            int opaque = 0;
            for (int row = 0; row < TileSize; row++)
            {
                for (int column = 0; column < TileSize; column++)
                {
                    int index = (sourceY + row) * sourceWidth + sourceX + column;
                    if (index >= current.Length || current[index].A < 128 || (keep != null && index < keep.Length && keep[index]))
                        continue;
                    opaque++;
                    if (ShowsLess(source[index], current[index]))
                        removed++;
                }
            }
            return removed >= 32 && removed * 2 >= opaque;
        }

        /// <summary>Get whether the other season's version of a tile takes away snow this season's version shows (like a snow drift that's gone in spring), so the overlay has to show what's underneath for the snow to melt away in patches.</summary>
        /// <param name="source">The other season's tile sheet pixels.</param>
        /// <param name="sourceWidth">The tile sheet's width in pixels.</param>
        /// <param name="sourceX">The tile's X pixel position in the tile sheet.</param>
        /// <param name="sourceY">The tile's Y pixel position in the tile sheet.</param>
        /// <param name="current">The current season's tile sheet pixels (the same layout).</param>
        /// <param name="keep">Which tile sheet pixels to leave as they are, or <c>null</c> for none.</param>
        /// <remarks>Only snow counts on the Front layers. Other things a season takes away there (like the leaves on a map tree in late fall) stay until the season changes, since the overlay can only show the map underneath, not the people and objects behind them.</remarks>
        internal static bool TakesAwaySnow(Color[] source, int sourceWidth, int sourceX, int sourceY, Color[] current, bool[]? keep)
        {
            int removed = 0;
            int snow = 0;
            for (int row = 0; row < TileSize; row++)
            {
                for (int column = 0; column < TileSize; column++)
                {
                    int index = (sourceY + row) * sourceWidth + sourceX + column;
                    if (index >= current.Length || !ShowsLess(source[index], current[index]) || (keep != null && index < keep.Length && keep[index]))
                        continue;
                    removed++;
                    if (RoofSnow.IsSnowColor(current[index]))
                        snow++;
                }
            }
            return removed > 0 && snow >= removed * MeltingSnowShare;
        }

        /// <summary>Get whether a tile pixel is noticeably more see-through in the other season.</summary>
        /// <param name="other">The other season's pixel.</param>
        /// <param name="current">The current season's pixel.</param>
        internal static bool ShowsLess(Color other, Color current)
        {
            return current.A - other.A > SameColorTolerance;
        }

        /// <summary>Draw one pixel over another, the way the game blends them (both premultiplied).</summary>
        /// <param name="top">The pixel drawn on top.</param>
        /// <param name="under">The pixel underneath.</param>
        internal static Color Over(Color top, Color under)
        {
            if (top.A == 255 || under.A == 0)
                return top;

            float rest = 1f - top.A / 255f;
            return new Color(
                ToByte(top.R + under.R * rest),
                ToByte(top.G + under.G * rest),
                ToByte(top.B + under.B * rest),
                ToByte(top.A + under.A * rest)
            );
        }

        /// <summary>Round a colour channel to a byte.</summary>
        /// <param name="value">The channel value.</param>
        private static byte ToByte(float value)
        {
            return (byte)Math.Clamp((int)(value + 0.5f), 0, 255);
        }

        /// <summary>Get whether a stone path pixel is something lying on or growing through the paving in one of the seasons (snow, frost, grass, or something that's there in only one season), which comes and goes in patches, rather than the paving itself, whose colour fades evenly (see <see cref="FadePavingShift"/>).</summary>
        /// <param name="color">The pixel (premultiplied alpha).</param>
        internal static bool IsOnThePaving(Color color)
        {
            if (color.A < 128)
                return true; // something that comes or goes, like a snow drift's edge
            return IsClearSnowPixel(color) || (color.G >= color.R + 12 && color.G >= color.B + 4); // snow, frost, or green grass
        }

        /// <summary>Get whether a stone path pixel only shifts colour a little between the seasons (see <see cref="FadePavingShift"/>).</summary>
        /// <param name="other">The other season's pixel.</param>
        /// <param name="current">The current season's pixel.</param>
        internal static bool IsPavingShift(Color other, Color current)
        {
            int difference = Math.Abs(other.R - current.R) + Math.Abs(other.G - current.G) + Math.Abs(other.B - current.B) + Math.Abs(other.A - current.A);
            return difference > SameColorTolerance && difference < PavingShiftTolerance;
        }

        /// <summary>Compose what the layers drawn before a layer show at a map tile inside the other season's patches (the same way their own overlays draw them), into <see cref="ScreenState.BelowPixels"/>, the way round the tiles appear.</summary>
        /// <param name="state">The screen state.</param>
        /// <param name="location">The location.</param>
        /// <param name="layer">The layer whose tile is being built.</param>
        /// <param name="x">The tile's X position.</param>
        /// <param name="y">The tile's Y position.</param>
        /// <param name="target">What to show this frame.</param>
        /// <returns>Whether there's anything underneath that can be matched.</returns>
        private bool ComposeLayersBelow(ScreenState state, GameLocation location, Layer layer, int x, int y, in SeasonTileTarget target)
        {
            Color[] below = state.BelowPixels;
            Color[] belowNow = state.BelowNowPixels; // (the same layers before they change, for a small object that loses a part as it changes)
            Array.Clear(below);
            Array.Clear(belowNow);
            bool snowArrives = target.OverlaySeason == Season.Winter;
            float pavingShare = target.OverlayShare * (snowArrives ? PathSnowShare : 1f);
            bool pavedHere = state.IsStonePath(x, y);
            HashSet<ulong>? pavingColours = pavedHere || state.IsNextToPaving(x, y) ? this.GetPavingColours(state, location, target.OverlaySeason) : null;
            bool pavingHere = pavedHere || pavingColours is { Count: > 0 };

            foreach (Layer lower in GetLayersBelow(location, layer))
            {
                if (x >= lower.LayerWidth || y >= lower.LayerHeight)
                    continue;
                Tile? tile = lower.Tiles[x, y];
                if (tile is null)
                    continue;
                // (an animated tile underneath, like swaying flowers, shows its current frame there until the snow is gone)
                TileSheet? sheet = tile.TileSheet;
                if (sheet is null || string.IsNullOrEmpty(sheet.ImageSource) || !TryGetOrientation(tile, out int orientation))
                    return false;

                // the tile as the game draws it
                xTile.Dimensions.Rectangle bounds = sheet.GetTileImageBounds(tile.TileIndex);
                SheetData? current = this.LoadSheet(sheet.ImageSource);
                if (current is null || !IsInside(bounds, current))
                    return false;

                // and its own overlay, the same way BuildCell makes it
                SheetData? other = this.TryGetOtherSheet(sheet.ImageSource, target.OverlaySeason, out string otherPath, out SheetData? found) && IsInside(bounds, found)
                    ? found
                    : null;
                bool[]? keep = null;
                if (other != null)
                {
                    float keptShare = this.GetKeptShare(sheet, tile, bounds, current, otherPath, other, out KeptPixels? kept);
                    if (keptShare >= MostlyKeptShare)
                        other = null;
                    else if (keptShare > 0f)
                        keep = kept!.Pixels;
                }
                bool sameLayout = other != null && other.Width == current.Width && other.Height == current.Height;
                bool paving = sameLayout && IndexOf(location.backgroundLayers, lower) >= 0 && pavingHere;

                // (a decoration on the ground in one season only stays whole, as in BuildCell)
                GroundDecoration? decoration = sameLayout && keep is null && IndexOf(location.backgroundLayers, lower) >= 0
                    ? this.GetGroundDecoration(location, target.OverlaySeason, tile, x, y)
                    : null;
                bool melting = sameLayout && TakesAwaySnow(other!.Pixels, other.Width, bounds.X, bounds.Y, current.Pixels, keep);

                for (int row = 0; row < TileSize; row++)
                {
                    for (int column = 0; column < TileSize; column++)
                    {
                        GetSpritePixel(orientation, column, row, out int spriteColumn, out int spriteRow);
                        int i = row * TileSize + column;
                        Color now = current.Pixels[(bounds.Y + spriteRow) * current.Width + bounds.X + spriteColumn];
                        belowNow[i] = Over(now, belowNow[i]);
                        Color drawn = Over(now, below[i]);
                        if (other is null)
                        {
                            below[i] = drawn;
                            continue;
                        }

                        int index = (bounds.Y + spriteRow) * other.Width + bounds.X + spriteColumn;
                        Color next = decoration != null ? decoration.GetOther(spriteRow * TileSize + spriteColumn, now, other.Pixels[index]) : other.Pixels[index];
                        if ((keep != null && index < keep.Length && keep[index]) || (sameLayout && LooksSame(next, now)))
                            below[i] = drawn;
                        else if (paving && FadesWithPaving(next, now, pavingColours))
                            below[i] = Over(new Color((byte)(next.R * pavingShare), (byte)(next.G * pavingShare), (byte)(next.B * pavingShare), (byte)(next.A * pavingShare)), drawn);
                        else if (melting && ShowsLess(next, now))
                            below[i] = Over(next, below[i]);
                        else
                            below[i] = Over(next, drawn);
                    }
                }
            }

            foreach (Color pixel in below)
            {
                if (pixel.A > 0)
                    return true;
            }
            return false;
        }

        /// <summary>Get the map layers drawn before a layer, in the order they're drawn.</summary>
        /// <param name="location">The location.</param>
        /// <param name="layer">The layer.</param>
        private static IEnumerable<Layer> GetLayersBelow(GameLocation location, Layer layer)
        {
            foreach (List<KeyValuePair<Layer, int>> group in new[] { location.backgroundLayers, location.buildingLayers, location.frontLayers, location.alwaysFrontLayers })
            {
                foreach (KeyValuePair<Layer, int> pair in group)
                {
                    if (ReferenceEquals(pair.Key, layer))
                        yield break;
                    yield return pair.Key;
                }
            }
        }

        /// <summary>Build a tile that fades evenly to the other season's version (for water and stone paths).</summary>
        /// <param name="state">The screen state.</param>
        /// <param name="other">The other season's tile sheet.</param>
        /// <param name="source">The tile's area in the tile sheet.</param>
        /// <param name="orientation">How the game draws the tile (see <see cref="TryGetOrientation"/>).</param>
        /// <param name="kept">The tile sheet pixels to leave as they are, or <c>null</c> if the tile has none.</param>
        /// <param name="share">How far the tile has faded, from 0 to 1.</param>
        private static Cell FadeWholeTile(ScreenState state, SheetData other, Rectangle source, int orientation, KeptPixels? kept, float share)
        {
            if (share <= 0.001f)
                return Cell.Empty; // nothing to fade (like water in the middle of winter, which keeps its winter look)
            if (orientation == 0 && kept is null)
                return new Cell(other.Texture, source, Color.White * share);

            CopyTile(other.Pixels, other.Width, source.X, source.Y, orientation, kept?.Pixels, state.CellPixels);
            return AddToAtlas(state, Color.White * share);
        }

        /// <summary>Get whether a tile's area lies inside a tile sheet image.</summary>
        /// <param name="bounds">The tile's area in the tile sheet.</param>
        /// <param name="sheet">The tile sheet image.</param>
        private static bool IsInside(xTile.Dimensions.Rectangle bounds, SheetData sheet)
        {
            return bounds.Width == TileSize && bounds.Height == TileSize && bounds.X >= 0 && bounds.Y >= 0 && bounds.X + TileSize <= sheet.Width && bounds.Y + TileSize <= sheet.Height;
        }

        /// <summary>Get whether a location's map should change on day 1 as usual instead of gradually today, because most of its ground uses another mod's art for this season only.</summary>
        /// <param name="location">The location.</param>
        /// <param name="map">Its map.</param>
        /// <param name="target">What would be shown.</param>
        /// <remarks>
        /// That happens with a recolour that only covers the current season's tile sheets (for example with Content Patcher's
        /// <c>{{season}}</c> token): the other season's tile sheets read today are still the game's own, so the recoloured ground
        /// would stay as it is while the paths, cliffs or buildings from other tile sheets turned around it. Small edits (a
        /// seasonal special order board, a dog in its doghouse) don't count; those few tiles just keep their look until day 1.
        /// </remarks>
        private bool IsWaitingForDayOne(GameLocation location, Map map, in SeasonTileTarget target)
        {
            string key = location.NameOrUniqueName ?? string.Empty;
            if (this.WaitingMaps.TryGetValue(key, out bool waiting))
                return waiting;

            int seasonal = 0;
            int kept = 0;
            string? keptSheet = null;
            Layer? back = map.GetLayer("Back");
            if (back != null)
            {
                Dictionary<TileSheet, (SheetData? Current, SheetData? Other, KeptPixels? Kept)> sheets = new();
                for (int y = 0; y < back.LayerHeight; y++)
                {
                    for (int x = 0; x < back.LayerWidth; x++)
                    {
                        Tile? tile = back.Tiles[x, y];
                        TileSheet? sheet = tile?.TileSheet;
                        if (tile is null || sheet is null || string.IsNullOrEmpty(sheet.ImageSource))
                            continue;

                        if (!sheets.TryGetValue(sheet, out var data))
                        {
                            data = (null, null, null);
                            if (this.TryGetOtherSheet(sheet.ImageSource, target.OverlaySeason, out string otherPath, out SheetData? other))
                            {
                                SheetData? current = this.LoadSheet(sheet.ImageSource);
                                data = (current, other, this.GetKeptPixels(sheet.ImageSource, current, otherPath, other));
                            }
                            sheets[sheet] = data;
                        }
                        if (data.Other is null)
                            continue;

                        xTile.Dimensions.Rectangle bounds = sheet.GetTileImageBounds(tile.TileIndex);
                        if (!IsInside(bounds, data.Other))
                            continue;

                        seasonal++;
                        if (data.Kept != null && data.Current != null && data.Kept.GetTileShare(bounds.X, bounds.Y, data.Current.Pixels) >= MostlyKeptShare)
                        {
                            kept++;
                            keptSheet ??= sheet.ImageSource;
                        }
                    }
                }
            }

            waiting = seasonal > 0 && kept >= seasonal * MapKeptShare;
            if (waiting)
            {
                this.Monitor.LogOnce("Another mod (probably a recolour) changes how some of this season's tile sheets look, but the other season's versions don't have that look today. Maps whose ground mostly uses those tile sheets change on day 1 as usual instead of gradually, so the two looks don't mix.", LogLevel.Info);
                this.Monitor.Log($"The map of {key} changes on day 1 as usual instead of gradually today: {kept} of its {seasonal} seasonal ground tiles use art another mod changed for this season only (like in {keptSheet}).", LogLevel.Trace);
            }
            this.WaitingMaps[key] = waiting;
            return waiting;
        }

        /// <summary>Create a texture whose pixels this mod keeps changing while you play (the atlas of partly turned tiles, the paths worn into the snow).</summary>
        /// <param name="device">The graphics device.</param>
        /// <param name="width">The width in pixels.</param>
        /// <param name="height">The height in pixels.</param>
        /// <remarks>
        /// It's made as a render target, which works like any texture here but tells mods that keep their own reworked copy of every
        /// texture (like SDV-Radiance's SheetUpscale, which keeps a smoothed copy at twice the size) that its pixels change, so they draw
        /// it as it is. Otherwise they'd keep drawing their first copy, and the tiles added since would show as missing or wrong squares
        /// until the effect was turned off and on again.
        /// </remarks>
        internal static Texture2D CreateLiveTexture(GraphicsDevice device, int width, int height)
        {
            return new RenderTarget2D(device, width, height, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
        }

        /// <summary>Get whether a texture made with <see cref="CreateLiveTexture"/> lost its pixels (which can happen to render targets when the graphics device is reset on some systems), so it needs filling again.</summary>
        /// <param name="texture">The texture.</param>
        internal static bool LostContent(Texture2D? texture)
        {
            return texture is RenderTarget2D { IsContentLost: true };
        }

        /// <summary>Add the tile in <see cref="ScreenState.CellPixels"/> to the atlas, or wait for the next frame if it's full.</summary>
        /// <param name="state">The screen state.</param>
        /// <param name="tint">The colour to draw the tile with.</param>
        private static Cell AddToAtlas(ScreenState state, Color tint)
        {
            if (state.Composing)
                return Cell.Composed(tint);
            if (state.NextSlot >= TotalAtlasCapacity)
            {
                state.AtlasFull = true;
                return Cell.NotYet;
            }
            int page = state.NextSlot / AtlasCapacity;
            while (state.Atlases.Count <= page)
                state.Atlases.Add(CreateLiveTexture(Game1.graphics.GraphicsDevice, AtlasSize, AtlasSize));
            Rectangle area = state.AddToAtlas(state.CellPixels);
            return new Cell(state.Atlases[page], area, tint);
        }

        /// <summary>Copy a whole tile the way round the game draws it.</summary>
        /// <param name="source">The tile sheet pixels.</param>
        /// <param name="sourceWidth">The tile sheet's width in pixels.</param>
        /// <param name="sourceX">The tile's X pixel position in the tile sheet.</param>
        /// <param name="sourceY">The tile's Y pixel position in the tile sheet.</param>
        /// <param name="orientation">How the game draws the tile (see <see cref="TryGetOrientation"/>).</param>
        /// <param name="keep">Which tile sheet pixels to leave out (see <see cref="KeptPixels"/>), or <c>null</c> for none.</param>
        /// <param name="output">Receives the tile's pixels.</param>
        private static void CopyTile(Color[] source, int sourceWidth, int sourceX, int sourceY, int orientation, bool[]? keep, Color[] output)
        {
            for (int row = 0; row < TileSize; row++)
            {
                for (int column = 0; column < TileSize; column++)
                {
                    GetSpritePixel(orientation, column, row, out int spriteColumn, out int spriteRow);
                    int index = (sourceY + spriteRow) * sourceWidth + sourceX + spriteColumn;
                    output[row * TileSize + column] = keep != null && index < keep.Length && keep[index] ? Color.Transparent : source[index];
                }
            }
        }

        /// <summary>Get a tile sheet's version for another season, if it has one.</summary>
        /// <param name="imageSource">The tile sheet's current image source, like <c>Maps\fall_outdoorsTileSheet</c>.</param>
        /// <param name="season">The season to get.</param>
        /// <param name="path">The other season's asset name, like <c>Maps\winter_outdoorsTileSheet</c>.</param>
        /// <param name="sheet">The other season's tile sheet.</param>
        private bool TryGetOtherSheet(string imageSource, Season season, out string path, [NotNullWhen(true)] out SheetData? sheet)
        {
            path = GameLocation.GetSeasonalTilesheetName(imageSource, Utility.getSeasonKey(season));
            sheet = string.Equals(path, imageSource, StringComparison.OrdinalIgnoreCase)
                ? null // not a seasonal tile sheet
                : this.LoadSheet(path);
            return sheet != null;
        }

        /// <summary>Get which pixels of a tile sheet are water and which are snow in its winter version, judged from every version there is: each season's tile sheet as the game uses it (with any recolour or other mod's edits), and the game's own art where it has its own version.</summary>
        /// <param name="path">The tile sheet's asset name.</param>
        /// <param name="current">The tile sheet as the game uses it today.</param>
        /// <remarks>
        /// A catch-all for recolours and other mods' tile sheets: the water and snow checks go by colour, tuned to the game's own
        /// palette, so a recolour that paints the water greyer in one season (like Earthy Recolour's spring water) or a mod's own
        /// tile sheet with water in its own colours could make a pond change in patches, or leave a patch's snow without its pale
        /// blue outline. A recolour keeps the game's layout and only changes colours, and whoever draws a tile sheet draws its water
        /// as water in every season, so a pixel that's clearly water in two seasons' versions (not counting winter, when rocks turn
        /// blue too) is water all year, and one that's snow in a winter version is snow.
        /// </remarks>
        private PixelKinds GetPixelKinds(string path, SheetData current)
        {
            if (this.Kinds.TryGetValue(path, out PixelKinds? kinds))
                return kinds;

            // (the pixels are judged tile by tile the first time a tile is made, see PixelKinds.Prepare, since most of a tile sheet
            // is never on screen)
            kinds = new PixelKinds(current.Width, current.Height);
            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
            foreach (Season season in new[] { Season.Spring, Season.Summer, Season.Fall, Season.Winter })
            {
                string seasonal = GameLocation.GetSeasonalTilesheetName(path, Utility.getSeasonKey(season));
                if (!seen.Add(seasonal))
                    continue;
                if (this.LoadSheet(seasonal) is SheetData sheet)
                    kinds.Versions.Add((sheet.Pixels, sheet.Width, sheet.Height, season));
                if (VanillaArt.TryLoad(seasonal, this.Monitor, out int width, out int height) is Color[] vanilla)
                    kinds.Versions.Add((vanilla, width, height, season));
            }
            this.Kinds[path] = kinds;
            return kinds;
        }

        /// <summary>Get the four seasons' versions of a seasonal tile sheet's asset name (just the name itself for a tile sheet that isn't seasonal).</summary>
        private static IEnumerable<string> SeasonsOf(string path)
        {
            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
            foreach (Season season in new[] { Season.Spring, Season.Summer, Season.Fall, Season.Winter })
            {
                string seasonal = GameLocation.GetSeasonalTilesheetName(path, Utility.getSeasonKey(season));
                if (seen.Add(seasonal))
                    yield return seasonal;
            }
        }

        /// <summary>Which pixels of a tile sheet are water and which are snow in its winter version (see <see cref="GetPixelKinds"/>), row by row.</summary>
        internal sealed class PixelKinds
        {
            /// <summary>The tile sheet's width and height.</summary>
            private readonly int Width;
            private readonly int Height;

            /// <summary>Which tiles have been judged (see <see cref="Prepare"/>).</summary>
            private readonly bool[] Done;

            /// <summary>Every version of the tile sheet to judge by, with its season: each season's as the game uses it, and the game's own.</summary>
            public List<(Color[] Pixels, int Width, int Height, Season Season)> Versions { get; } = new();

            /// <summary>The pixels that are water in at least two seasons (not counting winter, and one vote per season however many versions it has), where judged.</summary>
            public bool[] Water { get; }

            /// <summary>The pixels that are clear snow in a winter version, where judged.</summary>
            public bool[] WinterSnow { get; }

            /// <summary>Construct an instance.</summary>
            public PixelKinds(int width, int height)
            {
                this.Width = width;
                this.Height = height;
                this.Water = new bool[width * height];
                this.WinterSnow = new bool[width * height];
                this.Done = new bool[((width + TileSize - 1) / TileSize) * ((height + TileSize - 1) / TileSize)];
            }

            /// <summary>Judge a tile's pixels, if not done yet.</summary>
            /// <param name="left">The tile's left pixel in the tile sheet.</param>
            /// <param name="top">The tile's top pixel in the tile sheet.</param>
            public void Prepare(int left, int top)
            {
                int columns = (this.Width + TileSize - 1) / TileSize;
                int tile = top / TileSize * columns + left / TileSize;
                if (left < 0 || top < 0 || tile >= this.Done.Length || this.Done[tile])
                    return;
                this.Done[tile] = true;

                Span<byte> waterSeasons = stackalloc byte[TileSize * TileSize]; // (a bit per season)
                foreach ((Color[] pixels, int width, int height, Season season) in this.Versions)
                {
                    bool winter = season == Season.Winter;
                    for (int row = 0; row < TileSize; row++)
                    {
                        int y = top + row;
                        if (y >= height || y >= this.Height)
                            break;
                        for (int column = 0; column < TileSize; column++)
                        {
                            int x = left + column;
                            if (x >= width || x >= this.Width)
                                break;
                            Color pixel = pixels[y * width + x];
                            if (pixel.A < 128)
                                continue;
                            if (winter)
                                this.WinterSnow[y * this.Width + x] |= IsClearSnowPixel(pixel);
                            else if (IsWaterColor(pixel))
                                waterSeasons[row * TileSize + column] |= (byte)(1 << (int)season);
                        }
                    }
                }
                for (int row = 0; row < TileSize && top + row < this.Height; row++)
                {
                    for (int column = 0; column < TileSize && left + column < this.Width; column++)
                        this.Water[(top + row) * this.Width + left + column] = System.Numerics.BitOperations.PopCount(waterSeasons[row * TileSize + column]) >= 2;
                }
            }
        }

        /// <summary>Get whether a pixel of a winter tile sheet is snow, by its colour or, where a recolour or another mod's art paints it in colours the snow check doesn't know, by what's snow there in a winter version (see <see cref="GetPixelKinds"/>) as long as it's light too.</summary>
        internal static bool IsSnowAt(Color pixel, bool[]? winterSnow, int index)
        {
            return IsClearSnowPixel(pixel) || (winterSnow != null && index < winterSnow.Length && winterSnow[index] && IsBrightPixel(pixel));
        }

        /// <summary>Find which pixels of a tile sheet are another mod's art for this season only, which the other season's version doesn't have yet (found once per day).</summary>
        /// <param name="currentPath">This season's asset name.</param>
        /// <param name="current">This season's tile sheet, if it could be read.</param>
        /// <param name="otherPath">The other season's asset name.</param>
        /// <param name="other">The other season's tile sheet.</param>
        /// <returns>The pixels to keep, or <c>null</c> if there are none (or it can't be told, like for a mod's own tile sheet).</returns>
        private KeptPixels? GetKeptPixels(string currentPath, SheetData? current, string otherPath, SheetData other)
        {
            if (current is null || current.Width != other.Width || current.Height != other.Height)
                return null;

            string key = currentPath + "|" + otherPath;
            if (this.Kept.TryGetValue(key, out KeptPixels? kept))
                return kept;

            // compare with the game's own versions (a mod's own tile sheets have none, and change together)
            kept = null;
            if (this.TryGetSeasonArt(currentPath, current, out SeasonArt currentArt) && this.TryGetSeasonArt(otherPath, other, out SeasonArt otherArt))
            {
                List<SeasonArt> rest = new();
                foreach (Season season in new[] { Season.Spring, Season.Summer, Season.Fall, Season.Winter })
                {
                    string path = GameLocation.GetSeasonalTilesheetName(currentPath, Utility.getSeasonKey(season));
                    if (string.Equals(path, currentPath, StringComparison.OrdinalIgnoreCase) || string.Equals(path, otherPath, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (this.LoadSheet(path) is SheetData sheet && this.TryGetSeasonArt(path, sheet, out SeasonArt art))
                        rest.Add(art);
                }

                kept = KeptPixels.Find(currentArt, otherArt, rest, mapTiles: true);
                if (kept != null)
                    this.Monitor.Log($"Another mod changed or redrew {kept.Count} pixels of {currentPath} without changing {otherPath} or the other seasons to match (it probably only applies to the current season), so those pixels keep their look until the season changes.", LogLevel.Trace);
            }

            this.Kept[key] = kept;
            return kept;
        }

        /// <summary>Get the share of a map tile that is another mod's art for this season only, which stays as it is until the season changes (see <see cref="GetKeptPixels"/>).</summary>
        /// <param name="sheet">The tile's tile sheet.</param>
        /// <param name="tile">The map tile.</param>
        /// <param name="bounds">The tile's area in the tile sheet.</param>
        /// <param name="current">This season's tile sheet, if it could be read.</param>
        /// <param name="otherPath">The other season's asset name.</param>
        /// <param name="other">The other season's tile sheet.</param>
        /// <param name="kept">Receives the tile sheet's kept pixels, if any.</param>
        /// <remarks>Another mod's ice on the water's own moving tiles (like a frozen fountain) isn't kept but melts with the season, so the thaw never leaves square blocks of ice on the water (its tile can be kept along with other art next to it in the tile sheet, like a town retexture's buildings).</remarks>
        private float GetKeptShare(TileSheet sheet, Tile tile, xTile.Dimensions.Rectangle bounds, SheetData? current, string otherPath, SheetData other, out KeptPixels? kept)
        {
            kept = this.GetKeptPixels(sheet.ImageSource, current, otherPath, other); // (only if both sheets are the same size)
            if (kept is null || current is null)
                return 0f;
            float share = kept.GetTileShare(bounds.X, bounds.Y, current.Pixels);
            return share > 0f && tile is AnimatedTile && kept.IsIceOverWater(bounds.X, bounds.Y, current.Pixels, other.Pixels) ? 0f : share;
        }

        /// <summary>Get a tile sheet's pixels together with the game's own version of it.</summary>
        /// <param name="path">The tile sheet's asset name.</param>
        /// <param name="sheet">The tile sheet as the game uses it.</param>
        /// <param name="art">The tile sheet and the game's own version.</param>
        /// <returns>Whether the game has its own version (a mod's own tile sheet doesn't).</returns>
        private bool TryGetSeasonArt(string path, SheetData sheet, out SeasonArt art)
        {
            Color[]? vanilla = VanillaArt.TryLoad(path, this.Monitor, out int width, out int height);
            art = vanilla != null ? new SeasonArt(sheet.Pixels, sheet.Width, sheet.Height, vanilla, width, height) : default;
            return vanilla != null;
        }

        /// <summary>Forget the tile sheet pixels read so far and everything worked out from them.</summary>
        private void ClearSheets()
        {
            this.Sheets.Clear();
            this.Kept.Clear();
            this.Kinds.Clear();
            this.WaitingMaps.Clear();
            this.TileColours.Clear();
        }

        /// <summary>Get the pixels of a tile sheet image, if it exists (read once per day, then reused).</summary>
        /// <param name="path">The image's asset name, like <c>Maps\winter_outdoorsTileSheet</c>.</param>
        private SheetData? LoadSheet(string path)
        {
            if (this.Sheets.TryGetValue(path, out SheetData? data))
                return data;

            try
            {
                Texture2D texture = Game1.content.Load<Texture2D>(path);
                Color[] pixels = new Color[texture.Width * texture.Height];
                texture.GetData(pixels);
                data = new SheetData(texture, pixels, texture.Width, texture.Height);
            }
            catch
            {
                data = null; // no such image (like a season with no version of this tile sheet)
            }

            this.Sheets[path] = data;
            return data;
        }

        /// <summary>Get whether the game draws moving water on a tile.</summary>
        private static bool IsWater(GameLocation location, int x, int y)
        {
            WaterTiles.WaterTileData[,]? water = location.waterTiles?.waterTiles;
            return water != null
                && x >= 0
                && y >= 0
                && x < water.GetLength(0)
                && y < water.GetLength(1)
                && water[x, y].isWater;
        }

        /// <summary>Find which group of layers the game draws a layer with.</summary>
        /// <param name="location">The location whose map contains the layer.</param>
        /// <param name="layer">The layer.</param>
        /// <param name="group">The part of the world drawing the layer belongs to.</param>
        /// <param name="sortOffset">For a Front layer, the depth offset the game draws it with.</param>
        private static bool FindLayer(GameLocation location, Layer layer, out WorldDrawStep group, out float sortOffset)
        {
            sortOffset = 0f;
            if (IndexOf(location.backgroundLayers, layer) >= 0)
            {
                group = WorldDrawStep.Background;
                return true;
            }
            if (IndexOf(location.buildingLayers, layer) >= 0)
            {
                group = WorldDrawStep.Buildings;
                return true;
            }
            int front = IndexOf(location.frontLayers, layer);
            if (front >= 0)
            {
                // same as the game: 64 + 0.1 spread across the Front layers
                int count = location.frontLayers.Count;
                sortOffset = 64f + 0.1f * (count > 1 ? front / (float)(count - 1) : 0f);
                group = WorldDrawStep.Sorted;
                return true;
            }
            if (IndexOf(location.alwaysFrontLayers, layer) >= 0)
            {
                group = WorldDrawStep.AlwaysFront;
                return true;
            }

            group = WorldDrawStep.None;
            return false;
        }

        /// <summary>Get a layer's position in one of the game's sorted layer lists, or -1 if it's not there.</summary>
        private static int IndexOf(List<KeyValuePair<Layer, int>> layers, Layer layer)
        {
            for (int i = 0; i < layers.Count; i++)
            {
                if (ReferenceEquals(layers[i].Key, layer))
                    return i;
            }
            return -1;
        }

        /// <summary>Get a layer's position in its map.</summary>
        private static int IndexOf(Map map, Layer layer)
        {
            for (int i = 0; i < map.Layers.Count; i++)
            {
                if (ReferenceEquals(map.Layers[i], layer))
                    return i;
            }
            return -1;
        }

        /// <summary>Divide and round down, also for negative numbers.</summary>
        private static int FloorDivide(int value, int divisor)
        {
            int result = value / divisor;
            return value % divisor != 0 && value < 0 ? result - 1 : result;
        }

        /// <summary>Interpolate a 3x3 grid of per-tile values (at tile centres) at a pixel of the middle tile, so the value has no seams at tile edges.</summary>
        /// <param name="grid">The values, row by row.</param>
        /// <param name="column">The pixel's column in the middle tile (-1 to 16).</param>
        /// <param name="row">The pixel's row in the middle tile (-1 to 16).</param>
        private static float Bilinear(float[] grid, int column, int row)
        {
            float fx = (column + 0.5f) / TileSize - 0.5f;
            float fy = (row + 0.5f) / TileSize - 0.5f;
            int left = fx < 0f ? 0 : 1;
            int top = fy < 0f ? 0 : 1;
            float tx = fx < 0f ? fx + 1f : fx;
            float ty = fy < 0f ? fy + 1f : fy;

            float topLeft = grid[top * 3 + left];
            float topRight = grid[top * 3 + left + 1];
            float bottomLeft = grid[(top + 1) * 3 + left];
            float bottomRight = grid[(top + 1) * 3 + left + 1];
            float upper = topLeft + (topRight - topLeft) * tx;
            float lower = bottomLeft + (bottomRight - bottomLeft) * tx;
            return upper + (lower - upper) * ty;
        }

        /// <summary>Get the patch pattern's value for a world pixel: soft patches a few tiles across, with wobbly edges and no strips or flecks thinner than about a tile and a half (see <see cref="PatchField"/>).</summary>
        /// <param name="seed">The location seed.</param>
        /// <param name="x">The world X position in game pixels (16 per tile).</param>
        /// <param name="y">The world Y position in game pixels.</param>
        private static float Field(uint seed, int x, int y)
        {
            return PatchField.Get(seed, x, y);
        }

        /// <summary>Mute a green grass colour for winter: a little less saturated and a little darker, the same hue.</summary>
        /// <param name="color">The colour (premultiplied alpha).</param>
        internal static Color ToWinterGreen(Color color)
        {
            if (color.A == 0)
                return color;

            float scale = 255f / color.A; // undo premultiplied alpha
            float red = Math.Min(255f, color.R * scale);
            float green = Math.Min(255f, color.G * scale);
            float blue = Math.Min(255f, color.B * scale);
            float max = Math.Max(red, Math.Max(green, blue));
            float min = Math.Min(red, Math.Min(green, blue));
            if (max <= 0f)
                return color;

            // in hue, saturation and value terms each channel is value * (1 - saturation * its distance below the brightest one),
            // so scaling those two keeps the hue
            float saturation = (max - min) / max * WinterGreenSaturation;
            float value = max * WinterGreenValue;
            float alpha = color.A / 255f;
            byte Channel(float channel)
            {
                float result = max > min ? value * (1f - saturation * (max - channel) / (max - min)) : value;
                return (byte)Math.Clamp(MathF.Round(result * alpha), 0f, 255f);
            }
            return new Color(Channel(red), Channel(green), Channel(blue), color.A);
        }

        /// <summary>Fade an autumn colour toward dry winter grass: much less saturated and a little darker, with oranges pulled toward a straw brown.</summary>
        /// <param name="color">The colour (premultiplied alpha).</param>
        /// <param name="amount">How far to fade, from 0 to 1.</param>
        internal static Color ToDryGrass(Color color, float amount)
        {
            if (color.A == 0 || amount <= 0f)
                return color;

            float scale = 255f / color.A; // undo premultiplied alpha
            float red = Math.Min(255f, color.R * scale) / 255f;
            float green = Math.Min(255f, color.G * scale) / 255f;
            float blue = Math.Min(255f, color.B * scale) / 255f;

            // to hue, saturation and value
            float max = Math.Max(red, Math.Max(green, blue));
            float min = Math.Min(red, Math.Min(green, blue));
            float delta = max - min;
            float hue = 0f;
            if (delta > 0f)
            {
                if (max == red)
                    hue = (green - blue) / delta / 6f;
                else if (max == green)
                    hue = ((blue - red) / delta + 2f) / 6f;
                else
                    hue = ((red - green) / delta + 4f) / 6f;
                if (hue < 0f)
                    hue += 1f;
            }
            float saturation = max > 0f ? delta / max : 0f;
            float value = max;

            // dry it out
            if (hue < 0.2f)
                hue += (0.11f - hue) * 0.5f;
            saturation *= 0.42f;
            value *= 0.80f;

            // back to red, green and blue
            float chroma = value * saturation;
            float sector = hue * 6f;
            float second = chroma * (1f - Math.Abs(sector % 2f - 1f));
            float least = value - chroma;
            (float dryRed, float dryGreen, float dryBlue) = sector switch
            {
                < 1f => (chroma, second, 0f),
                < 2f => (second, chroma, 0f),
                < 3f => (0f, chroma, second),
                < 4f => (0f, second, chroma),
                < 5f => (second, 0f, chroma),
                _ => (chroma, 0f, second)
            };

            // blend, and premultiply again
            float alpha = color.A / 255f;
            return new Color(
                (byte)Math.Clamp(MathF.Round((red + (dryRed + least - red) * amount) * alpha * 255f), 0f, 255f),
                (byte)Math.Clamp(MathF.Round((green + (dryGreen + least - green) * amount) * alpha * 255f), 0f, 255f),
                (byte)Math.Clamp(MathF.Round((blue + (dryBlue + least - blue) * amount) * alpha * 255f), 0f, 255f),
                color.A
            );
        }


        /*********
        ** Private types
        *********/
        /// <summary>Identifies the overlay for one frame of one map tile.</summary>
        internal readonly struct CellKey : IEquatable<CellKey>
        {
            /// <summary>The layer's position in the map.</summary>
            private readonly int Layer;

            /// <summary>The tile's X position.</summary>
            private readonly int X;

            /// <summary>The tile's Y position.</summary>
            private readonly int Y;

            /// <summary>The tile sheet index being shown (differs for each frame of an animated tile).</summary>
            private readonly int TileIndex;

            /// <summary>Construct an instance.</summary>
            public CellKey(int layer, int x, int y, int tileIndex)
            {
                this.Layer = layer;
                this.X = x;
                this.Y = y;
                this.TileIndex = tileIndex;
            }

            /// <inheritdoc />
            public bool Equals(CellKey other)
            {
                return this.Layer == other.Layer && this.X == other.X && this.Y == other.Y && this.TileIndex == other.TileIndex;
            }

            /// <inheritdoc />
            public override bool Equals(object? obj)
            {
                return obj is CellKey other && this.Equals(other);
            }

            /// <inheritdoc />
            public override int GetHashCode()
            {
                return HashCode.Combine(this.Layer, this.X, this.Y, this.TileIndex);
            }
        }

        /// <summary>The overlay for one map tile.</summary>
        internal readonly struct Cell
        {
            /// <summary>Draw nothing.</summary>
            public static readonly Cell Empty = new(null, Rectangle.Empty, Color.Transparent, cacheable: true);

            /// <summary>Draw nothing this frame, and try again next frame.</summary>
            public static readonly Cell NotYet = new(null, Rectangle.Empty, Color.Transparent, cacheable: false);

            /// <summary>The tile's pixels were left in <see cref="ScreenState.CellPixels"/> instead of the atlas (see <see cref="ScreenState.Composing"/>), drawn with <see cref="Tint"/>.</summary>
            public static Cell Composed(Color tint) => new(null, Rectangle.Empty, tint, cacheable: false, composed: true);

            /// <summary>Whether the tile's pixels are in <see cref="ScreenState.CellPixels"/> (see <see cref="Composed"/>).</summary>
            public bool IsComposed { get; }

            /// <summary>The texture to draw from, or <c>null</c> to draw nothing.</summary>
            public Texture2D? Texture { get; }

            /// <summary>The area of the texture to draw.</summary>
            public Rectangle Source { get; }

            /// <summary>The colour to draw it with (white, or partly transparent for water).</summary>
            public Color Tint { get; }

            /// <summary>Whether the result can be reused on later frames.</summary>
            public bool Cacheable { get; }

            /// <summary>Which pixels along the tile's sides change, for finding straight seams between tiles (see <see cref="FindSeams"/>), if known.</summary>
            public Border Edges { get; }

            /// <summary>Construct an instance.</summary>
            public Cell(Texture2D texture, Rectangle source, Color tint)
                : this(texture, source, tint, cacheable: true) { }

            /// <summary>Construct an instance.</summary>
            private Cell(Texture2D? texture, Rectangle source, Color tint, bool cacheable, bool composed = false, Border edges = default)
            {
                this.Texture = texture;
                this.Source = source;
                this.Tint = tint;
                this.Cacheable = cacheable;
                this.IsComposed = composed;
                this.Edges = edges;
            }

            /// <summary>Get a copy with the tile's sides (see <see cref="Edges"/>).</summary>
            public Cell WithEdges(Border edges)
            {
                return new Cell(this.Texture, this.Source, this.Tint, this.Cacheable, this.IsComposed, edges);
            }
        }

        /// <summary>Which pixels along a tile's four sides (left, right, top, bottom; along each by row or column, bit <c>side * 16 + along</c>) visibly change in its overlay, and which could change at all, for finding straight seams along tile lines (see <see cref="FindSeams"/>).</summary>
        internal readonly struct Border
        {
            /// <summary>The pixels that visibly change.</summary>
            public ulong Drawn { get; }

            /// <summary>The pixels whose two seasons look different.</summary>
            public ulong Changeable { get; }

            /// <summary>The pixels that are solid in this season's look, so they hide what the layers under them draw.</summary>
            public ulong Covers { get; }

            /// <summary>The sides along which the tile's change was held back from a seam (a bit per side).</summary>
            public byte Mended { get; }

            /// <summary>Whether this was worked out for the tile (tiles that change in their own way, like water and paving, don't have one).</summary>
            public bool Known { get; }

            /// <summary>Construct an instance.</summary>
            public Border(ulong drawn, ulong changeable, ulong covers, byte mended = 0)
            {
                this.Drawn = drawn;
                this.Changeable = changeable;
                this.Covers = covers;
                this.Mended = mended;
                this.Known = true;
            }

            /// <summary>Get the pixels that visibly change along one side.</summary>
            public int DrawnOn(int side) => (int)(this.Drawn >> (side * TileSize)) & 0xFFFF;

            /// <summary>Get the pixels that could change along one side.</summary>
            public int ChangeableOn(int side) => (int)(this.Changeable >> (side * TileSize)) & 0xFFFF;

            /// <summary>Get the pixels that are solid along one side.</summary>
            public int CoversOn(int side) => (int)(this.Covers >> (side * TileSize)) & 0xFFFF;

            /// <summary>Get a copy with the sides held back.</summary>
            public Border WithMended(byte mended) => this.Known ? new Border(this.Drawn, this.Changeable, this.Covers, mended) : this;
        }

        /// <summary>A tile sheet's pixels.</summary>
        private sealed class SheetData
        {
            /// <summary>The texture.</summary>
            public Texture2D Texture { get; }

            /// <summary>Its pixels, row by row.</summary>
            public Color[] Pixels { get; }

            /// <summary>Its width.</summary>
            public int Width { get; }

            /// <summary>Its height.</summary>
            public int Height { get; }

            /// <summary>Construct an instance.</summary>
            public SheetData(Texture2D texture, Color[] pixels, int width, int height)
            {
                this.Texture = texture;
                this.Pixels = pixels;
                this.Width = width;
                this.Height = height;
            }
        }

        /// <summary>The small objects drawn on a map that change on their own (see <see cref="FindObjects"/>).</summary>
        private sealed class MapObjects
        {
            /// <summary>The date they were found on (see <see cref="SheetsDateKey"/>).</summary>
            public readonly int DateKey;

            /// <summary>The location's season then.</summary>
            public readonly Season Season;

            /// <summary>The season shown on top of the map then.</summary>
            public readonly Season OverlaySeason;

            /// <summary>The map's width in tiles.</summary>
            public readonly int Width;

            /// <summary>The map's height in tiles.</summary>
            public readonly int Height;

            /// <summary>The object each tile of a layer belongs to, as an index in <see cref="Objects"/> plus one (row by row), or 0 for none, by layer (only layers with objects).</summary>
            public readonly Dictionary<Layer, int[]> Cells = new();

            /// <summary>The objects.</summary>
            public readonly List<ObjectGroup> Objects = new();

            /// <summary>Construct an instance.</summary>
            public MapObjects(int dateKey, Season season, Season overlaySeason, int width, int height)
            {
                this.DateKey = dateKey;
                this.Season = season;
                this.OverlaySeason = overlaySeason;
                this.Width = Math.Max(0, width);
                this.Height = Math.Max(0, height);
            }
        }

        /// <summary>A small object drawn on the map, or a group of touching map tiles (see <see cref="FindObjects"/>).</summary>
        private readonly struct ObjectGroup
        {
            /// <summary>The number of tiles.</summary>
            public readonly int Tiles;

            /// <summary>The leftmost tile's X position.</summary>
            public readonly int MinX;

            /// <summary>The top tile's Y position.</summary>
            public readonly int MinY;

            /// <summary>The rightmost tile's X position.</summary>
            public readonly int MaxX;

            /// <summary>The bottom tile's Y position.</summary>
            public readonly int MaxY;

            /// <summary>Whether it's a different thing in each season (like the flower bed decoration in town: flower pots, palms, pumpkins and hay bales, then a decorated tree), so it switches as a whole on the first day of the season like the game's own instead of changing bit by bit; the ground around it still follows the patches (see <see cref="FindObjects"/>).</summary>
            public readonly bool SwapsWhole;

            /// <summary>Whether it's small enough to change on its own.</summary>
            public bool IsSmall => this.Tiles <= SmallObjectTiles && this.MaxX - this.MinX < MaxObjectSpan && this.MaxY - this.MinY < MaxObjectSpan;

            /// <summary>The X pixel position of its middle (16 pixels per tile).</summary>
            public int CentreX => (this.MinX + this.MaxX + 1) * TileSize / 2;

            /// <summary>The Y pixel position of its middle.</summary>
            public int CentreY => (this.MinY + this.MaxY + 1) * TileSize / 2;

            /// <summary>Get the extent of this and another object together.</summary>
            /// <param name="other">The other object.</param>
            public ObjectGroup Plus(in ObjectGroup other)
            {
                return new ObjectGroup(this.Tiles + other.Tiles, Math.Min(this.MinX, other.MinX), Math.Min(this.MinY, other.MinY), Math.Max(this.MaxX, other.MaxX), Math.Max(this.MaxY, other.MaxY));
            }

            /// <summary>Get a copy that switches as a whole on the first day of the season (see <see cref="SwapsWhole"/>).</summary>
            public ObjectGroup SwappedWhole()
            {
                return new ObjectGroup(this.Tiles, this.MinX, this.MinY, this.MaxX, this.MaxY, swapsWhole: true);
            }

            /// <summary>Construct an instance.</summary>
            public ObjectGroup(int tiles, int minX, int minY, int maxX, int maxY, bool swapsWhole = false)
            {
                this.Tiles = tiles;
                this.MinX = minX;
                this.MinY = minY;
                this.MaxX = maxX;
                this.MaxY = maxY;
                this.SwapsWhole = swapsWhole;
            }
        }

        /// <summary>Get whether a map uses any of these tile sheets, in any season's version.</summary>
        /// <param name="map">The map.</param>
        /// <param name="paths">The tile sheets' asset names.</param>
        private static bool MapUsesAnySheet(Map map, List<string> paths)
        {
            foreach (TileSheet sheet in map.TileSheets)
            {
                if (string.IsNullOrEmpty(sheet.ImageSource))
                    continue;
                foreach (string season in new[] { "spring", "summer", "fall", "winter" })
                {
                    string version = GameLocation.GetSeasonalTilesheetName(sheet.ImageSource, season);
                    foreach (string path in paths)
                    {
                        if (PathUtilities.NormalizeAssetName(version) == PathUtilities.NormalizeAssetName(path))
                            return true;
                    }
                }
            }
            return false;
        }

        /// <summary>The date and amounts a place's built tiles are for (see <see cref="ScreenState"/>).</summary>
        private readonly struct CellSettings
        {
            public static readonly CellSettings None = new(-1, default, false, -1f, -1f, false, false, -1f, false, false, false);
            public readonly int DateKey;
            public readonly Season OverlaySeason;
            public readonly bool Ramp;
            public readonly float NextShare;
            public readonly float BareShare;
            public readonly bool FromHighEnd;
            public readonly bool WaterChanges;
            public readonly float DryGrass;
            public readonly bool GreenGrass;
            public readonly bool Dusting;
            public readonly bool ObjectClumps;

            public CellSettings(int dateKey, Season overlaySeason, bool ramp, float nextShare, float bareShare, bool fromHighEnd, bool waterChanges, float dryGrass, bool greenGrass, bool dusting, bool objectClumps)
            {
                this.DateKey = dateKey;
                this.OverlaySeason = overlaySeason;
                this.Ramp = ramp;
                this.NextShare = nextShare;
                this.BareShare = bareShare;
                this.FromHighEnd = fromHighEnd;
                this.WaterChanges = waterChanges;
                this.DryGrass = dryGrass;
                this.GreenGrass = greenGrass;
                this.Dusting = dusting;
                this.ObjectClumps = objectClumps;
            }

            public static CellSettings For(in SeasonTileTarget target, int dateKey)
            {
                return new CellSettings(dateKey, target.OverlaySeason, target.Ramp, target.NextShare, target.BareShare, target.FromHighEnd, target.WaterChanges, target.DryGrass, target.GreenGrass, target.Dusting, target.ObjectClumps);
            }

            public bool Matches(in CellSettings other)
            {
                return this.DateKey == other.DateKey
                    && this.OverlaySeason == other.OverlaySeason
                    && this.Ramp == other.Ramp
                    && Math.Abs(this.NextShare - other.NextShare) < 0.0005f
                    && Math.Abs(this.BareShare - other.BareShare) < 0.0005f
                    && this.FromHighEnd == other.FromHighEnd
                    && this.WaterChanges == other.WaterChanges
                    && Math.Abs(this.DryGrass - other.DryGrass) < 0.0005f
                    && this.GreenGrass == other.GreenGrass
                    && this.Dusting == other.Dusting
                    && this.ObjectClumps == other.ObjectClumps;
            }
        }

        /// <summary>The overlay state for one split-screen player.</summary>
        private sealed class ScreenState
        {
            /// <summary>The <see cref="SeasonTileLayer.Generation"/> this state was last reset for.</summary>
            public int Generation = -1;

            /// <summary>The atlas pages holding partly turned tiles (made as needed).</summary>
            public readonly List<Texture2D> Atlases = new();

            /// <summary>The next free atlas cell, counting across the pages.</summary>
            public int NextSlot;

            /// <summary>Whether the atlas ran out of room this frame (it's cleared on the next one).</summary>
            public bool AtlasFull;

            /// <summary>The pixels of the atlas row being filled. Only the cells added since the last upload are sent to the graphics card (see <see cref="UploadAtlasRow"/>).</summary>
            private readonly Color[] RowPixels = new Color[AtlasSize * TileSize];

            /// <summary>The atlas row in <see cref="RowPixels"/>, counting across the pages, or -1 if none.</summary>
            private int Row = -1;

            /// <summary>The first cell (column) of <see cref="Row"/> added since the last upload, or -1 if none.</summary>
            private int UnsentFrom = -1;

            /// <summary>The last cell (column) of <see cref="Row"/> added since the last upload.</summary>
            private int UnsentTo = -1;

            /// <summary>A reusable buffer for the cells being sent to the graphics card, packed side by side.</summary>
            private readonly Color[] UploadPixels = new Color[AtlasSize * TileSize];

            /// <summary>The overlay for each tile built so far in the current place.</summary>
            public Dictionary<CellKey, Cell> Cells { get; private set; } = new();

            /// <summary>Whether tiles are being built only to look at their pixels (see <see cref="StartLineSearch"/>): they're left in <see cref="CellPixels"/> instead of the atlas.</summary>
            public bool Composing;

            /// <summary>A reusable list of the cells a layer draws after the others (see <see cref="DrawLayer"/>).</summary>
            public readonly List<(Vector2 Position, Cell Cell)> LaterCells = new();

            /// <summary>A reusable list of the layers built this frame (see <see cref="PrepareCells"/>).</summary>
            public readonly List<(Layer Layer, WorldDrawStep Group)> FrameLayers = new();

            /// <summary>A reusable pixel buffer for building cells.</summary>
            public readonly Color[] CellPixels = new Color[TileSize * TileSize];

            /// <summary>A reusable mask buffer for building cells.</summary>
            public readonly bool[] Mask = new bool[MaskSpan * MaskSpan];

            /// <summary>A reusable buffer for which pixels just across each side of a tile change with the patches (see <see cref="GetRimAcross"/>).</summary>
            public readonly bool[] RimAcross = new bool[4 * TileSize];

            /// <summary>A reusable buffer for the pixels a tile holds back from a straight seam (see <see cref="FindSeams"/>).</summary>
            public readonly bool[] Retreat = new bool[TileSize * TileSize];

            /// <summary>Whether this frame's changes aren't drawn because the tiles on screen are still being built while the screen is dark (see <see cref="PrepareCells"/>).</summary>
            public bool HoldDrawing;

            /// <summary>The next tiles made before the one being made that have to hold back their own change from a seam along the line they share (see <see cref="FindSeams"/>).</summary>
            public readonly List<(Layer Layer, int Index, WorldDrawStep Group, int X, int Y)> StaleNeighbours = new();

            /// <summary>A reusable list of the tiles showing across a tile's side (see <see cref="FindSeams"/>).</summary>
            public readonly List<(Layer Layer, int Index, WorldDrawStep Group, int Mask, byte Mended)> SeamOwners = new();

            /// <summary>The map's layers in the order the game draws them (see <see cref="GetDrawOrder"/>), or <c>null</c> if not found yet.</summary>
            public List<(Layer Layer, int Index, WorldDrawStep Group)>? DrawOrder;

            /// <summary>The sides of the tiles made while <see cref="Composing"/>, which aren't kept in <see cref="Cells"/> (see <see cref="FindSeams"/>).</summary>
            public readonly Dictionary<CellKey, Border> ComposedEdges = new();

            /// <summary>A reusable buffer for the path bias around a tile (3x3 tiles, row by row).</summary>
            public readonly float[] PathBias = new float[9];

            /// <summary>A reusable pixel buffer for what the layers under a tile show (see <see cref="ComposeLayersBelow"/>).</summary>
            public readonly Color[] BelowPixels = new Color[TileSize * TileSize];

            /// <summary>A reusable mask of a tile's snow lip (see <see cref="TryGetSnowLipMask"/>), or of the snow lying on the ground in a small object's tile (see <see cref="SortObjectPixels"/>).</summary>
            public readonly bool[] LipMask = new bool[TileSize * TileSize];

            /// <summary>A reusable mask of which pixels of a small object's tile are the object itself (see <see cref="SortObjectPixels"/>).</summary>
            public readonly bool[] ObjectMask = new bool[TileSize * TileSize];

            /// <summary>A reusable pixel buffer for what the layers under a tile look like before they change (see <see cref="ComposeLayersBelow"/>).</summary>
            public readonly Color[] BelowNowPixels = new Color[TileSize * TileSize];

            /// <summary>A reusable pixel buffer for a ground tile with a decoration in one season only, this season (see <see cref="GroundDecoration"/>).</summary>
            public readonly Color[] DecorationNow = new Color[TileSize * TileSize];

            /// <summary>A reusable pixel buffer for that tile in the other season without the decoration.</summary>
            public readonly Color[] DecorationOther = new Color[TileSize * TileSize];

            /// <summary>A reusable set for the colours of the ground near a tile this season (see <see cref="GetGroundColours"/>).</summary>
            public readonly HashSet<Color> GroundNow = new();

            /// <summary>A reusable set for the colours of the ground near a tile in the other season.</summary>
            public readonly HashSet<Color> GroundOther = new();


            /// <summary>The noise seed for the current location.</summary>
            public uint Seed;

            /// <summary>The part of the world the game is drawing now.</summary>
            public WorldDrawStep Step;

            /// <summary>The location being drawn this frame, or <c>null</c> to draw nothing.</summary>
            public GameLocation? FrameLocation;

            /// <summary>What to show this frame.</summary>
            public SeasonTileTarget FrameTarget;

            /// <summary>The map whose layers were last checked for listeners.</summary>
            public Map? AttachedMap;

            /// <summary>How many layers that map had then.</summary>
            public int AttachedLayerCount;

            /// <summary>The current map's ground layer.</summary>
            private Layer? BackLayer;

            /// <summary>What each ground tile is (see <see cref="FindPavedAreas"/>), row by row.</summary>
            private byte[] PavedTiles = Array.Empty<byte>();

            /// <summary>Whether <see cref="PavedTiles"/> was worked out for the current map.</summary>
            private bool PavedTilesReady;

            /// <summary>The location the cells are for.</summary>
            private GameLocation? Location;

            /// <summary>The map the cells are for.</summary>
            private Map? Map;

            /// <summary>The date and amounts the cells were built for.</summary>
            private CellSettings Settings = CellSettings.None;

            /// <summary>The cells of the last few places left today, kept so going back there doesn't build them again (see <see cref="StartFor"/>). Their atlas cells stay taken until the atlas is cleared.</summary>
            private readonly List<(GameLocation Location, Map Map, CellSettings Settings, Dictionary<CellKey, Cell> Cells)> Saved = new();

            /// <summary>Get whether the place shown now uses any of these tile sheets (in any season's version).</summary>
            /// <param name="paths">The tile sheets' asset names.</param>
            public bool UsesAnySheet(List<string> paths)
            {
                return this.Map != null && MapUsesAnySheet(this.Map, paths);
            }

            /// <summary>Forget the kept cells of the places left earlier whose maps use any of these tile sheets (in any season's version).</summary>
            /// <param name="paths">The tile sheets' asset names.</param>
            public void ForgetSavedUsing(List<string> paths)
            {
                this.Saved.RemoveAll(saved => MapUsesAnySheet(saved.Map, paths));
            }

            /// <summary>Get whether the cells are still valid.</summary>
            public bool IsFor(GameLocation location, Map map, in SeasonTileTarget target, int dateKey)
            {
                return ReferenceEquals(this.Location, location)
                    && ReferenceEquals(this.Map, map)
                    && this.Settings.Matches(CellSettings.For(target, dateKey));
            }

            /// <summary>Start over for a new location, map, date or amount.</summary>
            /// <remarks>The cells of the place being left are kept while they fit in the first atlas page, so going back there the same day shows them at once instead of building them again (arriving somewhere used to build every tile on screen in the first frame).</remarks>
            public void StartFor(GameLocation location, Map map, in SeasonTileTarget target, int dateKey)
            {
                CellSettings settings = CellSettings.For(target, dateKey);

                // set the place being left aside, or start the atlas over
                bool keep = this.Location != null && this.Map != null && this.Cells.Count > 0 && this.NextSlot < AtlasCapacity && this.Settings.DateKey == dateKey;
                if (keep)
                {
                    this.Saved.RemoveAll(saved => ReferenceEquals(saved.Location, this.Location));
                    this.Saved.Add((this.Location!, this.Map!, this.Settings, this.Cells));
                    if (this.Saved.Count > MaxSavedPlaces)
                        this.Saved.RemoveAt(0);
                    this.Cells = new Dictionary<CellKey, Cell>();
                }
                else
                {
                    this.ClearCells();
                    this.TrimAtlases(); // (let go of extra atlas pages a big view needed earlier, like a whole-map screenshot)
                }

                // and pick up this place's cells if it was left earlier today with the same look
                int index = this.Saved.FindIndex(saved => ReferenceEquals(saved.Location, location));
                if (index >= 0)
                {
                    var saved = this.Saved[index];
                    this.Saved.RemoveAt(index);
                    if (ReferenceEquals(saved.Map, map) && saved.Settings.Matches(settings))
                        this.Cells = saved.Cells;
                }

                this.Location = location;
                this.Map = map;
                this.Settings = settings;
                this.Seed = GroundLayer.StableHash(location.NameOrUniqueName ?? string.Empty);

                this.BackLayer = map.GetLayer("Back");
                this.PavedTilesReady = false;
                this.DrawOrder = null;
            }

            /// <summary>Dispose every atlas page after the first.</summary>
            public void TrimAtlases()
            {
                for (int i = this.Atlases.Count - 1; i >= 1; i--)
                {
                    this.Atlases[i].Dispose();
                    this.Atlases.RemoveAt(i);
                }
            }

            /// <summary>Forget the cells (the atlas is reused).</summary>
            public void ClearCells()
            {
                this.Cells.Clear();
                this.Saved.Clear(); // (their atlas cells are reused from now on)
                this.NextSlot = 0;
                this.AtlasFull = false;
                this.Row = -1;
                this.UnsentFrom = -1;
                this.UnsentTo = -1;
            }

            /// <summary>Get whether any atlas page lost its pixels (see <see cref="CreateLiveTexture"/>).</summary>
            public bool AtlasLostContent()
            {
                foreach (Texture2D page in this.Atlases)
                {
                    if (LostContent(page))
                        return true;
                }
                return false;
            }

            /// <summary>Throw away every atlas page and cell, so they're made again from scratch.</summary>
            public void ResetAtlas()
            {
                foreach (Texture2D page in this.Atlases)
                    page.Dispose();
                this.Atlases.Clear();
                this.ClearCells();
            }

            /// <summary>Put a tile's pixels in the next free atlas cell. Call <see cref="UploadAtlasRow"/> before drawing from it.</summary>
            /// <param name="pixels">The tile's pixels, row by row.</param>
            /// <returns>The cell's area in the atlas.</returns>
            public Rectangle AddToAtlas(Color[] pixels)
            {
                int slot = this.NextSlot++;
                int row = slot / CellsPerRow; // counting across the pages
                int column = slot % CellsPerRow;
                if (row != this.Row)
                {
                    this.UploadAtlasRow();
                    this.Row = row;
                }

                for (int y = 0; y < TileSize; y++)
                    Array.Copy(pixels, y * TileSize, this.RowPixels, y * AtlasSize + column * TileSize, TileSize);
                if (this.UnsentFrom < 0)
                    this.UnsentFrom = column;
                this.UnsentTo = column;

                return new Rectangle(column * TileSize, row % CellsPerRow * TileSize, TileSize, TileSize);
            }

            /// <summary>Send the cells added to the atlas row since the last upload to the graphics card.</summary>
            /// <remarks>Cells fill a row left to right, so the new ones are side by side: only they are sent, as one small rectangle (a single new tile is 1 KB, where the whole 2048-pixel row is 128 KB). Sending the whole row each time made walking into a new part of the map stutter on some systems.</remarks>
            public void UploadAtlasRow()
            {
                if (this.UnsentFrom < 0 || this.Row < 0)
                    return;
                int page = this.Row / CellsPerRow;
                if (page >= this.Atlases.Count)
                    return;

                int left = this.UnsentFrom * TileSize;
                int width = (this.UnsentTo - this.UnsentFrom + 1) * TileSize;
                for (int y = 0; y < TileSize; y++)
                    Array.Copy(this.RowPixels, y * AtlasSize + left, this.UploadPixels, y * width, width);
                TextureUpload.SetData(this.Atlases[page], new Rectangle(left, this.Row % CellsPerRow * TileSize, width, TileSize), this.UploadPixels, width * TileSize);
                this.UnsentFrom = -1;
                this.UnsentTo = -1;
            }

            /// <summary>Forget everything.</summary>
            public void Forget()
            {
                this.ClearCells();
                this.Step = WorldDrawStep.None;
                this.FrameLocation = null;
                this.FrameTarget = default;
                this.AttachedMap = null;
                this.AttachedLayerCount = 0;
                this.BackLayer = null;
                this.PavedTiles = Array.Empty<byte>();
                this.PavedTilesReady = false;
                this.Location = null;
                this.Map = null;
                this.Settings = CellSettings.None;
            }

            /// <summary>Fill <see cref="PathBias"/> for the 3x3 tiles around a tile.</summary>
            /// <param name="x">The middle tile's X position.</param>
            /// <param name="y">The middle tile's Y position.</param>
            /// <param name="strength">The bias on a stone path tile.</param>
            /// <returns>Whether any of those tiles is a stone path.</returns>
            public bool FillPathBias(int x, int y, float strength)
            {
                bool any = false;
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        bool stone = this.GetPaving(x + dx, y + dy) >= PathTile;
                        this.PathBias[(dy + 1) * 3 + dx + 1] = stone ? strength : 0f;
                        any |= stone;
                    }
                }
                return any;
            }

            /// <summary>Get whether a ground tile is part of a stone path or a paved area, where snow settles a little later (see <see cref="FindPavedAreas"/>).</summary>
            public bool IsPathOrPaving(int x, int y)
            {
                return this.GetPaving(x, y) >= PathTile;
            }

            /// <summary>Get whether a ground tile is part of a paved stone path or square, whose colour change fades evenly (see <see cref="FindPavedAreas"/>).</summary>
            public bool IsStonePath(int x, int y)
            {
                return this.GetPaving(x, y) == PavedTile;
            }

            /// <summary>Get whether a ground tile that isn't paved touches a paved area (see <see cref="IsStonePath"/>), side by side or corner to corner.</summary>
            public bool IsNextToPaving(int x, int y)
            {
                if (this.GetPaving(x, y) == PavedTile)
                    return false;
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if ((dx != 0 || dy != 0) && this.GetPaving(x + dx, y + dy) == PavedTile)
                            return true;
                    }
                }
                return false;
            }

            /// <summary>Get what each ground tile is (see <see cref="FindPavedAreas"/>), row by row, or an empty array if the map has no ground layer.</summary>
            public byte[] GetPavedTiles()
            {
                Layer? back = this.BackLayer;
                if (back is null)
                    return Array.Empty<byte>();

                if (!this.PavedTilesReady)
                {
                    this.PavedTiles = FindPavedAreas(back);
                    this.PavedTilesReady = true;
                }
                return this.PavedTiles;
            }

            /// <summary>Get what a ground tile is: <see cref="PavedTile"/>, <see cref="PathTile"/>, or 0 for neither (see <see cref="FindPavedAreas"/>).</summary>
            private byte GetPaving(int x, int y)
            {
                Layer? back = this.BackLayer;
                if (back is null || x < 0 || y < 0 || x >= back.LayerWidth || y >= back.LayerHeight)
                    return 0;
                return this.GetPavedTiles()[y * back.LayerWidth + x];
            }
        }

        /// <summary>The colour changes that belong to a map's paving (see <see cref="GetPavingColours"/>), for the day and season they were found for.</summary>
        /// <param name="DateKey">The day they were found for (see <see cref="SheetsDateKey"/>).</param>
        /// <param name="OverlaySeason">The season shown on top of the map.</param>
        /// <param name="Width">The ground layer's width in tiles (to notice a map edit that resizes it).</param>
        /// <param name="Height">The ground layer's height in tiles.</param>
        /// <param name="Pairs">The colour changes (see <see cref="PackPair"/>), or <c>null</c> if the map has no paved areas.</param>
        private sealed record PavingColours(int DateKey, Season OverlaySeason, int Width, int Height, HashSet<ulong>? Pairs);

        /// <summary>The ground tiles of a map with a decoration drawn in one season only (see <see cref="GetGroundDecorations"/>), for the day and season they were found for.</summary>
        /// <param name="DateKey">The day they were found for (see <see cref="SheetsDateKey"/>).</param>
        /// <param name="OverlaySeason">The season shown on top of the map.</param>
        /// <param name="Width">The ground layer's width in tiles (to notice a map edit that resizes it).</param>
        /// <param name="Height">The ground layer's height in tiles.</param>
        /// <param name="Tiles">The tiles by tile sheet and index, or <c>null</c> if there are none.</param>
        private sealed record GroundDecorations(int DateKey, Season OverlaySeason, int Width, int Height, Dictionary<(TileSheet Sheet, int Index), GroundDecoration>? Tiles);

        /// <summary>Where a ground tile has a decoration drawn in one season only (see <see cref="FindGroundDecorations"/>), and what the tile shows there in the other season without it. The tile's own pixels are read from the tile sheets each time, so another mod's edit to them later in the day still shows.</summary>
        /// <param name="Side">For each pixel (16x16, row by row, the way it is in the tile sheet): 0 if it's not part of the decoration, 1 if it shows this season's pixel (a decoration this season stays), or 2 if it shows <paramref name="Replacement"/> (where the other season has a decoration, the ground it has there).</param>
        /// <param name="Replacement">The pixels shown where <paramref name="Side"/> is 2 (the same layout).</param>
        private sealed record GroundDecoration(byte[] Side, Color[] Replacement)
        {
            /// <summary>Get a pixel of the tile in the other season without the decoration.</summary>
            /// <param name="index">The pixel's index in the tile (row by row, the way it is in the tile sheet).</param>
            /// <param name="now">The pixel this season.</param>
            /// <param name="other">The pixel in the other season.</param>
            public Color GetOther(int index, Color now, Color other)
            {
                return this.Side[index] switch
                {
                    1 => now,
                    2 => this.Replacement[index],
                    _ => other
                };
            }

            /// <summary>Copy the tile this season, and in the other season without the decoration, from the tile sheets.</summary>
            /// <param name="current">This season's tile sheet pixels.</param>
            /// <param name="other">The other season's tile sheet pixels (the same layout).</param>
            /// <param name="width">The tile sheets' width.</param>
            /// <param name="left">The tile's left pixel in them.</param>
            /// <param name="top">The tile's top pixel in them.</param>
            /// <param name="now">Receives the tile this season (16x16, row by row).</param>
            /// <param name="without">Receives the tile in the other season without the decoration.</param>
            public void Fill(Color[] current, Color[] other, int width, int left, int top, Color[] now, Color[] without)
            {
                for (int row = 0; row < TileSize; row++)
                {
                    for (int column = 0; column < TileSize; column++)
                    {
                        int index = row * TileSize + column;
                        int sheetIndex = (top + row) * width + left + column;
                        now[index] = current[sheetIndex];
                        without[index] = this.GetOther(index, current[sheetIndex], other[sheetIndex]);
                    }
                }
            }
        }

        /// <summary>Find the ground tiles that are paths: they get snow a little later than the ground around them (people keep paths clear), and those in a paved area also fade their colour change evenly (see <see cref="FadePavingShift"/>).</summary>
        /// <param name="back">The map's ground layer.</param>
        /// <returns>For each tile, row by row: <see cref="PavedTile"/> (part of a paved area), <see cref="PathTile"/> (a path tile on its own or in a small group), or 0 (neither).</returns>
        /// <remarks>
        /// The game marks paving with a <c>Type</c> of <c>Stone</c>. Two kinds of tiles around it are handled differently, because
        /// otherwise they changed differently from what's next to them, which showed as squares:
        /// <list type="bullet">
        ///   <item>Tiles with no type inside the paving (like the tire tracks on the Backwoods road), meaning short runs of them with
        ///   paving at both ends along a row or a column, are paved too, so they fade with the paving around them.</item>
        ///   <item>A few stone tiles on their own (like the stepping stones in front of Marnie's ranch), and lines of stone tiles only
        ///   one tile wide (like the stepping stones in front of the Saloon, which touch the town square), aren't a paved area:
        ///   they're mostly the ground they lie on, so their colour follows the patches like the ground around them, though snow
        ///   still comes to them a little later. A paved area is solid paving: each of its tiles is part of a 2x2 block of it.</item>
        /// </list>
        /// </remarks>
        internal static byte[] FindPavedAreas(Layer back)
        {
            int width = back.LayerWidth;
            int height = back.LayerHeight;
            byte[] paved = new byte[width * height];

            // what each tile is: stone (1), no type at all (0), or anything else (-1)
            sbyte[] kind = new sbyte[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    Tile? tile = back.Tiles[x, y];
                    if (tile is null)
                        kind[y * width + x] = -1;
                    else if (tile.Properties.TryGetValue("Type", out PropertyValue? type) || tile.TileIndexProperties.TryGetValue("Type", out type))
                        kind[y * width + x] = type?.ToString() == "Stone" ? (sbyte)1 : (sbyte)-1;
                    else
                        kind[y * width + x] = 0;
                }
            }

            // the paving, plus short runs of untyped tiles with paving at both ends
            bool[] candidate = new bool[width * height];
            for (int i = 0; i < kind.Length; i++)
                candidate[i] = kind[i] == 1;
            for (int y = 0; y < height; y++)
                MarkEnclosedRuns(kind, candidate, start: y * width, step: 1, count: width);
            for (int x = 0; x < width; x++)
                MarkEnclosedRuns(kind, candidate, start: x, step: width, count: height);

            // paved areas: groups of touching candidates (side by side) that are big enough
            bool[] seen = new bool[width * height];
            List<int> group = new();
            Stack<int> pending = new();
            for (int start = 0; start < candidate.Length; start++)
            {
                if (!candidate[start] || seen[start])
                    continue;

                group.Clear();
                seen[start] = true;
                pending.Push(start);
                while (pending.Count > 0)
                {
                    int index = pending.Pop();
                    group.Add(index);
                    int x = index % width;
                    int y = index / width;
                    if (x > 0)
                        Visit(index - 1);
                    if (x < width - 1)
                        Visit(index + 1);
                    if (y > 0)
                        Visit(index - width);
                    if (y < height - 1)
                        Visit(index + width);
                }

                foreach (int index in group)
                    paved[index] = group.Count >= MinPavedArea && InPavedBlock(candidate, width, height, index % width, index / width) ? PavedTile : PathTile;
            }
            return paved;

            void Visit(int index)
            {
                if (candidate[index] && !seen[index])
                {
                    seen[index] = true;
                    pending.Push(index);
                }
            }
        }

        /// <summary>Get whether a tile is part of a 2x2 block of paving candidates (see <see cref="FindPavedAreas"/>).</summary>
        /// <param name="candidate">Whether each tile may be part of a paved area.</param>
        /// <param name="width">The map width in tiles.</param>
        /// <param name="height">The map height in tiles.</param>
        /// <param name="x">The tile's X position.</param>
        /// <param name="y">The tile's Y position.</param>
        private static bool InPavedBlock(bool[] candidate, int width, int height, int x, int y)
        {
            for (int top = y - 1; top <= y; top++)
            {
                for (int left = x - 1; left <= x; left++)
                {
                    if (left < 0 || top < 0 || left + 1 >= width || top + 1 >= height)
                        continue;
                    int index = top * width + left;
                    if (candidate[index] && candidate[index + 1] && candidate[index + width] && candidate[index + width + 1])
                        return true;
                }
            }
            return false;
        }

        /// <summary>Mark the short runs of untyped tiles along one row or column that have paving at both ends (see <see cref="FindPavedAreas"/>).</summary>
        /// <param name="kind">What each tile is: stone (1), no type (0), or anything else (-1).</param>
        /// <param name="candidate">Whether each tile may be part of a paved area (updated).</param>
        /// <param name="start">The index of the row's or column's first tile.</param>
        /// <param name="step">The index step between tiles along it.</param>
        /// <param name="count">The number of tiles along it.</param>
        private static void MarkEnclosedRuns(sbyte[] kind, bool[] candidate, int start, int step, int count)
        {
            int i = 0;
            while (i < count)
            {
                if (kind[start + i * step] != 0)
                {
                    i++;
                    continue;
                }

                int end = i;
                while (end < count && kind[start + end * step] == 0)
                    end++;
                if (end - i <= MaxEnclosedRun && i > 0 && end < count && kind[start + (i - 1) * step] == 1 && kind[start + end * step] == 1)
                {
                    for (int j = i; j < end; j++)
                        candidate[start + j * step] = true;
                }
                i = end;
            }
        }
    }
}
