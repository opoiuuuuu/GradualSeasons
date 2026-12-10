using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Locations;
using StardewValley.Menus;
using StardewValley.Network;

namespace GSDump
{
    public sealed class DumpPlan
    {
        /// <summary>The save folder to load (a throwaway copy).</summary>
        public string Save { get; set; } = "";
        public int SettleTicks { get; set; } = 150;

        /// <summary>Where tile sheet dumps go (absolute path).</summary>
        public string DumpFolder { get; set; } = "";

        /// <summary>Seasonal tile sheet base names to dump for every season, like "town".</summary>
        public List<string> DumpSheets { get; set; } = new();

        public List<Step> Steps { get; set; } = new();

        /// <summary>The answer key to pick when a mod asks a question (like Gradual Seasons' first-spring question), instead of closing it, "escape" to press Escape on it, or "wait" to leave it on screen for a person to answer.</summary>
        public string? Answer { get; set; }
    }

    /// <summary>Set the date to the evening of <see cref="SetDate"/>, sleep one real night, then dump and take the shots.</summary>
    public sealed class Step
    {
        public string Label { get; set; } = "";
        public string SetDate { get; set; } = "fall 25";
        public bool Dump { get; set; }

        /// <summary>The weather to show: Sun (default), Rain or Storm.</summary>
        public string Weather { get; set; } = "Sun";

        /// <summary>The time of day to show, like 1200 or 2100.</summary>
        public int Time { get; set; } = 1200;

        /// <summary>If set, the weather the game should start the next day with (any weather ID, like a mod's custom weather); use Weather "Keep" to leave it alone after that.</summary>
        public string? TomorrowWeather { get; set; }

        /// <summary>If above 0, the Seasons of Stardew month (1-3) to be in: extra nights from day 28 of this step's season advance the month first.</summary>
        public int SosMonth { get; set; }
        public List<Shot> Shots { get; set; } = new();
    }

    public sealed class Shot
    {
        public string Location { get; set; } = "Town";
        public float Scale { get; set; } = 0.25f;

        /// <summary>If true, capture what's on the screen (with falling particles and lighting) instead of a map screenshot.</summary>
        public bool Screen { get; set; }

        /// <summary>If set with X/Y, log the map tiles in a 9x9 area around that tile (sheet, index, water) instead of nothing extra.</summary>
        public bool Report { get; set; }

        /// <summary>If true, also write the map's ground layer and Gradual Seasons' paving classification as text.</summary>
        public bool MapText { get; set; }

        /// <summary>A console command to run just before the shot (like gs_find_lines).</summary>
        public string? Command { get; set; }

        /// <summary>For a screen capture, the tile to stand on (or -1 for the location's arrival tile).</summary>
        public int X { get; set; } = -1;
        public int Y { get; set; } = -1;

        /// <summary>Tiles to walk the farmer through, in order, before the shot (like [[10,20],[18,20]]), starting on the first.</summary>
        public List<int[]> Walk { get; set; } = new();

        /// <summary>How fast to walk, in screen pixels per tick.</summary>
        public float WalkSpeed { get; set; } = 4f;

        /// <summary>If set, walk this villager along the waypoints instead of the farmer (the farmer stands at X/Y to watch).</summary>
        public string? WalkNpc { get; set; }
    }

    /// <summary>A temporary test tool. It never saves the game.</summary>
    public sealed class ModEntry : Mod
    {
        private enum Phase { Title, Loading, NextStep, GoingHome, Sleeping, Morning, NextShot, Arriving, Walking, Settling, Done }
        private int WalkIndex;
        private bool CommandRun;

        private DumpPlan Plan = new();
        private Phase Current = Phase.Title;
        private int Wait = 180;
        private DateTime Deadline;
        private DateTime WarpStarted;
        private int StepIndex = -1;
        private readonly Queue<Shot> Pending = new();
        private Shot? CurrentShot;
        private GameLocation? Target;
        private bool NewDayStarted;
        private string StatusPath = "";
        private int EventSkips;
        private bool VanillaDumped;
        private string? CaptureName;
        private bool CaptureDone;

        public override void Entry(IModHelper helper)
        {
            this.Plan = helper.Data.ReadJsonFile<DumpPlan>("plan.json") ?? new DumpPlan();
            this.StatusPath = Path.Combine(helper.DirectoryPath, "status.txt");
            File.WriteAllText(this.StatusPath, $"starting: {this.Plan.Steps.Count} steps from save {this.Plan.Save}\n");
            helper.Events.GameLoop.UpdateTicked += this.OnUpdateTicked;
            helper.Events.GameLoop.DayStarted += (_, _) => this.NewDayStarted = true;
            helper.Events.Display.Rendered += this.OnRendered;
        }

        [EventPriority(EventPriority.Low - 100000)] // after every other mod has drawn (like a lighting mod)
        private void OnRendered(object? sender, RenderedEventArgs e)
        {
            if (this.CaptureName is null || this.CaptureDone)
                return;
            try
            {
                GraphicsDevice device = Game1.graphics.GraphicsDevice;
                int width = device.PresentationParameters.BackBufferWidth;
                int height = device.PresentationParameters.BackBufferHeight;
                Color[] pixels = new Color[width * height];
                device.GetBackBufferData(pixels);
                // the back buffer comes back bottom row first on this setup, so turn it the right way up
                Color[] line = new Color[width];
                for (int y = 0; y < height / 2; y++)
                {
                    Array.Copy(pixels, y * width, line, 0, width);
                    Array.Copy(pixels, (height - 1 - y) * width, pixels, y * width, width);
                    Array.Copy(line, 0, pixels, (height - 1 - y) * width, width);
                }
                for (int i = 0; i < pixels.Length; i++)
                    pixels[i].A = 255;
                using Texture2D texture = new(device, width, height);
                texture.SetData(pixels);
                string folder = Path.Combine(this.Plan.DumpFolder, "screens");
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, this.CaptureName + ".png");
                using (FileStream file = File.Create(path))
                    texture.SaveAsPng(file, width, height);
                LocationWeather? here = Game1.currentLocation?.GetWeather();
                this.Status($"captured screen {this.CaptureName} ({width}x{height}); weather {here?.Weather} rain={here?.IsRaining} snow={here?.IsSnowing} wind={here?.IsDebrisWeather}");
            }
            catch (Exception ex)
            {
                this.Status($"couldn't capture the screen: {ex.Message}");
            }
            this.CaptureDone = true;
        }

        private void Status(string text)
        {
            this.Monitor.Log(text, LogLevel.Info);
            File.AppendAllText(this.StatusPath, $"[{DateTime.Now:HH:mm:ss}] {text}\n");
        }

        private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
        {
            try
            {
                if (Game1.options != null)
                    Game1.options.pauseWhenOutOfFocus = false; // in memory only
                if (this.Current == Phase.Done)
                    return;
                if (Context.IsWorldReady && this.Current != Phase.Sleeping)
                    Game1.gameTimeInterval = 0;
                if (this.Wait > 0)
                {
                    this.Wait--;
                    return;
                }
                this.Step();
            }
            catch (Exception ex)
            {
                this.Status("ERROR " + ex);
                this.Finish();
            }
        }

        private void Finish()
        {
            this.Current = Phase.Done;
            File.AppendAllText(this.StatusPath, "DONE\n");
        }

        private void Step()
        {
            switch (this.Current)
            {
                case Phase.Title:
                    if (Game1.activeClickableMenu is TitleMenu && Game1.gameMode == Game1.titleScreenGameMode)
                    {
                        this.Status("loading save " + this.Plan.Save);
                        SaveGame.Load(this.Plan.Save);
                        Game1.exitActiveMenu();
                        this.Current = Phase.Loading;
                    }
                    this.Wait = 30;
                    break;

                case Phase.Loading:
                    if (!Context.IsWorldReady || !this.ClearInterruptions())
                    {
                        this.Wait = 30;
                        break;
                    }
                    this.Status($"loaded: {Game1.currentSeason} {Game1.dayOfMonth} y{Game1.year}");
                    this.Current = Phase.NextStep;
                    this.Wait = 60;
                    break;

                case Phase.NextStep:
                {
                    this.StepIndex++;
                    this.MonthAdvances = 0;
                    if (this.StepIndex >= this.Plan.Steps.Count)
                    {
                        this.Status("all steps done");
                        this.Finish();
                        break;
                    }

                    if (Game1.currentLocation is not FarmHouse)
                    {
                        this.GoHome();
                        this.Current = Phase.GoingHome;
                        this.Deadline = DateTime.Now.AddSeconds(25);
                        this.Wait = 20;
                        break;
                    }
                    this.StartNight();
                    break;
                }

                case Phase.GoingHome:
                    if (DateTime.Now > this.Deadline || this.EventSkips > 20)
                    {
                        this.Status("couldn't settle at home; sleeping where I am");
                        Game1.CurrentEvent?.exitEvent();
                        this.StartNight();
                        break;
                    }
                    if (!this.ClearInterruptions() || Game1.currentLocation is not FarmHouse || Game1.locationRequest != null || Game1.globalFade)
                    {
                        this.Wait = 10;
                        break;
                    }
                    this.StartNight();
                    break;

                case Phase.Sleeping:
                    if (DateTime.Now > this.Deadline)
                    {
                        this.Status("the night never ended; stopping");
                        this.Finish();
                        break;
                    }
                    if (Game1.activeClickableMenu is SaveGameMenu || !this.NewDayStarted || !Context.IsWorldReady)
                        break;
                    if (this.EventSkips > 20)
                    {
                        this.Status($"an event keeps restarting in {Game1.currentLocation?.Name}; going home");
                        Game1.CurrentEvent?.exitEvent();
                        this.GoHome();
                        this.Wait = 120;
                        break;
                    }
                    if (!this.ClearInterruptions() || Game1.globalFade || Game1.fadeToBlack || Game1.locationRequest != null)
                    {
                        this.Wait = 20;
                        break;
                    }
                    string sosMonth = Game1.MasterPlayer?.modData.TryGetValue("MoYu.SeasonsOfStardew/Month", out string? month) == true ? month : "(none)";
                    this.Status($"step {this.Plan.Steps[this.StepIndex].Label}: new day {Game1.currentSeason} {Game1.dayOfMonth} y{Game1.year}; Seasons of Stardew month {sosMonth}");
                    if (this.AdvancingMonth)
                    {
                        this.AdvancingMonth = false;
                        if (Game1.currentLocation is not FarmHouse)
                        {
                            this.GoHome();
                            this.Current = Phase.GoingHome;
                            this.Deadline = DateTime.Now.AddSeconds(25);
                            this.Wait = 20;
                        }
                        else
                        {
                            this.Current = Phase.GoingHome;
                            this.Wait = 30;
                        }
                        break;
                    }
                    this.Current = Phase.Morning;
                    this.Wait = 90;
                    break;

                case Phase.Morning:
                {
                    this.SetWeather();
                    this.SetTime(this.Plan.Steps[this.StepIndex].Time);
                    this.SetWeather();
                    Step current = this.Plan.Steps[this.StepIndex];
                    if (current.Dump)
                        this.DumpSheets(current.Label);
                    this.Pending.Clear();
                    foreach (Shot shot in current.Shots)
                        this.Pending.Enqueue(shot);
                    this.Status($"{this.Pending.Count} shots today");
                    this.Current = Phase.NextShot;
                    break;
                }

                case Phase.NextShot:
                {
                    if (this.Pending.Count == 0)
                    {
                        this.Current = Phase.NextStep;
                        break;
                    }
                    this.CurrentShot = this.Pending.Dequeue();
                    this.CommandRun = false;
                    this.Target = Game1.getLocationFromName(this.CurrentShot.Location);
                    if (this.Target is null)
                    {
                        this.Status($"skip {this.CurrentShot.Location}: no such location");
                        break;
                    }
                    Point tile = new(this.Target.Map.Layers[0].LayerWidth / 2, this.Target.Map.Layers[0].LayerHeight / 2);
                    if (Game1.locationData != null && Game1.locationData.TryGetValue(this.Target.Name, out var data) && data?.DefaultArrivalTile is Point arrival)
                        tile = arrival;
                    this.MarkEventsSeen(this.Target.Name);
                    this.EventSkips = 0;
                    Game1.warpFarmer(this.Target.NameOrUniqueName, tile.X, tile.Y, 2);
                    this.Current = Phase.Arriving;
                    this.WarpStarted = DateTime.Now;
                    this.Deadline = DateTime.Now.AddSeconds(25);
                    this.Wait = 20;
                    break;
                }

                case Phase.Arriving:
                    if (this.EventSkips > 20)
                    {
                        this.Status($"skip {this.CurrentShot?.Location}: an event keeps restarting there");
                        Game1.CurrentEvent?.exitEvent();
                        Game1.warpFarmer("FarmHouse", 9, 9, 2);
                        this.EventSkips = 0;
                        this.Current = Phase.NextShot;
                        this.Wait = 120;
                        break;
                    }
                    if (DateTime.Now > this.Deadline)
                    {
                        this.Status($"skip {this.CurrentShot?.Location}: couldn't get there (now in {Game1.currentLocation?.NameOrUniqueName})");
                        this.Current = Phase.NextShot;
                        break;
                    }
                    if (Game1.currentLocation != null && !ReferenceEquals(Game1.currentLocation, this.Target) && Game1.locationRequest == null && !Game1.globalFade && !Game1.fadeToBlack && DateTime.Now > this.WarpStarted.AddSeconds(5))
                    {
                        this.Status($"skip {this.CurrentShot?.Location}: the game sent me to {Game1.currentLocation.NameOrUniqueName} instead");
                        this.Current = Phase.NextShot;
                        break;
                    }
                    if (!this.ClearInterruptions() || !ReferenceEquals(Game1.currentLocation, this.Target) || Game1.locationRequest != null || Game1.globalFade)
                    {
                        this.Wait = 10;
                        break;
                    }
                    this.SetWeather();
                    Game1.player.Halt();
                    // stand up normally (after a night's sleep the farmer can still be drawn in the sleeping pose)
                    Game1.player.isInBed.Value = false;
                    Game1.player.completelyStopAnimatingOrDoingAction();
                    Game1.player.FarmerSprite.StopAnimation();
                    Game1.player.rotation = 0f;
                    Game1.player.faceDirection(2);
                    if (this.CurrentShot!.Screen && this.CurrentShot.X >= 0)
                        Game1.player.setTileLocation(new Vector2(this.CurrentShot.X, this.CurrentShot.Y));
                    Game1.displayHUD = !this.CurrentShot.Screen;
                    if (this.CurrentShot.Walk.Count > 0)
                    {
                        int[] first = this.CurrentShot.Walk[0];
                        if (!string.IsNullOrEmpty(this.CurrentShot.WalkNpc))
                        {
                            NPC? npc = Game1.getCharacterFromName(this.CurrentShot.WalkNpc);
                            if (npc is null)
                            {
                                this.Status($"skip walking: no villager named {this.CurrentShot.WalkNpc}");
                                this.CurrentShot.Walk.Clear();
                                this.Current = Phase.Settling;
                                this.Wait = this.Plan.SettleTicks;
                                break;
                            }
                            if (!ReferenceEquals(npc.currentLocation, this.Target))
                                Game1.warpCharacter(npc, this.Target!, new Vector2(first[0], first[1]));
                            npc.controller = null;
                            npc.Halt();
                            npc.setTileLocation(new Vector2(first[0], first[1]));
                        }
                        else
                            Game1.player.setTileLocation(new Vector2(first[0], first[1]));
                        this.WalkIndex = 1;
                        this.Current = Phase.Walking;
                        this.Wait = 10;
                        this.Status($"walking {this.CurrentShot.Walk.Count} waypoints in {this.Target!.NameOrUniqueName}");
                        break;
                    }
                    this.Current = Phase.Settling;
                    this.Wait = this.Plan.SettleTicks;
                    this.SettleStarted = System.Diagnostics.Stopwatch.GetTimestamp();
                    break;

                case Phase.Walking:
                {
                    // walk the farmer to the next waypoint (the camera follows), then settle and shoot
                    this.SetWeather();
                    Shot shot = this.CurrentShot!;
                    if (this.WalkIndex >= shot.Walk.Count)
                    {
                        Game1.player.Halt();
                        this.Current = Phase.Settling;
                        this.Wait = 30;
                        this.SettleStarted = System.Diagnostics.Stopwatch.GetTimestamp();
                        this.Status($"walked to {Game1.player.Tile}");
                        break;
                    }
                    int[] next = shot.Walk[this.WalkIndex];
                    Vector2 goal = new(next[0] * 64f, next[1] * 64f);
                    if (!string.IsNullOrEmpty(shot.WalkNpc))
                    {
                        NPC? npc = Game1.getCharacterFromName(shot.WalkNpc);
                        if (npc is null) { this.WalkIndex = shot.Walk.Count; break; }
                        npc.controller = null;
                        Vector2 npcDelta = goal - npc.Position;
                        float npcLength = npcDelta.Length();
                        if (npcLength <= shot.WalkSpeed)
                        {
                            npc.Position = goal;
                            this.WalkIndex++;
                            break;
                        }
                        Vector2 npcStep = npcDelta / npcLength * shot.WalkSpeed;
                        npc.Position += npcStep;
                        npc.faceDirection(Math.Abs(npcStep.X) > Math.Abs(npcStep.Y) ? (npcStep.X > 0 ? 1 : 3) : (npcStep.Y > 0 ? 2 : 0));
                        break;
                    }
                    Vector2 delta = goal - Game1.player.Position;
                    float length = delta.Length();
                    if (length <= shot.WalkSpeed)
                    {
                        Game1.player.Position = goal;
                        this.WalkIndex++;
                        break;
                    }
                    Vector2 step = delta / length * shot.WalkSpeed;
                    Game1.player.Position += step;
                    Game1.player.faceDirection(Math.Abs(step.X) > Math.Abs(step.Y) ? (step.X > 0 ? 1 : 3) : (step.Y > 0 ? 2 : 0));
                    Game1.player.FarmerSprite.animate(Math.Abs(step.X) > Math.Abs(step.Y) ? (step.X > 0 ? 40 : 56) : (step.Y > 0 ? 32 : 48), Game1.currentGameTime ?? new GameTime());
                    break;
                }

                case Phase.Settling:
                {
                    this.SetWeather();
                    string name = $"GSV_{this.Plan.Steps[this.StepIndex].Label}_{Sanitize(this.Target!.NameOrUniqueName)}";
                    if (!string.IsNullOrEmpty(this.CurrentShot!.Command) && !this.CommandRun)
                    {
                        string[] parts = this.CurrentShot.Command.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        // (SMAPI 4 can't run another mod's console command, so call Gradual Seasons' handler for it directly)
                        object? gs = this.Helper.ModRegistry.Get("opoiuuuu.GradualSeasons")?.GetType().GetProperty("Mod")?.GetValue(this.Helper.ModRegistry.Get("opoiuuuu.GradualSeasons"));
                        string handler = parts[0] == "gs_find_lines" ? "OnFindLinesCommand" : parts[0] == "gs_status" ? "OnStatusCommand" : parts[0];
                        gs?.GetType().GetMethod(handler, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)?.Invoke(gs, new object[] { parts[0], parts.Skip(1).ToArray() });
                        this.Status($"ran '{this.CurrentShot.Command}'");
                        this.CommandRun = true;
                        this.Wait = 10;
                        break;
                    }
                    {
                        // (gs_find_lines works a little each frame: wait until it's done)
                        object? gsMod = this.Helper.ModRegistry.Get("opoiuuuu.GradualSeasons")?.GetType().GetProperty("Mod")?.GetValue(this.Helper.ModRegistry.Get("opoiuuuu.GradualSeasons"));
                        if (gsMod?.GetType().GetField("PendingLineCheck", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.GetValue(gsMod) != null)
                        {
                            this.Wait = 10;
                            break;
                        }
                    }
                    if (this.CurrentShot!.Screen)
                    {
                        if (this.CaptureName is null)
                        {
                            this.CaptureName = name + (this.CurrentShot.X >= 0 ? $"_{this.CurrentShot.X}_{this.CurrentShot.Y}" : "") + "_screen";
                            this.CaptureDone = false;
                            this.Wait = 2;
                            break;
                        }
                        if (!this.CaptureDone)
                        {
                            this.Wait = 2;
                            break;
                        }
                        this.CaptureName = null;
                        Game1.displayHUD = true;
                    }
                    else
                    {
                        double tickMs = (System.Diagnostics.Stopwatch.GetTimestamp() - this.SettleStarted) * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Math.Max(1, this.Plan.SettleTicks);
                        long shotStarted = System.Diagnostics.Stopwatch.GetTimestamp();
                        string? file = Game1.game1.takeMapScreenshot(this.CurrentShot!.Scale, name, () => { });
                        double shotMs = (System.Diagnostics.Stopwatch.GetTimestamp() - shotStarted) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                        this.Status($"shot {name}: {file ?? "FAILED"} (tick {tickMs:0.0} ms while settling, map screenshot {shotMs:0} ms)");
                        if (this.CurrentShot.Report && this.CurrentShot.X >= 0)
                            this.ReportTiles(this.Target!, this.CurrentShot.X, this.CurrentShot.Y);
                        if (this.CurrentShot.MapText)
                            this.WriteMapText(this.Target!, name);
                    }
                    this.Current = Phase.NextShot;
                    this.Wait = 15;
                    break;
                }
            }
        }

        /// <summary>Save every season's version of each listed tile sheet as the game uses it today (with every mod's changes), plus the game's own versions once.</summary>
        private void DumpSheets(string label)
        {
            if (string.IsNullOrWhiteSpace(this.Plan.DumpFolder))
                return;

            string folder = Path.Combine(this.Plan.DumpFolder, label);
            Directory.CreateDirectory(folder);
            string vanillaFolder = Path.Combine(this.Plan.DumpFolder, "vanilla");
            Directory.CreateDirectory(vanillaFolder);
            RawContent? raw = this.VanillaDumped ? null : new RawContent(Game1.content.ServiceProvider, Constants.ContentPath);

            int count = 0;
            foreach (string sheet in this.Plan.DumpSheets)
            {
                foreach (string season in new[] { "spring", "summer", "fall", "winter" })
                {
                    string asset = $"Maps/{season}_{sheet}";
                    try
                    {
                        Texture2D texture = Game1.content.Load<Texture2D>(asset);
                        WriteRaw(Path.Combine(folder, $"{season}_{sheet}.raw"), texture);
                        count++;
                    }
                    catch (Exception ex)
                    {
                        this.Status($"couldn't dump {asset}: {ex.Message}");
                    }

                    if (raw != null)
                    {
                        try
                        {
                            using Texture2D vanilla = raw.ReadFresh<Texture2D>($"Maps{Path.DirectorySeparatorChar}{season}_{sheet}");
                            WriteRaw(Path.Combine(vanillaFolder, $"{season}_{sheet}.raw"), vanilla);
                        }
                        catch (Exception ex)
                        {
                            this.Status($"couldn't dump vanilla {asset}: {ex.Message}");
                        }
                    }
                }
            }
            this.VanillaDumped = true;
            raw?.Dispose();
            this.Status($"dumped {count} tile sheets to {folder} (season now {Game1.currentSeason} {Game1.dayOfMonth})");
        }

        private static void WriteRaw(string path, Texture2D texture)
        {
            Color[] pixels = new Color[texture.Width * texture.Height];
            texture.GetData(pixels);
            using FileStream file = File.Create(path);
            using BinaryWriter writer = new(file);
            writer.Write(texture.Width);
            writer.Write(texture.Height);
            foreach (Color c in pixels)
            {
                writer.Write(c.R);
                writer.Write(c.G);
                writer.Write(c.B);
                writer.Write(c.A);
            }
        }

        private sealed class RawContent : ContentManager
        {
            public RawContent(IServiceProvider services, string root)
                : base(services, root) { }

            public T ReadFresh<T>(string relativePath)
            {
                return this.ReadAsset<T>(relativePath, null);
            }
        }

        /// <summary>The Seasons of Stardew month, or 0 if it's not installed.</summary>
        private static int GetSosMonth()
        {
            return Game1.MasterPlayer?.modData.TryGetValue("MoYu.SeasonsOfStardew/Month", out string? month) == true && int.TryParse(month, out int value) ? value : 0;
        }

        /// <summary>When the settling before a shot started (<see cref="System.Diagnostics.Stopwatch"/> timestamp).</summary>
        private long SettleStarted;

        /// <summary>Whether the night being slept only advances the Seasons of Stardew month (no shots after it).</summary>
        private bool AdvancingMonth;

        /// <summary>How many extra nights this step has slept to reach its Seasons of Stardew month.</summary>
        private int MonthAdvances;

        /// <summary>Set the evening of this step's date and sleep one real night.</summary>
        private void StartNight()
        {
            Step step = this.Plan.Steps[this.StepIndex];
            string[] parts = step.SetDate.Split(' ');
            SDate evening = new(int.Parse(parts[1]), parts[0].ToLowerInvariant(), Game1.year);
            int sosMonth = GetSosMonth();
            this.AdvancingMonth = step.SosMonth > 0 && sosMonth > 0 && sosMonth != step.SosMonth && this.MonthAdvances < 5;
            if (this.AdvancingMonth)
            {
                this.MonthAdvances++;
                evening = new SDate(28, parts[0].ToLowerInvariant(), Game1.year);
                this.Status($"step {step.Label}: Seasons of Stardew month {sosMonth}, want {step.SosMonth}; sleeping through day 28 ({this.MonthAdvances})");
            }
            this.SetDate(evening);
            if (!string.IsNullOrWhiteSpace(step.TomorrowWeather))
            {
                Game1.weatherForTomorrow = step.TomorrowWeather;
                Game1.netWorldState.Value.WeatherForTomorrow = step.TomorrowWeather;
                List<string> contexts = new() { "Default" };
                if (Game1.locationContextData != null)
                    contexts.AddRange(Game1.locationContextData.Keys);
                foreach (string contextId in contexts)
                    Game1.netWorldState.Value.GetWeatherForLocation(contextId).WeatherForTomorrow = step.TomorrowWeather;
            }
            this.Status($"step {step.Label}: sleeping from {evening} in {Game1.currentLocation?.Name}" + (string.IsNullOrWhiteSpace(step.TomorrowWeather) ? "" : $" (tomorrow: {step.TomorrowWeather})"));
            this.NewDayStarted = false;
            this.EventSkips = 0;
            Game1.player.isInBed.Value = true;
            Game1.player.sleptInTemporaryBed.Value = Game1.currentLocation is not FarmHouse;
            Game1.currentLocation.answerDialogueAction("Sleep_Yes", null);
            this.Current = Phase.Sleeping;
            this.Deadline = DateTime.Now.AddMinutes(5);
            this.Wait = 60;
        }

        private void GoHome()
        {
            FarmHouse home = Utility.getHomeOfFarmer(Game1.player);
            Point bed = home.GetPlayerBedSpot();
            this.MarkEventsSeen(home.Name);
            this.EventSkips = 0;
            Game1.warpFarmer(home.NameOrUniqueName, bed.X, bed.Y, 2);
        }

        private void ReportTiles(GameLocation location, int cx, int cy)
        {
            var map = location.Map;
            System.Text.StringBuilder text = new();
            // map screenshots of maps with a ScreenshotRegion start at that region's corner: X/Y are picture tiles
            string? region = map.Properties.TryGetValue("ScreenshotRegion", out var regionValue) ? regionValue?.ToString() : null;
            text.AppendLine($"map {map.Layers[0].LayerWidth}x{map.Layers[0].LayerHeight}, ScreenshotRegion: {region ?? "(none)"}");
            if (region != null)
            {
                string[] parts = region.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && int.TryParse(parts[0], out int rx) && int.TryParse(parts[1], out int ry))
                {
                    cx += rx;
                    cy += ry;
                    text.AppendLine($"picture tile -> map tile ({cx}, {cy})");
                }
            }
            text.AppendLine($"tiles around ({cx}, {cy}) in {location.NameOrUniqueName}:");
            foreach (var layer in map.Layers)
            {
                if (!layer.Id.StartsWith("Back") && !layer.Id.StartsWith("Buildings") && !layer.Id.StartsWith("Front") && !layer.Id.StartsWith("AlwaysFront"))
                    continue;
                bool any = false;
                for (int yy = cy - 4; yy <= cy + 4 && !any; yy++)
                    for (int xx = cx - 4; xx <= cx + 4 && !any; xx++)
                        any = xx >= 0 && yy >= 0 && xx < layer.LayerWidth && yy < layer.LayerHeight && layer.Tiles[xx, yy] != null;
                if (!any)
                    continue;
                for (int y = cy - 4; y <= cy + 4; y++)
                {
                    System.Text.StringBuilder line = new($"  {layer.Id,-10} y{y,3}: ");
                    for (int x = cx - 4; x <= cx + 4; x++)
                    {
                        if (x < 0 || y < 0 || x >= layer.LayerWidth || y >= layer.LayerHeight)
                        {
                            line.Append(" ---------- ");
                            continue;
                        }
                        var tile = layer.Tiles[x, y];
                        bool water = location.waterTiles != null && x < location.waterTiles.waterTiles.GetLength(0) && y < location.waterTiles.waterTiles.GetLength(1) && location.waterTiles.waterTiles[x, y].isWater;
                        string sheet = tile?.TileSheet?.ImageSource ?? "";
                        sheet = System.IO.Path.GetFileName(sheet);
                        sheet = sheet.Replace("outdoorsTileSheet", "o").Replace("winter_", "w").Replace("fall_", "f");
                        if (sheet.Length > 8)
                            sheet = sheet.Substring(0, 8);
                        string type = layer.Id == "Back" ? (location.doesTileHaveProperty(x, y, "Type", "Back") ?? "-") : "";
                        if (type.Length > 2)
                            type = type.Substring(0, 2);
                        bool front = map.GetLayer("Front")?.Tiles[x, y] != null || map.GetLayer("AlwaysFront")?.Tiles[x, y] != null;
                        line.Append(tile is null ? "     .         " : $"{sheet}:{tile.TileIndex,4}{(water ? "W" : " ")}{type,-2}{(front ? "F" : " ")} ");
                    }
                    text.AppendLine(line.ToString());
                }
            }
            this.Status(text.ToString());
        }

        /// <summary>Write the location's ground layer (sheet:index|Type per tile) and Gradual Seasons' paving classification.</summary>
        private void WriteMapText(GameLocation location, string name)
        {
            try
            {
                var map = location.Map;
                var back = map.GetLayer("Back");
                var text = new System.Text.StringBuilder();
                text.AppendLine($"map {location.NameOrUniqueName} sheets {map.TileSheets.Count} layers {map.Layers.Count}");
                foreach (var sheet in map.TileSheets)
                    text.AppendLine($"sheet\t{sheet.Id}\t{sheet.ImageSource}\t{sheet.SheetWidth}x{sheet.SheetHeight}");
                text.AppendLine($"layer Back {back.LayerWidth}x{back.LayerHeight}");
                for (int y = 0; y < back.LayerHeight; y++)
                {
                    var row = new System.Text.StringBuilder();
                    for (int x = 0; x < back.LayerWidth; x++)
                    {
                        if (x > 0) row.Append(' ');
                        var tile = back.Tiles[x, y];
                        if (tile is null) { row.Append('.'); continue; }
                        string? type = null;
                        if (tile.Properties.TryGetValue("Type", out var value) || tile.TileIndexProperties.TryGetValue("Type", out value))
                            type = value?.ToString();
                        row.Append($"{map.TileSheets.IndexOf(tile.TileSheet)}:{tile.TileIndex}{(type != null ? "|" + type.Replace(' ', '_') : "")}");
                    }
                    text.AppendLine(row.ToString());
                }

                // Gradual Seasons' own classification: 2 = paved area, 1 = path, 0 = neither
                var gsType = AppDomain.CurrentDomain.GetAssemblies()
                    .Select(a => a.GetType("GradualSeasons.SeasonTileLayer", throwOnError: false))
                    .FirstOrDefault(t => t != null);
                var find = gsType?.GetMethod("FindPavedAreas", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (find?.Invoke(null, new object[] { back }) is byte[] paved)
                {
                    text.AppendLine($"paving {back.LayerWidth}x{back.LayerHeight}");
                    for (int y = 0; y < back.LayerHeight; y++)
                    {
                        var row = new System.Text.StringBuilder(back.LayerWidth);
                        for (int x = 0; x < back.LayerWidth; x++)
                            row.Append((char)('0' + paved[y * back.LayerWidth + x]));
                        text.AppendLine(row.ToString());
                    }
                }
                else
                    text.AppendLine("paving unavailable (Gradual Seasons not found)");

                // the other layers (a moving tile is marked with *)
                foreach (var layer in map.Layers)
                {
                    if (ReferenceEquals(layer, back))
                        continue;
                    text.AppendLine($"layer {layer.Id.Replace(' ', '_')} {layer.LayerWidth}x{layer.LayerHeight}");
                    for (int y = 0; y < layer.LayerHeight; y++)
                    {
                        var row = new System.Text.StringBuilder();
                        for (int x = 0; x < layer.LayerWidth; x++)
                        {
                            if (x > 0) row.Append(' ');
                            var tile = layer.Tiles[x, y];
                            if (tile is null) { row.Append('.'); continue; }
                            row.Append($"{map.TileSheets.IndexOf(tile.TileSheet)}:{tile.TileIndex}{(tile is xTile.Tiles.AnimatedTile ? "*" : "")}");
                        }
                        text.AppendLine(row.ToString());
                    }
                }

                string folder = Path.Combine(this.Plan.DumpFolder, "maps");
                Directory.CreateDirectory(folder);
                string file = Path.Combine(folder, name + "_map.txt");
                File.WriteAllText(file, text.ToString());
                this.Status($"map text {file}");
            }
            catch (Exception ex)
            {
                this.Status($"map text failed: {ex}");
            }
        }

        private static string Sanitize(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return name.Replace(' ', '_');
        }

        private bool ClearInterruptions()
        {
            if (Game1.CurrentEvent is Event ev && !ev.isFestival)
            {
                this.EventSkips++;
                if (this.EventSkips <= 3 || this.EventSkips % 50 == 0)
                    this.Status($"skipping event {ev.id} in {Game1.currentLocation?.Name} ({this.EventSkips})");
                ev.skipEvent();
                return false;
            }
            if (Game1.activeClickableMenu is SaveGameMenu)
                return false;
            if (Game1.activeClickableMenu is DialogueBox { isQuestion: true } && this.Plan?.Answer is string answer && Game1.currentLocation?.afterQuestion != null)
            {
                if (answer == "wait")
                    return false;
                if (answer == "escape")
                {
                    this.Status($"pressing Escape on the question in {Game1.currentLocation.Name}");
                    Game1.activeClickableMenu.receiveKeyPress(Microsoft.Xna.Framework.Input.Keys.Escape);
                    return false;
                }
                this.Status($"answering the question in {Game1.currentLocation.Name} with '{answer}'");
                Game1.currentLocation.answerDialogue(new Response(answer, answer));
            }
            if (Game1.activeClickableMenu != null)
            {
                Game1.exitActiveMenu();
                Game1.activeClickableMenu = null;
                return false;
            }
            return !Game1.dialogueUp && !Game1.eventUp;
        }

        private void MarkEventsSeen(string locationName)
        {
            string asset = "Data/Events/" + locationName;
            try
            {
                if (!Game1.content.DoesAssetExist<Dictionary<string, string>>(asset))
                    return;
                foreach (string key in Game1.content.Load<Dictionary<string, string>>(asset).Keys)
                {
                    string id = key.Split('/')[0];
                    if (id.Length > 0)
                        Game1.player.eventsSeen.Add(id);
                }
            }
            catch
            {
                // no events there
            }
        }

        private void SetDate(SDate date)
        {
            Game1.year = date.Year;
            if (!string.Equals(Game1.currentSeason, date.SeasonKey, StringComparison.OrdinalIgnoreCase))
            {
                Game1.currentSeason = date.SeasonKey;
                Game1.setGraphicsForSeason(false);
            }
            Game1.dayOfMonth = date.Day;
            Game1.stats.DaysPlayed = (uint)date.DaysSinceStart;
        }

        private void SetTime(int time)
        {
            int steps = Utility.CalculateMinutesBetweenTimes(Game1.timeOfDay, time) / 10;
            for (int i = 0; i < steps; i++)
                Game1.performTenMinuteClockUpdate();
            Game1.outdoorLight = Color.White;
            Game1.ambientLight = Color.White;
            Game1.gameTimeInterval = 0;
            Game1.UpdateGameClock(Game1.currentGameTime);
        }

        private void SetWeather()
        {
            string weather = this.StepIndex >= 0 && this.StepIndex < this.Plan.Steps.Count ? this.Plan.Steps[this.StepIndex].Weather : "Sun";
            if (weather == "Keep")
                return; // leave the day's own weather (like a mod's custom weather)
            if (weather is not ("Rain" or "Storm"))
            {
                this.SetSunny();
                return;
            }
            bool storm = weather == "Storm";
            List<string> contexts = new() { "Default" };
            if (Game1.locationContextData != null)
                contexts.AddRange(Game1.locationContextData.Keys);
            foreach (string contextId in contexts)
            {
                LocationWeather state = Game1.netWorldState.Value.GetWeatherForLocation(contextId);
                state.Weather = storm ? "Storm" : "Rain";
                state.IsRaining = true;
                state.IsSnowing = false;
                state.IsLightning = storm;
                state.IsDebrisWeather = false;
                state.IsGreenRain = false;
            }
            Game1.isRaining = true;
            Game1.isSnowing = false;
            Game1.isLightning = storm;
            Game1.isDebrisWeather = false;
            Game1.isGreenRain = false;
            Game1.debrisWeather?.Clear();
            Game1.updateWeatherIcon();
        }

        private void SetSunny()
        {
            List<string> contexts = new() { "Default" };
            if (Game1.locationContextData != null)
                contexts.AddRange(Game1.locationContextData.Keys);
            foreach (string contextId in contexts)
            {
                LocationWeather weather = Game1.netWorldState.Value.GetWeatherForLocation(contextId);
                weather.Weather = "Sun";
                weather.IsRaining = false;
                weather.IsSnowing = false;
                weather.IsLightning = false;
                weather.IsDebrisWeather = false;
                weather.IsGreenRain = false;
            }
            Game1.isRaining = false;
            Game1.isSnowing = false;
            Game1.isLightning = false;
            Game1.isDebrisWeather = false;
            Game1.isGreenRain = false;
            Game1.debrisWeather?.Clear();
            Game1.updateWeatherIcon();
        }
    }
}
