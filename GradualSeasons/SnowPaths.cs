using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace GradualSeasons
{
    /// <summary>Paths worn into the snow where people and animals keep walking, which build up over the days and fade where nobody walks or fresh snow falls.</summary>
    /// <remarks>
    /// Every footprint (see <see cref="FootprintLayer"/>) also wears the snow down a little where it lands, on a grid of
    /// <see cref="CellSize"/>-pixel cells. A way walked again and again (a villager's daily walk, your way to the shops)
    /// turns into a trodden path in the game's own colours: white snow turns the light cyan of the game's snowy paths, snow
    /// that's already cyan turns a shade darker, and busy ways get boot dents a shade darker again, while places nobody
    /// walks keep their fresh snow. Each night the paths fade a little, and a lot after fresh snow, so routes nobody uses
    /// any more disappear in a few days. They're drawn on the ground like the footprints, only on pixels that look like
    /// snow, and saved with the game (the main player's copy).
    /// </remarks>
    internal sealed class SnowPaths
    {
        /*********
        ** Delegates
        *********/
        /// <summary>Get the colour of the ground at a spot, if it looks like snow right now.</summary>
        /// <param name="pixelX">The X position, in game pixels.</param>
        /// <param name="pixelY">The Y position, in game pixels.</param>
        /// <param name="snow">The ground's colour there (premultiplied), if it's snow.</param>
        public delegate bool SnowReader(int pixelX, int pixelY, out Color snow);


        /*********
        ** Fields
        *********/
        /// <summary>The size of a wear cell, in game pixels.</summary>
        internal const int CellSize = 4;

        /// <summary>How much one of a person's footprints wears the snow where it lands.</summary>
        internal const float PersonWear = 1f;

        /// <summary>How much one of a pet's or farm animal's prints wears the snow.</summary>
        internal const float AnimalWear = 0.5f;

        /// <summary>How much one of a horse's hoof prints wears the snow.</summary>
        internal const float HorseWear = 1.2f;

        /// <summary>How worn the snow must be for a path to start showing (a pass or two the same way).</summary>
        internal const float ShowFrom = 1.5f;

        /// <summary>How much more wear it takes from <see cref="ShowFrom"/> until a path is trodden all over, rather than scattered pixels (about two passes).</summary>
        private const float EdgeWear = 1.5f;

        /// <summary>How worn the snow must be for boot dents to start showing (a way walked a few times a day for a few days).</summary>
        private const float DentsFrom = 10f;

        /// <summary>How much more wear it takes from <see cref="DentsFrom"/> until the dents are as many as they get.</summary>
        private const float DentsWear = 12f;

        /// <summary>How worn the snow must be for the middle of a path to start turning a shade darker all over (one of the busiest ways).</summary>
        private const float DeepFrom = 20f;

        /// <summary>How much more wear it takes from <see cref="DeepFrom"/> until the middle is as dark as it gets.</summary>
        private const float DeepWear = 10f;

        /// <summary>The most wear a cell keeps, so a very busy path still fades within days once nobody uses it.</summary>
        internal const float MaxWear = 48f;

        /// <summary>How much of a path is left after a night.</summary>
        internal const float NightlyKeep = 0.7f;

        /// <summary>How much of a path is left after a night of snowfall (multiplied with <see cref="NightlyKeep"/>).</summary>
        internal const float FreshSnowKeep = 0.4f;

        /// <summary>How much of a path is left after an hour of snowfall during the day.</summary>
        internal const float SnowingHourKeep = 0.9f;

        /// <summary>How far a footprint spreads its wear, in cells each way: people never walk exactly the same line, so a path is wider than one trail (about a tile and a half once it's well trodden).</summary>
        private const int SpreadCells = 3;

        /// <summary>How quickly a footprint's wear falls off with distance, in cells (a Gaussian's standard deviation).</summary>
        private const float SpreadSigma = 1.4f;

        /// <summary>The share of a footprint's wear each cell around it gets, by its offset (row by row, <see cref="SpreadCells"/> each way).</summary>
        private static readonly float[] Spread = BuildSpread();

        /// <summary>The number of map tiles along each side of a drawing chunk.</summary>
        private const int ChunkTiles = 16;

        /// <summary>The number of game pixels along each side of a drawing chunk.</summary>
        private const int ChunkPixels = ChunkTiles * 16;

        /// <summary>The fewest ticks between two redraws of the same chunk while the paths there change.</summary>
        private const int RedrawTicks = 45;

        /// <summary>One shade down the game's own snow colours, as a multiplier for red, green and blue: its white snow (253, 255, 255) times this is the light cyan of its snowy paths (198, 243, 255), and that times this is close to its next blue (145, 229, 255).</summary>
        private static readonly Vector3 ShadeDown = new(198f / 253f, 243f / 255f, 1f);

        /// <summary>The paths in each place, by location name.</summary>
        private readonly Dictionary<string, PathMap> Maps = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The time of day the snowfall wear was last applied, or -1 to start counting.</summary>
        private int LastTime = -1;


        /*********
        ** Public methods
        *********/
        /// <summary>Wear the snow down where a footprint lands.</summary>
        /// <param name="location">The location.</param>
        /// <param name="pixelX">The print's X position, in game pixels.</param>
        /// <param name="pixelY">The print's Y position, in game pixels.</param>
        /// <param name="amount">How much the print wears the snow (see <see cref="PersonWear"/>).</param>
        public void Step(GameLocation location, int pixelX, int pixelY, float amount)
        {
            PathMap? map = this.GetMap(location, create: true);
            if (map is not null)
                StepOn(map, pixelX, pixelY, amount);
        }

        /// <summary>Wear the snow down where a footprint lands in a place given by name and size (for tests).</summary>
        /// <param name="name">The location name.</param>
        /// <param name="widthTiles">The map width in tiles.</param>
        /// <param name="heightTiles">The map height in tiles.</param>
        /// <param name="pixelX">The print's X position, in game pixels.</param>
        /// <param name="pixelY">The print's Y position, in game pixels.</param>
        /// <param name="amount">How much the print wears the snow.</param>
        internal void StepOn(string name, int widthTiles, int heightTiles, int pixelX, int pixelY, float amount)
        {
            if (!this.Maps.TryGetValue(name, out PathMap? map))
                this.Maps[name] = map = new PathMap(name, (widthTiles * 16 + CellSize - 1) / CellSize, (heightTiles * 16 + CellSize - 1) / CellSize);
            StepOn(map, pixelX, pixelY, amount);
        }

        /// <summary>Get the wear at a pixel of a place given by name (for tests and the status command), or 0 if it has no paths.</summary>
        /// <param name="name">The location name.</param>
        /// <param name="pixelX">The X position, in game pixels.</param>
        /// <param name="pixelY">The Y position, in game pixels.</param>
        internal float SampleOn(string name, int pixelX, int pixelY)
        {
            return this.Maps.TryGetValue(name, out PathMap? map) ? map.Sample(pixelX, pixelY) : 0f;
        }

        /// <summary>Wear a map's snow down where a footprint lands.</summary>
        private static void StepOn(PathMap map, int pixelX, int pixelY, float amount)
        {
            int cellX = pixelX / CellSize;
            int cellY = pixelY / CellSize;
            const int Side = SpreadCells * 2 + 1;
            for (int dy = -SpreadCells; dy <= SpreadCells; dy++)
            {
                for (int dx = -SpreadCells; dx <= SpreadCells; dx++)
                {
                    int x = cellX + dx;
                    int y = cellY + dy;
                    float share = Spread[(dy + SpreadCells) * Side + dx + SpreadCells];
                    if (share <= 0f || x < 0 || y < 0 || x >= map.Width || y >= map.Height)
                        continue;
                    int index = y * map.Width + x;
                    map.Wear[index] = Math.Min(MaxWear, map.Wear[index] + amount * share);
                }
            }
            map.MarkChanged(cellX * CellSize, cellY * CellSize);
        }

        /// <summary>Fill the paths in a little while it snows. Call this every tick.</summary>
        /// <param name="isSnowing">Whether it's snowing in a location right now.</param>
        public void Update(Func<GameLocation, bool> isSnowing)
        {
            int time = Game1.timeOfDay;
            if (this.LastTime < 0 || time < this.LastTime)
            {
                this.LastTime = time;
                return;
            }
            if (time / 100 == this.LastTime / 100)
                return; // (once an hour)
            this.LastTime = time;

            foreach (PathMap map in this.Maps.Values)
            {
                GameLocation? location = Game1.getLocationFromName(map.Name);
                if (location != null && isSnowing(location))
                    map.Scale(SnowingHourKeep);
            }
        }

        /// <summary>Fade the paths for a new day: a little each night, and a lot after a night of snowfall.</summary>
        /// <param name="freshSnow">Whether snow fell overnight (it's snowing at the start of the day).</param>
        public void StartDay(bool freshSnow)
        {
            this.LastTime = -1;
            List<string>? gone = null;
            foreach ((string name, PathMap map) in this.Maps)
            {
                map.Scale(NightlyKeep * (freshSnow ? FreshSnowKeep : 1f));
                map.MarkAllChanged(); // (the ground's snow changes from day to day)
                if (map.MaxWear() < ShowFrom * 0.5f)
                    (gone ??= new List<string>()).Add(name);
            }
            if (gone != null)
            {
                foreach (string name in gone)
                {
                    this.Maps[name].Dispose();
                    this.Maps.Remove(name);
                }
            }
        }

        /// <summary>Forget every path (when returning to the title screen).</summary>
        public void Clear()
        {
            foreach (PathMap map in this.Maps.Values)
                map.Dispose();
            this.Maps.Clear();
            this.LastTime = -1;
        }

        /// <summary>Draw the paths in the current location. Call this right after the game draws the ground (<c>RenderSteps.World_Background</c>), before the footprints.</summary>
        /// <param name="spriteBatch">The sprite batch being drawn.</param>
        /// <param name="location">The current location.</param>
        /// <param name="readSnow">Gets the ground's colour at a spot (in game pixels), if it looks like snow right now.</param>
        public void Draw(SpriteBatch spriteBatch, GameLocation location, SnowReader readSnow)
        {
            PathMap? map = this.GetMap(location, create: false);
            if (map is null)
                return;

            xTile.Dimensions.Rectangle viewport = Game1.viewport;
            int zoom = Game1.pixelZoom;
            int firstX = Math.Max(0, viewport.X / zoom / ChunkPixels);
            int firstY = Math.Max(0, viewport.Y / zoom / ChunkPixels);
            int lastX = Math.Min(map.ChunkColumns - 1, (viewport.X + viewport.Width) / zoom / ChunkPixels);
            int lastY = Math.Min(map.ChunkRows - 1, (viewport.Y + viewport.Height) / zoom / ChunkPixels);
            bool redrawn = false;
            for (int chunkY = firstY; chunkY <= lastY; chunkY++)
            {
                for (int chunkX = firstX; chunkX <= lastX; chunkX++)
                {
                    int key = chunkY * map.ChunkColumns + chunkX;
                    if (!map.Chunks.TryGetValue(key, out Chunk? chunk))
                        continue; // (no path was ever worn here)

                    // draw it again if its pixels were lost (see SeasonTileLayer.CreateLiveTexture)
                    if (SeasonTileLayer.LostContent(chunk.Texture))
                    {
                        chunk.Texture!.Dispose();
                        chunk.Texture = null;
                        chunk.Changed = true;
                    }

                    // redraw a changed chunk now and then (one a frame, so walking never stutters)
                    if (chunk.Changed && !redrawn && (chunk.Texture is null || Game1.ticks - chunk.DrawnTick >= RedrawTicks))
                    {
                        chunk = map.Redraw(key, chunkX, chunkY, readSnow, spriteBatch.GraphicsDevice);
                        redrawn = true;
                    }
                    if (chunk.Texture is null)
                        continue;

                    spriteBatch.Draw(chunk.Texture, new Vector2(chunkX * ChunkPixels * zoom - viewport.X, chunkY * ChunkPixels * zoom - viewport.Y), null, Color.White, 0f, Vector2.Zero, zoom, SpriteEffects.None, 0f);
                }
            }
        }

        /// <summary>Redraw the paths over an area soon, when something the paths leave alone (a floor, tilled soil or a building) is added or removed there.</summary>
        /// <param name="location">The location.</param>
        /// <param name="tiles">The area, in tiles.</param>
        public void MarkTilesChanged(GameLocation location, Rectangle tiles)
        {
            PathMap? map = this.GetMap(location, create: false);
            if (map is null || tiles.Width <= 0 || tiles.Height <= 0)
                return;

            int firstX = Math.Max(0, tiles.Left / ChunkTiles);
            int firstY = Math.Max(0, tiles.Top / ChunkTiles);
            int lastX = Math.Min(map.ChunkColumns - 1, Math.Max(0, tiles.Right - 1) / ChunkTiles);
            int lastY = Math.Min(map.ChunkRows - 1, Math.Max(0, tiles.Bottom - 1) / ChunkTiles);
            for (int y = firstY; y <= lastY; y++)
            {
                for (int x = firstX; x <= lastX; x++)
                {
                    if (map.Chunks.TryGetValue(y * map.ChunkColumns + x, out Chunk? chunk))
                        chunk.Changed = true; // (only chunks with paths: nothing to redraw elsewhere)
                }
            }
        }

        /// <summary>Get how much of the current location's snow is worn into paths, for the status command.</summary>
        /// <param name="location">The location.</param>
        /// <returns>The number of wear cells that show a path.</returns>
        public int CountPathCells(GameLocation location)
        {
            PathMap? map = this.GetMap(location, create: false);
            if (map is null)
                return 0;
            int count = 0;
            foreach (float wear in map.Wear)
            {
                if (wear >= ShowFrom)
                    count++;
            }
            return count;
        }

        /// <summary>Get the paths as save data.</summary>
        public SnowPathData ToData()
        {
            SnowPathData data = new();
            foreach (PathMap map in this.Maps.Values)
            {
                byte[] bytes = new byte[map.Wear.Length];
                for (int i = 0; i < bytes.Length; i++)
                    bytes[i] = (byte)Math.Clamp((int)MathF.Round(map.Wear[i] * 4f), 0, 255);

                using MemoryStream stream = new();
                using (DeflateStream deflate = new(stream, CompressionLevel.Optimal, leaveOpen: true))
                    deflate.Write(bytes, 0, bytes.Length);
                data.Places[map.Name] = new SnowPathData.Place { Width = map.Width, Height = map.Height, Wear = Convert.ToBase64String(stream.ToArray()) };
            }
            return data;
        }

        /// <summary>Load the paths from save data.</summary>
        /// <param name="data">The save data.</param>
        public void FromData(SnowPathData? data)
        {
            this.Clear();
            if (data?.Places is null)
                return;

            foreach ((string name, SnowPathData.Place place) in data.Places)
            {
                if (place is null || place.Width <= 0 || place.Height <= 0 || string.IsNullOrEmpty(place.Wear))
                    continue;

                using MemoryStream compressed = new(Convert.FromBase64String(place.Wear));
                using DeflateStream deflate = new(compressed, CompressionMode.Decompress);
                using MemoryStream raw = new();
                deflate.CopyTo(raw);
                byte[] bytes = raw.ToArray();
                if (bytes.Length != place.Width * place.Height)
                    continue;

                PathMap map = new(name, place.Width, place.Height);
                for (int i = 0; i < bytes.Length; i++)
                {
                    map.Wear[i] = bytes[i] / 4f;
                    if (map.Wear[i] >= ShowFrom * 0.5f)
                        map.MarkChanged(i % place.Width * CellSize, i / place.Width * CellSize);
                }
                this.Maps[name] = map;
            }
        }

        /// <summary>Get how many shades darker one pixel of a path is than the snow under it.</summary>
        /// <param name="wear">How worn the snow is there (see <see cref="ShowFrom"/>).</param>
        /// <param name="pixelX">The pixel's X position, in game pixels.</param>
        /// <param name="pixelY">The pixel's Y position, in game pixels.</param>
        /// <param name="seed">The location's seed, for the edge and the dents.</param>
        /// <returns>0 for fresh snow (nothing drawn), 1 for trodden snow, or 2 for a boot dent or the middle of one of the busiest ways.</returns>
        /// <remarks>
        /// Like the game's own pixel art there are no soft blends, only whole shades: the edge wobbles gently (a little more
        /// or less wear, on a noise a few pixels across), so a path never looks drawn with a ruler, and fades out as
        /// scattered pixels like the edges of the game's snowy paths. Dents come in little clumps rather than single-pixel grain.
        /// </remarks>
        internal static int GetShades(float wear, int pixelX, int pixelY, uint seed)
        {
            float level = wear * (0.85f + 0.3f * GroundLayer.ValueNoise(seed, pixelX, pixelY, 5f, 61));
            if (level < ShowFrom)
                return 0;

            // trodden snow, scattered in along the edge
            float trodden = Math.Min(1f, (level - ShowFrom) / EdgeWear);
            if (GroundLayer.ToUnit(GroundLayer.Hash(seed, pixelX, pixelY, 71)) >= trodden)
                return 0;

            // boot dents on a busy way (pairs of pixels, side by side or one above the other), and a darker middle on the busiest
            float dents = Math.Clamp((level - DentsFrom) / DentsWear, 0f, 1f);
            uint clump = (uint)(pixelX + pixelY) % 3u != 0u
                ? GroundLayer.Hash(seed, pixelX >> 1, pixelY, 73)
                : GroundLayer.Hash(seed, pixelX, pixelY >> 1, 74);
            if (level >= DentsFrom * 0.6f && GroundLayer.ToUnit(clump) < 0.04f + 0.16f * dents)
                return 2;
            float deep = Math.Clamp((level - DeepFrom) / DeepWear, 0f, 1f);
            return GroundLayer.ToUnit(GroundLayer.Hash(seed, pixelX, pixelY, 75)) < deep * 0.85f ? 2 : 1;
        }

        /// <summary>Get the colour of snow a few shades down the game's own snow colours (see <see cref="ShadeDown"/>).</summary>
        /// <param name="snow">The snow's colour (premultiplied).</param>
        /// <param name="shades">How many shades darker.</param>
        /// <returns>The darker colour, solid.</returns>
        internal static Color Darken(Color snow, int shades)
        {
            float scale = snow.A is > 0 and < 255 ? 255f / snow.A : 1f; // (undo premultiplied alpha)
            float r = Math.Min(255f, snow.R * scale);
            float g = Math.Min(255f, snow.G * scale);
            float b = Math.Min(255f, snow.B * scale);
            for (int i = 0; i < shades; i++)
            {
                r *= ShadeDown.X;
                g *= ShadeDown.Y;
                b *= ShadeDown.Z;
            }
            return new Color((int)MathF.Round(r), (int)MathF.Round(g), (int)MathF.Round(b), 255);
        }


        /*********
        ** Private methods
        *********/
        /// <summary>Build the share of a footprint's wear each cell around it gets (see <see cref="Spread"/>): a round Gaussian, cut off beyond <see cref="SpreadCells"/>.</summary>
        private static float[] BuildSpread()
        {
            const int Side = SpreadCells * 2 + 1;
            float[] spread = new float[Side * Side];
            for (int dy = -SpreadCells; dy <= SpreadCells; dy++)
            {
                for (int dx = -SpreadCells; dx <= SpreadCells; dx++)
                {
                    float distance = MathF.Sqrt(dx * dx + dy * dy);
                    spread[(dy + SpreadCells) * Side + dx + SpreadCells] = distance > SpreadCells + 0.5f ? 0f : MathF.Exp(-distance * distance / (2f * SpreadSigma * SpreadSigma));
                }
            }
            return spread;
        }

        /// <summary>Get a location's paths.</summary>
        /// <param name="location">The location.</param>
        /// <param name="create">Whether to start an empty map if it has none yet.</param>
        /// <remarks>Paths worn on a map of another size are forgotten: a mod changed the map since (like Stardew Valley Expanded added to a save), so they'd lie across its new layout, and its new part could never get paths.</remarks>
        private PathMap? GetMap(GameLocation location, bool create)
        {
            string name = location.NameOrUniqueName ?? string.Empty;
            if (location.Map?.Layers is not { Count: > 0 } layers)
                return null;
            int width = (layers[0].LayerWidth * 16 + CellSize - 1) / CellSize;
            int height = (layers[0].LayerHeight * 16 + CellSize - 1) / CellSize;

            if (this.Maps.TryGetValue(name, out PathMap? map))
            {
                if (map.Width == width && map.Height == height)
                    return map;
                map.Dispose();
                this.Maps.Remove(name);
            }
            if (!create)
                return null;

            map = new PathMap(name, width, height);
            this.Maps[name] = map;
            return map;
        }


        /*********
        ** Classes
        *********/
        /// <summary>The paths in one place.</summary>
        private sealed class PathMap : IDisposable
        {
            /// <summary>The location name.</summary>
            public readonly string Name;

            /// <summary>The number of wear cells across.</summary>
            public readonly int Width;

            /// <summary>The number of wear cells down.</summary>
            public readonly int Height;

            /// <summary>How worn each cell is, row by row.</summary>
            public readonly float[] Wear;

            /// <summary>The number of drawing chunks across.</summary>
            public int ChunkColumns => (this.Width * CellSize + ChunkPixels - 1) / ChunkPixels;

            /// <summary>The number of drawing chunks down.</summary>
            public int ChunkRows => (this.Height * CellSize + ChunkPixels - 1) / ChunkPixels;

            /// <summary>The drawn chunks, by index (row by row).</summary>
            public readonly Dictionary<int, Chunk> Chunks = new();

            /// <summary>The seed for the dents and slush.</summary>
            private readonly uint Seed;

            /// <summary>A reusable buffer for redrawing a chunk.</summary>
            private Color[]? Buffer;

            /// <summary>Construct an instance.</summary>
            public PathMap(string name, int width, int height)
            {
                this.Name = name;
                this.Width = width;
                this.Height = height;
                this.Wear = new float[width * height];
                this.Seed = GroundLayer.StableHash(name) ^ 0x5A0Du;
            }

            /// <summary>Mark the chunk containing a pixel (and its neighbours, for the wear spread across a chunk edge) as changed.</summary>
            public void MarkChanged(int pixelX, int pixelY)
            {
                const int Reach = (SpreadCells + 1) * CellSize; // (a footprint's spread, plus the blend between cells)
                for (int dy = -Reach; dy <= Reach; dy += Reach)
                {
                    for (int dx = -Reach; dx <= Reach; dx += Reach)
                    {
                        int x = (pixelX + dx) / ChunkPixels;
                        int y = (pixelY + dy) / ChunkPixels;
                        if (pixelX + dx < 0 || pixelY + dy < 0 || x >= this.ChunkColumns || y >= this.ChunkRows)
                            continue;
                        int key = y * this.ChunkColumns + x;
                        if (this.Chunks.TryGetValue(key, out Chunk? chunk))
                            chunk.Changed = true;
                        else
                            this.Chunks[key] = new Chunk { Changed = true };
                    }
                }
            }

            /// <summary>Mark every drawn chunk as changed.</summary>
            public void MarkAllChanged()
            {
                foreach (Chunk chunk in this.Chunks.Values)
                    chunk.Changed = true;
            }

            /// <summary>Scale every cell's wear.</summary>
            public void Scale(float keep)
            {
                for (int i = 0; i < this.Wear.Length; i++)
                    this.Wear[i] *= keep;
                this.MarkAllChanged();
            }

            /// <summary>Get the most worn cell's wear.</summary>
            public float MaxWear()
            {
                float max = 0f;
                foreach (float wear in this.Wear)
                    max = Math.Max(max, wear);
                return max;
            }

            /// <summary>Redraw one chunk's texture from the wear.</summary>
            /// <returns>The chunk, with no texture if no path shows in it.</returns>
            public Chunk Redraw(int key, int chunkX, int chunkY, SnowReader readSnow, GraphicsDevice device)
            {
                if (!this.Chunks.TryGetValue(key, out Chunk? chunk))
                    this.Chunks[key] = chunk = new Chunk();
                chunk.Changed = false;
                chunk.DrawnTick = Game1.ticks;

                Color[] pixels = this.Buffer ??= new Color[ChunkPixels * ChunkPixels];
                bool any = false;
                int left = chunkX * ChunkPixels;
                int top = chunkY * ChunkPixels;
                const float DrawFrom = ShowFrom * 0.8f; // (the least wear that can show, with the edge's wobble)
                for (int cellY = 0; cellY < ChunkPixels / CellSize; cellY++)
                {
                    for (int cellX = 0; cellX < ChunkPixels / CellSize; cellX++)
                    {
                        // skip a cell quickly if no path reaches it (its pixels blend only the cells right around it)
                        int mapCellX = left / CellSize + cellX;
                        int mapCellY = top / CellSize + cellY;
                        bool near = false;
                        for (int dy = -1; dy <= 1 && !near; dy++)
                        {
                            for (int dx = -1; dx <= 1 && !near; dx++)
                                near = this.At(mapCellX + dx, mapCellY + dy) >= DrawFrom;
                        }

                        for (int row = 0; row < CellSize; row++)
                        {
                            for (int column = 0; column < CellSize; column++)
                            {
                                int x = cellX * CellSize + column;
                                int y = cellY * CellSize + row;
                                Color color = Color.Transparent;
                                if (near)
                                {
                                    int pixelX = left + x;
                                    int pixelY = top + y;
                                    float wear = this.Sample(pixelX, pixelY);
                                    int shades = wear >= DrawFrom ? GetShades(wear, pixelX, pixelY, this.Seed) : 0;
                                    if (shades > 0 && readSnow(pixelX, pixelY, out Color snow))
                                        color = Darken(snow, shades); // (only on snow: not on paving, floors or tilled soil)
                                }
                                pixels[y * ChunkPixels + x] = color;
                                any |= color.A > 0;
                            }
                        }
                    }
                }

                if (!any)
                {
                    chunk.Texture?.Dispose();
                    chunk.Texture = null;
                    return chunk;
                }
                chunk.Texture ??= SeasonTileLayer.CreateLiveTexture(device, ChunkPixels, ChunkPixels); // (its pixels change as people walk, see CreateLiveTexture)
                TextureUpload.SetData(chunk.Texture, new Rectangle(0, 0, ChunkPixels, ChunkPixels), pixels, ChunkPixels * ChunkPixels);
                return chunk;
            }

            /// <summary>Get the wear at a pixel, blended smoothly between the cells around it.</summary>
            public float Sample(int pixelX, int pixelY)
            {
                float fx = (pixelX + 0.5f) / CellSize - 0.5f;
                float fy = (pixelY + 0.5f) / CellSize - 0.5f;
                int x0 = (int)MathF.Floor(fx);
                int y0 = (int)MathF.Floor(fy);
                float tx = fx - x0;
                float ty = fy - y0;
                float top = this.At(x0, y0) + (this.At(x0 + 1, y0) - this.At(x0, y0)) * tx;
                float bottom = this.At(x0, y0 + 1) + (this.At(x0 + 1, y0 + 1) - this.At(x0, y0 + 1)) * tx;
                return top + (bottom - top) * ty;
            }

            /// <inheritdoc />
            public void Dispose()
            {
                foreach (Chunk chunk in this.Chunks.Values)
                    chunk.Texture?.Dispose();
                this.Chunks.Clear();
            }

            /// <summary>Get a cell's wear (0 outside the map).</summary>
            private float At(int x, int y)
            {
                return x < 0 || y < 0 || x >= this.Width || y >= this.Height ? 0f : this.Wear[y * this.Width + x];
            }
        }

        /// <summary>A drawn square of the paths.</summary>
        private sealed class Chunk
        {
            /// <summary>The drawn paths, or <c>null</c> if none show here.</summary>
            public Texture2D? Texture;

            /// <summary>Whether the wear changed since it was drawn.</summary>
            public bool Changed;

            /// <summary>When it was last drawn (<see cref="Game1.ticks"/>).</summary>
            public int DrawnTick;
        }
    }

    /// <summary>The snow paths saved with the game (see <see cref="SnowPaths"/>).</summary>
    internal sealed class SnowPathData
    {
        /// <summary>The paths in each place, by location name.</summary>
        public Dictionary<string, Place> Places { get; set; } = new();

        /// <summary>The paths in one place.</summary>
        internal sealed class Place
        {
            /// <summary>The number of wear cells across.</summary>
            public int Width { get; set; }

            /// <summary>The number of wear cells down.</summary>
            public int Height { get; set; }

            /// <summary>Each cell's wear times four, as compressed bytes in base 64.</summary>
            public string Wear { get; set; } = string.Empty;
        }
    }
}
