using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;
using StardewValley.Network;

namespace GSPlayTool
{
    /// <summary>The tool's settings (config.json).</summary>
    internal sealed class ModConfig
    {
        /// <summary>The save folder to load straight away at the title screen (a throwaway copy), or empty to choose yourself.</summary>
        public string AutoLoadSave { get; set; } = "";

        /// <summary>Go to the next day (festival days are skipped).</summary>
        public KeybindList NextDay { get; set; } = KeybindList.Parse("OemCloseBrackets");

        /// <summary>Go to the previous day (festival days are skipped).</summary>
        public KeybindList PreviousDay { get; set; } = KeybindList.Parse("OemOpenBrackets");

        /// <summary>Jump to the next interesting date for the season changes.</summary>
        public KeybindList NextPreset { get; set; } = KeybindList.Parse("OemPipe");

        /// <summary>Switch the weather: sun, rain (snow in winter), storm.</summary>
        public KeybindList Weather { get; set; } = KeybindList.Parse("OemQuotes");

        /// <summary>One hour later (up to midnight).</summary>
        public KeybindList LaterTime { get; set; } = KeybindList.Parse("OemSemicolon");

        /// <summary>Warp to the next test spot.</summary>
        public KeybindList NextPlace { get; set; } = KeybindList.Parse("PageUp");

        /// <summary>Switch god mode on or off: no damage, never tired, and walk through anything (on by default on the test save).</summary>
        public KeybindList GodMode { get; set; } = KeybindList.Parse("End");

        /// <summary>Show or hide the tool's box.</summary>
        public KeybindList ToggleBox { get; set; } = KeybindList.Parse("Home");

        /// <summary>A file to save one picture of the screen to, a few seconds after the save loads (to check the box), or empty for none.</summary>
        public string CheckPictureFile { get; set; } = "";

        /// <summary>The key Gradual Seasons itself uses to hide its changes while held (shown in the box as a reminder).</summary>
        public string CompareKeyLabel { get; set; } = "` (hold)";

        /// <summary>The test spots to warp to, in order, as "Location X Y label" (or empty for the built-in ones).</summary>
        public List<string> Places { get; set; } = new();
    }

    /// <summary>A temporary test tool for Gradual Seasons: change the date, weather and time with a key press and warp to test spots. Not part of the mod.</summary>
    public sealed class ModEntry : Mod
    {
        private ModConfig Config = null!;
        private bool LoadRequested;
        private int TitleTicks;
        /// <summary>How the box shows: 0 = full (every key), 1 = small (date and a reminder), 2 = hidden.</summary>
        private int BoxMode;
        private int PresetIndex = -1;
        private int PlaceIndex = -1;
        private string Message = "";
        private int LoadedTicks;
        private bool PictureTaken;
        private int MessageTicks;
        private bool God = true;

        /// <summary>Dates worth seeing: each season change's last week and first days (festival days are left out).</summary>
        private static readonly (string Season, int Day)[] Presets =
        {
            ("spring", 22), ("spring", 26), ("spring", 28), ("summer", 2),
            ("summer", 22), ("summer", 25), ("summer", 27), ("fall", 2),
            ("fall", 22), ("fall", 25), ("fall", 26), ("fall", 28), ("winter", 2),
            ("winter", 10), ("winter", 22), ("winter", 26), ("winter", 28), ("spring", 2)
        };

        /// <summary>Test spots: location, tile, label (unless the config lists its own).</summary>
        private static readonly (string Location, int X, int Y, string Label)[] DefaultPlaces =
        {
            ("Town", 34, 81, "town square grass bed"),
            ("Town", 26, 30, "town fountain"),
            ("Town", 44, 71, "Saloon"),
            ("Town", 105, 61, "by JojaMart"),
            ("Farm", 64, 17, "your farmhouse"),
            ("EastScarp_Village", 69, 81, "East Scarp")
        };

        /// <summary>The test spots in use.</summary>
        private (string Location, int X, int Y, string Label)[] Places = DefaultPlaces;

        public override void Entry(IModHelper helper)
        {
            this.Config = helper.ReadConfig<ModConfig>();
            List<(string, int, int, string)> places = new();
            foreach (string line in this.Config.Places)
            {
                string[] parts = line.Split(' ', 4, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 3 && int.TryParse(parts[1], out int x) && int.TryParse(parts[2], out int y))
                    places.Add((parts[0], x, y, parts.Length > 3 ? parts[3] : parts[0]));
            }
            if (places.Count > 0)
                this.Places = places.ToArray();
            helper.Events.GameLoop.UpdateTicked += this.OnUpdateTicked;
            helper.Events.Input.ButtonsChanged += this.OnButtonsChanged;
            helper.Events.Display.RenderedHud += this.OnRenderedHud;
            helper.Events.Display.Rendered += this.OnRendered;
        }

        [EventPriority(EventPriority.Low - 100000)] // after everything else is drawn
        private void OnRendered(object? sender, RenderedEventArgs e)
        {
            if (this.PictureTaken || string.IsNullOrWhiteSpace(this.Config.CheckPictureFile) || !Context.IsWorldReady)
                return;
            if (++this.LoadedTicks < 480)
                return;
            this.PictureTaken = true;
            try
            {
                GraphicsDevice device = Game1.graphics.GraphicsDevice;
                int width = device.PresentationParameters.BackBufferWidth;
                int height = device.PresentationParameters.BackBufferHeight;
                Color[] pixels = new Color[width * height];
                device.GetBackBufferData(pixels);
                Color[] line = new Color[width]; // (the back buffer comes back bottom row first here)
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
                using (FileStream file = File.Create(this.Config.CheckPictureFile))
                    texture.SaveAsPng(file, width, height);
                this.Monitor.Log($"Saved a check picture of the screen to {this.Config.CheckPictureFile}.", LogLevel.Trace);
            }
            catch (Exception ex)
            {
                this.Monitor.Log($"Couldn't save the check picture: {ex.Message}", LogLevel.Trace);
            }
        }

        private void OnUpdateTicked(object? sender, UpdateTickedEventArgs e)
        {
            if (this.MessageTicks > 0)
                this.MessageTicks--;

            // god mode (test save only): no damage, never tired, walk through anything
            if (Context.IsWorldReady && this.IsTestSave())
            {
                Farmer player = Game1.player;
                player.ignoreCollisions = this.God;
                if (this.God)
                {
                    player.health = player.maxHealth;
                    player.stamina = player.MaxStamina;
                    player.temporarilyInvincible = true;
                    player.temporaryInvincibilityTimer = 0;
                }
            }

            // load the throwaway save copy straight away
            if (!this.LoadRequested && !Context.IsWorldReady && !string.IsNullOrWhiteSpace(this.Config.AutoLoadSave)
                && Game1.activeClickableMenu is TitleMenu && Game1.gameMode == Game1.titleScreenGameMode)
            {
                if (++this.TitleTicks < 90)
                    return;
                string folder = Path.Combine(Constants.SavesPath, this.Config.AutoLoadSave);
                if (!Directory.Exists(folder))
                {
                    this.Monitor.Log($"The save copy '{this.Config.AutoLoadSave}' isn't there, so pick a save yourself.", LogLevel.Warn);
                    this.LoadRequested = true;
                    return;
                }
                this.LoadRequested = true;
                this.Monitor.Log($"Loading the throwaway save copy {this.Config.AutoLoadSave}.", LogLevel.Info);
                SaveGame.Load(this.Config.AutoLoadSave);
                Game1.exitActiveMenu();
            }
        }

        private void OnButtonsChanged(object? sender, ButtonsChangedEventArgs e)
        {
            if (!Context.IsWorldReady || !Context.IsPlayerFree && Game1.activeClickableMenu != null)
                return;

            try
            {
                if (this.Config.ToggleBox.JustPressed())
                {
                    this.BoxMode = (this.BoxMode + 1) % 3;
                    return;
                }
                if (this.Config.GodMode.JustPressed() && this.IsTestSave())
                {
                    this.God = !this.God;
                    if (!this.God)
                        Game1.player.ignoreCollisions = false;
                    this.Say(this.God ? "God mode on: no damage, never tired, walk through anything." : "God mode off.");
                    return;
                }

                // only on the throwaway test save: these change the date, weather and time
                bool anyToolKey = this.Config.NextDay.JustPressed() || this.Config.PreviousDay.JustPressed() || this.Config.NextPreset.JustPressed()
                    || this.Config.Weather.JustPressed() || this.Config.LaterTime.JustPressed() || this.Config.NextPlace.JustPressed();
                if (anyToolKey && !this.IsTestSave())
                {
                    this.Say("Not the test save: the tool's keys are switched off here.");
                    return;
                }

                if (this.Config.NextDay.JustPressed())
                    this.StepDays(+1);
                else if (this.Config.PreviousDay.JustPressed())
                    this.StepDays(-1);
                else if (this.Config.NextPreset.JustPressed())
                    this.NextPreset();
                else if (this.Config.Weather.JustPressed())
                    this.NextWeather();
                else if (this.Config.LaterTime.JustPressed())
                    this.LaterTime();
                else if (this.Config.NextPlace.JustPressed())
                    this.NextPlace();
            }
            catch (Exception ex)
            {
                this.Monitor.Log($"Couldn't do that: {ex}", LogLevel.Error);
            }
        }

        /// <summary>Go forward or back by days, skipping festival days.</summary>
        private void StepDays(int direction)
        {
            SDate date = SDate.Now();
            for (int i = 0; i < 6; i++)
            {
                if (direction < 0 && date.Year == 1 && date.SeasonIndex == 0 && date.Day == 1)
                {
                    this.Say("That's the first day of the game.");
                    return;
                }
                date = date.AddDays(direction);
                if (!Utility.isFestivalDay(date.Day, date.Season))
                    break;
            }
            this.SetDate(date);
        }

        /// <summary>Jump to the next interesting date.</summary>
        private void NextPreset()
        {
            this.PresetIndex = (this.PresetIndex + 1) % Presets.Length;
            var (season, day) = Presets[this.PresetIndex];
            SDate now = SDate.Now();
            int year = now.Year;
            int nowIndex = now.SeasonIndex;
            int targetIndex = Array.IndexOf(new[] { "spring", "summer", "fall", "winter" }, season);
            if (targetIndex < nowIndex || (targetIndex == nowIndex && day < now.Day))
                year++; // (forward in time, so the old season lingers like after a real winter)
            this.SetDate(new SDate(day, season, Math.Max(1, year)));
        }

        /// <summary>Set the date now, the way SMAPI's own world_setseason and world_setday commands do (Gradual Seasons follows within a second).</summary>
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
            this.Say($"Now {Capitalize(date.SeasonKey)} {date.Day}, year {date.Year}");
        }

        /// <summary>Switch the weather here: sun, rain (snow in winter), storm.</summary>
        private void NextWeather()
        {
            GameLocation location = Game1.currentLocation;
            string context = location?.GetLocationContextId() ?? "Default";
            LocationWeather weather = Game1.netWorldState.Value.GetWeatherForLocation(context);
            bool winter = Game1.season == Season.Winter;
            string next = weather.IsLightning ? "Sun" : (weather.IsRaining || weather.IsSnowing) ? (winter ? "Sun" : "Storm") : (winter ? "Snow" : "Rain");

            weather.Weather = next;
            weather.IsRaining = next is "Rain" or "Storm";
            weather.IsSnowing = next == "Snow";
            weather.IsLightning = next == "Storm";
            weather.IsDebrisWeather = false;
            weather.IsGreenRain = false;
            if (context == "Default")
            {
                Game1.isRaining = weather.IsRaining;
                Game1.isSnowing = weather.IsSnowing;
                Game1.isLightning = weather.IsLightning;
                Game1.isDebrisWeather = false;
                Game1.isGreenRain = false;
            }
            Game1.randomizeRainPositions();
            Game1.updateWeatherIcon();
            this.Say($"Weather: {next}");
        }

        /// <summary>One hour later, up to midnight.</summary>
        private void LaterTime()
        {
            if (Game1.timeOfDay >= 2400)
            {
                this.Say("It's already midnight (go to bed or step a day).");
                return;
            }
            for (int i = 0; i < 6 && Game1.timeOfDay < 2400; i++)
                Game1.performTenMinuteClockUpdate();
            this.Say($"Time: {Game1.getTimeOfDayString(Game1.timeOfDay)}");
        }

        /// <summary>Warp to the next test spot.</summary>
        private void NextPlace()
        {
            for (int i = 0; i < this.Places.Length; i++)
            {
                this.PlaceIndex = (this.PlaceIndex + 1) % this.Places.Length;
                var place = this.Places[this.PlaceIndex];
                if (Game1.getLocationFromName(place.Location) is null)
                    continue;
                Game1.warpFarmer(place.Location, place.X, place.Y, 2);
                this.Say($"Warped: {place.Label}");
                return;
            }
        }

        private void Say(string text)
        {
            this.Message = text;
            this.MessageTicks = 180;
            this.Monitor.Log(text, LogLevel.Info);
        }

        /// <summary>Whether the loaded save is the throwaway test copy (the only save the tool's keys work on).</summary>
        private bool IsTestSave()
        {
            string folder = Constants.SaveFolderName ?? "";
            return !string.IsNullOrWhiteSpace(this.Config.AutoLoadSave) && string.Equals(folder, this.Config.AutoLoadSave, StringComparison.OrdinalIgnoreCase);
        }

        private void OnRenderedHud(object? sender, RenderedHudEventArgs e)
        {
            if (this.BoxMode == 2 || !Context.IsWorldReady || Game1.eventUp)
                return;

            SpriteBatch b = e.SpriteBatch;
            SpriteFont font = Game1.smallFont;
            bool testSave = this.IsTestSave();
            SDate date = SDate.Now();
            string weather = Game1.currentLocation?.GetWeather() is LocationWeather w ? (w.IsLightning ? "storm" : w.IsSnowing ? "snow" : w.IsRaining ? "rain" : w.IsDebrisWeather ? "windy" : "sun") : "?";
            Color text = Game1.textColor;
            Color good = new(20, 110, 20);
            Color bad = new(190, 20, 20);

            // (key, what it does) rows; a null key is a plain line
            List<(string? Key, string Text, Color Color)> rows = new()
            {
                (null, "Gradual Seasons test tool", text),
                (null, testSave ? $"Test save: {Game1.player.farmName.Value} (safe to change)" : $"NOT the test save ({Constants.SaveFolderName}): keys are off", testSave ? good : bad),
                (null, $"{Capitalize(date.SeasonKey)} {date.Day}, year {date.Year}   {Game1.getTimeOfDayString(Game1.timeOfDay)}   {weather}", text)
            };
            if (this.BoxMode == 0)
            {
                rows.Add((null, "", text));
                rows.Add((Key(this.Config.NextDay), "next day", text));
                rows.Add((Key(this.Config.PreviousDay), "previous day", text));
                rows.Add((Key(this.Config.NextPreset), "jump to the next season-change day", text));
                rows.Add((Key(this.Config.Weather), "change the weather", text));
                rows.Add((Key(this.Config.LaterTime), "one hour later", text));
                rows.Add((Key(this.Config.NextPlace), "warp to the next test spot", text));
                rows.Add((Key(this.Config.GodMode), this.God && testSave ? "god mode: ON (walk through walls, no damage)" : "god mode: off", this.God && testSave ? good : text));
                rows.Add((this.Config.CompareKeyLabel, "hide Gradual Seasons (plain game)", text));
                rows.Add((Key(this.Config.ToggleBox), "smaller box / hide / full box", text));
            }
            else
                rows.Add((Key(this.Config.ToggleBox), "show the keys", text));
            if (this.MessageTicks > 0)
            {
                rows.Add((null, "", text));
                rows.Add((null, this.Message, this.Message.StartsWith("Not the test save") ? bad : good));
            }

            // measure: a key column, then the text
            const float Scale = 1f;
            float keyWidth = 0f;
            float width = 0f;
            foreach (var row in rows)
            {
                if (row.Key != null)
                    keyWidth = Math.Max(keyWidth, font.MeasureString(row.Key).X * Scale);
            }
            keyWidth += 24;
            foreach (var row in rows)
                width = Math.Max(width, (row.Key != null ? keyWidth : 0f) + font.MeasureString(row.Text).X * Scale);
            int lineHeight = (int)(font.LineSpacing * Scale) + 2;
            int padding = 28;
            int boxX = 12;
            int boxY = 140;
            int boxWidth = (int)width + padding * 2;
            int boxHeight = lineHeight * rows.Count + padding * 2;

            // the game's own menu box, with dark text on it like the game's menus
            IClickableMenu.drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), boxX, boxY, boxWidth, boxHeight, Color.White);
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                Vector2 position = new(boxX + padding, boxY + padding + lineHeight * i);
                if (row.Key != null)
                {
                    Utility.drawTextWithShadow(b, row.Key, font, position, new Color(40, 60, 150), Scale);
                    position.X += keyWidth;
                }
                Utility.drawTextWithShadow(b, row.Text, font, position, row.Color, Scale);
            }
        }

        private static string Key(KeybindList keys)
        {
            string text = keys.ToString();
            return text switch
            {
                "OemPipe" => "\\",
                "OemQuotes" => "'",
                "OemSemicolon" => ";",
                "OemCloseBrackets" => "]",
                "OemOpenBrackets" => "[",
                "PageUp" => "Page Up",
                _ => text
            };
        }

        private static string Capitalize(string text)
        {
            return string.IsNullOrEmpty(text) ? text : char.ToUpperInvariant(text[0]) + text[1..];
        }
    }
}
