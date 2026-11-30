using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Mods;
using StardewValley.TerrainFeatures;

namespace GradualSeasons
{
    /// <summary>The mod entry point.</summary>
    public sealed class ModEntry : Mod
    {
        /*********
        ** Fields
        *********/
        /// <summary>The unique ID of Generic Mod Config Menu.</summary>
        private const string GenericModConfigMenuId = "spacechase0.GenericModConfigMenu";

        /// <summary>The unique ID of Dynamic Shader, whose 3D Perspective can't show the changes on things standing on the map (see <see cref="ModConfig.EnableMapBuildingsAndTrees"/>).</summary>
        private const string DynamicShaderId = "Nook.DynamicShader";

        /// <summary>The mod settings.</summary>
        private ModConfig Config = new();

        /// <summary>The places the mod leaves alone (see <see cref="ModConfig.SkipLocations"/>).</summary>
        private HashSet<string> SkippedLocations = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Changes tomorrow's forecast during transitions (main player only).</summary>
        private WeatherNudger Nudger = null!;

        /// <summary>Draws the transition particles.</summary>
        private readonly ParticleLayer Particles = new();

        /// <summary>Draws the transition ground cover.</summary>
        private GroundLayer Ground = null!;

        /// <summary>Leaves footprints in the snow.</summary>
        private readonly FootprintLayer Footprints = new();

        /// <summary>The paths worn into the snow where people and animals keep walking.</summary>
        private readonly SnowPaths Paths = new();

        /// <summary>The key the snow paths are saved under in the save file.</summary>
        private const string SnowPathsKey = "snow-paths";

        /// <summary>The place each split-screen player is in (see <see cref="IsInPlaceOfEarlierScreen"/>).</summary>
        private readonly PerScreen<GameLocation?> ScreenPlaces = new();

        /// <summary>Whether a footprint error was already logged today.</summary>
        private bool LoggedFootprintError;

        /// <summary>Gradually changes trees and buildings to the next season's look.</summary>
        private TextureBlender Blender = null!;

        /// <summary>Gradually turns the map itself (ground, water, cliffs, big map trees) into the next season using the game's own tiles.</summary>
        private SeasonTileLayer Tiles = null!;

        /// <summary>The season when the date was last checked, to notice console season changes.</summary>
        private Season? LastSeason;

        /// <summary>The particle sprite sheet, or <c>null</c> if it couldn't be created.</summary>
        private Texture2D? ParticleTexture;

        /// <summary>The ground cover sprite sheet, or <c>null</c> if it couldn't be created.</summary>
        private Texture2D? GroundTexture;

        /// <summary>Today's transition state.</summary>
        private TransitionInfo Today;

        /// <summary>Tomorrow's transition state.</summary>
        private TransitionInfo Tomorrow;

        /// <summary>A number identifying the date <see cref="Today"/> was calculated for, or -1 if it hasn't been yet.</summary>
        private int LastDateKey = -1;

        /// <summary>Whether <c>gs_preview</c> is showing another date's particles.</summary>
        private bool PreviewActive;

        /// <summary>The season being previewed.</summary>
        private Season PreviewSeason;

        /// <summary>The day being previewed.</summary>
        private int PreviewDay;

        /// <summary>The transition state of the date being previewed.</summary>
        private TransitionInfo PreviewInfo;

        /// <summary>Whether a particle drawing error was already logged today (so a broken frame doesn't flood the log).</summary>
        private bool LoggedDrawError;

        /// <summary>Whether a ground cover drawing error was already logged today.</summary>
        private bool LoggedGroundError;


        /*********
        ** Public methods
        *********/
        /// <summary>The mod entry point, called after the mod is first loaded.</summary>
        /// <param name="helper">Provides simplified APIs for writing mods.</param>
        public override void Entry(IModHelper helper)
        {
            this.Config = this.LoadConfig();
            this.SkippedLocations = this.Config.GetSkippedLocations();
            this.Nudger = new WeatherNudger(this.Monitor);
            this.Blender = new TextureBlender(helper, this.Monitor);
            this.Tiles = new SeasonTileLayer(this.Monitor);
            this.Ground = new GroundLayer(this.Monitor);

            helper.Events.GameLoop.GameLaunched += this.OnGameLaunched;
            helper.Events.GameLoop.SaveLoaded += this.OnSaveLoaded;
            helper.Events.GameLoop.DayStarted += this.OnDayStarted;
            helper.Events.GameLoop.Saving += this.OnSaving;
            helper.Events.World.TerrainFeatureListChanged += this.OnTerrainFeatureListChanged;
            helper.Events.World.BuildingListChanged += this.OnBuildingListChanged;
            helper.Events.GameLoop.OneSecondUpdateTicked += this.OnOneSecondUpdateTicked;
            helper.Events.GameLoop.UpdateTicked += this.OnUpdateTicked;
            helper.Events.GameLoop.ReturnedToTitle += this.OnReturnedToTitle;
            helper.Events.Display.RenderedWorld += this.OnRenderedWorld;
            helper.Events.Display.RenderedStep += this.OnRenderedStep;
            helper.Events.Display.RenderingStep += this.OnRenderingStep;
            helper.Events.Content.AssetRequested += this.OnAssetRequested;
            helper.Events.Content.AssetsInvalidated += this.OnAssetsInvalidated;

            helper.ConsoleCommands.Add(
                "gs_status",
                "Shows Gradual Seasons' state: the date, today's and tomorrow's transition intensity, tomorrow's forecast, what the mod changed, and the particles and ground cover here.\n\nUsage: gs_status",
                this.OnStatusCommand
            );
            helper.ConsoleCommands.Add(
                "gs_preview",
                "Shows another date's transition particles and ground cover right now (cosmetic only; nothing is saved).\n\nUsage: gs_preview <season> <day>\n- season: spring, summer, fall or winter\n- day: 1 to 28\nExample: gs_preview fall 26\n\nUsage: gs_preview off\nStops the preview.",
                this.OnPreviewCommand
            );
        }


        /*********
        ** Private methods
        *********/
        /****
        ** Event handlers
        ****/
        /// <inheritdoc cref="IGameLoopEvents.GameLaunched"/>
        private void OnGameLaunched(object? sender, GameLaunchedEventArgs e)
        {
            // mods that change how long seasons last
            SeasonCalendar.Init(this.Helper.ModRegistry);
            if (SeasonCalendar.MonthsPerSeason > 1)
                this.Monitor.Log($"Seasons of Stardew is installed, so each season lasts {SeasonCalendar.MonthsPerSeason} months: the next season creeps in at the end of the last month, and snow days are only added in winter (that mod clears snow at other times).", LogLevel.Info);

            // a 3D view that can't show the changes on things standing on the map
            if (this.Helper.ModRegistry.IsLoaded(DynamicShaderId) && this.Config.EnableMapBuildingsAndTrees)
                this.Monitor.Log("Dynamic Shader is installed. Its 3D Perspective redraws buildings, cliffs and map trees in 3D and can't show Gradual Seasons' gradual changes on them. If you use 3D Perspective, turn off \"Buildings, cliffs and map trees\" (EnableMapBuildingsAndTrees) so only the ground changes gradually and those switch on day 1 like in the plain game. With 3D Perspective off, everything works together.", LogLevel.Info);

            try
            {
                this.ParticleTexture = SpriteFactory.LoadOrCreate(this.Helper, this.Monitor, SpriteFactory.Particles);
            }
            catch (Exception ex)
            {
                this.Monitor.Log($"Couldn't set up the particle sprites, so particles are disabled (weather changes still work). Technical details:\n{ex}", LogLevel.Error);
            }

            try
            {
                this.GroundTexture = SpriteFactory.LoadOrCreate(this.Helper, this.Monitor, SpriteFactory.Ground);
            }
            catch (Exception ex)
            {
                this.Monitor.Log($"Couldn't set up the ground cover sprites, so snow patches, grass and flowers are disabled (everything else still works). Technical details:\n{ex}", LogLevel.Error);
            }

            try
            {
                this.RegisterConfigMenu();
            }
            catch (Exception ex)
            {
                this.Monitor.Log($"Couldn't add the Generic Mod Config Menu page (you can still edit config.json). Technical details:\n{ex}", LogLevel.Warn);
            }
        }

        /// <inheritdoc cref="IGameLoopEvents.SaveLoaded"/>
        private void OnSaveLoaded(object? sender, SaveLoadedEventArgs e)
        {
            try
            {
                this.RefreshDates(force: true);
            }
            catch (Exception ex)
            {
                this.Monitor.Log($"Error while loading the save. Technical details:\n{ex}", LogLevel.Error);
            }

            // the paths worn into the snow on earlier days (only the main player has the save's own data; split-screen players share the first screen's paths)
            try
            {
                if (Context.ScreenId == 0)
                    this.Paths.FromData(Context.IsMainPlayer ? this.Helper.Data.ReadSaveData<SnowPathData>(SnowPathsKey) : null);
            }
            catch (Exception ex)
            {
                this.Monitor.Log($"Couldn't load the paths worn into the snow, so they start over. Technical details:\n{ex}", LogLevel.Warn);
            }
        }

        /// <inheritdoc cref="IGameLoopEvents.Saving"/>
        private void OnSaving(object? sender, SavingEventArgs e)
        {
            try
            {
                if (Context.IsMainPlayer)
                {
                    SnowPathData data = this.Paths.ToData();
                    this.Helper.Data.WriteSaveData(SnowPathsKey, data.Places.Count > 0 ? data : null);
                }
            }
            catch (Exception ex)
            {
                this.Monitor.Log($"Couldn't save the paths worn into the snow. Technical details:\n{ex}", LogLevel.Warn);
            }
        }

        /// <inheritdoc cref="IGameLoopEvents.DayStarted"/>
        private void OnDayStarted(object? sender, DayStartedEventArgs e)
        {
            try
            {
                this.LoggedDrawError = false;
                this.LoggedGroundError = false;
                this.LoggedFootprintError = false;
                this.Footprints.ResetAll(); // (the night's snow and thaw cover yesterday's prints)
                if (Context.ScreenId == 0)
                    this.Paths.StartDay(freshSnow: Game1.isSnowing); // (paths fade overnight, a lot under fresh snow; once, not once per split-screen player)
                this.Tiles.ResetErrorLog();
                this.RefreshDates(force: true);
                this.Nudger.OnDayStarted(this.Config);
            }
            catch (Exception ex)
            {
                this.Monitor.Log($"Error while checking tomorrow's weather (the forecast was left unchanged). Technical details:\n{ex}", LogLevel.Error);
            }
        }

        /// <inheritdoc cref="IGameLoopEvents.OneSecondUpdateTicked"/>
        private void OnOneSecondUpdateTicked(object? sender, OneSecondUpdateTickedEventArgs e)
        {
            try
            {
                // catches date changes from console commands like world_setday, not only new days
                if (Context.IsWorldReady)
                {
                    Season? before = this.LastSeason;
                    this.RefreshDates(force: false);
                    if (before.HasValue && before.Value != Game1.season)
                        this.RefreshSeasonalWorld();
                }
            }
            catch (Exception ex)
            {
                this.Monitor.LogOnce($"Error while checking the date. Technical details:\n{ex}", LogLevel.Error);
            }
        }

        /// <inheritdoc cref="IGameLoopEvents.UpdateTicked"/>
        private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
        {
            if ((!this.Config.EnableFootprints && !this.Config.EnableSnowPaths) || !Context.IsWorldReady)
                return;

            try
            {
                // falling snow slowly fills in the paths
                if (this.Config.EnableSnowPaths)
                    this.Paths.Update(place => VanillaWeather.For(place).Snowing);

                // characters leave footprints where the ground looks snowy (with the map's seasonal change on top), and wear paths
                GameLocation? location = Game1.currentLocation;
                this.ScreenPlaces.Value = location;
                if (location is null || this.GetDrawBlocker(location, inMapScreenshots: true, weatherEffect: true) != null)
                    return;

                SeasonTileTarget target = this.GetTileTarget(location, this.Config.EnableMapChanges || this.PreviewActive);
                bool wearPaths = this.Config.EnableSnowPaths && !this.IsInPlaceOfEarlierScreen(location); // (so two split-screen players in one place don't wear it twice)
                this.Footprints.Update(location, (x, y) => this.Tiles.IsSnowyGround(location, target, x, y), this.Config.EnableFootprints, wearPaths ? this.Paths : null);
            }
            catch (Exception ex)
            {
                if (!this.LoggedFootprintError)
                {
                    this.LoggedFootprintError = true;
                    this.Monitor.Log($"Error while leaving footprints in the snow (repeats are hidden until tomorrow). Technical details:\n{ex}", LogLevel.Error);
                }
            }
        }

        /// <summary>Get the colour of the ground at a spot if it's open snow a path can be worn into: snow on the map (see <see cref="SeasonTileLayer.TryGetSnowyGround"/>), not a floor or tilled soil the player made, and not where a building is drawn.</summary>
        /// <param name="location">The location.</param>
        /// <param name="target">What the map shows.</param>
        /// <param name="buildingAreas">The tiles each building in the location is drawn over (see <see cref="GetBuildingAreas"/>).</param>
        /// <param name="pixelX">The X position, in game pixels.</param>
        /// <param name="pixelY">The Y position, in game pixels.</param>
        /// <param name="snow">The snow's colour there, if it's open snow.</param>
        /// <remarks>The game draws floors and some buildings' ground art (like a foundation) before the paths, so the paths leave those tiles alone instead of covering them.</remarks>
        private bool TryGetOpenSnow(GameLocation location, in SeasonTileTarget target, List<Microsoft.Xna.Framework.Rectangle> buildingAreas, int pixelX, int pixelY, out Microsoft.Xna.Framework.Color snow)
        {
            snow = default;
            int tileX = (int)MathF.Floor(pixelX / 16f);
            int tileY = (int)MathF.Floor(pixelY / 16f);
            if (location.terrainFeatures.TryGetValue(new Microsoft.Xna.Framework.Vector2(tileX, tileY), out TerrainFeature? feature) && feature is Flooring or HoeDirt)
                return false;
            foreach (Microsoft.Xna.Framework.Rectangle area in buildingAreas)
            {
                if (area.Contains(tileX, tileY))
                    return false;
            }
            return this.Tiles.TryGetSnowyGround(location, target, pixelX, pixelY, out snow);
        }

        /// <summary>Get the tiles each building in a location is drawn over, the same area the game uses to decide which buildings' ground art to draw.</summary>
        /// <param name="location">The location.</param>
        private static List<Microsoft.Xna.Framework.Rectangle> GetBuildingAreas(GameLocation location)
        {
            List<Microsoft.Xna.Framework.Rectangle> areas = new();
            foreach (StardewValley.Buildings.Building building in location.buildings)
                areas.Add(GetBuildingArea(building));
            return areas;
        }

        /// <summary>Get the tiles a building is drawn over (see <see cref="GetBuildingAreas"/>).</summary>
        /// <param name="building">The building.</param>
        private static Microsoft.Xna.Framework.Rectangle GetBuildingArea(StardewValley.Buildings.Building building)
        {
            int radius = building.GetAdditionalTilePropertyRadius();
            Microsoft.Xna.Framework.Rectangle source = building.getSourceRect();
            int bottom = building.tileY.Value + building.tilesHigh.Value + radius;
            int top = bottom - (int)Math.Ceiling(source.Height * 4f / 64f) - radius;
            return new Microsoft.Xna.Framework.Rectangle(building.tileX.Value - radius, top, building.tilesWide.Value + radius * 2, Math.Max(1, bottom - top));
        }

        /// <inheritdoc cref="IWorldEvents.TerrainFeatureListChanged"/>
        private void OnTerrainFeatureListChanged(object? sender, TerrainFeatureListChangedEventArgs e)
        {
            // a floor or tilled soil added or removed: the paths leave those alone, so redraw them there
            try
            {
                foreach (KeyValuePair<Microsoft.Xna.Framework.Vector2, TerrainFeature> pair in e.Added)
                {
                    if (pair.Value is Flooring or HoeDirt)
                        this.Paths.MarkTilesChanged(e.Location, new Microsoft.Xna.Framework.Rectangle((int)pair.Key.X, (int)pair.Key.Y, 1, 1));
                }
                foreach (KeyValuePair<Microsoft.Xna.Framework.Vector2, TerrainFeature> pair in e.Removed)
                {
                    if (pair.Value is Flooring or HoeDirt)
                        this.Paths.MarkTilesChanged(e.Location, new Microsoft.Xna.Framework.Rectangle((int)pair.Key.X, (int)pair.Key.Y, 1, 1));
                }
            }
            catch (Exception ex)
            {
                this.Monitor.Log($"Couldn't update the paths worn into the snow for a new floor or tilled soil. Technical details:\n{ex}", LogLevel.Trace);
            }
        }

        /// <inheritdoc cref="IWorldEvents.BuildingListChanged"/>
        private void OnBuildingListChanged(object? sender, BuildingListChangedEventArgs e)
        {
            // a building added or removed: the paths leave the tiles it's drawn over alone, so redraw them there
            try
            {
                foreach (StardewValley.Buildings.Building building in e.Added)
                    this.Paths.MarkTilesChanged(e.Location, GetBuildingArea(building));
                foreach (StardewValley.Buildings.Building building in e.Removed)
                    this.Paths.MarkTilesChanged(e.Location, GetBuildingArea(building));
            }
            catch (Exception ex)
            {
                this.Monitor.Log($"Couldn't update the paths worn into the snow for a new building. Technical details:\n{ex}", LogLevel.Trace);
            }
        }

        /// <summary>Get whether a split-screen player on an earlier screen is in the same place, so that screen already wears the paths there.</summary>
        /// <param name="location">The current screen's location.</param>
        private bool IsInPlaceOfEarlierScreen(GameLocation location)
        {
            if (Context.ScreenId == 0)
                return false;
            foreach (KeyValuePair<int, GameLocation?> screen in this.ScreenPlaces.GetActiveValues())
            {
                if (screen.Key < Context.ScreenId && ReferenceEquals(screen.Value, location))
                    return true;
            }
            return false;
        }

        /// <inheritdoc cref="IGameLoopEvents.ReturnedToTitle"/>
        private void OnReturnedToTitle(object? sender, ReturnedToTitleEventArgs e)
        {
            try
            {
                this.Footprints.ResetAll();
                if (Context.ScreenId == 0)
                    this.Paths.Clear(); // (not when a split-screen player leaves)
                this.PreviewActive = false;
                this.LastDateKey = -1;
                this.Today = default;
                this.Tomorrow = default;
                this.Nudger.Reset();
                this.Particles.ResetAll();
                this.Ground.ResetAll();
                this.Tiles.ResetAll();
                this.Blender.Reset();
                this.LastSeason = null;
            }
            catch (Exception ex)
            {
                this.Monitor.Log($"Error while resetting on the title screen. Technical details:\n{ex}", LogLevel.Error);
            }
        }

        /// <inheritdoc cref="IDisplayEvents.RenderedWorld"/>
        private void OnRenderedWorld(object? sender, RenderedWorldEventArgs e)
        {
            this.Tiles.EndWorldDraw();
        }

        /// <summary>Draw the falling particles. Call this when the game draws its own weather (<c>RenderSteps.World_Weather</c>).</summary>
        /// <param name="spriteBatch">The game's sprite batch, open for the weather.</param>
        /// <remarks>
        /// That's before the game darkens the world for the time of day and the weather, so the particles get as dark as the game's
        /// own rain and snow at dusk, at night and in a storm, and lamps light them up.
        /// </remarks>
        private void DrawParticles(SpriteBatch spriteBatch)
        {
            try
            {
                Texture2D? texture = this.ParticleTexture;
                GameLocation? location = Game1.currentLocation;
                if (texture is null || location is null || this.GetDrawBlocker(location, weatherEffect: true) != null)
                {
                    this.Particles.Hide();
                    return;
                }

                bool enabled = this.Config.EnableParticles || this.PreviewActive;
                float treeShare = this.Ground.GetTreeShareOnScreen(location);
                if (this.PreviewActive)
                    this.Particles.Draw(spriteBatch, texture, this.PreviewInfo, this.Config, location, enabled, treeShare);
                else
                    this.Particles.Draw(spriteBatch, texture, this.Today, this.Config, location, enabled, treeShare);
            }
            catch (Exception ex)
            {
                if (!this.LoggedDrawError)
                {
                    this.LoggedDrawError = true;
                    this.Monitor.Log($"Error while drawing particles (repeats are hidden until tomorrow). Technical details:\n{ex}", LogLevel.Error);
                }
            }
        }

        /// <inheritdoc cref="IDisplayEvents.RenderedStep"/>
        private void OnRenderedStep(object? sender, RenderedStepEventArgs e)
        {
            // the map's seasonal change is drawn right after each map layer, so it only needs to know which part of the world is being drawn
            switch (e.Step)
            {
                // falling particles go with the game's own weather, so the game's lighting darkens them like its own rain and snow
                case RenderSteps.World_Weather:
                    this.DrawParticles(e.SpriteBatch);
                    return;

                case RenderSteps.World_Background:
                    this.Tiles.SetStep(WorldDrawStep.Buildings);
                    break;

                case RenderSteps.World_Sorted:
                    this.Tiles.SetStep(WorldDrawStep.None);
                    return;

                case RenderSteps.World_AlwaysFront:
                    this.Tiles.EndWorldDraw();
                    return;

                default:
                    return;
            }

            // paths worn into the snow are part of the ground itself, so fallen leaves lie on top of them (solid pixels: only where
            // the ground is snow, never on floors or tilled soil the player made)
            try
            {
                GameLocation? location = Game1.currentLocation;
                if (this.Config.EnableSnowPaths && location != null && this.GetDrawBlocker(location, inMapScreenshots: true, weatherEffect: true) is null)
                {
                    SeasonTileTarget target = this.GetTileTarget(location, this.Config.EnableMapChanges || this.PreviewActive);
                    List<Microsoft.Xna.Framework.Rectangle>? buildingAreas = null; // (only worked out if part of the paths is redrawn this frame)
                    this.Paths.Draw(e.SpriteBatch, location, (int x, int y, out Microsoft.Xna.Framework.Color snow) =>
                    {
                        buildingAreas ??= GetBuildingAreas(location);
                        return this.TryGetOpenSnow(location, target, buildingAreas, x, y, out snow);
                    });
                }
            }
            catch (Exception ex)
            {
                if (!this.LoggedFootprintError)
                {
                    this.LoggedFootprintError = true;
                    this.Monitor.Log($"Error while drawing the paths worn into the snow (repeats are hidden until tomorrow). Technical details:\n{ex}", LogLevel.Error);
                }
            }

            // leaves, petals and flowers go right after the game draws the ground, so they're under shadows, cliffs, buildings, crops and characters
            try
            {
                GameLocation? location = Game1.currentLocation;
                if (location is null || this.GetDrawBlocker(location, inMapScreenshots: true, weatherEffect: true) != null)
                {
                    this.Ground.Hide();
                    return;
                }

                bool enabled = this.Config.EnableMapChanges || this.PreviewActive;
                if (this.PreviewActive)
                    this.Ground.Draw(e.SpriteBatch, this.GroundTexture, this.ParticleTexture, this.PreviewInfo, this.Config, location, enabled);
                else
                    this.Ground.Draw(e.SpriteBatch, this.GroundTexture, this.ParticleTexture, this.Today, this.Config, location, enabled);
            }
            catch (Exception ex)
            {
                if (!this.LoggedGroundError)
                {
                    this.LoggedGroundError = true;
                    this.Monitor.Log($"Error while drawing ground cover (repeats are hidden until tomorrow). Technical details:\n{ex}", LogLevel.Error);
                }
            }

            // footprints, on the ground (and any fallen leaves), under everything standing on it
            try
            {
                GameLocation? location = Game1.currentLocation;
                if (this.Config.EnableFootprints && this.GroundTexture != null && location != null && this.GetDrawBlocker(location, inMapScreenshots: true, weatherEffect: true) is null)
                    this.Footprints.Draw(e.SpriteBatch, this.GroundTexture, location);
            }
            catch (Exception ex)
            {
                if (!this.LoggedFootprintError)
                {
                    this.LoggedFootprintError = true;
                    this.Monitor.Log($"Error while drawing footprints in the snow (repeats are hidden until tomorrow). Technical details:\n{ex}", LogLevel.Error);
                }
            }
        }

        /// <inheritdoc cref="IDisplayEvents.RenderingStep"/>
        private void OnRenderingStep(object? sender, RenderingStepEventArgs e)
        {
            switch (e.Step)
            {
                // the game is about to draw the ground: decide what the map shows this frame
                case RenderSteps.World_Background:
                    try
                    {
                        GameLocation? location = Game1.currentLocation;
                        if (location is null || this.GetDrawBlocker(location, inMapScreenshots: true) != null)
                            this.Tiles.BeginWorldDraw(null, SeasonTileTarget.None);
                        else
                        {
                            bool enabled = this.Config.EnableMapChanges || this.PreviewActive;
                            this.Tiles.BeginWorldDraw(location, this.GetTileTarget(location, enabled));
                        }
                    }
                    catch (Exception ex)
                    {
                        this.Tiles.EndWorldDraw();
                        if (!this.LoggedGroundError)
                        {
                            this.LoggedGroundError = true;
                            this.Monitor.Log($"Error while preparing the map's seasonal change (repeats are hidden until tomorrow). Technical details:\n{ex}", LogLevel.Error);
                        }
                    }
                    break;

                // the sorted world (including the Front layer) and then the AlwaysFront layer
                case RenderSteps.World_Sorted:
                    this.Tiles.SetStep(WorldDrawStep.Sorted);
                    break;

                case RenderSteps.World_AlwaysFront:
                    this.Tiles.SetStep(WorldDrawStep.AlwaysFront);
                    break;
            }
        }

        /// <inheritdoc cref="IContentEvents.AssetRequested"/>
        private void OnAssetRequested(object? sender, AssetRequestedEventArgs e)
        {
            try
            {
                this.Blender.OnAssetRequested(e);
            }
            catch (Exception ex)
            {
                this.Monitor.LogOnce($"Error while preparing a seasonal tree or building texture (it keeps its normal look). Technical details:\n{ex}", LogLevel.Error);
            }
        }

        /// <inheritdoc cref="IContentEvents.AssetsInvalidated"/>
        private void OnAssetsInvalidated(object? sender, AssetsInvalidatedEventArgs e)
        {
            try
            {
                this.Tiles.OnAssetsInvalidated(e.NamesWithoutLocale);
                this.Ground.OnAssetsInvalidated(e.NamesWithoutLocale);
            }
            catch (Exception ex)
            {
                this.Monitor.LogOnce($"Error while noting that another mod changed a tile sheet. Technical details:\n{ex}", LogLevel.Error);
            }
        }

        /****
        ** Console commands
        ****/
        /// <summary>Handle the <c>gs_status</c> console command.</summary>
        /// <param name="command">The command name.</param>
        /// <param name="args">The command arguments.</param>
        private void OnStatusCommand(string command, string[] args)
        {
            try
            {
                if (!Context.IsWorldReady)
                {
                    this.Monitor.Log("Load a save first: gs_status shows the in-game date and weather.", LogLevel.Info);
                    return;
                }

                this.RefreshDates(force: true);

                WorldDate today = new(Game1.year, Game1.season, Game1.dayOfMonth);
                SeasonCalendar.GetTomorrow(this.Config, out WorldDate tomorrow);

                string? forecast = Context.IsMainPlayer ? Game1.weatherForTomorrow : Game1.netWorldState.Value.WeatherForTomorrow;
                string forecastText = forecast is null
                    ? "unknown"
                    : $"'{forecast}' (the TV shows '{Game1.getWeatherModificationsForDate(tomorrow, forecast)}')";
                string todayWeather = Game1.netWorldState.Value.GetWeatherForLocation(LocationContexts.DefaultId).Weather ?? "unknown";

                StringBuilder report = new();
                report.AppendLine("Gradual Seasons status");
                report.AppendLine($"  Date:       {Game1.season} {Game1.dayOfMonth}, year {Game1.year}{SeasonCalendar.DescribeMonth()} (day {Game1.stats.DaysPlayed} of this save)");
                report.AppendLine($"  Today:      {this.Today.Describe()}{this.DescribeStrength(this.Today)}");
                report.AppendLine($"  Tomorrow:   {tomorrow.Season} {tomorrow.DayOfMonth}: {this.Tomorrow.Describe()}{this.DescribeStrength(this.Tomorrow)}");
                report.AppendLine($"  Forecast:   tomorrow in the valley is {forecastText}");
                report.AppendLine($"  Mod change: {this.DescribeDecision(today)}");
                report.AppendLine($"  Weather:    today in the valley is '{todayWeather}'");
                report.AppendLine($"  This place: {Game1.currentLocation?.NameOrUniqueName ?? "none"} (the name to use in SkipLocations to leave it alone)");
                report.AppendLine($"  Particles:  {this.DescribeParticlesHere()}");
                report.AppendLine($"  Map:        {this.DescribeMapHere()}");
                report.AppendLine($"  Ground:     {this.DescribeGroundHere()}");
                report.AppendLine($"  Footprints: {(this.Config.EnableFootprints ? (Game1.currentLocation is GameLocation here ? $"on, {this.Footprints.CountPrints(here)} in the snow here" : "on") : "turned off in the config (EnableFootprints)")}");
                report.AppendLine($"  Snow paths: {(this.Config.EnableSnowPaths ? (Game1.currentLocation is GameLocation there ? $"on, {this.Paths.CountPathCells(there)} worn cells here ({SnowPaths.CellSize}x{SnowPaths.CellSize} pixels each)" : "on") : "turned off in the config (EnableSnowPaths)")}");
                report.AppendLine($"  Trees:      {(this.Config.EnableTreeAndBuildingChanges || this.Config.EnableRoofSnow ? this.Blender.Status : "turned off in the config")} (trees and roofs follow the real date, not gs_preview)");
                report.AppendLine($"  Preview:    {(this.PreviewActive ? $"on, showing {this.PreviewSeason} {this.PreviewDay} ({this.PreviewInfo.Describe()})" : "off")}");
                report.Append(
                    $"  Config:     season changes spring-summer {OnOff(this.Config.EnableSpringToSummer)}, summer-fall {OnOff(this.Config.EnableSummerToFall)}, fall-winter {OnOff(this.Config.EnableFallToWinter)}, winter-spring {OnOff(this.Config.EnableWinterToSpring)}, "
                    + $"weather changes {OnOff(this.Config.EnableWeatherChanges)} (late-fall snow {OnOff(this.Config.WeatherSnowInLateFall)}, thaw and cold snaps {OnOff(this.Config.WeatherThawAndColdSnaps)}, snowfall in early spring {OnOff(this.Config.EnableSpringSnowfall)}, storms {OnOff(this.Config.WeatherStorms)}), particles {OnOff(this.Config.EnableParticles)} (snow {OnOff(this.Config.EnableFallingSnow)}, leaves {OnOff(this.Config.EnableFallingLeaves)}, petals {OnOff(this.Config.EnableFallingPetals)}), "
                    + $"map changes {OnOff(this.Config.EnableMapChanges)} (water {OnOff(this.Config.EnableWaterChanges)}, buildings, cliffs and map trees {OnOff(this.Config.EnableMapBuildingsAndTrees)}, trees and small things bit by bit {OnOff(this.Config.ChangeObjectsBitByBit)}, fallen leaves {OnOff(this.Config.EnableFallenLeaves)}, summer flowers {OnOff(this.Config.EnableSummerFlowers)}, the farm {OnOff(this.Config.EnableFarmChanges)}, skipped places '{this.Config.SkipLocations}'), "
                    + $"less snowy winter {OnOff(this.Config.LessSnowyWinter)} (snow cover {Fmt.Percent(this.Config.WinterSnowCover)}, bare ground {this.Config.BareGround}, light snow on it {OnOff(this.Config.SnowDusting)}), footprints {OnOff(this.Config.EnableFootprints)}, snow paths {OnOff(this.Config.EnableSnowPaths)}, "
                    + $"trees and buildings {OnOff(this.Config.EnableTreeAndBuildingChanges)}, roof snow {OnOff(this.Config.EnableRoofSnow)}, "
                    + $"ramp {this.Config.RampDays} days, linger {this.Config.LingerDays} days (by change: {DescribeDays(this.Config.RampDaysByChange)} / {DescribeDays(this.Config.LingerDaysByChange)}), strength {Fmt.Num(this.Config.Strength)}, hide key '{this.Config.HideChangesKey}', "
                    + $"max {this.Config.MaxParticles} particles, during festivals {OnOff(this.Config.ShowDuringFestivals)}, debug logging {OnOff(this.Config.DebugLogging)}"
                );

                this.Monitor.Log(report.ToString(), LogLevel.Info);
            }
            catch (Exception ex)
            {
                this.Monitor.Log($"Error while building the status report. Technical details:\n{ex}", LogLevel.Error);
            }
        }

        /// <summary>Handle the <c>gs_preview</c> console command.</summary>
        /// <param name="command">The command name.</param>
        /// <param name="args">The command arguments.</param>
        private void OnPreviewCommand(string command, string[] args)
        {
            try
            {
                // gs_preview off
                if (args.Length == 1 && args[0].Equals("off", StringComparison.OrdinalIgnoreCase))
                {
                    if (this.PreviewActive)
                    {
                        this.PreviewActive = false;
                        this.Monitor.Log("Preview stopped. Particles and ground cover are back to today's date (the preview ones fade or melt away).", LogLevel.Info);
                    }
                    else
                        this.Monitor.Log("No preview is running.", LogLevel.Info);
                    return;
                }

                // gs_preview <season> <day>
                if (args.Length != 2
                    || !TransitionSchedule.TryParseSeason(args[0], out Season season)
                    || !int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int day)
                    || day < 1
                    || day > TransitionSchedule.DaysPerSeason)
                {
                    this.Monitor.Log("Usage: gs_preview <season> <day>, for example 'gs_preview fall 26' (season: spring, summer, fall or winter; day: 1 to 28). Use 'gs_preview off' to stop.", LogLevel.Info);
                    return;
                }

                this.PreviewSeason = season;
                this.PreviewDay = day;
                this.PreviewInfo = SeasonCalendar.OnlyIfEnabled(TransitionSchedule.Get(season, day, TransitionSchedule.RampDaysFor(season, this.Config), TransitionSchedule.LingerDaysFor(season, this.Config)), this.Config);
                this.PreviewActive = true;

                StringBuilder message = new();
                message.Append($"Previewing {season} {day}: {this.PreviewInfo.Describe()}.");
                message.Append($" Particles: {ParticleLayer.DescribeEffect(this.PreviewInfo)}. Ground: {GroundLayer.DescribeEffect(this.PreviewInfo)}.");
                if (!this.PreviewInfo.IsActive)
                    message.Append(" That date isn't in a transition, so nothing extra is drawn.");
                if (this.Config.Strength <= 0f)
                    message.Append(" Strength is 0 in the config, so nothing is drawn.");
                else if (this.Config.MaxParticles <= 0)
                    message.Append(" MaxParticles is 0 in the config, so no particles are drawn.");
                if (!this.Config.EnableParticles || !this.Config.EnableMapChanges)
                    message.Append(" (Some visuals are off in the config, but the preview shows them anyway.)");
                message.Append($" Right now, map: {this.DescribeMapHere()}. Particles: {this.DescribeParticlesHere()}. Ground: {this.DescribeGroundHere()}.");
                message.Append(" Type 'gs_preview off' to stop.");

                this.Monitor.Log(message.ToString(), LogLevel.Info);
            }
            catch (Exception ex)
            {
                this.Monitor.Log($"Error while starting the preview. Technical details:\n{ex}", LogLevel.Error);
            }
        }

        /****
        ** Config
        ****/
        /// <summary>Read <c>config.json</c>, falling back to the defaults if it can't be read.</summary>
        private ModConfig LoadConfig()
        {
            ModConfig config;
            try
            {
                config = this.Helper.ReadConfig<ModConfig>();
            }
            catch (Exception ex)
            {
                this.Monitor.Log($"Couldn't read config.json, so the default settings are used for now. Fix or delete the file to change the settings. Technical details:\n{ex}", LogLevel.Warn);
                config = new ModConfig();
            }

            if (config.Clamp())
                this.Monitor.Log($"Some config.json values were out of range and are being treated as: RampDays {config.RampDays} (0-{ModConfig.MaxRampDays}), LingerDays {config.LingerDays} (0-{ModConfig.MaxLingerDays}), Strength {Fmt.Num(config.Strength)} (0-2), MaxParticles {config.MaxParticles} (0-{ModConfig.MaxParticleLimit}).", LogLevel.Warn);

            return config;
        }

        /// <summary>Add the config page to Generic Mod Config Menu, if it's installed.</summary>
        private void RegisterConfigMenu()
        {
            IGenericModConfigMenuApi? api = this.Helper.ModRegistry.GetApi<IGenericModConfigMenuApi>(GenericModConfigMenuId);
            if (api is null)
                return;

            IManifest mod = this.ModManifest;
            api.Register(mod, reset: this.ResetConfig, save: this.SaveConfig);

            api.AddParagraph(mod, () => "Seasons blend into each other: in the last days of a season the next season's weather creeps in, and the old season lingers for the first days of the new one.");

            api.AddSectionTitle(mod, () => "Season changes");
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.EnableSpringToSummer,
                setValue: value => this.Config.EnableSpringToSummer = value,
                name: () => "Spring into summer",
                tooltip: () => "Blend spring into summer (summer wildflowers in late spring, the last cherry petals in early summer). Off: spring switches to summer on day 1 like the base game."
            );
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.EnableSummerToFall,
                setValue: value => this.Config.EnableSummerToFall = value,
                name: () => "Summer into fall",
                tooltip: () => "Blend summer into fall (fall colours and falling leaves in late summer). Off: summer switches to fall on day 1 like the base game."
            );
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.EnableFallToWinter,
                setValue: value => this.Config.EnableFallToWinter = value,
                name: () => "Fall into winter",
                tooltip: () => "Blend fall into winter (snow settling in late fall, the last leaves in early winter). Off: fall switches to winter on day 1 like the base game."
            );
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.EnableWinterToSpring,
                setValue: value => this.Config.EnableWinterToSpring = value,
                name: () => "Winter into spring",
                tooltip: () => "Blend winter into spring (the thaw in late winter, the last snow in early spring). Off: winter switches to spring on day 1 like the base game."
            );

            api.AddSectionTitle(mod, () => "Weather");
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.EnableWeatherChanges,
                setValue: value => this.Config.EnableWeatherChanges = value,
                name: () => "Change the weather",
                tooltip: () => "Let transitions change tomorrow's forecast (for example rain turning to snow in late fall). In multiplayer only the host's setting matters."
            );
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.WeatherSnowInLateFall,
                setValue: value => this.Config.WeatherSnowInLateFall = value,
                name: () => "Snow in late fall",
                tooltip: () => "Rain and storms may turn to snow in late fall, with the odd early snow day. Snow doesn't water crops, so turn this off if you'd rather water your fall crops with the rain. Needs 'Change the weather'."
            );
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.WeatherThawAndColdSnaps,
                setValue: value => this.Config.WeatherThawAndColdSnaps = value,
                name: () => "Thaw and cold snaps",
                tooltip: () => "Snow may turn to rain as the thaw starts in late winter, and rain back to snow in an early-spring cold snap. Needs 'Change the weather'."
            );
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.EnableSpringSnowfall,
                setValue: value => this.Config.EnableSpringSnowfall = value,
                name: () => "Snowfall in early spring",
                tooltip: () => "Snow can still fall in the first days of spring: light flurries on dry days, and the odd cold snap turning rain into a snow day. Off: no snow falls in spring, while the last snow on the ground still melts away gradually."
            );
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.WeatherStorms,
                setValue: value => this.Config.WeatherStorms = value,
                name: () => "Storms",
                tooltip: () => "Rain may turn into a thunderstorm in late spring and early fall, and storms calm in late summer. Needs 'Change the weather'."
            );

            api.AddSectionTitle(mod, () => "Particles");
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.EnableParticles,
                setValue: value => this.Config.EnableParticles = value,
                name: () => "Show particles",
                tooltip: () => "Draw the cosmetic snow flurries, sleet, leaves and petals."
            );
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.EnableFallingSnow,
                setValue: value => this.Config.EnableFallingSnow = value,
                name: () => "Falling snow",
                tooltip: () => "Snow flurries and sleet in late fall, late winter and early spring. Needs 'Show particles'."
            );
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.EnableFallingLeaves,
                setValue: value => this.Config.EnableFallingLeaves = value,
                name: () => "Falling leaves",
                tooltip: () => "Autumn leaves drifting down from the trees in late summer and early winter. Needs 'Show particles'."
            );
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.EnableFallingPetals,
                setValue: value => this.Config.EnableFallingPetals = value,
                name: () => "Falling petals",
                tooltip: () => "The last cherry petals drifting down in early summer. Needs 'Show particles'."
            );
            api.AddNumberOption(
                mod,
                getValue: () => this.Config.MaxParticles,
                setValue: value => this.Config.MaxParticles = value,
                name: () => "Max particles",
                tooltip: () => "The most particles of one kind on screen at once (leaves and petals use a third of this). Lower it if the game slows down.",
                min: 0,
                max: 500,
                interval: 10
            );
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.ShowDuringFestivals,
                setValue: value => this.Config.ShowDuringFestivals = value,
                name: () => "Show during festivals",
                tooltip: () => "Also draw particles and the map changes while a festival is running."
            );

            api.AddSectionTitle(mod, () => "The map");
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.EnableMapChanges,
                setValue: value => this.Config.EnableMapChanges = value,
                name: () => "Change the map",
                tooltip: () => "The map gradually turns into the next season before it arrives: the game's own next-season ground, cliffs, pond banks, town roofs and big map trees appear in natural patches (snow settling in late fall, the thaw in late winter), ponds and rivers slowly change colour, and fallen leaves, petals and flowers appear. The old season fades out the same way early in the new one. Cosmetic only."
            );
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.EnableWaterChanges,
                setValue: value => this.Config.EnableWaterChanges = value,
                name: () => "Change water colour",
                tooltip: () => "Ponds, rivers and the sea slowly take on the next season's colour. Off: the water keeps this season's colour until the season changes (their banks still change with the ground). Needs 'Change the map'."
            );
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.EnableMapBuildingsAndTrees,
                setValue: value => this.Config.EnableMapBuildingsAndTrees = value,
                name: () => "Buildings, cliffs and map trees",
                tooltip: () => "The things standing on the map change gradually too: the town's buildings and roofs, cliffs, fences, the big trees drawn on the map, signs and stalls. Off: only the ground changes gradually, and those switch on day 1 like in the plain game. Turn this off if you use a mod that redraws them in 3D, like Dynamic Shader's 3D Perspective, which can't show these changes. Needs 'Change the map'."
            );
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.ChangeObjectsBitByBit,
                setValue: value => this.Config.ChangeObjectsBitByBit = value,
                name: () => "Trees and small things bit by bit",
                tooltip: () => "Trees and small things drawn on the map, like bushes, market stalls, signs and rocks, change bit by bit all over in small leaf-sized clumps, like the game's own trees, instead of a patch edge cutting straight through them. The ground around them still changes in patches. Needs 'Change the map'."
            );
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.EnableFallenLeaves,
                setValue: value => this.Config.EnableFallenLeaves = value,
                name: () => "Fallen leaves and petals",
                tooltip: () => "Fallen leaves gather under the trees in late summer and early winter, and cherry petals in early summer. Needs 'Change the map'."
            );
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.EnableSummerFlowers,
                setValue: value => this.Config.EnableSummerFlowers = value,
                name: () => "Summer flowers",
                tooltip: () => "Summer wildflowers and deep green grass sprout in late spring. Needs 'Change the map'."
            );
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.EnableFarmChanges,
                setValue: value => this.Config.EnableFarmChanges = value,
                name: () => "Change the farm",
                tooltip: () => "The farm changes too: its map, the fallen leaves and flowers, and the particles. Off: the farm keeps the game's normal look until the season changes (trees and roof snow have their own settings)."
            );
            api.AddTextOption(
                mod,
                getValue: () => this.Config.SkipLocations,
                setValue: value => this.Config.SkipLocations = value,
                name: () => "Skip these places",
                tooltip: () => "Places to leave alone (no map changes, ground details or particles), as names separated by commas, like 'Mountain, Custom_ESNorth'. Type gs_status in the SMAPI console to see the name of the place you're in."
            );

            api.AddSectionTitle(mod, () => "Winter");
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.LessSnowyWinter,
                setValue: value => this.Config.LessSnowyWinter = value,
                name: () => "Less snowy winter",
                tooltip: () => "Keep patches of bare ground clear of snow all winter, instead of the game's all-white winter. How much snow there is: 'Snow cover'. The patches shrink on snowy days and turn green first when the thaw comes. Roofs, trees, rocks and cliffs keep their snow. Needs 'Change the map'."
            );
            api.AddNumberOption(
                mod,
                getValue: () => this.Config.WinterSnowCover,
                setValue: value => this.Config.WinterSnowCover = value,
                name: () => "Snow cover",
                tooltip: () => "How much of the ground snow covers in a less snowy winter (turn on 'Less snowy winter'). 70% leaves a few bare patches here and there; lower leaves more bare ground. 100% is all of it, like the game's normal winter.",
                min: 0f,
                max: 1f,
                interval: 0.05f,
                formatValue: value => (value * 100f).ToString("0", CultureInfo.InvariantCulture) + "%"
            );
            api.AddTextOption(
                mod,
                getValue: () => this.Config.BareGround,
                setValue: value => this.Config.BareGround = value,
                name: () => "Bare ground",
                tooltip: () => "How the bare ground looks in a less snowy winter. Dead grass: the game's autumn ground fades to dull, dry winter grass over the first days of winter. Green grass: the game's own green grass, a little muted. Autumn: the game's orange autumn ground.",
                allowedValues: new[] { ModConfig.DeadGrass, ModConfig.GreenGrass, ModConfig.AutumnGround },
                formatAllowedValue: value => value switch
                {
                    ModConfig.GreenGrass => "Green grass",
                    ModConfig.AutumnGround => "Autumn",
                    _ => "Dead grass"
                }
            );
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.SnowDusting,
                setValue: value => this.Config.SnowDusting = value,
                name: () => "Light snow on bare ground",
                tooltip: () => "In a less snowy winter, the bare ground keeps a light dusting of snow (slightly covered) instead of being fully bare."
            );
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.EnableFootprints,
                setValue: value => this.Config.EnableFootprints = value,
                name: () => "Footprints in the snow",
                tooltip: () => "You, other players, villagers, pets and farm animals leave footprints in the snow, which fade over a few hours (faster while it's snowing). They show wherever the ground looks snowy: all winter, and on the snow patches as the snow comes and goes."
            );
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.EnableSnowPaths,
                setValue: value => this.Config.EnableSnowPaths = value,
                name: () => "Worn paths in the snow",
                tooltip: () => "The ways people and animals keep walking wear into trodden paths in the snow, in the light blue of the game's own snowy paths (with boot dents where they're busiest), which build up over the days, while places nobody walks keep their fresh snow. Paths fade a little each night and a lot after fresh snow."
            );

            api.AddSectionTitle(mod, () => "Trees and buildings");
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.EnableTreeAndBuildingChanges,
                setValue: value => this.Config.EnableTreeAndBuildingChanges = value,
                name: () => "Change trees",
                tooltip: () => "Trees gradually take on the next season's look (leaves turning in late summer, leaves dropping and snow settling in late fall, buds in late winter) instead of switching on day 1. This edits their textures in memory only; turning it off restores them right away."
            );
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.EnableRoofSnow,
                setValue: value => this.Config.EnableRoofSnow = value,
                name: () => "Snow on roofs",
                tooltip: () => "Snow builds up on the farmhouse and farm building roofs through late fall, stays all winter and melts in early spring (the game gives them no winter look). Turn this off if another mod already gives your buildings a winter look. In memory only; turning it off restores them right away."
            );

            api.AddSectionTitle(mod, () => "Transition timing");
            api.AddNumberOption(
                mod,
                getValue: () => this.Config.RampDays,
                setValue: value => this.Config.RampDays = value,
                name: () => "Ramp days",
                tooltip: () => "How many days at the end of each season the next season creeps in (0 turns it off). The default 7 means days 22 to 28. To give one season change different days (like a longer autumn), set RampDaysByChange in config.json.",
                min: 0,
                max: ModConfig.MaxRampDays,
                interval: 1
            );
            api.AddNumberOption(
                mod,
                getValue: () => this.Config.LingerDays,
                setValue: value => this.Config.LingerDays = value,
                name: () => "Linger days",
                tooltip: () => "How many days at the start of each season the previous season lingers (0 turns it off). The default 3 means days 1 to 3. To give one season change different days, set LingerDaysByChange in config.json.",
                min: 0,
                max: ModConfig.MaxLingerDays,
                interval: 1
            );
            api.AddNumberOption(
                mod,
                getValue: () => this.Config.Strength,
                setValue: value => this.Config.Strength = value,
                name: () => "Strength",
                tooltip: () => "Multiplies every weather chance and particle count: 0 = off, 1 = normal, 2 = double.",
                min: 0f,
                max: ModConfig.MaxStrength,
                interval: 0.05f,
                formatValue: value => value.ToString("0.00", CultureInfo.InvariantCulture) + "x"
            );

            api.AddSectionTitle(mod, () => "Controls");
            api.AddKeybindList(
                mod,
                getValue: () => this.Config.HideChangesKey,
                setValue: value => this.Config.HideChangesKey = value,
                name: () => "Hold to hide the changes",
                tooltip: () => "While you hold this key, the map, the ground details and the particles look like the plain game, so you can compare (trees and roof snow stay as they are). Not set by default."
            );

            api.AddSectionTitle(mod, () => "Troubleshooting");
            api.AddBoolOption(
                mod,
                getValue: () => this.Config.DebugLogging,
                setValue: value => this.Config.DebugLogging = value,
                name: () => "Debug logging",
                tooltip: () => "Show every weather decision in the SMAPI console (normally they only go to the log file)."
            );
        }

        /// <summary>Reset the config to its defaults (called by Generic Mod Config Menu).</summary>
        private void ResetConfig()
        {
            try
            {
                this.Config = new ModConfig();
                this.ApplyConfig();
            }
            catch (Exception ex)
            {
                this.Monitor.Log($"Error while resetting the config. Technical details:\n{ex}", LogLevel.Error);
            }
        }

        /// <summary>Save the config (called by Generic Mod Config Menu).</summary>
        private void SaveConfig()
        {
            try
            {
                this.Config.Clamp();
                this.Helper.WriteConfig(this.Config);
                this.ApplyConfig();
            }
            catch (Exception ex)
            {
                this.Monitor.Log($"Error while saving the config. Technical details:\n{ex}", LogLevel.Error);
            }
        }

        /// <summary>Recalculate everything that depends on the config.</summary>
        private void ApplyConfig()
        {
            this.SkippedLocations = this.Config.GetSkippedLocations();
            if (this.PreviewActive)
                this.PreviewInfo = SeasonCalendar.OnlyIfEnabled(TransitionSchedule.Get(this.PreviewSeason, this.PreviewDay, TransitionSchedule.RampDaysFor(this.PreviewSeason, this.Config), TransitionSchedule.LingerDaysFor(this.PreviewSeason, this.Config)), this.Config);
            if (Context.IsWorldReady)
                this.RefreshDates(force: true);

            this.Monitor.Log("Config updated.", LogLevel.Trace);
        }

        /****
        ** Helpers
        ****/
        /// <summary>Recalculate today's and tomorrow's transition state if the date changed.</summary>
        /// <param name="force">Whether to recalculate even if the date didn't change.</param>
        private void RefreshDates(bool force)
        {
            int dateKey = (Game1.year * WorldDate.DaysPerYear + (int)Game1.season * WorldDate.DaysPerMonth + Game1.dayOfMonth) * 4 + SeasonCalendar.GetMonth();
            bool dateChanged = dateKey != this.LastDateKey;
            if (!force && !dateChanged)
                return;

            this.LastDateKey = dateKey;
            this.Today = SeasonCalendar.GetToday(this.Config);
            this.Tomorrow = SeasonCalendar.GetTomorrow(this.Config, out _);

            if (dateChanged)
                this.Monitor.Log($"Date is {Game1.season} {Game1.dayOfMonth}, year {Game1.year}{SeasonCalendar.DescribeMonth()}. Today: {this.Today.Describe()}. Tomorrow: {this.Tomorrow.Describe()}.", this.Config.DebugLogging ? LogLevel.Info : LogLevel.Trace);

            // trees and buildings follow the date too (this only reloads textures when the blend actually changes)
            this.Blender.Update(this.Config);
            this.LastSeason = Game1.season;
        }

        /// <summary>Make trees and wind debris match the season after it was changed mid-day by a console command (the game normally does this overnight).</summary>
        private void RefreshSeasonalWorld()
        {
            Utility.ForEachLocation(location =>
            {
                foreach (TerrainFeature feature in location.terrainFeatures.Values)
                {
                    switch (feature)
                    {
                        // a tree remembers its own season (normally updated overnight or when you enter the location), so update
                        // that first; resetting only the texture would reload the old season's look
                        case Tree tree:
                            tree.performPlayerEntryAction();
                            break;

                        case Grass grass:
                            grass.loadSprite();
                            break;
                    }
                }

                foreach (LargeTerrainFeature feature in location.largeTerrainFeatures)
                {
                    if (feature is Bush bush)
                        bush.setUpSourceRect();
                }
                return true;
            }, includeInteriors: false);

            if (Game1.isDebrisWeather)
                Game1.populateDebrisWeatherArray();

            this.Monitor.Log("The season changed mid-day (probably a console command), so trees and wind debris were refreshed to match it.", LogLevel.Trace);
        }

        /// <summary>Get which other season's map tiles to show in a location right now.</summary>
        /// <param name="location">The location.</param>
        /// <param name="enabled">Whether the map change is wanted at all.</param>
        private SeasonTileTarget GetTileTarget(GameLocation location, bool enabled)
        {
            if (!enabled)
                return SeasonTileTarget.None;

            VanillaWeather weather = VanillaWeather.For(location);
            return this.PreviewActive
                ? SeasonTileLayer.ComputeTarget(this.PreviewInfo, this.Config, weather)
                : SeasonTileLayer.ComputeTarget(this.Today, this.Config, weather);
        }

        /// <summary>Describe the map's seasonal change in the current location, for the console commands.</summary>
        private string DescribeMapHere()
        {
            if (!this.Config.EnableMapChanges && !this.PreviewActive)
                return "turned off in the config (EnableMapChanges)";

            GameLocation? location = Game1.currentLocation;
            string? blocker = this.GetDrawBlocker(location);
            if (location is null || blocker != null)
                return $"not drawn here because {blocker ?? "there's no location"}";

            return SeasonTileLayer.Describe(this.GetTileTarget(location, enabled: true));
        }

        /// <summary>Get why the mod's visuals can't be drawn in a location right now, or <c>null</c> if they can.</summary>
        /// <param name="location">The location to check.</param>
        /// <param name="inMapScreenshots">Whether this visual belongs in the game's map screenshots (true for things on the map itself, false for particles, which are drawn across the screen and would repeat in every part of the screenshot).</param>
        /// <param name="weatherEffect">Whether this visual is a weather effect (falling particles, and leaves, petals and flowers on the ground), which is left out where it never rains or snows.</param>
        /// <remarks>This runs every frame, so it only returns constant strings (no allocations).</remarks>
        private string? GetDrawBlocker(GameLocation? location, bool inMapScreenshots = false, bool weatherEffect = false)
        {
            if (!Context.IsWorldReady || location is null)
                return "the world isn't ready";
            if (!location.IsOutdoors)
                return "you're indoors";
            if (location is Summit)
                return "the summit has its own sky";
            if (!this.Config.EnableFarmChanges && location.IsFarm)
                return "the farm is turned off in the config (EnableFarmChanges)";
            if (this.SkippedLocations.Count > 0 && (this.SkippedLocations.Contains(location.NameOrUniqueName) || this.SkippedLocations.Contains(location.Name)))
                return "this place is turned off in the config (SkipLocations)";
            if (this.Config.HideChangesKey.IsDown())
                return "the hide key is held (HideChangesKey)";
            if (SeasonLock.KeepsOwnSeason(location))
                return "this area keeps its own season";
            if (weatherEffect && SeasonLock.HasDryClimate(location))
                return "this area's climate never brings rain or snow";
            if (!this.Config.ShowDuringFestivals && Game1.isFestival())
                return "a festival is running (see ShowDuringFestivals)";
            if (Game1.IsFakedBlackScreen())
                return "the screen is blacked out";
            if (!inMapScreenshots && Game1.game1.takingMapScreenshot)
                return "a map screenshot is being taken";
            return null;
        }

        /// <summary>Describe what particles are showing in the current location, for the console commands.</summary>
        private string DescribeParticlesHere()
        {
            TransitionInfo shown = this.PreviewActive ? this.PreviewInfo : this.Today;
            string effect = ParticleLayer.DescribeEffect(shown);

            if (this.ParticleTexture is null)
                return "disabled (the sprites couldn't be created; see the earlier error)";
            if (!this.Config.EnableParticles && !this.PreviewActive)
                return "turned off in the config";

            GameLocation? location = Game1.currentLocation;
            string? blocker = this.GetDrawBlocker(location, weatherEffect: true);
            if (location is null || blocker != null)
                return $"{effect}; not drawn here because {blocker ?? "there's no location"}";

            VanillaWeather weather = VanillaWeather.For(location);
            ParticleTargets targets = ParticleLayer.ComputeTargets(shown, this.Config, weather, this.Ground.GetTreeShareOnScreen(location));
            this.Particles.GetScreenStatus(out _, out int alive);

            StringBuilder text = new();
            text.Append($"{effect}; target here in {location.NameOrUniqueName}: {ParticleLayer.DescribeTargets(targets)} ({alive} alive right now)");
            if (weather.Snowing)
                text.Append("; vanilla snow is falling, so no extra flakes");
            if (weather.DebrisType != VanillaWeather.NoDebris)
                text.Append("; vanilla wind debris is blowing, so that kind isn't doubled");
            if (weather.GreenRain)
                text.Append("; it's Green Rain, so nothing is added");
            return text.ToString();
        }

        /// <summary>Describe the ground cover in the current location, for the console commands.</summary>
        private string DescribeGroundHere()
        {
            TransitionInfo shown = this.PreviewActive ? this.PreviewInfo : this.Today;
            string effect = GroundLayer.DescribeEffect(shown);

            if (this.GroundTexture is null && this.ParticleTexture is null)
                return "disabled (the sprites couldn't be created; see the earlier error)";
            if (!this.Config.EnableMapChanges && !this.PreviewActive)
                return "turned off in the config";

            GameLocation? location = Game1.currentLocation;
            string? blocker = this.GetDrawBlocker(location, weatherEffect: true);
            if (location is null || blocker != null)
                return $"{effect}; not drawn here because {blocker ?? "there's no location"}";

            GroundCoverTarget target = GroundLayer.ComputeTarget(shown, this.Config, VanillaWeather.For(location));
            if (target.Kind == GroundCoverKind.None)
                return $"{effect}; nothing on the ground here today";

            this.Ground.GetScreenStatus(out GroundCoverKind drawnKind, out float drawnCoverage);
            return $"{effect}; {GroundLayer.GetName(target.Kind)} on {Fmt.Percent(target.Coverage)} of the open ground here (drawn right now: {GroundLayer.GetName(drawnKind)} at {Fmt.Percent(drawnCoverage)}; it catches up over a few seconds)";
        }

        /// <summary>Describe the mod's weather decision for today, for the status command.</summary>
        /// <param name="today">Today's date.</param>
        private string DescribeDecision(WorldDate today)
        {
            if (!Context.IsMainPlayer)
                return "none here: only the host's game changes the weather (you're a farmhand)";

            NudgeRecord? decision = this.Nudger.LastDecision;
            if (decision is null || decision.DecidedOnTotalDays != today.TotalDays)
                return "no decision for this date yet (the mod decides when a day starts, so sleep to trigger it)";

            return decision.Changed
                ? $"yes, {decision.TomorrowDate} changed from '{decision.OriginalForecast}' to '{decision.FinalForecast}'.\n              {decision.Summary}"
                : $"no change for {decision.TomorrowDate}.\n              {decision.Summary}";
        }

        /// <summary>Describe how the strength setting affects an intensity, like " (x1.50 strength = 1.08)".</summary>
        /// <param name="info">The transition state.</param>
        private string DescribeStrength(in TransitionInfo info)
        {
            if (!info.IsActive)
                return string.Empty;

            return $" (x{Fmt.Num(this.Config.Strength)} strength = {Fmt.Num(info.Intensity * this.Config.Strength)})";
        }

        /// <summary>Format a boolean setting.</summary>
        private static string OnOff(bool value)
        {
            return value ? "on" : "off";
        }

        /// <summary>Format days set for some season changes, like "FallToWinter 10".</summary>
        /// <param name="days">The days by season change.</param>
        private static string DescribeDays(Dictionary<string, int>? days)
        {
            if (days is null || days.Count == 0)
                return "none";

            StringBuilder text = new();
            foreach ((string change, int count) in days)
            {
                if (text.Length > 0)
                    text.Append(", ");
                text.Append(change).Append(' ').Append(count);
            }
            return text.ToString();
        }
    }
}
