using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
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
    internal sealed class SeasonTileLayer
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

        /// <summary>The number of cells all atlas pages can hold.</summary>
        private const int TotalAtlasCapacity = AtlasCapacity * MaxAtlasPages;

        /// <summary>The largest total difference across a pixel's colour channels (0 to 1020) for a stone path pixel's change to count as the paving's colour shifting (faded evenly, so there are no stains). A bigger change, like snow, frost or grass covering it, comes and goes in patches like the ground around it. Measured on the game's own paving: between seasons without snow 94-97% of its pixels change by less than this, while snow changes them by 75-400.</summary>
        private const int PavingShiftTolerance = 75;

        /// <summary>How much darker the edge of a patch is drawn, so it reads as lying on top of the ground.</summary>
        private const float EdgeShade = 0.84f;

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

        /// <summary>A value stored for each map layer the overlay listens to.</summary>
        private static readonly object Attached = new();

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

        /// <summary>The things drawn on each map over the ground, for the day and seasons they were found for (see <see cref="TryGetWholeObject"/>).</summary>
        private readonly ConditionalWeakTable<Map, MapObjects> MapObjectsByMap = new();

        /// <summary>The distinct visible colours of each ground tile, by tile sheet asset name and tile index (found once per day; see <see cref="GetGroundColours"/>).</summary>
        private readonly Dictionary<(string Path, int Index), Color[]> TileColours = new();

        /// <summary>The other season's tile sheets, by asset name (pixels are read once, then reused).</summary>
        private readonly Dictionary<string, SheetData?> Sheets = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The pixels of each tile sheet that another mod changed for this season only, by this season's and the other season's asset names (found once per day).</summary>
        private readonly Dictionary<string, KeptPixels?> Kept = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Whether each location's map waits for day 1 today (see <see cref="MapKeptShare"/>), by location name.</summary>
        private readonly Dictionary<string, bool> WaitingMaps = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The state for each split-screen player.</summary>
        private readonly PerScreen<ScreenState> Screens = new(() => new ScreenState());

        /// <summary>The map layers the overlay listens to (weakly held, so old maps can still be unloaded).</summary>
        private readonly ConditionalWeakTable<Layer, object> AttachedLayers = new();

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

            foreach (IAssetName name in names)
            {
                foreach (string key in this.Sheets.Keys)
                {
                    if (name.IsEquivalentTo(key))
                    {
                        this.ClearSheets();
                        this.Generation++; // every screen rebuilds its tiles
                        return;
                    }
                }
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
            int dateKey = Game1.year * WorldDate.DaysPerYear + (int)Game1.season * WorldDate.DaysPerMonth + Game1.dayOfMonth;
            if (dateKey != this.SheetsDateKey)
            {
                this.ClearSheets(); // other mods may edit tile sheets daily
                VanillaArt.ClearCache();
                this.SheetsDateKey = dateKey;
            }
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
            int column = pixelX - x * TileSize;
            int row = pixelY - y * TileSize;

            // (pixels are read once per day, then reused)
            int dateKey = Game1.year * WorldDate.DaysPerYear + (int)Game1.season * WorldDate.DaysPerMonth + Game1.dayOfMonth;
            if (dateKey != this.SheetsDateKey)
            {
                this.ClearSheets();
                VanillaArt.ClearCache();
                this.SheetsDateKey = dateKey;
            }

            List<KeyValuePair<Layer, int>> groundLayers = location.backgroundLayers;
            for (int i = groundLayers.Count - 1; i >= 0; i--)
            {
                Layer layer = groundLayers[i].Key;
                if (x < 0 || y < 0 || x >= layer.LayerWidth || y >= layer.LayerHeight)
                    continue;
                Tile? tile = layer.Tiles[x, y];
                TileSheet? sheet = tile?.TileSheet;
                if (tile is null || sheet is null || string.IsNullOrEmpty(sheet.ImageSource) || !TryGetOrientation(tile, out int orientation))
                    continue;

                SheetData? current = this.LoadSheet(sheet.ImageSource);
                xTile.Dimensions.Rectangle bounds = sheet.GetTileImageBounds(tile.TileIndex);
                if (current is null || !IsInside(bounds, current))
                    continue;
                GetSpritePixel(orientation, column, row, out int spriteColumn, out int spriteRow);
                int index = (bounds.Y + spriteRow) * current.Width + bounds.X + spriteColumn;
                Color pixel = current.Pixels[index];

                // the other season's look where the patches show it
                if (target.Active && this.TryGetOtherSheet(sheet.ImageSource, target.OverlaySeason, out _, out SheetData? other) && other.Width == current.Width && other.Height == current.Height)
                {
                    uint seed = GroundLayer.StableHash(location.NameOrUniqueName ?? string.Empty);
                    bool bareHere = location.doesTileHaveProperty(x, y, "Type", "Back") is not ("Stone" or "Wood");
                    if (IsOverlayShownAt(seed, pixelX, pixelY, target, bareHere))
                        pixel = other.Pixels[index];
                }

                if (pixel.A < 128)
                    continue; // (nothing here on this layer: the one underneath shows)
                if (!IsLightSnowPixel(pixel))
                    return false;
                snow = pixel;
                return true;
            }
            return false;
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

            float value = Field(seed, pixelX, pixelY);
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
        /// <returns>The number of pixels that visibly change.</returns>
        /// <remarks>Every map layer uses the same pattern at the same spot, so a cliff, bank or wall turns together with the ground around it.</remarks>
        internal static int ComposeTile(Color[] source, int sourceWidth, int sourceX, int sourceY, Color[]? current, bool[]? keep, int orientation, int tileX, int tileY, uint seed, float threshold, bool ramp, float speckleRate, float[]? pathBias, bool[] mask, bool shadeEdges, Color[] output, out bool anyEdge, out int covered, Color[]? below = null, float bareThreshold = float.PositiveInfinity, bool bareShows = false, bool strictBare = false, bool fromHighEnd = false, bool[]? bareMask = null, float dryGrass = 0f, bool snowRim = false, Color[]? bareSource = null, bool dryGrassBareOnly = false, bool greenGrass = false, bool dusting = false, bool[]? objectMask = null, float objectShare = 0f, float groundBareThreshold = float.PositiveInfinity, Color[]? belowNow = null, bool objectStays = false)
        {
            // which pixels show the overlay (with a one-pixel border, so the patch edge can be shaded), and which of those only
            // because they're in a bare winter patch; and for a small object, whether the ground under each pixel shows it
            Span<bool> bareOnly = stackalloc bool[MaskSpan * MaskSpan];
            Span<bool> groundShows = stackalloc bool[TileSize * TileSize];
            for (int row = -1; row <= TileSize; row++)
            {
                for (int column = -1; column <= TileSize; column++)
                {
                    int pixelX = tileX * TileSize + column;
                    int pixelY = tileY * TileSize + row;
                    float value = Field(seed, pixelX, pixelY);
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
                        // the snow along a patch's edge (only next to this tile's own patch pixels, so there's never an outline
                        // along a tile's side where the next tile doesn't take part; not on an object, which changes on its own)
                        bool rim = snowRim
                            && !isObject
                            && current != null && sourceIndex < current.Length
                            && (keep is null || sourceIndex >= keep.Length || !keep[sourceIndex])
                            && ((row > 0 && mask[maskIndex - MaskSpan]) || (row < TileSize - 1 && mask[maskIndex + MaskSpan]) || (column > 0 && mask[maskIndex - 1]) || (column < TileSize - 1 && mask[maskIndex + 1]))
                            && IsClearSnowPixel(current[sourceIndex]);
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
                            ? current != null && sourceIndex < current.Length && IsClearSnowPixel(current[sourceIndex])
                                && (!strictBare || !IsWaterColor(source[sourceIndex]) || RoofSnow.IsSnowColor(current[sourceIndex]))
                            : !(IsClearSnowPixel(source[sourceIndex]) && current != null && sourceIndex < current.Length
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
        /// <returns>The number of pixels faded.</returns>
        /// <remarks>Snow, frost or grass on the paving (see <see cref="IsOnThePaving"/>) keeps the patches from <see cref="ComposeTile"/>, so it follows the ground around the path instead of making the whole tile stand out as a square.</remarks>
        internal static int FadePavingShift(Color[] source, int sourceWidth, int sourceX, int sourceY, Color[] current, bool[]? keep, int orientation, float share, Color[] output)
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
                    if (!IsPavingShift(other, now) && (LooksSame(other, now) || IsOnThePaving(other) || IsOnThePaving(now)))
                        continue; // the same in both seasons, or snow, frost or grass on the paving, which follow the patches

                    output[row * TileSize + column] = new Color((byte)(other.R * share), (byte)(other.G * share), (byte)(other.B * share), (byte)(other.A * share));
                    faded++;
                }
            }
            return faded;
        }

        /// <summary>On a water tile, fade the pixels that are water in both seasons evenly toward the other season (over whatever <see cref="ComposeTile"/> drew there), so ponds, rivers and the sea change colour all at once under the game's moving water, while the bank, its snow and grass, and the ice forming at the edge keep the patches.</summary>
        /// <param name="source">The other season's tile sheet pixels.</param>
        /// <param name="sourceWidth">The tile sheet's width in pixels.</param>
        /// <param name="sourceX">The tile's X pixel position in the tile sheet.</param>
        /// <param name="sourceY">The tile's Y pixel position in the tile sheet.</param>
        /// <param name="current">The current season's tile sheet pixels (the same layout).</param>
        /// <param name="keep">Which tile sheet pixels to leave as they are (see <see cref="KeptPixels"/>), or <c>null</c> for none.</param>
        /// <param name="orientation">How the game draws the tile flipped or turned (see <see cref="TryGetOrientation"/>).</param>
        /// <param name="share">How far the water has faded, from 0 to 1.</param>
        /// <param name="output">The tile's pixels from <see cref="ComposeTile"/>, updated in place.</param>
        /// <returns>The number of pixels faded.</returns>
        /// <remarks>Fading whole water tiles made the bank at the edge of a pond change in a tile-shaped rim.</remarks>
        internal static int FadeWaterPixels(Color[] source, int sourceWidth, int sourceX, int sourceY, Color[] current, bool[]? keep, int orientation, float share, Color[] output)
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
                    if (!IsWaterColor(other) || !IsWaterColor(now))
                        continue; // the bank, and ice or snow on the water: they follow the patches

                    output[row * TileSize + column] = LooksSame(other, now) || share <= 0f
                        ? Color.Transparent
                        : new Color((byte)(other.R * share), (byte)(other.G * share), (byte)(other.B * share), (byte)(other.A * share));
                    faded++;
                }
            }
            return faded;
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
                        if (tile?.TileSheet is null || tile is AnimatedTile || !TryGetOrientation(tile, out int orientation) || orientation != 0 || this.IsGroundTile(location, tile) || (!this.ShowsAnything(tile) && !this.ShowsAnything(tile, overlaySeason)))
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

                HashSet<int> pieceCells = new();
                foreach (int node in members)
                    pieceCells.Add(node % area);

                int outline = 0;
                int attachedPixels = 0;
                bool touchesCut = false;
                foreach (int cell in pieceCells)
                {
                    int x = cell % width;
                    int y = cell / width;
                    for (int side = 0; side < 4; side++)
                    {
                        (int dx, int dy) = side switch { 0 => (1, 0), 1 => (-1, 0), 2 => (0, 1), _ => (0, -1) };
                        int nx = x + dx;
                        int ny = y + dy;
                        bool inside = nx >= 0 && ny >= 0 && nx < width && ny < height;
                        if (inside && pieceCells.Contains(ny * width + nx))
                            continue;
                        outline += TileSize;
                        if (!inside)
                            continue;

                        int most = 0;
                        foreach (int node in members)
                        {
                            if (node % area != cell)
                                continue;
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
                foreach ((Layer layer, int[] cells) in objects.Cells)
                {
                    for (int cell = 0; cell < cells.Length; cell++)
                    {
                        int index = cells[cell];
                        int x = cell % width;
                        int y = cell / width;
                        if (index <= 0 || x >= layer.LayerWidth || y >= layer.LayerHeight || layer.Tiles[x, y] is not Tile tile)
                            continue;
                        bool? different = this.IsDrawnDifferently(tile, season, scratch);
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

            this.Monitor.Log($"Found {alone + beside} small things drawn on the map in {location.NameOrUniqueName} that change on their own, bit by bit ({alone} standing on their own, {beside} next to something else; {swapped} are a different thing each season, which switch on day 1).", LogLevel.Trace);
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
            for (int i = 0; i < map.Layers.Count; i++)
            {
                Layer layer = map.Layers[i];
                if (this.AttachedLayers.TryGetValue(layer, out _))
                    continue;

                layer.AfterDraw += this.AfterDrawHandler;
                this.AttachedLayers.Add(layer, Attached);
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
                if (state.Step == WorldDrawStep.None || location is null)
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

            // first make sure every visible tile has its cell (the atlas must not change after drawing starts)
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

                    Cell cell = this.BuildCell(state, location, layer, tile, group, x, y, target);
                    if (cell.Cacheable)
                        state.Cells[key] = cell;
                }
            }
            state.UploadAtlasRow();

            // then draw them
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

                    batch.Draw(
                        cell.Texture,
                        new Vector2(x * Game1.tileSize - viewport.X, y * Game1.tileSize - viewport.Y),
                        cell.Source,
                        cell.Tint,
                        0f,
                        Vector2.Zero,
                        Game1.pixelZoom,
                        SpriteEffects.None,
                        layerDepth
                    );
                }
            }
        }

        /// <summary>Build the overlay for one map tile (for an animated tile, its current frame).</summary>
        private Cell BuildCell(ScreenState state, GameLocation location, Layer layer, Tile tile, WorldDrawStep group, int x, int y, in SeasonTileTarget target)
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
            KeptPixels? kept = this.GetKeptPixels(sheet.ImageSource, current, otherPath, other);
            float keptShare = kept != null && current != null ? kept.GetTileShare(bounds.X, bounds.Y, current.Pixels) : 0f;

            // but another mod's ice on the water's own moving tiles (like a frozen fountain) melts with the season, so the thaw
            // never leaves square blocks of ice on the water (its tile can be kept along with other art next to it in the tile
            // sheet, like a town retexture's buildings)
            if (keptShare > 0f && tile is AnimatedTile && current != null && current.Width == other.Width && current.Height == other.Height
                && kept!.IsIceOverWater(bounds.X, bounds.Y, current.Pixels, other.Pixels))
                keptShare = 0f;

            if (keptShare >= MostlyKeptShare)
                return Cell.Empty;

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
            bool snow = target.OverlaySeason == Season.Winter;

            // snow the other season doesn't have on this layer (like a drift piled against a tree, which is gone in spring) melts
            // away in the same patches as the ground: there the overlay shows what the layers underneath look like in the other
            // season, instead of the snow staying as a tile-shaped block until day 1. The same goes for anything a Buildings tile
            // loses in the other season (like the town fountain's moving water, which the winter tile sheet leaves out so the
            // frozen basin underneath shows): people and things are drawn after that layer, so nothing else needs redrawing
            Color[]? below = currentPixels != null
                && !IsWater(location, x, y)
                && (TakesAwaySnow(other.Pixels, other.Width, bounds.X, bounds.Y, currentPixels, keep)
                    || (group == WorldDrawStep.Buildings && TakesAwayMost(other.Pixels, other.Width, bounds.X, bounds.Y, currentPixels, keep)))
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

            // the bare patches can show another season's ground than the overlay (spring's green grass under the last of the
            // autumn ground in early winter)
            Color[]? bareSource = null;
            if (bareHere && !snow && target.BareSeason != target.OverlaySeason
                && this.TryGetOtherSheet(sheet.ImageSource, target.BareSeason, out _, out SheetData? bareSheet)
                && bareSheet.Width == other.Width && bareSheet.Height == other.Height)
                bareSource = bareSheet.Pixels;

            float threshold = target.FromHighEnd ? FieldQuantiles.Get(1f - target.NextShare) : FieldQuantiles.Get(target.NextShare);
            float groundBareThreshold = target.BareShare > 0f ? FieldQuantiles.Get(1f - target.BareShare) : float.PositiveInfinity;
            int shown = ComposeTile(other.Pixels, other.Width, bounds.X, bounds.Y, currentPixels, keep, orientation, x, y, state.Seed, threshold, target.Ramp, GetSpeckleRate(target), pathBias, state.Mask, shadeEdges: snow, state.CellPixels, out bool anyEdge, out int covered, below, bareThreshold, bareShows: !snow, strictBare: strictBare, fromHighEnd: target.FromHighEnd, bareMask: bareMask, dryGrass: target.DryGrass, snowRim: snowRim,
                bareSource: bareSource, dryGrassBareOnly: target.DryGrassBareOnly, greenGrass: target.GreenGrass, dusting: target.Dusting,
                objectMask: wholeObject ? state.ObjectMask : null, objectShare: wholeObject ? FieldQuantiles.GetShare(Field(state.Seed, objectX, objectY)) : 0f, groundBareThreshold: groundBareThreshold, belowNow: below != null ? state.BelowNowPixels : null,
                objectStays: wholeObject && objectSwapsWhole);

            // the water itself (and the ice on it) fades evenly over whatever the patches drew, so only the bank follows them
            if (water && currentPixels != null)
            {
                int faded = FadeWaterPixels(other.Pixels, other.Width, bounds.X, bounds.Y, currentPixels, keep, orientation, target.WaterChanges ? target.OverlayShare : 0f, state.CellPixels);
                if (shown == 0 && faded == 0)
                    return Cell.Empty;
                return AddToAtlas(state, Color.White);
            }

            // on paved stone paths and squares, the paving's own colour change fades evenly instead, however big (patches of
            // different paving look like stains, like on a town square a recolour makes lighter in winter), a little behind the
            // ground when snow comes (people keep paths clear); snow, frost or grass on the paving still comes and goes in the same
            // patches as the ground around it, so the path never shows as squares
            if (group == WorldDrawStep.Background && currentPixels != null && state.IsStonePath(x, y))
            {
                float share = target.OverlayShare * (snow ? PathSnowShare : 1f);
                int faded = FadePavingShift(other.Pixels, other.Width, bounds.X, bounds.Y, currentPixels, keep, orientation, share, state.CellPixels);
                if (shown == 0 && faded == 0)
                    return Cell.Empty;
                return AddToAtlas(state, Color.White);
            }

            if (shown == 0)
                return Cell.Empty;

            // a fully turned tile can be drawn straight from the other season's tile sheet, unless some of its pixels differ by too
            // little to count (those are left out above, so drawing them here would turn the middle of every patch into whole tiles
            // a shade off, like on a road a tile sheet pack shades slightly differently each season)
            if (covered == TileSize * TileSize && !anyEdge && orientation == 0 && keptShare <= 0f && below is null && target.DryGrass <= 0f && !target.GreenGrass && bareSource is null && (currentPixels is null || !HasSubtleDifferences(other.Pixels, other.Width, bounds.X, bounds.Y, currentPixels)))
                return new Cell(other.Texture, source, Color.White);

            // otherwise draw it from the atlas
            return AddToAtlas(state, Color.White);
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
                    KeptPixels? kept = this.GetKeptPixels(sheet.ImageSource, current, otherPath, other);
                    float keptShare = kept?.GetTileShare(bounds.X, bounds.Y, current.Pixels) ?? 0f;
                    if (keptShare > 0f && tile is AnimatedTile && other.Width == current.Width && other.Height == current.Height
                        && kept!.IsIceOverWater(bounds.X, bounds.Y, current.Pixels, other.Pixels))
                        keptShare = 0f; // (another mod's ice on the water melts with the season, as in BuildCell)
                    if (keptShare >= MostlyKeptShare)
                        other = null;
                    else if (keptShare > 0f)
                        keep = kept!.Pixels;
                }
                bool sameLayout = other != null && other.Width == current.Width && other.Height == current.Height;
                bool paving = sameLayout && IndexOf(location.backgroundLayers, lower) >= 0 && state.IsStonePath(x, y);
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
                        Color next = other.Pixels[index];
                        if ((keep != null && index < keep.Length && keep[index]) || (sameLayout && LooksSame(next, now)))
                            below[i] = drawn;
                        else if (paving && IsPavingShift(next, now))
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
        private readonly struct CellKey : IEquatable<CellKey>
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
        private readonly struct Cell
        {
            /// <summary>Draw nothing.</summary>
            public static readonly Cell Empty = new(null, Rectangle.Empty, Color.Transparent, cacheable: true);

            /// <summary>Draw nothing this frame, and try again next frame.</summary>
            public static readonly Cell NotYet = new(null, Rectangle.Empty, Color.Transparent, cacheable: false);

            /// <summary>The texture to draw from, or <c>null</c> to draw nothing.</summary>
            public Texture2D? Texture { get; }

            /// <summary>The area of the texture to draw.</summary>
            public Rectangle Source { get; }

            /// <summary>The colour to draw it with (white, or partly transparent for water).</summary>
            public Color Tint { get; }

            /// <summary>Whether the result can be reused on later frames.</summary>
            public bool Cacheable { get; }

            /// <summary>Construct an instance.</summary>
            public Cell(Texture2D texture, Rectangle source, Color tint)
                : this(texture, source, tint, cacheable: true) { }

            /// <summary>Construct an instance.</summary>
            private Cell(Texture2D? texture, Rectangle source, Color tint, bool cacheable)
            {
                this.Texture = texture;
                this.Source = source;
                this.Tint = tint;
                this.Cacheable = cacheable;
            }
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

            /// <summary>The pixels of the atlas row being filled, uploaded in one go instead of one tile at a time.</summary>
            private readonly Color[] RowPixels = new Color[AtlasSize * TileSize];

            /// <summary>The atlas row in <see cref="RowPixels"/>, counting across the pages, or -1 if none.</summary>
            private int Row = -1;

            /// <summary>Whether <see cref="RowPixels"/> has changes that aren't uploaded yet.</summary>
            private bool RowChanged;

            /// <summary>The overlay for each tile built so far.</summary>
            public readonly Dictionary<CellKey, Cell> Cells = new();

            /// <summary>A reusable pixel buffer for building cells.</summary>
            public readonly Color[] CellPixels = new Color[TileSize * TileSize];

            /// <summary>A reusable mask buffer for building cells.</summary>
            public readonly bool[] Mask = new bool[MaskSpan * MaskSpan];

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

            /// <summary>Whether each ground tile is a stone path (-1 not checked yet, 0 no, 1 yes), row by row.</summary>
            private sbyte[] StoneTiles = Array.Empty<sbyte>();

            /// <summary>The location the cells are for.</summary>
            private GameLocation? Location;

            /// <summary>The map the cells are for.</summary>
            private Map? Map;

            /// <summary>The date the cells are for.</summary>
            private int DateKey = -1;

            /// <summary>The season the cells show.</summary>
            private Season OverlaySeason;

            /// <summary>Whether the cells are for the end of a season.</summary>
            private bool Ramp;

            /// <summary>The next-season share the cells were built for.</summary>
            private float NextShare = -1f;

            /// <summary>The share of bare winter patches the cells were built for.</summary>
            private float BareShare = -1f;

            /// <summary>Whether the cells were built with the next season starting from the other end of the patch pattern.</summary>
            private bool FromHighEnd;

            /// <summary>Whether the cells were built with the water changing colour.</summary>
            private bool WaterChanges;

            /// <summary>How far the cells were built with the autumn ground faded to dry winter grass.</summary>
            private float DryGrass = -1f;

            /// <summary>Whether the cells were built with green grass in the bare winter patches.</summary>
            private bool GreenGrass;

            /// <summary>Whether the cells were built with a light dusting of snow on the bare winter patches.</summary>
            private bool Dusting;

            /// <summary>Whether the cells were built with small objects changing in clumps.</summary>
            private bool ObjectClumps;

            /// <summary>Get whether the cells are still valid.</summary>
            public bool IsFor(GameLocation location, Map map, in SeasonTileTarget target, int dateKey)
            {
                return ReferenceEquals(this.Location, location)
                    && ReferenceEquals(this.Map, map)
                    && this.DateKey == dateKey
                    && this.OverlaySeason == target.OverlaySeason
                    && this.Ramp == target.Ramp
                    && Math.Abs(this.NextShare - target.NextShare) < 0.0005f
                    && Math.Abs(this.BareShare - target.BareShare) < 0.0005f
                    && this.FromHighEnd == target.FromHighEnd
                    && this.WaterChanges == target.WaterChanges
                    && Math.Abs(this.DryGrass - target.DryGrass) < 0.0005f
                    && this.GreenGrass == target.GreenGrass
                    && this.Dusting == target.Dusting
                    && this.ObjectClumps == target.ObjectClumps;
            }

            /// <summary>Forget the current cells and start over for a new location, map, date or amount.</summary>
            public void StartFor(GameLocation location, Map map, in SeasonTileTarget target, int dateKey)
            {
                this.ClearCells();
                this.Location = location;
                this.Map = map;
                this.DateKey = dateKey;
                this.OverlaySeason = target.OverlaySeason;
                this.Ramp = target.Ramp;
                this.NextShare = target.NextShare;
                this.BareShare = target.BareShare;
                this.FromHighEnd = target.FromHighEnd;
                this.WaterChanges = target.WaterChanges;
                this.DryGrass = target.DryGrass;
                this.GreenGrass = target.GreenGrass;
                this.Dusting = target.Dusting;
                this.ObjectClumps = target.ObjectClumps;
                this.Seed = GroundLayer.StableHash(location.NameOrUniqueName ?? string.Empty);

                this.BackLayer = map.GetLayer("Back");
                int size = this.BackLayer is null ? 0 : this.BackLayer.LayerWidth * this.BackLayer.LayerHeight;
                if (this.StoneTiles.Length != size)
                    this.StoneTiles = new sbyte[size];
                Array.Fill(this.StoneTiles, (sbyte)-1);

                // let go of extra atlas pages a big view needed earlier (like a whole-map screenshot)
                this.TrimAtlases();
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
                this.NextSlot = 0;
                this.AtlasFull = false;
                this.Row = -1;
                this.RowChanged = false;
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
                    Array.Clear(this.RowPixels);
                }

                for (int y = 0; y < TileSize; y++)
                    Array.Copy(pixels, y * TileSize, this.RowPixels, y * AtlasSize + column * TileSize, TileSize);
                this.RowChanged = true;

                return new Rectangle(column * TileSize, row % CellsPerRow * TileSize, TileSize, TileSize);
            }

            /// <summary>Upload the atlas row being filled, if it changed.</summary>
            public void UploadAtlasRow()
            {
                if (!this.RowChanged || this.Row < 0)
                    return;
                int page = this.Row / CellsPerRow;
                if (page >= this.Atlases.Count)
                    return;

                this.Atlases[page].SetData(0, new Rectangle(0, this.Row % CellsPerRow * TileSize, AtlasSize, TileSize), this.RowPixels, 0, this.RowPixels.Length);
                this.RowChanged = false;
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
                this.StoneTiles = Array.Empty<sbyte>();
                this.Location = null;
                this.Map = null;
                this.DateKey = -1;
                this.NextShare = -1f;
                this.BareShare = -1f;
                this.DryGrass = -1f;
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
                        bool stone = this.IsStone(x + dx, y + dy);
                        this.PathBias[(dy + 1) * 3 + dx + 1] = stone ? strength : 0f;
                        any |= stone;
                    }
                }
                return any;
            }

            /// <summary>Get whether a ground tile is a stone path.</summary>
            public bool IsStonePath(int x, int y)
            {
                return this.IsStone(x, y);
            }

            /// <summary>Get whether a ground tile is a stone path (cached per tile).</summary>
            private bool IsStone(int x, int y)
            {
                Layer? back = this.BackLayer;
                if (back is null || x < 0 || y < 0 || x >= back.LayerWidth || y >= back.LayerHeight)
                    return false;

                int index = y * back.LayerWidth + x;
                sbyte known = this.StoneTiles[index];
                if (known >= 0)
                    return known == 1;

                Tile? tile = back.Tiles[x, y];
                bool stone = tile != null
                    && (tile.Properties.TryGetValue("Type", out PropertyValue? type) || tile.TileIndexProperties.TryGetValue("Type", out type))
                    && type?.ToString() == "Stone";
                this.StoneTiles[index] = stone ? (sbyte)1 : (sbyte)0;
                return stone;
            }
        }
    }

    /// <summary>Maps a share (0 to 1) to a noise threshold, so a share of 0.3 covers about 30% of an area.</summary>
    internal sealed class QuantileTable
    {
        /// <summary>The noise value at each percent, from 0% to 100%.</summary>
        private readonly float[] Values = new float[101];

        /// <summary>Construct an instance by sampling a noise function.</summary>
        /// <param name="sample">The noise function to sample.</param>
        public QuantileTable(Func<int, int, float> sample)
        {
            // sample a wide area (thousands of pixels across), so even the biggest patches are well represented
            const int Side = 200;
            float[] samples = new float[Side * Side];
            for (int y = 0; y < Side; y++)
            {
                for (int x = 0; x < Side; x++)
                    samples[y * Side + x] = sample(x * 23 + 3, y * 23 + 5);
            }
            this.Fill(samples);
        }

        /// <summary>Construct an instance from noise values sampled across a wide area.</summary>
        /// <param name="samples">The values (sorted in place).</param>
        public QuantileTable(float[] samples)
        {
            this.Fill(samples);
        }

        /// <summary>Fill <see cref="Values"/> from samples.</summary>
        /// <param name="samples">The values (sorted in place).</param>
        private void Fill(float[] samples)
        {
            Array.Sort(samples);
            for (int i = 0; i <= 100; i++)
                this.Values[i] = samples[Math.Min(samples.Length - 1, i * (samples.Length - 1) / 100)];
        }

        /// <summary>Get the noise threshold below which about this share of values fall.</summary>
        /// <param name="share">The share, from 0 to 1.</param>
        public float Get(float share)
        {
            if (share <= 0f)
                return float.NegativeInfinity;
            if (share >= 1f)
                return float.PositiveInfinity;

            float position = share * 100f;
            int index = (int)position;
            float fraction = position - index;
            return this.Values[index] + (this.Values[Math.Min(100, index + 1)] - this.Values[index]) * fraction;
        }

        /// <summary>Get the share of values that fall below a noise value (the inverse of <see cref="Get"/>).</summary>
        /// <param name="value">The noise value.</param>
        public float GetShare(float value)
        {
            if (value <= this.Values[0])
                return 0f;
            if (value >= this.Values[100])
                return 1f;

            int low = 0;
            int high = 100;
            while (high - low > 1)
            {
                int middle = (low + high) / 2;
                if (this.Values[middle] <= value)
                    low = middle;
                else
                    high = middle;
            }

            float span = this.Values[high] - this.Values[low];
            float fraction = span > 0f ? (value - this.Values[low]) / span : 0f;
            return (low + fraction) / 100f;
        }
    }

    /// <summary>The noise pattern the seasonal patches are cut from: soft, rounded patches a few tiles across, with nothing thinner than about a tile and a half.</summary>
    /// <remarks>
    /// Cutting plain noise at a level leaves thin winding strips wherever two patches nearly meet (like thin white bands of snow between
    /// bare patches, or stray flecks). So the noise is read on a coarse grid (one value every 4 pixels) and cleaned up there: a closing
    /// then an opening with a disk (a grey-scale "min of max", then "max of min") takes out every dip and bump narrower than the disk,
    /// and a soft blur rounds off the flat sides and corners that leaves. Any level cut from the result gives whole, rounded patches, and
    /// since every season change cuts the same pattern, the patches still grow from the same spots and never leave a band between two
    /// levels. The noise is read on grids turned to odd angles, so no edge follows the map's tile grid; it's read a little off (up to two
    /// tiles, bending slowly) before the clean-up, so its long valleys and ridges curve instead of leaving patches with straight sides;
    /// and the edges wander by reading the cleaned-up pattern a few pixels off at several sizes, so they look natural instead of drawn
    /// with a ruler or a compass. The grid is built in chunks, which are kept for each location.
    /// </remarks>
    internal static class PatchField
    {
        /*********
        ** Fields
        *********/
        /// <summary>The pixels between two values of the coarse grid.</summary>
        private const int Step = 4;

        /// <summary>The grid cells along each side of a chunk.</summary>
        private const int ChunkCells = 64;

        /// <summary>The radius of the clean-up disk in grid cells (3 cells is 12 pixels, so nothing narrower than about 24 pixels is left).</summary>
        private const int Radius = 3;

        /// <summary>How soft the blur after the clean-up is (its standard deviation, in grid cells). It rounds off the flat sides the clean-up leaves, which would otherwise show as edges that stay on one straight line for days.</summary>
        private const float BlurSigma = 4f;

        /// <summary>How far the blur reaches each side, in grid cells (three standard deviations).</summary>
        private const int BlurRadius = 12;

        /// <summary>How the raw noise is bent before the clean-up, so its long valleys and ridges curve and the patches built from them have no straight sides: how far (in pixels) over what size (the noise cell, in pixels), with the salts for the X and Y offsets.</summary>
        private static readonly (float Distance, float Cell, int SaltX, int SaltY)[] RawBends =
        {
            (32f, 131f, 41, 42)
        };

        /// <summary>The extra cells each side of a chunk that its clean-up and blur read (four passes of the disk, then the blur).</summary>
        private const int Margin = 4 * Radius + BlurRadius;

        /// <summary>How the edges bend, so they're uneven like real snow and grass and never long straight lines: how far (in pixels) over what size (the noise cell, in pixels), with the salts for the X and Y offsets. Each is small for its size, so the bends never fold a patch into new strips or flecks.</summary>
        /// <remarks>Before 1.2.1 the biggest bend was 7 pixels over 41, which left some edges as long, nearly straight lines a few tiles long (like down the middle of the grass bed by the town square in late spring); bends of a tile over four tiles, with smaller ones on top, make every edge wander.</remarks>
        private static readonly (float Distance, float Cell, int SaltX, int SaltY)[] Bends =
        {
            (16f, 61f, 37, 38),
            (10f, 31f, 35, 36),
            (5f, 15f, 33, 34),
            (2f, 7f, 31, 32)
        };

        /// <summary>The noise layers the pattern is made of: weight, cell size in pixels, salt, and the angle their grid is turned by (so no edge lines up with the map's tiles).</summary>
        private static readonly (float Weight, float Cell, int Salt, float Cos, float Sin)[] Layers =
        {
            Layer(0.40f, 52f, 11, 27f),
            Layer(0.30f, 31f, 14, 71f),
            Layer(0.30f, 15f, 12, -61f)
        };

        /// <summary>The blur weights, from the middle out.</summary>
        private static readonly float[] BlurWeights = BuildBlurWeights();

        /// <summary>The most chunks kept before starting over (each is about 17 KB).</summary>
        private const int MaxChunks = 512;

        /// <summary>The cells inside the clean-up disk, relative to its middle.</summary>
        private static readonly Point[] Disk = BuildDisk(Radius);

        /// <summary>The grid chunks built so far, by location seed and chunk position.</summary>
        private static readonly Dictionary<(uint Seed, int X, int Y), float[]> Chunks = new();

        /// <summary>The key of the chunk read last.</summary>
        private static (uint Seed, int X, int Y) LastKey = (0, int.MinValue, int.MinValue);

        /// <summary>The chunk read last (most reads are in the same chunk as the one before).</summary>
        private static float[]? LastChunk;


        /*********
        ** Public methods
        *********/
        /// <summary>Get the pattern's value at a world pixel, from 0 to 1.</summary>
        /// <param name="seed">The location seed.</param>
        /// <param name="x">The world X position in game pixels (16 per tile).</param>
        /// <param name="y">The world Y position in game pixels.</param>
        public static float Get(uint seed, int x, int y)
        {
            // read the grid a few pixels off, so the edges bend unevenly at several sizes
            float readX = x;
            float readY = y;
            foreach (var bend in Bends)
            {
                readX += (GroundLayer.ValueNoise(seed, x, y, bend.Cell, bend.SaltX) - 0.5f) * 2f * bend.Distance;
                readY += (GroundLayer.ValueNoise(seed, x, y, bend.Cell, bend.SaltY) - 0.5f) * 2f * bend.Distance;
            }

            float gridX = readX / Step;
            float gridY = readY / Step;
            int cellX = (int)MathF.Floor(gridX);
            int cellY = (int)MathF.Floor(gridY);
            int chunkX = FloorDiv(cellX, ChunkCells);
            int chunkY = FloorDiv(cellY, ChunkCells);
            float[] chunk = GetChunk(seed, chunkX, chunkY);

            // (each chunk has one extra row and column, so the four cells around a point are always in the same chunk)
            const int Stride = ChunkCells + 1;
            int index = (cellY - chunkY * ChunkCells) * Stride + cellX - chunkX * ChunkCells;
            float fractionX = gridX - cellX;
            float fractionY = gridY - cellY;
            float top = chunk[index] + (chunk[index + 1] - chunk[index]) * fractionX;
            float bottom = chunk[index + Stride] + (chunk[index + Stride + 1] - chunk[index + Stride]) * fractionX;
            return top + (bottom - top) * fractionY;
        }

        /// <summary>Sample the pattern's values across a wide area (for <see cref="QuantileTable"/>), without keeping the chunks.</summary>
        /// <param name="seed">The seed to sample.</param>
        public static float[] Sample(uint seed)
        {
            // chunks spread far apart, so the samples cover many independent patches
            const int ChunksPerSide = 6;
            const int Spacing = 3;
            const int Every = 2;
            List<float> samples = new();
            for (int chunkY = 0; chunkY < ChunksPerSide; chunkY++)
            {
                for (int chunkX = 0; chunkX < ChunksPerSide; chunkX++)
                {
                    float[] chunk = BuildChunk(seed, chunkX * Spacing, chunkY * Spacing);
                    for (int row = 0; row < ChunkCells; row += Every)
                    {
                        for (int column = 0; column < ChunkCells; column += Every)
                            samples.Add(chunk[row * (ChunkCells + 1) + column]);
                    }
                }
            }
            return samples.ToArray();
        }

        /// <summary>Forget the chunks built so far.</summary>
        public static void Clear()
        {
            Chunks.Clear();
            LastChunk = null;
            LastKey = (0, int.MinValue, int.MinValue);
        }


        /*********
        ** Private methods
        *********/
        /// <summary>Get a chunk of the grid, building it if needed.</summary>
        /// <param name="seed">The location seed.</param>
        /// <param name="chunkX">The chunk's X position, in chunks.</param>
        /// <param name="chunkY">The chunk's Y position, in chunks.</param>
        private static float[] GetChunk(uint seed, int chunkX, int chunkY)
        {
            var key = (seed, chunkX, chunkY);
            if (LastChunk != null && LastKey == key)
                return LastChunk;

            if (!Chunks.TryGetValue(key, out float[]? chunk))
            {
                if (Chunks.Count >= MaxChunks)
                    Chunks.Clear();
                chunk = BuildChunk(seed, chunkX, chunkY);
                Chunks[key] = chunk;
            }
            LastKey = key;
            LastChunk = chunk;
            return chunk;
        }

        /// <summary>Build one chunk of the cleaned-up grid: <see cref="ChunkCells"/> + 1 cells along each side.</summary>
        /// <param name="seed">The location seed.</param>
        /// <param name="chunkX">The chunk's X position, in chunks.</param>
        /// <param name="chunkY">The chunk's Y position, in chunks.</param>
        internal static float[] BuildChunk(uint seed, int chunkX, int chunkY)
        {
            // the raw noise, with enough around the chunk for the clean-up to be exact inside it
            int size = ChunkCells + 1 + 2 * Margin;
            int originX = chunkX * ChunkCells - Margin;
            int originY = chunkY * ChunkCells - Margin;
            float[] values = new float[size * size];
            for (int row = 0; row < size; row++)
            {
                float pixelY = (originY + row) * Step;
                for (int column = 0; column < size; column++)
                {
                    float pixelX = (originX + column) * Step;

                    // (read a little off, so the noise's long valleys and ridges curve)
                    float readX = pixelX;
                    float readY = pixelY;
                    foreach (var bend in RawBends)
                    {
                        readX += (GroundLayer.ValueNoise(seed, (int)pixelX, (int)pixelY, bend.Cell, bend.SaltX) - 0.5f) * 2f * bend.Distance;
                        readY += (GroundLayer.ValueNoise(seed, (int)pixelX, (int)pixelY, bend.Cell, bend.SaltY) - 0.5f) * 2f * bend.Distance;
                    }

                    float value = 0f;
                    foreach (var layer in Layers)
                        value += layer.Weight * TurnedNoise(seed, readX, readY, layer.Cell, layer.Salt, layer.Cos, layer.Sin);
                    values[row * size + column] = value;
                }
            }

            // closing (fills dips narrower than the disk: thin strips at the low end), then opening (takes off bumps narrower than
            // the disk: thin strips at the high end), then a soft blur to round off the flat sides and corners
            values = Filter(values, ref size, max: true);
            values = Filter(values, ref size, max: false);
            values = Filter(values, ref size, max: false);
            values = Filter(values, ref size, max: true);
            return Blur(values, size);
        }

        /// <summary>Blur a square grid (Gaussian, row then column). The result is <see cref="BlurRadius"/> cells smaller on each side.</summary>
        /// <param name="source">The values, row by row.</param>
        /// <param name="size">The number of values along each side.</param>
        private static float[] Blur(float[] source, int size)
        {
            int resultSize = size - 2 * BlurRadius;

            // along the rows
            float[] rows = new float[size * resultSize];
            for (int row = 0; row < size; row++)
            {
                for (int column = 0; column < resultSize; column++)
                {
                    int middle = row * size + column + BlurRadius;
                    float sum = source[middle] * BlurWeights[0];
                    for (int offset = 1; offset <= BlurRadius; offset++)
                        sum += (source[middle - offset] + source[middle + offset]) * BlurWeights[offset];
                    rows[row * resultSize + column] = sum;
                }
            }

            // then down the columns
            float[] result = new float[resultSize * resultSize];
            for (int row = 0; row < resultSize; row++)
            {
                for (int column = 0; column < resultSize; column++)
                {
                    int middle = (row + BlurRadius) * resultSize + column;
                    float sum = rows[middle] * BlurWeights[0];
                    for (int offset = 1; offset <= BlurRadius; offset++)
                        sum += (rows[middle - offset * resultSize] + rows[middle + offset * resultSize]) * BlurWeights[offset];
                    result[row * resultSize + column] = sum;
                }
            }
            return result;
        }

        /// <summary>Get value noise from 0 to 1 on a grid turned by an angle.</summary>
        /// <param name="seed">The location seed.</param>
        /// <param name="x">The world X position in pixels.</param>
        /// <param name="y">The world Y position in pixels.</param>
        /// <param name="cell">The grid's cell size in pixels.</param>
        /// <param name="salt">A number that makes this layer differ from the others.</param>
        /// <param name="cos">The cosine of the angle the grid is turned by.</param>
        /// <param name="sin">The sine of that angle.</param>
        private static float TurnedNoise(uint seed, float x, float y, float cell, int salt, float cos, float sin)
        {
            float gridX = (x * cos - y * sin) / cell;
            float gridY = (x * sin + y * cos) / cell;
            int x0 = (int)MathF.Floor(gridX);
            int y0 = (int)MathF.Floor(gridY);
            float tx = gridX - x0;
            float ty = gridY - y0;
            tx = tx * tx * (3f - 2f * tx);
            ty = ty * ty * (3f - 2f * ty);

            float topLeft = GroundLayer.ToUnit(GroundLayer.Hash(seed, x0, y0, salt));
            float topRight = GroundLayer.ToUnit(GroundLayer.Hash(seed, x0 + 1, y0, salt));
            float bottomLeft = GroundLayer.ToUnit(GroundLayer.Hash(seed, x0, y0 + 1, salt));
            float bottomRight = GroundLayer.ToUnit(GroundLayer.Hash(seed, x0 + 1, y0 + 1, salt));
            float top = topLeft + (topRight - topLeft) * tx;
            float bottom = bottomLeft + (bottomRight - bottomLeft) * tx;
            return top + (bottom - top) * ty;
        }

        /// <summary>Describe one noise layer of the pattern.</summary>
        /// <param name="weight">How much it counts.</param>
        /// <param name="cell">Its cell size in pixels.</param>
        /// <param name="salt">A number that makes it differ from the other layers.</param>
        /// <param name="degrees">The angle its grid is turned by.</param>
        private static (float Weight, float Cell, int Salt, float Cos, float Sin) Layer(float weight, float cell, int salt, float degrees)
        {
            float radians = degrees * MathF.PI / 180f;
            return (weight, cell, salt, MathF.Cos(radians), MathF.Sin(radians));
        }

        /// <summary>Build the blur weights (a Gaussian with <see cref="BlurSigma"/>, adding up to 1 over the whole width).</summary>
        private static float[] BuildBlurWeights()
        {
            float[] weights = new float[BlurRadius + 1];
            float total = 0f;
            for (int offset = 0; offset <= BlurRadius; offset++)
            {
                weights[offset] = MathF.Exp(-offset * offset / (2f * BlurSigma * BlurSigma));
                total += offset == 0 ? weights[offset] : 2f * weights[offset];
            }
            for (int offset = 0; offset <= BlurRadius; offset++)
                weights[offset] /= total;
            return weights;
        }

        /// <summary>Replace each value with the largest or smallest value in the disk around it. The result is <see cref="Radius"/> cells smaller on each side.</summary>
        /// <param name="source">The values, row by row.</param>
        /// <param name="size">The number of values along each side; updated to the result's.</param>
        /// <param name="max">Whether to take the largest value (else the smallest).</param>
        private static float[] Filter(float[] source, ref int size, bool max)
        {
            int resultSize = size - 2 * Radius;
            float[] result = new float[resultSize * resultSize];
            for (int row = 0; row < resultSize; row++)
            {
                for (int column = 0; column < resultSize; column++)
                {
                    int middle = (row + Radius) * size + column + Radius;
                    float best = source[middle];
                    foreach (Point offset in Disk)
                    {
                        float value = source[middle + offset.Y * size + offset.X];
                        if (max ? value > best : value < best)
                            best = value;
                    }
                    result[row * resultSize + column] = best;
                }
            }
            size = resultSize;
            return result;
        }

        /// <summary>Get the cells inside a disk, relative to its middle.</summary>
        /// <param name="radius">The disk's radius in cells.</param>
        private static Point[] BuildDisk(int radius)
        {
            List<Point> cells = new();
            for (int y = -radius; y <= radius; y++)
            {
                for (int x = -radius; x <= radius; x++)
                {
                    if (x * x + y * y <= radius * radius + radius)
                        cells.Add(new Point(x, y));
                }
            }
            return cells.ToArray();
        }

        /// <summary>Divide, rounding down (also for negative values).</summary>
        private static int FloorDiv(int value, int divisor)
        {
            int result = value / divisor;
            return value % divisor != 0 && value < 0 ? result - 1 : result;
        }
    }
}
