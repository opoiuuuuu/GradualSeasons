using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Characters;
using StardewValley.TerrainFeatures;

namespace GradualSeasons
{
    /// <summary>Footprints left in the snow by the players, villagers, pets and farm animals, fading over a few hours (faster while it's snowing).</summary>
    /// <remarks>
    /// Each character drops a print every few steps, alternating left and right foot, but only where the ground looks like snow right
    /// now (the game's own winter ground, or a snow patch of the map's seasonal change; see <see cref="SeasonTileLayer.IsSnowyGround"/>).
    /// The prints are the mod's own sprites, drawn on the ground under characters, crops and buildings, so the game's lighting darkens
    /// them at night. They're cosmetic and only kept for the day.
    /// </remarks>
    internal sealed class FootprintLayer
    {
        /*********
        ** Fields
        *********/
        /// <summary>How far apart a person's prints are, in game pixels (16 per tile).</summary>
        internal const float PersonStride = 9f;

        /// <summary>How far apart a pet's or farm animal's prints are, in game pixels.</summary>
        internal const float AnimalStride = 6f;

        /// <summary>How far apart a horse's prints are, in game pixels.</summary>
        internal const float HorseStride = 12f;

        /// <summary>How far each foot is from the middle of the trail, in game pixels.</summary>
        internal const float SideOffset = 2f;

        /// <summary>The most a character can move in one tick and still be walking (more is a warp or a cutscene jump), in game pixels.</summary>
        private const float MaxStepPerTick = 16f;

        /// <summary>The most prints kept in one place (the oldest go first).</summary>
        internal const int MaxPrintsPerPlace = 900;

        /// <summary>How long a print lasts with no fresh snow, in game minutes.</summary>
        internal const float LifeMinutes = 300f;

        /// <summary>How long a print takes to fade away at the end of its life, in game minutes.</summary>
        internal const float FadeMinutes = 150f;

        /// <summary>How much faster prints fill in while it's snowing.</summary>
        internal const float SnowingWear = 4f;

        /// <summary>How visible a fresh print is, from 0 to 1.</summary>
        internal const float FreshOpacity = 0.8f;

        /// <summary>The middle of a footprint cell, which is drawn at the print's position.</summary>
        private static readonly Vector2 PrintOrigin = new(SpriteFactory.GroundCellSize / 2f, SpriteFactory.GroundCellSize / 2f);

        /// <summary>The state for each split-screen player.</summary>
        private readonly PerScreen<ScreenState> Screens = new(() => new ScreenState());

        /// <summary>Incremented to make every screen start over on its next update.</summary>
        private int Generation;


        /*********
        ** Public methods
        *********/
        /// <summary>Forget every print and walker (e.g. on a new day or when returning to the title screen).</summary>
        public void ResetAll()
        {
            this.Generation++;
        }

        /// <summary>Follow the characters in the current location and leave prints where they walk on snow. Call this every tick.</summary>
        /// <param name="location">The current location.</param>
        /// <param name="isSnowy">Whether the ground at a spot (in game pixels) looks like snow right now.</param>
        /// <param name="leavePrints">Whether to leave footprints (they can be turned off while the paths stay on).</param>
        /// <param name="paths">The paths each step wears into the snow, or <c>null</c> for none.</param>
        public void Update(GameLocation location, Func<int, int, bool> isSnowy, bool leavePrints = true, SnowPaths? paths = null)
        {
            ScreenState state = this.GetState();
            state.Tick++;

            // prints fill in as time passes, faster while it's snowing there
            this.Wear(state);

            // follow the characters here (starting over in a new location, so nobody leaves a trail across the warp)
            if (!ReferenceEquals(state.Location, location))
            {
                state.Location = location;
                state.Walkers.Clear();
            }
            Place place = state.GetPlace(location);

            foreach (Farmer farmer in location.farmers)
            {
                if (!farmer.isRidingHorse() && !farmer.hidden.Value)
                    this.Follow(state, place, farmer, StepKind.Person, isSnowy, leavePrints, paths);
            }
            foreach (NPC npc in location.characters)
            {
                if (npc.IsMonster || npc.IsInvisible)
                    continue;
                StepKind kind = npc switch
                {
                    Horse => StepKind.Horse,
                    Pet or JunimoHarvester => StepKind.Animal,
                    _ => StepKind.Person
                };
                this.Follow(state, place, npc, kind, isSnowy, leavePrints, paths);
            }
            foreach (FarmAnimal animal in location.animals.Values)
                this.Follow(state, place, animal, StepKind.Animal, isSnowy, leavePrints, paths);

            // forget characters that left now and then
            if (state.Tick % 120 == 0 && state.Walkers.Count > 0)
            {
                List<Character>? gone = null;
                foreach ((Character who, Walker walker) in state.Walkers)
                {
                    if (state.Tick - walker.SeenTick > 60)
                        (gone ??= new List<Character>()).Add(who);
                }
                if (gone != null)
                {
                    foreach (Character who in gone)
                        state.Walkers.Remove(who);
                }
            }
        }

        /// <summary>Draw the prints in the current location. Call this right after the game draws the ground (<c>RenderSteps.World_Background</c>).</summary>
        /// <param name="spriteBatch">The sprite batch being drawn.</param>
        /// <param name="texture">The ground sprite sheet.</param>
        /// <param name="location">The current location.</param>
        public void Draw(SpriteBatch spriteBatch, Texture2D texture, GameLocation location)
        {
            ScreenState state = this.GetState();
            if (!state.Places.TryGetValue(location.NameOrUniqueName ?? string.Empty, out Place? place) || place.Prints.Count == 0)
                return;

            xTile.Dimensions.Rectangle viewport = Game1.viewport;
            int margin = SpriteFactory.GroundCellSize * Game1.pixelZoom;
            foreach (Print print in place.Prints)
            {
                float opacity = GetOpacity(print.Age);
                if (opacity <= 0f)
                    continue;

                Vector2 screen = new(print.X * Game1.pixelZoom - viewport.X, print.Y * Game1.pixelZoom - viewport.Y);
                if (screen.X < -margin || screen.Y < -margin || screen.X > viewport.Width + margin || screen.Y > viewport.Height + margin)
                    continue;

                spriteBatch.Draw(texture, screen, SpriteFactory.Ground.GetSourceRect(print.Cell), Color.White * opacity, 0f, PrintOrigin, Game1.pixelZoom, print.Effects, 0f);
            }
        }

        /// <summary>Get how many prints there are in a location right now, for the status command.</summary>
        /// <param name="location">The location.</param>
        public int CountPrints(GameLocation location)
        {
            return this.GetState().Places.TryGetValue(location.NameOrUniqueName ?? string.Empty, out Place? place) ? place.Prints.Count : 0;
        }

        /// <summary>Get how visible a print is at an age, from 0 to <see cref="FreshOpacity"/>.</summary>
        /// <param name="age">How worn the print is, in game minutes (see <see cref="SnowingWear"/>).</param>
        internal static float GetOpacity(float age)
        {
            return FreshOpacity * Math.Clamp((LifeMinutes - age) / FadeMinutes, 0f, 1f);
        }

        /// <summary>Get where the next print goes, if a character has walked far enough since its last one.</summary>
        /// <param name="feet">Where the character's feet are now, in game pixels.</param>
        /// <param name="move">How far the character moved since the last tick, in game pixels.</param>
        /// <param name="distance">How far the character has walked since its last print (updated).</param>
        /// <param name="left">Whether the last print was the left foot (updated).</param>
        /// <param name="stride">How far apart the prints are.</param>
        /// <param name="at">Receives where the print goes, rounded to whole game pixels.</param>
        /// <param name="sideways">Receives whether the character is walking left or right, rather than up or down.</param>
        internal static bool TryStep(Vector2 feet, Vector2 move, ref float distance, ref bool left, float stride, out Point at, out bool sideways)
        {
            at = Point.Zero;
            sideways = Math.Abs(move.X) > Math.Abs(move.Y);
            distance += move.Length();
            if (distance < stride)
                return false;
            distance = Math.Min(distance - stride, stride); // (no bursts of prints after a long tick)

            // alternate feet either side of the trail
            left = !left;
            float side = left ? -SideOffset : SideOffset;
            Vector2 print = sideways ? new Vector2(feet.X, feet.Y + side) : new Vector2(feet.X + side, feet.Y);
            at = new Point((int)MathF.Round(print.X), (int)MathF.Round(print.Y));
            return true;
        }


        /*********
        ** Private methods
        *********/
        /// <summary>Get the current screen's state, starting over if needed.</summary>
        private ScreenState GetState()
        {
            ScreenState state = this.Screens.Value;
            int dayKey = Game1.year * WorldDate.DaysPerYear + (int)Game1.season * WorldDate.DaysPerMonth + Game1.dayOfMonth;
            if (state.Generation != this.Generation || state.DayKey != dayKey)
            {
                state.Reset();
                state.Generation = this.Generation;
                state.DayKey = dayKey;
            }
            return state;
        }

        /// <summary>Wear down every print as game time passes.</summary>
        /// <param name="state">The screen state.</param>
        private void Wear(ScreenState state)
        {
            float clock = GetClock();
            if (state.LastClock < 0f || clock < state.LastClock)
            {
                state.LastClock = clock;
                return;
            }
            float elapsed = clock - state.LastClock;
            if (elapsed < 0.5f)
                return; // (a little at a time)
            state.LastClock = clock;

            foreach (Place place in state.Places.Values)
            {
                float wear = elapsed * (VanillaWeather.For(place.Location).Snowing ? SnowingWear : 1f);
                List<Print> prints = place.Prints;
                for (int i = 0; i < prints.Count; i++)
                {
                    Print print = prints[i];
                    print.Age += wear;
                    prints[i] = print;
                }
                prints.RemoveAll(print => print.Age >= LifeMinutes);
            }
        }

        /// <summary>Follow one character and leave a print if it's walked far enough on snow.</summary>
        private void Follow(ScreenState state, Place place, Character who, StepKind kind, Func<int, int, bool> isSnowy, bool leavePrints, SnowPaths? paths)
        {
            Rectangle box = who.GetBoundingBox();
            if (box.IsEmpty)
                return;
            Vector2 feet = new(box.Center.X / (float)Game1.pixelZoom, box.Center.Y / (float)Game1.pixelZoom);

            if (!state.Walkers.TryGetValue(who, out Walker? walker))
            {
                state.Walkers[who] = new Walker { Last = feet, SeenTick = state.Tick };
                return;
            }
            walker.SeenTick = state.Tick;
            Vector2 move = feet - walker.Last;
            walker.Last = feet;
            if (move.LengthSquared() < 0.0001f)
                return;
            if (move.Length() > MaxStepPerTick)
            {
                walker.Distance = 0f; // a warp or a jump, not a step
                return;
            }

            float stride = kind switch { StepKind.Horse => HorseStride, StepKind.Animal => AnimalStride, _ => PersonStride };
            if (!TryStep(feet, move, ref walker.Distance, ref walker.Left, stride, out Point at, out bool sideways))
                return;

            // only on snow (the print's middle and both ends), not on floors or tilled soil the player made
            int reach = kind == StepKind.Person ? 2 : 1;
            bool snowy = sideways
                ? isSnowy(at.X, at.Y) && isSnowy(at.X - reach, at.Y) && isSnowy(at.X + reach, at.Y)
                : isSnowy(at.X, at.Y) && isSnowy(at.X, at.Y - reach) && isSnowy(at.X, at.Y + reach);
            if (!snowy)
                return;
            Vector2 tile = new(MathF.Floor(at.X / 16f), MathF.Floor(at.Y / 16f));
            if (place.Location.terrainFeatures.TryGetValue(tile, out TerrainFeature? feature) && feature is Flooring or HoeDirt)
                return;

            // each step wears the snow down a little, so a way walked again and again becomes a trodden path
            paths?.Step(place.Location, at.X, at.Y, kind switch { StepKind.Horse => SnowPaths.HorseWear, StepKind.Animal => SnowPaths.AnimalWear, _ => SnowPaths.PersonWear });
            if (!leavePrints)
                return;

            // which way the print points
            byte cell;
            SpriteEffects effects;
            if (kind != StepKind.Person)
            {
                cell = SpriteFactory.GroundPawPrint;
                effects = SpriteEffects.None;
            }
            else if (sideways)
            {
                // (the foot on the lower side of the trail is the mirror image, so its toe also turns outward)
                cell = SpriteFactory.GroundFootprintLeft;
                effects = (walker.Left ? SpriteEffects.None : SpriteEffects.FlipVertically) | (move.X > 0 ? SpriteEffects.FlipHorizontally : SpriteEffects.None);
            }
            else
            {
                cell = SpriteFactory.GroundFootprintUp;
                effects = (walker.Left ? SpriteEffects.None : SpriteEffects.FlipHorizontally) | (move.Y > 0 ? SpriteEffects.FlipVertically : SpriteEffects.None);
            }

            List<Print> prints = place.Prints;
            prints.Add(new Print { X = at.X, Y = at.Y, Cell = cell, Effects = effects });
            if (prints.Count > MaxPrintsPerPlace)
                prints.RemoveRange(0, prints.Count - MaxPrintsPerPlace);
        }

        /// <summary>Get the time of day in game minutes since midnight, including the minutes passing until the clock next ticks.</summary>
        private static float GetClock()
        {
            int time = Game1.timeOfDay;
            float minutes = time / 100 * 60 + time % 100;
            int perTenMinutes = Game1.realMilliSecondsPerGameTenMinutes;
            if (perTenMinutes > 0)
                minutes += Math.Clamp(Game1.gameTimeInterval / (float)perTenMinutes, 0f, 1f) * 10f;
            return minutes;
        }


        /*********
        ** Private types
        *********/
        /// <summary>What kind of steps a character takes.</summary>
        private enum StepKind
        {
            /// <summary>A person's boots (players, villagers, children).</summary>
            Person,

            /// <summary>A pet's or farm animal's paws or hooves.</summary>
            Animal,

            /// <summary>A horse's hooves (a longer stride).</summary>
            Horse
        }

        /// <summary>One print in the snow.</summary>
        private struct Print
        {
            /// <summary>Its middle's X position, in game pixels.</summary>
            public int X;

            /// <summary>Its middle's Y position, in game pixels.</summary>
            public int Y;

            /// <summary>Its sprite in the ground sheet.</summary>
            public byte Cell;

            /// <summary>How the sprite is flipped to point the way the character walked.</summary>
            public SpriteEffects Effects;

            /// <summary>How worn it is, in game minutes (see <see cref="SnowingWear"/>).</summary>
            public float Age;
        }

        /// <summary>A character being followed.</summary>
        private sealed class Walker
        {
            /// <summary>Where its feet were last tick, in game pixels.</summary>
            public Vector2 Last;

            /// <summary>How far it's walked since its last print.</summary>
            public float Distance;

            /// <summary>Whether its last print was the left foot.</summary>
            public bool Left;

            /// <summary>The last tick it was seen.</summary>
            public int SeenTick;
        }

        /// <summary>The prints in one location.</summary>
        private sealed class Place
        {
            /// <summary>The location.</summary>
            public readonly GameLocation Location;

            /// <summary>The prints, oldest first.</summary>
            public readonly List<Print> Prints = new();

            /// <summary>Construct an instance.</summary>
            public Place(GameLocation location)
            {
                this.Location = location;
            }
        }

        /// <summary>The footprints for one split-screen player.</summary>
        private sealed class ScreenState
        {
            /// <summary>The <see cref="FootprintLayer.Generation"/> this state was last reset for.</summary>
            public int Generation = -1;

            /// <summary>The date the prints are for.</summary>
            public int DayKey = -1;

            /// <summary>The prints in each location, by location name.</summary>
            public readonly Dictionary<string, Place> Places = new(StringComparer.OrdinalIgnoreCase);

            /// <summary>The characters being followed in the current location.</summary>
            public readonly Dictionary<Character, Walker> Walkers = new(ReferenceEqualityComparer.Instance);

            /// <summary>The location being followed.</summary>
            public GameLocation? Location;

            /// <summary>The game clock when prints last wore down, in game minutes, or -1 if not yet.</summary>
            public float LastClock = -1f;

            /// <summary>The number of updates so far.</summary>
            public int Tick;

            /// <summary>Get the prints for a location, adding it if needed.</summary>
            /// <param name="location">The location.</param>
            public Place GetPlace(GameLocation location)
            {
                string key = location.NameOrUniqueName ?? string.Empty;
                if (!this.Places.TryGetValue(key, out Place? place) || !ReferenceEquals(place.Location, location))
                    this.Places[key] = place = new Place(location);
                return place;
            }

            /// <summary>Forget everything.</summary>
            public void Reset()
            {
                this.Places.Clear();
                this.Walkers.Clear();
                this.Location = null;
                this.LastClock = -1f;
                this.Tick = 0;
            }
        }
    }
}
