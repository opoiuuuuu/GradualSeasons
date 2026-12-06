using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;
using xTile;
using xTile.Layers;
using xTile.Tiles;

namespace GradualSeasons
{
    /// <summary>The search for snow that stops in a straight line along the tile grid (the <c>gs_find_lines</c> command and the line check key), worked through a little at a time so the game keeps running.</summary>
    internal sealed partial class SeasonTileLayer
    {
        /// <summary>How different two pixels must be (red, green and blue differences added up) to count as a change (see <see cref="FinishLineSearch"/>).</summary>
        private const int LineColourDifference = 40;

        /// <summary>How long (in pixels) each of two sides meeting at a tile's corner must be perfectly straight for a search to call it a square (see <see cref="FinishLineSearch"/>).</summary>
        private const int SquareSidePixels = 8;

        /// <summary>The state for looking for straight snow lines (see <see cref="StartLineSearch"/>), apart from the screens' so a search never makes the player's tiles be built again.</summary>
        private readonly ScreenState FinderState = new();

        /// <summary>Start looking for where the snow coming or going stops in a straight line along the tile grid, like a square of snow left in the thaw or a tile the snow skipped (for the <c>gs_find_lines</c> console command). The search is worked through a little at a time with <see cref="ContinueLineSearch"/>, so the game keeps running.</summary>
        /// <param name="location">The location.</param>
        /// <param name="target">What the map shows today.</param>
        /// <param name="minLength">The fewest tiles in a row for a line to count.</param>
        /// <param name="buildingAreas">The tiles the location's buildings are drawn over.</param>
        /// <param name="reason">Receives why there's nothing to look at here, if there isn't.</param>
        /// <returns>The search, or <c>null</c> if there's nothing to look at here (see <paramref name="reason"/>).</returns>
        /// <remarks>
        /// Every tile of the map is built the way the game draws it (all its layers, with the change on top) and compared with the map
        /// fully in this season and fully in the other season. Only snow counts: a pixel "can change" where snow comes or goes between
        /// the two seasons (not where grass, paving or water only change colour), and "changed" where the map as drawn differs from this
        /// season. A line is where the snow stops exactly on a tile line for at least a whole tile (changed on one side, not on the
        /// other); a square is a tile with two such straight sides meeting at its corner, like a tile left behind by a per-tile rule.
        /// Walls and roof edges look the same in both seasons, so they never count.
        /// Edges this mod makes on purpose don't count either: along water (the ice forms and melts evenly while its bank follows the
        /// patches), along paths and bridges (snow settles there later), around the small things drawn on the map that change as a
        /// whole (see <see cref="TryGetWholeObject"/>), and the ground hidden under farm buildings.
        /// </remarks>
        public LineSearch? StartLineSearch(GameLocation location, in SeasonTileTarget target, int minLength, List<Rectangle> buildingAreas, out string? reason)
        {
            reason = null;
            Map? map = location.Map;
            Layer? back = map?.GetLayer("Back");
            if (map is null || back is null)
            {
                reason = "its map has no ground layer";
                return null;
            }
            if (!target.Active || (target.OverlaySeason != Season.Winter && location.GetSeason() != Season.Winter))
            {
                reason = "no snow is coming or going here today (it only looks at snow)";
                return null;
            }
            int dateKey = this.StartDayIfNeeded();
            ScreenState state = this.FinderState;
            if (!state.IsFor(location, map, target, dateKey))
                state.StartFor(location, map, target, dateKey);
            if (this.IsWaitingForDayOne(location, map, target))
            {
                reason = "this map changes on day 1 today, like in the plain game, because another mod's art covers most of its ground for this season only";
                return null;
            }

            // the layers the game draws, in its order, and which of them change
            var layers = new List<(Layer Layer, WorldDrawStep Group, int Index, bool Changes)>();
            foreach (Layer layer in map.Layers)
            {
                if (!FindLayer(location, layer, out WorldDrawStep group, out _))
                    continue;
                bool changes = !(target.GroundOnly && group is not (WorldDrawStep.Background or WorldDrawStep.Buildings or WorldDrawStep.Sorted))
                    && (target.StandingChanges || group is WorldDrawStep.Background);
                layers.Add((layer, group, IndexOf(map, layer), changes));
            }
            layers.Sort((a, b) => a.Group != b.Group ? a.Group.CompareTo(b.Group) : a.Index.CompareTo(b.Index));
            state.ComposedEdges.Clear();
            return new LineSearch(location, map, target, minLength, buildingAreas, layers, back.LayerWidth, back.LayerHeight);
        }

        /// <summary>Work on a search for straight snow lines (see <see cref="StartLineSearch"/>) for a while.</summary>
        /// <param name="search">The search.</param>
        /// <param name="budgetMs">About how long to work this time, in milliseconds.</param>
        /// <returns>Whether the search is done (its <see cref="LineSearch.Lines"/> and <see cref="LineSearch.Squares"/> are then filled in).</returns>
        public bool ContinueLineSearch(LineSearch search, double budgetMs)
        {
            System.Diagnostics.Stopwatch timer = System.Diagnostics.Stopwatch.StartNew();
            int dateKey = this.StartDayIfNeeded();
            ScreenState state = this.FinderState;
            if (!state.IsFor(search.Location, search.Map, search.Target, dateKey))
            {
                state.StartFor(search.Location, search.Map, search.Target, dateKey);
                if (search.Pass > 0 || search.Next > 0)
                {
                    // (another search used the state in between: start this one over)
                    state.ComposedEdges.Clear();
                    search.Pass = 0;
                    search.Next = 0;
                    search.Made.Clear();
                }
            }

            // every tile is made twice: first so each one knows what the tiles around it draw along their shared sides (see
            // FindSeams), then to see what it looks like with them
            int tiles = search.Width * search.Height;
            state.Composing = true;
            try
            {
                while (search.Pass < 2)
                {
                    if (search.Next >= tiles)
                    {
                        search.Pass++;
                        search.Next = 0;
                        continue;
                    }
                    int x = search.Next % search.Width;
                    int y = search.Next / search.Width;
                    search.Next++;
                    if (search.Pass == 0)
                    {
                        foreach ((Layer layer, WorldDrawStep group, int index, bool changes) in search.Layers)
                        {
                            if (changes && x < layer.LayerWidth && y < layer.LayerHeight && layer.Tiles[x, y] is Tile tile)
                            {
                                // (kept for the second time round, which only makes again the tiles that hold back from a seam)
                                Cell cell = this.BuildCell(state, search.Location, layer, index, tile, group, x, y, search.Target);
                                search.Made[new CellKey(index, x, y, tile.TileIndex)] = (cell, cell.IsComposed ? (Color[])state.CellPixels.Clone() : null);
                            }
                        }
                    }
                    else
                        this.ComposeTileForLines(state, search, x, y);

                    if (timer.Elapsed.TotalMilliseconds >= budgetMs)
                    {
                        search.WorkMs += timer.Elapsed.TotalMilliseconds;
                        return false;
                    }
                }
            }
            finally
            {
                state.Composing = false;
            }

            state.ComposedEdges.Clear();
            this.FinishLineSearch(state, search);
            search.WorkMs += timer.Elapsed.TotalMilliseconds;
            return true;
        }

        /// <summary>Build one tile of a map the way the game draws it (all its layers, with the change on top), and note which of its pixels changed and could change (see <see cref="StartLineSearch"/>).</summary>
        private void ComposeTileForLines(ScreenState state, LineSearch search, int x, int y)
        {
            Color[] now = search.Now;
            Color[] other = search.Other;
            Color[] shown = search.Shown;
            Array.Clear(now);
            Array.Clear(other);
            Array.Clear(shown);
            foreach ((Layer layer, WorldDrawStep group, int layerIndex, bool changes) in search.Layers)
            {
                if (x >= layer.LayerWidth || y >= layer.LayerHeight || layer.Tiles[x, y] is not Tile tile || tile.TileSheet is not TileSheet sheet
                    || string.IsNullOrEmpty(sheet.ImageSource) || !TryGetOrientation(tile, out int orientation) || this.LoadSheet(sheet.ImageSource) is not SheetData current)
                    continue;
                xTile.Dimensions.Rectangle bounds = sheet.GetTileImageBounds(tile.TileIndex);
                if (!IsInside(bounds, current))
                    continue;
                SheetData? otherSheet = this.TryGetOtherSheet(sheet.ImageSource, search.Target.OverlaySeason, out _, out SheetData? found) && found.Width == current.Width && found.Height == current.Height ? found : null;

                // the change drawn over this layer's tile, the way the game draws it (as made the first time round, unless it has to hold
                // back from a seam now that every tile around it is known)
                Cell cell = Cell.Empty;
                Color[]? pixels = null;
                if (changes)
                {
                    CellKey key = new(layerIndex, x, y, tile.TileIndex);
                    if (search.Made.TryGetValue(key, out var made) && !this.HoldsBack(state, search, layer, layerIndex, x, y, key))
                        (cell, pixels) = made;
                    else
                    {
                        cell = this.BuildCell(state, search.Location, layer, layerIndex, tile, group, x, y, search.Target);
                        pixels = state.CellPixels;
                    }
                }
                for (int row = 0; row < TileSize; row++)
                {
                    for (int column = 0; column < TileSize; column++)
                    {
                        if (!IsLineFrame(column, row))
                            continue;
                        int i = row * TileSize + column;
                        GetSpritePixel(orientation, column, row, out int spriteColumn, out int spriteRow);
                        int index = (bounds.Y + spriteRow) * current.Width + bounds.X + spriteColumn;
                        Color pixel = current.Pixels[index];
                        Color overlay = Color.Transparent;
                        if (cell.IsComposed && pixels != null)
                            overlay = pixels[i] * (cell.Tint.A / 255f);
                        else if (cell.Texture != null && otherSheet != null && ReferenceEquals(cell.Texture, otherSheet.Texture))
                            overlay = otherSheet.Pixels[(cell.Source.Y + row) * otherSheet.Width + cell.Source.X + column] * (cell.Tint.A / 255f);
                        now[i] = Over(pixel, now[i]);
                        other[i] = Over(otherSheet?.Pixels[index] ?? pixel, other[i]);
                        shown[i] = Over(overlay, Over(pixel, shown[i]));
                    }
                }
            }

            for (int row = 0; row < TileSize; row++)
            {
                for (int column = 0; column < TileSize; column++)
                {
                    if (!IsLineFrame(column, row))
                        continue;
                    int i = row * TileSize + column;
                    int at = (y * TileSize + row) * search.Width * TileSize + x * TileSize + column;
                    search.Changed[at] = Difference(shown[i], now[i]) > LineColourDifference;
                    search.Changeable[at] = Difference(other[i], now[i]) > LineColourDifference && IsSnowForLines(other[i]) != IsSnowForLines(now[i]);
                }
            }
        }

        /// <summary>Get whether a pixel of a tile is within two pixels of its sides, the only ones a search for straight lines looks at (see <see cref="FinishLineSearch"/>).</summary>
        private static bool IsLineFrame(int column, int row)
        {
            return column < 2 || column >= TileSize - 2 || row < 2 || row >= TileSize - 2;
        }

        /// <summary>Get whether a tile made the first time round in a search holds back from a seam (see <see cref="FindSeams"/>), either then or now that every tile around it is known, so it has to be made again.</summary>
        private bool HoldsBack(ScreenState state, LineSearch search, Layer layer, int layerIndex, int x, int y, CellKey key)
        {
            if (!state.ComposedEdges.TryGetValue(key, out Border edges))
                return false; // (a tile without sides noted never holds back)
            if (edges.Mended != 0)
                return true;
            this.FindSeams(state, search.Location, layer, layerIndex, x, y, ref edges, canMend: true);
            return edges.Mended != 0;
        }

        /// <summary>Find the straight lines and squares once every tile of a search is built (see <see cref="StartLineSearch"/>).</summary>
        private void FinishLineSearch(ScreenState state, LineSearch search)
        {
            GameLocation location = search.Location;
            SeasonTileTarget target = search.Target;
            List<Rectangle> buildingAreas = search.BuildingAreas;
            var layers = search.Layers;
            int width = search.Width;
            int height = search.Height;
            int pixelWidth = width * TileSize;
            bool[] changed = search.Changed;
            bool[] changeable = search.Changeable;
            int minLength = search.MinLength;
            var lines = search.Lines;
            var squares = search.Squares;

            // the tiles whose edges are straight on purpose: water, paths and bridges, small things that change as a whole, and
            // the ground under buildings
            bool[] onPurpose = new bool[width * height];
            bool[] objectTile = new bool[width * height]; // (a small object's own tiles change bit by bit on their own, so the edges between them are its art's)
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    bool skip = IsWater(location, x, y) || state.IsPathOrPaving(x, y) || location.doesTileHaveProperty(x, y, "Type", "Back") is "Stone" or "Wood";
                    foreach (Rectangle area in buildingAreas)
                        skip |= area.Contains(x, y);
                    foreach ((Layer layer, WorldDrawStep group, _, bool changes) in layers)
                    {
                        if (objectTile[y * width + x])
                            break;
                        objectTile[y * width + x] = changes && group != WorldDrawStep.Background && target.ObjectClumps && x < layer.LayerWidth && y < layer.LayerHeight && layer.Tiles[x, y] != null
                            && this.TryGetWholeObject(location, layer, x, y, target.OverlaySeason, out _, out _, out _);
                    }
                    onPurpose[y * width + x] = skip || objectTile[y * width + x];
                }
            }

            // along each tile edge, the longest run of pixels where the snow stops exactly on the tile line: it changed on one side and
            // not the other, two pixels deep on both sides (the patches' own edges cross a tile line or wobble along it)
            int[] leftRun = new int[width * height];   // the tile's left edge
            int[] topRun = new int[width * height];    // the tile's top edge
            bool IsExactEdge(int insideA, int outsideA, int insideB, int outsideB)
            {
                return changeable[insideA] && changeable[outsideA] && changeable[insideB] && changeable[outsideB]
                    && changed[insideA] == changed[outsideA] && changed[insideB] == changed[outsideB] && changed[insideA] != changed[insideB];
            }
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int tile = y * width + x;
                    if (x > 0 && onPurpose[tile] == onPurpose[tile - 1] && !(objectTile[tile] && objectTile[tile - 1])) // (not where something straight on purpose meets the rest, or inside a small object)
                    {
                        int run = 0;
                        for (int row = 0; row < TileSize; row++)
                        {
                            int at = (y * TileSize + row) * pixelWidth + x * TileSize;
                            run = IsExactEdge(at - 1, at - 2, at, at + 1) ? run + 1 : 0;
                            leftRun[tile] = Math.Max(leftRun[tile], run);
                        }
                    }
                    if (y > 0 && onPurpose[tile] == onPurpose[tile - width] && !(objectTile[tile] && objectTile[tile - width]))
                    {
                        int run = 0;
                        for (int column = 0; column < TileSize; column++)
                        {
                            int at = y * TileSize * pixelWidth + x * TileSize + column;
                            run = IsExactEdge(at - pixelWidth, at - 2 * pixelWidth, at, at + pixelWidth) ? run + 1 : 0;
                            topRun[tile] = Math.Max(topRun[tile], run);
                        }
                    }
                }
            }

            // lines: perfectly straight along a whole tile edge or more
            for (int x = 1; x < width; x++)
            {
                for (int y = 0; y < height;)
                {
                    int start = y;
                    while (y < height && leftRun[y * width + x] >= TileSize)
                        y++;
                    if (y - start >= minLength)
                        lines.Add((true, x, start, y - start));
                    y = Math.Max(y, start + 1);
                }
            }
            for (int y = 1; y < height; y++)
            {
                for (int x = 0; x < width;)
                {
                    int start = x;
                    while (x < width && topRun[y * width + x] >= TileSize)
                        x++;
                    if (x - start >= minLength)
                        lines.Add((false, start, y, x - start));
                    x = Math.Max(x, start + 1);
                }
            }

            // squares: a tile with straight sides meeting at a corner, which the patches' rounded shapes never make
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int across = Math.Max(leftRun[y * width + x], x + 1 < width ? leftRun[y * width + x + 1] : 0);
                    int down = Math.Max(topRun[y * width + x], y + 1 < height ? topRun[(y + 1) * width + x] : 0);
                    if (across >= SquareSidePixels && down >= SquareSidePixels)
                        squares.Add(new Point(x, y));
                }
            }
        }

        /// <summary>Get whether a pixel counts as snow when looking for straight lines (not water's blue, or the blue of winter rock).</summary>
        private static bool IsSnowForLines(Color color)
        {
            return IsLightSnowPixel(color) && !IsWaterColor(color);
        }

        /// <summary>A search for straight snow lines in one place, worked through a little at a time (see <see cref="StartLineSearch"/>).</summary>
        public sealed class LineSearch
        {
            /// <summary>The place being searched.</summary>
            public GameLocation Location { get; }

            /// <summary>The straight lines found along the tile grid (vertical or not, the first tile, and the length in tiles).</summary>
            public List<(bool Vertical, int X, int Y, int Length)> Lines { get; } = new();

            /// <summary>The single tiles changed differently from all around them.</summary>
            public List<Point> Squares { get; } = new();

            /// <summary>How long the search has worked so far, in milliseconds.</summary>
            public double WorkMs { get; internal set; }

            internal Map Map { get; }
            internal SeasonTileTarget Target { get; }
            internal int MinLength { get; }
            internal List<Rectangle> BuildingAreas { get; }
            internal List<(Layer Layer, WorldDrawStep Group, int Index, bool Changes)> Layers { get; }
            internal int Width { get; }
            internal int Height { get; }

            /// <summary>Which pixels of the whole map changed, and which could change (row by row).</summary>
            internal bool[] Changed { get; }
            internal bool[] Changeable { get; }

            /// <summary>Buffers for one tile as it looks now, in the other season, and as drawn.</summary>
            internal Color[] Now { get; } = new Color[TileSize * TileSize];
            internal Color[] Other { get; } = new Color[TileSize * TileSize];
            internal Color[] Shown { get; } = new Color[TileSize * TileSize];

            /// <summary>Each tile's change as made the first time round, with its pixels if they're its own (see <see cref="HoldsBack"/>).</summary>
            internal Dictionary<CellKey, (Cell Cell, Color[]? Pixels)> Made { get; } = new();

            /// <summary>Which time the tiles are being made (0 or 1), and the next tile to make.</summary>
            internal int Pass;
            internal int Next;

            internal LineSearch(GameLocation location, Map map, SeasonTileTarget target, int minLength, List<Rectangle> buildingAreas, List<(Layer Layer, WorldDrawStep Group, int Index, bool Changes)> layers, int width, int height)
            {
                this.Location = location;
                this.Map = map;
                this.Target = target;
                this.MinLength = minLength;
                this.BuildingAreas = buildingAreas;
                this.Layers = layers;
                this.Width = width;
                this.Height = height;
                this.Changed = new bool[width * TileSize * height * TileSize];
                this.Changeable = new bool[this.Changed.Length];
            }
        }
    }
}
