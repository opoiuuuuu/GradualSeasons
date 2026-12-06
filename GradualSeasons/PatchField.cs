using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;

namespace GradualSeasons
{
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

        /// <summary>This thread's reusable buffers for building chunks (see <see cref="BuildChunk"/>).</summary>
        [ThreadStatic]
        private static float[]? ScratchA, ScratchB, ScratchRows;

        /// <summary>The cells inside the clean-up disk, relative to its middle.</summary>
        private static readonly Point[] Disk = BuildDisk(Radius);

        /// <summary>The grid chunks built so far, by location seed and chunk position.</summary>
        private static readonly Dictionary<(uint Seed, int X, int Y), float[]> Chunks = new();

        /// <summary>The key of the chunk read last.</summary>
        private static (uint Seed, int X, int Y) LastKey = (0, int.MinValue, int.MinValue);

        /// <summary>The chunk read last (most reads are in the same chunk as the one before).</summary>
        private static float[]? LastChunk;

        /// <summary>How far the edges' bends read the grid away from a pixel, at most, in pixels (see <see cref="Bends"/>).</summary>
        private static readonly int BendReach = (int)MathF.Ceiling(SumBends());

        /// <summary>How far around the screen chunks are built ahead of time, in pixels (about 16 tiles: a few seconds of walking).</summary>
        private const int AheadMargin = ChunkCells * Step;

        /// <summary>The chunks built ahead of time on another thread, waiting to be picked up (see <see cref="BuildAhead"/>).</summary>
        private static readonly ConcurrentDictionary<(uint Seed, int X, int Y), float[]> BuiltAhead = new();

        /// <summary>The chunks waiting to be built ahead of time, nearest first.</summary>
        private static readonly ConcurrentQueue<(uint Seed, int X, int Y)> AheadQueue = new();

        /// <summary>The chunks asked for ahead of time and not picked up yet (waiting, being built, or built).</summary>
        private static readonly ConcurrentDictionary<(uint Seed, int X, int Y), byte> AheadRequested = new();

        /// <summary>Whether the background builder is running (1) or not (0).</summary>
        private static int AheadRunning;

        /// <summary>The number of chunks built ahead of time and not picked up yet (for tests).</summary>
        internal static int BuiltAheadCount => BuiltAhead.Count;

        /// <summary>Whether chunks are waiting to be built ahead of time, or being built (for tests).</summary>
        internal static bool BuildingAhead => !AheadQueue.IsEmpty || Volatile.Read(ref AheadRunning) != 0;

        /// <summary>A reusable list for sorting the chunks to build ahead of time, nearest first.</summary>
        private static readonly List<(int Distance, int X, int Y)> AheadScratch = new();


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

        /// <summary>Get the pattern's values for a square block of pixels at once: exactly the same values as <see cref="Get"/>, but each corner of the bends' noise grids is worked out once for the block instead of once for every pixel (most of the time spent building a tile).</summary>
        /// <param name="seed">The location's seed.</param>
        /// <param name="left">The block's left pixel.</param>
        /// <param name="top">The block's top pixel.</param>
        /// <param name="size">The block's width and height in pixels.</param>
        /// <param name="output">Receives the values, row by row (at least <paramref name="size"/> squared).</param>
        public static void GetBlock(uint seed, int left, int top, int size, Span<float> output)
        {
            Span<float> readX = stackalloc float[size * size];
            Span<float> readY = stackalloc float[size * size];
            for (int row = 0; row < size; row++)
            {
                for (int column = 0; column < size; column++)
                {
                    readX[row * size + column] = left + column;
                    readY[row * size + column] = top + row;
                }
            }
            foreach (var bend in Bends)
            {
                AddBend(seed, left, top, size, bend.Cell, bend.SaltX, bend.Distance, readX);
                AddBend(seed, left, top, size, bend.Cell, bend.SaltY, bend.Distance, readY);
            }

            const int Stride = ChunkCells + 1;
            for (int i = 0; i < size * size; i++)
            {
                float gridX = readX[i] / Step;
                float gridY = readY[i] / Step;
                int cellX = (int)MathF.Floor(gridX);
                int cellY = (int)MathF.Floor(gridY);
                int chunkX = FloorDiv(cellX, ChunkCells);
                int chunkY = FloorDiv(cellY, ChunkCells);
                float[] chunk = GetChunk(seed, chunkX, chunkY);
                int index = (cellY - chunkY * ChunkCells) * Stride + cellX - chunkX * ChunkCells;
                float fractionX = gridX - cellX;
                float fractionY = gridY - cellY;
                float upper = chunk[index] + (chunk[index + 1] - chunk[index]) * fractionX;
                float lower = chunk[index + Stride] + (chunk[index + Stride + 1] - chunk[index + Stride]) * fractionX;
                output[i] = upper + (lower - upper) * fractionY;
            }
        }

        /// <summary>Add one bend's offset to a block of read positions, the same way <see cref="Get"/> does (see <see cref="GroundLayer.ValueNoise"/>).</summary>
        private static void AddBend(uint seed, int left, int top, int size, float cellSize, int salt, float distance, Span<float> read)
        {
            // where each column and row falls in the noise grid
            Span<int> columnCell = stackalloc int[size];
            Span<float> columnT = stackalloc float[size];
            Span<int> rowCell = stackalloc int[size];
            Span<float> rowT = stackalloc float[size];
            for (int i = 0; i < size; i++)
            {
                float fx = (left + i) / cellSize;
                columnCell[i] = (int)MathF.Floor(fx);
                columnT[i] = Smooth(fx - columnCell[i]);
                float fy = (top + i) / cellSize;
                rowCell[i] = (int)MathF.Floor(fy);
                rowT[i] = Smooth(fy - rowCell[i]);
            }

            // the grid's corner values around the block
            int firstX = columnCell[0];
            int firstY = rowCell[0];
            int cornersX = columnCell[size - 1] - firstX + 2;
            int cornersY = rowCell[size - 1] - firstY + 2;
            Span<float> corners = stackalloc float[cornersX * cornersY];
            for (int y = 0; y < cornersY; y++)
            {
                for (int x = 0; x < cornersX; x++)
                    corners[y * cornersX + x] = GroundLayer.ToUnit(GroundLayer.Hash(seed, firstX + x, firstY + y, salt));
            }

            for (int row = 0; row < size; row++)
            {
                int y0 = rowCell[row] - firstY;
                float ty = rowT[row];
                for (int column = 0; column < size; column++)
                {
                    int x0 = columnCell[column] - firstX;
                    float tx = columnT[column];
                    float topLeft = corners[y0 * cornersX + x0];
                    float topRight = corners[y0 * cornersX + x0 + 1];
                    float bottomLeft = corners[(y0 + 1) * cornersX + x0];
                    float bottomRight = corners[(y0 + 1) * cornersX + x0 + 1];
                    float upper = topLeft + (topRight - topLeft) * tx;
                    float lower = bottomLeft + (bottomRight - bottomLeft) * tx;
                    float value = upper + (lower - upper) * ty;
                    read[row * size + column] += (value - 0.5f) * 2f * distance;
                }
            }

            static float Smooth(float t) => t * t * (3f - 2f * t);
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
            AheadQueue.Clear();
            BuiltAhead.Clear();
            AheadRequested.Clear();
        }

        /// <summary>Start building the chunks around an area on another thread, so they're ready before they're needed.</summary>
        /// <param name="seed">The location seed.</param>
        /// <param name="left">The area's left edge, in game pixels.</param>
        /// <param name="top">The area's top edge, in game pixels.</param>
        /// <param name="right">The area's right edge, in game pixels.</param>
        /// <param name="bottom">The area's bottom edge, in game pixels.</param>
        /// <remarks>
        /// Each chunk takes a few milliseconds to build, which made walking into a new part of the map stutter now and then (and the
        /// same way back smooth, since the chunks were built by then). Building the ones around the screen ahead of time, on a spare
        /// core, means they're usually ready when you get there. They come out exactly the same as when built on the spot.
        /// </remarks>
        public static void BuildAhead(uint seed, int left, int top, int right, int bottom)
        {
            // (start over if results were left behind, like after a whole-map screenshot)
            if (BuiltAhead.Count > MaxChunks || AheadRequested.Count > MaxChunks)
            {
                BuiltAhead.Clear();
                AheadRequested.Clear();
            }

            // the chunks the area reads, with the margin around it and the edges' bends, nearest to the middle first
            int firstX = FloorDiv(FloorDiv(left - AheadMargin - BendReach, Step), ChunkCells);
            int firstY = FloorDiv(FloorDiv(top - AheadMargin - BendReach, Step), ChunkCells);
            int lastX = FloorDiv(FloorDiv(right + AheadMargin + BendReach, Step), ChunkCells);
            int lastY = FloorDiv(FloorDiv(bottom + AheadMargin + BendReach, Step), ChunkCells);
            int middleX = (firstX + lastX) / 2;
            int middleY = (firstY + lastY) / 2;
            AheadScratch.Clear();
            for (int y = firstY; y <= lastY; y++)
            {
                for (int x = firstX; x <= lastX; x++)
                {
                    var key = (seed, x, y);
                    if (!Chunks.ContainsKey(key) && !AheadRequested.ContainsKey(key))
                        AheadScratch.Add((Math.Abs(x - middleX) + Math.Abs(y - middleY), x, y));
                }
            }
            if (AheadScratch.Count == 0)
                return;
            AheadScratch.Sort();
            foreach (var chunk in AheadScratch)
            {
                var key = (seed, chunk.X, chunk.Y);
                AheadRequested[key] = 0;
                AheadQueue.Enqueue(key);
            }

            // start the builder if it isn't running
            if (Interlocked.CompareExchange(ref AheadRunning, 1, 0) == 0)
                Task.Run(BuildQueued);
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
                if (BuiltAhead.TryRemove(key, out chunk))
                    AheadRequested.TryRemove(key, out _);
                else
                    chunk = BuildChunk(seed, chunkX, chunkY); // (not built ahead, or not yet: building it now is quicker than waiting)
                Chunks[key] = chunk;
            }
            LastKey = key;
            LastChunk = chunk;
            return chunk;
        }

        /// <summary>Build the chunks waiting in <see cref="AheadQueue"/>, on a background thread (see <see cref="BuildAhead"/>).</summary>
        private static void BuildQueued()
        {
            while (true)
            {
                while (AheadQueue.TryDequeue(out var key))
                {
                    try
                    {
                        BuiltAhead[key] = BuildChunk(key.Seed, key.X, key.Y);
                    }
                    catch
                    {
                        AheadRequested.TryRemove(key, out _); // (it'll be built when it's needed instead)
                    }
                }

                // stop, unless more were asked for after the queue ran out
                Interlocked.Exchange(ref AheadRunning, 0);
                if (AheadQueue.IsEmpty || Interlocked.CompareExchange(ref AheadRunning, 1, 0) != 0)
                    return;
            }
        }

        /// <summary>Get how far the edges' bends can read the grid away from a pixel, in pixels.</summary>
        private static float SumBends()
        {
            float sum = 0f;
            foreach (var bend in Bends)
                sum += bend.Distance;
            return sum;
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
            float[] values = GetScratch(ref ScratchA, size * size); // (the in-between grids reuse this thread's buffers: a new set of them for
            float[] other = GetScratch(ref ScratchB, size * size);  // every chunk made the game pause to tidy up memory as you arrived somewhere)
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
            Filter(values, ref size, max: true, other);
            Filter(other, ref size, max: false, values);
            Filter(values, ref size, max: false, other);
            Filter(other, ref size, max: true, values);
            return Blur(values, size);
        }

        /// <summary>Blur a square grid (Gaussian, row then column). The result is <see cref="BlurRadius"/> cells smaller on each side.</summary>
        /// <param name="source">The values, row by row.</param>
        /// <param name="size">The number of values along each side.</param>
        private static float[] Blur(float[] source, int size)
        {
            int resultSize = size - 2 * BlurRadius;

            // along the rows
            float[] rows = GetScratch(ref ScratchRows, size * resultSize);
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
        /// <param name="result">Receives the result, row by row (at least the result's size squared).</param>
        private static void Filter(float[] source, ref int size, bool max, float[] result)
        {
            int resultSize = size - 2 * Radius;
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
        }

        /// <summary>Get a reusable buffer of at least a given length (one set per thread, see <see cref="BuildChunk"/>).</summary>
        private static float[] GetScratch(ref float[]? buffer, int length)
        {
            if (buffer is null || buffer.Length < length)
                buffer = new float[length];
            return buffer;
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
