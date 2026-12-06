using System;
using System.Collections.Generic;
using StardewModdingAPI.Utilities;

namespace GradualSeasons
{
    /// <summary>The mod settings. SMAPI saves these in the mod folder as <c>config.json</c>.</summary>
    public sealed class ModConfig
    {
        /*********
        ** Limits
        *********/
        /// <summary>The largest allowed <see cref="RampDays"/> value.</summary>
        public const int MaxRampDays = 14;

        /// <summary>The largest allowed <see cref="LingerDays"/> value.</summary>
        public const int MaxLingerDays = 7;

        /// <summary>The largest allowed <see cref="Strength"/> value.</summary>
        public const float MaxStrength = 2f;

        /// <summary>The largest allowed <see cref="MaxParticles"/> value.</summary>
        public const int MaxParticleLimit = 1000;


        /*********
        ** Settings
        *********/
        /// <summary>Whether spring blends into summer (summer creeps in at the end of spring, and spring lingers into summer).</summary>
        public bool EnableSpringToSummer { get; set; } = true;

        /// <summary>Whether summer blends into fall.</summary>
        public bool EnableSummerToFall { get; set; } = true;

        /// <summary>Whether fall blends into winter (snow settling in late fall, the last leaves in early winter).</summary>
        public bool EnableFallToWinter { get; set; } = true;

        /// <summary>Whether winter blends into spring (the thaw in late winter, the last snow in early spring).</summary>
        public bool EnableWinterToSpring { get; set; } = true;

        /// <summary>Whether the main player's game may change tomorrow's weather forecast during a transition.</summary>
        public bool EnableWeatherChanges { get; set; } = true;

        /// <summary>Whether rain and storms may turn to snow in late fall, with the odd early snow day (needs <see cref="EnableWeatherChanges"/>). Snow doesn't water crops.</summary>
        public bool WeatherSnowInLateFall { get; set; } = true;

        /// <summary>Whether snow may turn to rain as the thaw starts in late winter, and rain back to snow in an early-spring cold snap (needs <see cref="EnableWeatherChanges"/>).</summary>
        public bool WeatherThawAndColdSnaps { get; set; } = true;

        /// <summary>Whether snow can still fall in the first days of spring: light flurries on dry days, and the odd late cold snap turning rain into a snow day (that part also needs <see cref="WeatherThawAndColdSnaps"/>). Off: no snow falls in spring, while the last snow on the ground still melts away gradually.</summary>
        public bool EnableSpringSnowfall { get; set; } = true;

        /// <summary>Whether winter lingers into a new save's first spring too, like every later spring. Off (the default): a new game starts in spring with no winter before it, so its first days have no leftover snow or cold snaps.</summary>
        public bool WinterInFirstSpring { get; set; }

        /// <summary>Whether storms may build in late spring and early fall and calm in late summer (needs <see cref="EnableWeatherChanges"/>).</summary>
        public bool WeatherStorms { get; set; } = true;

        /// <summary>Whether to draw the cosmetic transition particles (snow flurries, sleet, leaves, petals).</summary>
        public bool EnableParticles { get; set; } = true;

        /// <summary>Whether falling snow flurries and sleet are drawn (needs <see cref="EnableParticles"/>).</summary>
        public bool EnableFallingSnow { get; set; } = true;

        /// <summary>Whether falling autumn leaves are drawn (needs <see cref="EnableParticles"/>).</summary>
        public bool EnableFallingLeaves { get; set; } = true;

        /// <summary>Whether falling cherry petals are drawn (needs <see cref="EnableParticles"/>).</summary>
        public bool EnableFallingPetals { get; set; } = true;

        /// <summary>Whether the map gradually turns into the next season during transitions (the game's own next-season ground, water, cliffs, town roofs and map trees in patches), with fallen leaves, petals and flowers on top.</summary>
        public bool EnableMapChanges { get; set; } = true;

        /// <summary>Whether the things standing on the map (the town's buildings and roofs, cliffs, fences, map trees, signs and stalls) change gradually too, not only the ground (needs <see cref="EnableMapChanges"/>). Turn this off for mods that redraw them in 3D and can't show the changes (like Dynamic Shader's 3D Perspective): they then switch on day 1 like in the plain game, while the ground still changes gradually.</summary>
        public bool EnableMapBuildingsAndTrees { get; set; } = true;

        /// <summary>Whether ponds, rivers and the sea slowly take on the next season's colour (needs <see cref="EnableMapChanges"/>). Their banks follow the patches either way.</summary>
        public bool EnableWaterChanges { get; set; } = true;

        /// <summary>Whether trees and small things drawn on the map (bushes, market stalls, signs, rocks) change bit by bit all over, in small leaf-sized clumps like the game's own trees, instead of a patch edge cutting straight through them (needs <see cref="EnableMapChanges"/>). The ground around them still changes in patches.</summary>
        public bool ChangeObjectsBitByBit { get; set; } = true;

        /// <summary>Whether the farm changes too (the map, fallen leaves and flowers, and particles). Trees and roof snow have their own settings.</summary>
        public bool EnableFarmChanges { get; set; } = true;

        /// <summary>Places the mod leaves alone (no map changes, ground details or particles), as location names separated by commas, like <c>Mountain, Custom_ESNorth</c>. The console command <c>gs_status</c> shows the name of the place you're in.</summary>
        public string SkipLocations { get; set; } = string.Empty;

        /// <summary>Whether fallen leaves and petals gather on the ground (needs <see cref="EnableMapChanges"/>).</summary>
        public bool EnableFallenLeaves { get; set; } = true;

        /// <summary>Whether summer wildflowers and deep green grass sprout in late spring (needs <see cref="EnableMapChanges"/>).</summary>
        public bool EnableSummerFlowers { get; set; } = true;

        /// <summary>Whether trees (and the few buildings with their own seasonal look, like the pet bowl) gradually take on the next season's look: leaves turning, leaves dropping and snow on branches, buds. Town buildings are map tiles, so they follow <see cref="EnableMapChanges"/>.</summary>
        public bool EnableTreeAndBuildingChanges { get; set; } = true;

        /// <summary>Whether snow builds up on the roofs of the farmhouse and farm buildings through late fall, stays all winter and melts in early spring (the game gives them no winter look). Turn this off if another mod already gives your buildings a winter look.</summary>
        public bool EnableRoofSnow { get; set; } = true;

        /// <summary>Whether winter is less snowy: patches of bare ground stay clear of snow all winter (how much snow there is: <see cref="WinterSnowCover"/>). They shrink on snowy days and turn green first when the thaw comes. Roofs, trees, rocks and cliffs keep their snow. Off is the game's normal all-white winter. Needs <see cref="EnableMapChanges"/>.</summary>
        public bool LessSnowyWinter { get; set; } = false;

        /// <summary>How much of the ground snow covers in a less snowy winter (<see cref="LessSnowyWinter"/>), from 0 to 1 (1 = all of it, like the game's normal winter).</summary>
        public float WinterSnowCover { get; set; } = 0.7f;

        /// <summary>How the bare ground looks in a less snowy winter: <see cref="DeadGrass"/> (dull dry winter grass, fading in over the first days of winter), <see cref="GreenGrass"/> (the game's own green grass, a little muted) or <see cref="AutumnGround"/> (the game's orange autumn ground).</summary>
        public string BareGround { get; set; } = DeadGrass;

        /// <summary>Whether the bare ground in a less snowy winter keeps a light dusting of snow (slightly covered) instead of being fully bare.</summary>
        public bool SnowDusting { get; set; } = false;

        /// <summary>Whether you, other players, villagers, pets and farm animals leave footprints in the snow, which fade over a few hours (faster while it's snowing). They show wherever the ground looks snowy: all winter, and on the snow patches as the snow comes and goes.</summary>
        public bool EnableFootprints { get; set; } = true;

        /// <summary>Whether the ways people and animals keep walking wear into trodden paths in the snow, which build up over the days and fade where nobody walks or fresh snow falls.</summary>
        public bool EnableSnowPaths { get; set; } = true;

        /// <summary>The <see cref="BareGround"/> value for dull dry winter grass.</summary>
        public const string DeadGrass = "DeadGrass";

        /// <summary>The <see cref="BareGround"/> value for green grass.</summary>
        public const string GreenGrass = "GreenGrass";

        /// <summary>The <see cref="BareGround"/> value for the game's autumn ground.</summary>
        public const string AutumnGround = "Autumn";

        /// <summary>How many days at the end of each season the next season creeps in (0 disables the ramp).</summary>
        public int RampDays { get; set; } = 7;

        /// <summary>How many days at the start of each season the previous season lingers (0 disables the linger).</summary>
        public int LingerDays { get; set; } = 3;

        /// <summary>Different ramp days for some season changes (config.json only), by change: <c>SpringToSummer</c>, <c>SummerToFall</c>, <c>FallToWinter</c> or <c>WinterToSpring</c>. The others use <see cref="RampDays"/>.</summary>
        public Dictionary<string, int> RampDaysByChange { get; set; } = new();

        /// <summary>Different linger days for some season changes (config.json only), like <see cref="RampDaysByChange"/>. The others use <see cref="LingerDays"/>.</summary>
        public Dictionary<string, int> LingerDaysByChange { get; set; } = new();

        /// <summary>A key that hides the mod's changes to the map, the ground details and the particles while it's held, to compare with the plain game (unset by default). Trees and roof snow stay as they are.</summary>
        public KeybindList HideChangesKey { get; set; } = new();

        /// <summary>A key that checks the place you're in for snow that stops in a straight line along the tile grid (like <c>gs_find_lines</c>): it marks the spots, says what it found, and saves a report to paste into a bug report (unset by default).</summary>
        public KeybindList FindLinesKey { get; set; } = new();

        /// <summary>A multiplier for every transition chance and particle count (0 = off, 1 = normal, 2 = double).</summary>
        public float Strength { get; set; } = 1.0f;

        /// <summary>The most particles of one type drawn at once (leaves and petals use a third of this).</summary>
        public int MaxParticles { get; set; } = 150;

        /// <summary>Whether to draw particles while a festival is running.</summary>
        public bool ShowDuringFestivals { get; set; } = false;

        /// <summary>Whether to log every weather decision at Info level (visible in the SMAPI console) instead of Trace (log file only).</summary>
        public bool DebugLogging { get; set; } = false;


        /*********
        ** Methods
        *********/
        /// <summary>Get whether a season change is turned on.</summary>
        /// <param name="kind">The season change.</param>
        public bool IsEnabled(TransitionKind kind)
        {
            return kind switch
            {
                TransitionKind.SpringToSummer => this.EnableSpringToSummer,
                TransitionKind.SummerToFall => this.EnableSummerToFall,
                TransitionKind.FallToWinter => this.EnableFallToWinter,
                TransitionKind.WinterToSpring => this.EnableWinterToSpring,
                _ => true
            };
        }

        /// <summary>Get how many days at the end of a season the next season creeps in, for one season change.</summary>
        /// <param name="kind">The season change.</param>
        public int GetRampDays(TransitionKind kind)
        {
            return this.RampDaysByChange != null && this.RampDaysByChange.TryGetValue(kind.ToString(), out int days)
                ? Math.Clamp(days, 0, MaxRampDays)
                : Math.Clamp(this.RampDays, 0, MaxRampDays);
        }

        /// <summary>Get how many days at the start of a season the previous season lingers, for one season change.</summary>
        /// <param name="kind">The season change.</param>
        public int GetLingerDays(TransitionKind kind)
        {
            return this.LingerDaysByChange != null && this.LingerDaysByChange.TryGetValue(kind.ToString(), out int days)
                ? Math.Clamp(days, 0, MaxLingerDays)
                : Math.Clamp(this.LingerDays, 0, MaxLingerDays);
        }

        /// <summary>Get the places to leave alone, from <see cref="SkipLocations"/>.</summary>
        public HashSet<string> GetSkippedLocations()
        {
            HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
            foreach (string name in (this.SkipLocations ?? string.Empty).Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                names.Add(name);
            return names;
        }

        /// <summary>Force every value into its allowed range.</summary>
        /// <returns>Returns whether any value was changed.</returns>
        public bool Clamp()
        {
            bool changed = false;

            int rampDays = Math.Clamp(this.RampDays, 0, MaxRampDays);
            int lingerDays = Math.Clamp(this.LingerDays, 0, MaxLingerDays);
            int maxParticles = Math.Clamp(this.MaxParticles, 0, MaxParticleLimit);
            float strength = float.IsNaN(this.Strength) || float.IsInfinity(this.Strength)
                ? 1f
                : Math.Clamp(this.Strength, 0f, MaxStrength);

            float snowCover = float.IsNaN(this.WinterSnowCover) || float.IsInfinity(this.WinterSnowCover)
                ? 0.7f
                : Math.Clamp(this.WinterSnowCover, 0f, 1f);

            string bareGround = this.BareGround?.Trim() switch
            {
                string value when value.Equals(GreenGrass, StringComparison.OrdinalIgnoreCase) => GreenGrass,
                string value when value.Equals(AutumnGround, StringComparison.OrdinalIgnoreCase) => AutumnGround,
                _ => DeadGrass
            };

            if (rampDays != this.RampDays || lingerDays != this.LingerDays || maxParticles != this.MaxParticles || !strength.Equals(this.Strength) || !snowCover.Equals(this.WinterSnowCover) || bareGround != this.BareGround)
                changed = true;
            this.BareGround = bareGround;

            // (missing or broken values from config.json)
            if (this.RampDaysByChange is null || this.LingerDaysByChange is null || this.SkipLocations is null || this.HideChangesKey is null || this.FindLinesKey is null)
                changed = true;
            this.RampDaysByChange ??= new();
            this.LingerDaysByChange ??= new();
            this.SkipLocations ??= string.Empty;
            this.HideChangesKey ??= new();
            this.FindLinesKey ??= new();

            this.RampDays = rampDays;
            this.LingerDays = lingerDays;
            this.MaxParticles = maxParticles;
            this.Strength = strength;
            this.WinterSnowCover = snowCover;
            return changed;
        }
    }
}
