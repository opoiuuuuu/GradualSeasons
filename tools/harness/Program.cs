using System;
using System.Collections.Generic;
using System.Globalization;
using GradualSeasons;
using StardewValley;

internal static class Program
{
    private static int Failures;
    private static int Checks;
    private static bool MapTilesMode;
    private static string Prefix = "";

    private static KeptPixels? FindKept(SeasonArt current, SeasonArt other, System.Collections.Generic.IReadOnlyList<SeasonArt> rest) => KeptPixels.Find(current, other, rest, MapTilesMode);

    private static int Main(string[] args)
    {
        if (args.Length >= 5 && args[0] == "deco")
        {
            // deco <map dump folder> <map> <current season> <other season>: the ground tiles with a decoration drawn in one season only
            // (the folder has <map>.txt from the test dump's MapText and raw/<season>_<sheet>.raw tile sheet dumps)
            string folder = args[1];
            string[] lines = System.IO.File.ReadAllText(System.IO.Path.Combine(folder, args[2] + ".txt")).Split('\n');
            var sheets = new List<string>();
            var uses = new Dictionary<(int Sheet, int Index), int>();
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].TrimEnd('\r');
                if (line.StartsWith("sheet\t"))
                {
                    string image = line.Split('\t')[2];
                    sheets.Add(image.Substring(image.LastIndexOfAny(new[] { '\\', '/' }) + 1));
                }
                else if (line.StartsWith("layer "))
                {
                    string[] parts = line.Split(' ');
                    int height = int.Parse(parts[2].Split('x')[1]);
                    if (parts[1].StartsWith("Back"))
                    {
                        for (int row = 1; row <= height; row++)
                        {
                            foreach (string token in lines[i + row].TrimEnd('\r').Split(' '))
                            {
                                string tile = token.Split('|')[0];
                                if (!tile.Contains(':') || tile.Contains('*'))
                                    continue;
                                string[] at = tile.Split(':');
                                var key = (int.Parse(at[0]), int.Parse(at[1]));
                                uses[key] = uses.GetValueOrDefault(key) + 1;
                            }
                        }
                    }
                    i += height;
                }
            }
            var raws = new Dictionary<string, (Microsoft.Xna.Framework.Color[] P, int W, int H)?>();
            (Microsoft.Xna.Framework.Color[] P, int W, int H)? Raw(string sheet, string season)
            {
                if (!sheet.StartsWith("spring_"))
                    return null;
                string file = System.IO.Path.Combine(folder, "raw", season + "_" + sheet.Substring(7) + ".raw");
                if (!raws.TryGetValue(file, out var raw))
                {
                    if (System.IO.File.Exists(file))
                    {
                        byte[] bytes = System.IO.File.ReadAllBytes(file);
                        int w = BitConverter.ToInt32(bytes, 0), h = BitConverter.ToInt32(bytes, 4);
                        var p = new Microsoft.Xna.Framework.Color[w * h];
                        for (int i = 0; i < p.Length; i++)
                            p[i] = new Microsoft.Xna.Framework.Color(bytes[8 + i * 4], bytes[9 + i * 4], bytes[10 + i * 4], bytes[11 + i * 4]);
                        raw = (p, w, h);
                    }
                    raws[file] = raw;
                }
                return raw;
            }
            var keys = new List<(int Sheet, int Index)>();
            var tiles = new List<(Microsoft.Xna.Framework.Color[] Now, Microsoft.Xna.Framework.Color[] Other, int Uses)>();
            foreach (var use in uses)
            {
                var now = Raw(sheets[use.Key.Sheet], args[3]);
                var other = Raw(sheets[use.Key.Sheet], args[4]);
                if (now is null || other is null || now.Value.W != other.Value.W)
                    continue;
                int cols = now.Value.W / 16, x0 = use.Key.Index % cols * 16, y0 = use.Key.Index / cols * 16;
                var a = new Microsoft.Xna.Framework.Color[256];
                var b = new Microsoft.Xna.Framework.Color[256];
                for (int row = 0; row < 16; row++)
                {
                    Array.Copy(now.Value.P, (y0 + row) * now.Value.W + x0, a, row * 16, 16);
                    Array.Copy(other.Value.P, (y0 + row) * other.Value.W + x0, b, row * 16, 16);
                }
                keys.Add(use.Key);
                tiles.Add((a, b, use.Value));
            }
            var first = System.Diagnostics.Stopwatch.StartNew();
            SeasonTileLayer.FindGroundDecorations(tiles); // (warm up the code)
            Console.WriteLine($"first call {first.Elapsed.TotalMilliseconds:0.00} ms");
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var found = SeasonTileLayer.FindGroundDecorations(tiles);
            double ms = timer.Elapsed.TotalMilliseconds;
            var flagged = new List<string>();
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] is null)
                    continue;
                int changed = 0, kept = 0;
                for (int p = 0; p < 256; p++)
                {
                    if (found[i]![p] != tiles[i].Other[p])
                    {
                        changed++;
                        kept += found[i]![p] == tiles[i].Now[p] ? 1 : 0;
                    }
                }
                flagged.Add($"  {sheets[keys[i].Sheet]}:{keys[i].Index} used {tiles[i].Uses}x, {changed} px ({kept} kept as this season)");
            }
            Console.WriteLine($"{args[2]} {args[3]}->{args[4]}: {tiles.Count} ground tiles, {flagged.Count} with a decoration, in {ms:0.00} ms");
            foreach (string line in flagged)
                Console.WriteLine(line);
            return 0;
        }
        if (args.Length >= 5 && args[0] == "roof")
        {
            // roof <building.raw> <mask.raw> <out.bin> <borrowed 0/1>: which pixels get roof snow
            static (Microsoft.Xna.Framework.Color[] P, int W, int H) LoadRaw(string file)
            {
                byte[] raw = System.IO.File.ReadAllBytes(file);
                int w = BitConverter.ToInt32(raw, 0), h = BitConverter.ToInt32(raw, 4);
                var p = new Microsoft.Xna.Framework.Color[w * h];
                for (int i = 0; i < p.Length; i++)
                    p[i] = new Microsoft.Xna.Framework.Color(raw[8 + i * 4], raw[9 + i * 4], raw[10 + i * 4], raw[11 + i * 4]);
                return (p, w, h);
            }
            var b = LoadRaw(args[1]);
            var m = LoadRaw(args[2]);
            bool[] roof = RoofSnow.FindRoof(b.P, b.W, b.H, m.P, Microsoft.Xna.Framework.Rectangle.Empty, 1u, 0.6f, out int bad, borrowedMask: args[4] == "1");
            byte[] outBytes = new byte[roof.Length];
            int n = 0;
            for (int i = 0; i < roof.Length; i++) { outBytes[i] = roof[i] ? (byte)1 : (byte)0; n += outBytes[i]; }
            System.IO.File.WriteAllBytes(args[3], outBytes);
            Console.WriteLine($"roof {n} mismatched {bad}");
            return 0;
        }
        if (args.Length >= 4 && args[0] == "keptwhy")
        {
            // keptwhy <dump folder> <vanilla folder> <sheet> <tile index>...: the kept-pixel scores of map tiles (winter now, spring next)
            static (Microsoft.Xna.Framework.Color[] P, int W, int H) LoadRaw(string file)
            {
                byte[] raw = System.IO.File.ReadAllBytes(file);
                int w = BitConverter.ToInt32(raw, 0), h = BitConverter.ToInt32(raw, 4);
                var p = new Microsoft.Xna.Framework.Color[w * h];
                for (int i = 0; i < p.Length; i++)
                    p[i] = new Microsoft.Xna.Framework.Color(raw[8 + i * 4], raw[9 + i * 4], raw[10 + i * 4], raw[11 + i * 4]);
                return (p, w, h);
            }
            var arts = new Dictionary<string, SeasonArt>();
            foreach (string season in new[] { "winter", "spring", "summer", "fall" })
            {
                var m = LoadRaw(System.IO.Path.Combine(args[1], $"{season}_{args[3]}.raw"));
                var v = LoadRaw(System.IO.Path.Combine(args[2], $"{season}_{args[3]}.raw"));
                arts[season] = new SeasonArt(m.P, m.W, m.H, v.P, v.W, v.H);
            }
            var scratch = new KeptPixels.TileScratch();
            int columns = arts["winter"].Width / 16;
            for (int i = 4; i < args.Length; i++)
            {
                int index = int.Parse(args[i]);
                int left = index % columns * 16, top = index / columns * 16;
                var line = new System.Text.StringBuilder($"{index}: redrawn");
                foreach (var pair in arts)
                {
                    float share = KeptPixels.GetRedrawnShare(pair.Value, left, top, scratch, out int visible);
                    float beyondSnow = KeptPixels.GetStructureShare(pair.Value.Pixels, pair.Value.Width, pair.Value.Vanilla, pair.Value.VanillaWidth, left, top, skipSnow: true, scratch, out int visibleNoSnow);
                    line.Append($" {pair.Key} {share:0.00} ({visible} px, beyond snow {beyondSnow:0.00} of {visibleNoSnow})");
                }
                Console.WriteLine(line);

                // the "redrawn unlike the other season" test: how differently winter and spring draw the tile (leaving out snow), the mod's vs the game's
                SeasonArt w = arts["winter"], s = arts["spring"];
                float modOne = KeptPixels.GetStructureShare(w.Pixels, w.Width, s.Pixels, s.Width, left, top, skipSnow: true, scratch, out int modVisible);
                float modTwo = KeptPixels.GetStructureShare(s.Pixels, s.Width, w.Pixels, w.Width, left, top, skipSnow: true, scratch, out _);
                float gameOne = KeptPixels.GetStructureShare(w.Vanilla, w.VanillaWidth, s.Vanilla, s.VanillaWidth, left, top, skipSnow: true, scratch, out int gameVisible);
                float gameTwo = KeptPixels.GetStructureShare(s.Vanilla, s.VanillaWidth, w.Vanilla, w.VanillaWidth, left, top, skipSnow: true, scratch, out _);
                Console.WriteLine($"   winter vs spring, leaving out snow: mod {Math.Max(modOne, modTwo):0.00} ({modOne:0.00}/{modTwo:0.00}, {modVisible} px), game {Math.Max(gameOne, gameTwo):0.00} ({gameOne:0.00}/{gameTwo:0.00}, {gameVisible} px)");
            }
            return 0;
        }

        if (args.Length >= 6 && args[0] == "kept")
        {
            // kept <current> <current vanilla> <other> <other vanilla> <out> [<rest> <rest vanilla>]...
            static (Microsoft.Xna.Framework.Color[] P, int W, int H) Load(string file)
            {
                byte[] raw = System.IO.File.ReadAllBytes(file);
                int w = BitConverter.ToInt32(raw, 0), h = BitConverter.ToInt32(raw, 4);
                var p = new Microsoft.Xna.Framework.Color[w * h];
                for (int i = 0; i < p.Length; i++)
                    p[i] = new Microsoft.Xna.Framework.Color(raw[8 + i * 4], raw[9 + i * 4], raw[10 + i * 4], raw[11 + i * 4]);
                return (p, w, h);
            }
            static SeasonArt ArtOf(string file, string vanillaFile)
            {
                var m = Load(file);
                var v = Load(vanillaFile);
                return new SeasonArt(m.P, m.W, m.H, v.P, v.W, v.H);
            }
            SeasonArt cur = ArtOf(args[1], args[2]);
            SeasonArt oth = ArtOf(args[3], args[4]);
            var rest = new System.Collections.Generic.List<SeasonArt>();
            for (int i = 6; i + 1 < args.Length; i += 2)
                rest.Add(ArtOf(args[i], args[i + 1]));
            bool mapTilesArg = Environment.GetEnvironmentVariable("GS_MAPTILES") != "0";
            int repeat = int.TryParse(Environment.GetEnvironmentVariable("GS_REPEAT"), out int r) ? r : 1;
            KeptPixels? kept = KeptPixels.Find(cur, oth, rest, mapTiles: mapTilesArg); // warm up
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int n = 0; n < repeat; n++)
                kept = KeptPixels.Find(cur, oth, rest, mapTiles: mapTilesArg);
            watch.Stop();
            watch = new System.Diagnostics.Stopwatch(); // report the average below
            long ticks = 0;
            for (int n = 0; n < repeat; n++)
            {
                var one = System.Diagnostics.Stopwatch.StartNew();
                kept = KeptPixels.Find(cur, oth, rest, mapTiles: mapTilesArg);
                ticks += one.ElapsedTicks;
            }
            Console.WriteLine($"average {ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / repeat:0.0} ms per call (map tiles: {mapTilesArg})");
            byte[] mask = new byte[cur.Width * cur.Height];
            if (kept != null)
                for (int i = 0; i < mask.Length; i++)
                    mask[i] = kept.Pixels[i] ? (byte)1 : (byte)0;
            System.IO.File.WriteAllBytes(args[5], mask);
            Console.WriteLine($"kept {kept?.Count ?? 0} in {watch.ElapsedMilliseconds} ms");
            return 0;
        }
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        // mask <location name> <share> <x0> <y0> <w> <h>: how much of each tile the patches cover, in percent (diagnostic)
        // fieldraw <location> <x0 px> <y0 px> <w px> <h px> <out file>: the raw pattern values (float32, row by row)
        if (args.Length >= 8 && args[0] == "composecheck")
        {
            // composecheck <location> <winter sheet raw> <spring sheet raw> <tile index> <tx> <ty> <share>: thaw tile, shown mask vs pattern
            static (Microsoft.Xna.Framework.Color[] P, int W, int H) LoadRaw2(string file)
            {
                byte[] raw = System.IO.File.ReadAllBytes(file);
                int w = BitConverter.ToInt32(raw, 0), h = BitConverter.ToInt32(raw, 4);
                var px = new Microsoft.Xna.Framework.Color[w * h];
                for (int i = 0; i < px.Length; i++) px[i] = new Microsoft.Xna.Framework.Color(raw[8 + i * 4], raw[9 + i * 4], raw[10 + i * 4], raw[11 + i * 4]);
                return (px, w, h);
            }
            uint seed = GroundLayer.StableHash(args[1]);
            var winter = LoadRaw2(args[2]); var spring = LoadRaw2(args[3]);
            int index = int.Parse(args[4]), tx = int.Parse(args[5]), ty = int.Parse(args[6]);
            float share = float.Parse(args[7], CultureInfo.InvariantCulture);
            int cols = winter.W / 16; int sx = index % cols * 16, sy = index / cols * 16;
            float threshold = SeasonTileLayer.GetThreshold(share);
            bool[] mask = new bool[18 * 18]; var output = new Microsoft.Xna.Framework.Color[256];
            int shown = SeasonTileLayer.ComposeTile(spring.P, spring.W, sx, sy, winter.P, null, 0, tx, ty, seed, threshold, true, 0f, null, mask, false, output, out bool anyEdge, out int covered, snowRim: true);
            Console.WriteLine($"tile {tx},{ty} index {index}: shown {shown}, covered {covered}, threshold {threshold}");
            for (int r = 0; r < 16; r++)
            {
                var line = new System.Text.StringBuilder();
                for (int c = 0; c < 16; c++)
                {
                    bool pattern = PatchField.Get(seed, tx * 16 + c, ty * 16 + r) < threshold;
                    bool drawn = output[r * 16 + c].A > 0;
                    line.Append(drawn == pattern ? (drawn ? '#' : '.') : (drawn ? '+' : '-'));
                }
                Console.WriteLine(line);
            }
            return 0;
        }
        if (args.Length >= 4 && args[0] == "blockcheck")
        {
            // blockcheck <location> <width tiles> <height tiles>: compare PatchField.GetBlock (18x18 per tile, as ComposeTile asks) with Get
            uint seed = GroundLayer.StableHash(args[1]);
            int tw = int.Parse(args[2]), th = int.Parse(args[3]);
            float[] block = new float[18 * 18];
            int bad = 0, badTiles = 0; float worst = 0;
            for (int ty = 0; ty < th; ty++)
                for (int tx = 0; tx < tw; tx++)
                {
                    PatchField.GetBlock(seed, tx * 16 - 1, ty * 16 - 1, 18, block);
                    int here = 0;
                    for (int r = 0; r < 18; r++)
                        for (int c = 0; c < 18; c++)
                        {
                            float d = Math.Abs(block[r * 18 + c] - PatchField.Get(seed, tx * 16 - 1 + c, ty * 16 - 1 + r));
                            if (d > 0) { bad++; here++; worst = Math.Max(worst, d); }
                        }
                    if (here > 0) { badTiles++; if (badTiles <= 5) Console.WriteLine($"tile {tx},{ty}: {here} pixels differ"); }
                }
            Console.WriteLine($"{args[1]}: {badTiles} of {tw * th} tiles differ, {bad} pixels, worst {worst}");
            return 0;
        }
        if (args.Length >= 7 && args[0] == "fieldraw")
        {
            uint seed = GroundLayer.StableHash(args[1]);
            int fx0 = int.Parse(args[2]), fy0 = int.Parse(args[3]), fw = int.Parse(args[4]), fh = int.Parse(args[5]);
            using var writer = new System.IO.BinaryWriter(System.IO.File.Create(args[6]));
            for (int y = fy0; y < fy0 + fh; y++)
                for (int x = fx0; x < fx0 + fw; x++)
                    writer.Write(PatchField.Get(seed, x, y));
            for (int i = 0; i <= 100; i++)
                writer.Write(SeasonTileLayer.GetThreshold(i / 100f));
            return 0;
        }
        // field <location> <x0 px> <y0 px> <w px> <h px> <share>: the raw patch pattern as characters ('#' at or above the cut for the share)
        if (args.Length >= 6 && args[0] == "field")
        {
            uint seed = GroundLayer.StableHash(args[1]);
            int fx0 = int.Parse(args[2]), fy0 = int.Parse(args[3]), fw = int.Parse(args[4]), fh = int.Parse(args[5]);
            float share = float.Parse(args[6], CultureInfo.InvariantCulture);
            float threshold = SeasonTileLayer.GetThreshold(share);
            Console.WriteLine($"seed {seed} share {share} threshold {threshold}");
            for (int y = fy0; y < fy0 + fh; y += 2)
            {
                var line = new System.Text.StringBuilder($"{y / 16,3}.{y % 16:00} ");
                for (int x = fx0; x < fx0 + fw; x++)
                {
                    float v = PatchField.Get(seed, x, y);
                    line.Append(v >= threshold ? '#' : (v >= threshold - 0.02f ? '+' : '.'));
                }
                Console.WriteLine(line);
            }
            return 0;
        }
        if (args.Length >= 7 && args[0] == "mask")
        {
            uint seed = GroundLayer.StableHash(args[1]);
            float share = float.Parse(args[2], CultureInfo.InvariantCulture);
            int mx0 = int.Parse(args[3]), my0 = int.Parse(args[4]), mw = int.Parse(args[5]), mh = int.Parse(args[6]);
            var src = new Microsoft.Xna.Framework.Color[256];
            var cur = new Microsoft.Xna.Framework.Color[256];
            Array.Fill(src, new Microsoft.Xna.Framework.Color(255, 0, 0, 255));
            Array.Fill(cur, new Microsoft.Xna.Framework.Color(0, 0, 255, 255));
            var maskBuffer = new bool[18 * 18];
            var output = new Microsoft.Xna.Framework.Color[256];
            float threshold = SeasonTileLayer.GetThreshold(share);
            Console.WriteLine($"seed {seed} share {share} threshold {threshold}");
            for (int ty = my0; ty < my0 + mh; ty++)
            {
                var line = new System.Text.StringBuilder($"{ty,4}: ");
                for (int tx = mx0; tx < mx0 + mw; tx++)
                {
                    SeasonTileLayer.ComposeTile(src, 16, 0, 0, cur, null, 0, tx, ty, seed, threshold, true, 0f, null, maskBuffer, false, output, out _, out int covered);
                    line.Append($"{covered * 100 / 256,4}");
                }
                Console.WriteLine(line);
            }
            return 0;
        }

        // 1. built-in art -> PNG via the mod's own writer
        string particlePath = args.Length > 0 ? args[0] : "builtin_particles.png";
        string groundPath = args.Length > 1 ? args[1] : "builtin_ground.png";
        SpriteFactory.SaveBuiltInPng(SpriteFactory.Particles, particlePath);
        SpriteFactory.SaveBuiltInPng(SpriteFactory.Ground, groundPath);
        Console.WriteLine($"wrote {particlePath} and {groundPath}");
        Check("seam runs: a 5-pixel run counts", SeasonTileLayer.GetSeamRuns(0b11111) == 0b11111);
        Check("seam runs: 4 pixels and single crossings don't", SeasonTileLayer.GetSeamRuns(0b1111) == 0 && SeasonTileLayer.GetSeamRuns(0b0101_0101_0101_0101) == 0);
        Check("seam runs: only the long run of a mixed side", SeasonTileLayer.GetSeamRuns(0b1011_1111_0001_1011) == 0b0011_1111_0000_0000);
        Check("seam runs: a whole side", SeasonTileLayer.GetSeamRuns(0xFFFF) == 0xFFFF);
        {
            bool seamInRange = true, seamVaries = false, seamAgree = true;
            int first = SeasonTileLayer.GetSeamDepth(7u, 0, 10, 10, 0);
            for (int along = 0; along < 16; along++)
            {
                int depth = SeasonTileLayer.GetSeamDepth(7u, 0, 10, 10, along);
                seamInRange &= depth >= 1 && depth <= 5;
                seamVaries |= depth != first;
                seamAgree &= depth == SeasonTileLayer.GetSeamDepth(7u, 1, 9, 10, along); // (the same line from the tile on its left)
            }
            Check("seam depth: 1 to 5 pixels, wobbles, and both tiles on a line agree", seamInRange && seamVaries && seamAgree);
            bool deeper = true;
            for (int along = 0; along < 16; along++)
                deeper &= SeasonTileLayer.GetSeamDepth(7u, 0, 10, 10, along, 3) is >= 4 and <= 12 && SeasonTileLayer.GetSeamDepth(7u, 0, 10, 10, along, 2) is >= 2 and <= 8;
            Check("seam depth: deeper for a tile hemmed in on two or three sides", deeper);
        }
        Check("particle sheet is 80x8", SpriteFactory.Particles.Width == 80 && SpriteFactory.Particles.Height == 8 && SpriteFactory.Particles.CellCount == 10);
        Check("ground sheet is 80x16 (grass tuft, summer flowers, two boot prints, a paw print)", SpriteFactory.Ground.Width == 80 && SpriteFactory.Ground.Height == 16 && SpriteFactory.Ground.CellCount == 5);
        Check("ground source rect for cell 1", SpriteFactory.Ground.GetSourceRect(SpriteFactory.GroundSummerFlowers) == new Microsoft.Xna.Framework.Rectangle(16, 0, 16, 16));
        Check("out-of-range cell falls back to cell 0", SpriteFactory.Particles.GetSourceRect(200) == new Microsoft.Xna.Framework.Rectangle(0, 0, 8, 8));

        // premultiplied alpha for the semi-transparent sleet pixels
        int sheetWidth = SpriteFactory.Particles.Width;
        byte[] straight = SpriteFactory.BuildRgba(SpriteFactory.Particles, premultiply: false);
        byte[] premultiplied = SpriteFactory.BuildRgba(SpriteFactory.Particles, premultiply: true);
        int sleetPixel = ((0 * sheetWidth) + 9 * SpriteFactory.ParticleCellSize + 7) * 4; // cell 9, row 0, x 7 ('j')
        Check("sleet tail alpha", straight[sleetPixel + 3] == 0x50);
        Check("sleet tail straight red", straight[sleetPixel] == 0xC8);
        Check("sleet tail premultiplied red", premultiplied[sleetPixel] == (0xC8 * 0x50 + 127) / 255);
        Check("cell 0 corner is transparent", straight[3] == 0);
        int center = ((3 * sheetWidth) + 3) * 4; // cell 0, row 3, x 3 ('W')
        Check("cell 0 centre is opaque white", straight[center] == 255 && straight[center + 1] == 255 && straight[center + 2] == 255 && straight[center + 3] == 255);

        // 2. intensity math
        TransitionInfo info;
        info = TransitionSchedule.Get(Season.Fall, 22, 7, 3);
        Check("fall 22 ramp start 0.15", info.Phase == TransitionPhase.Ramp && info.Kind == TransitionKind.FallToWinter && Near(info.Intensity, 0.15f) && info.Step == 1 && info.Length == 7);
        info = TransitionSchedule.Get(Season.Fall, 25, 7, 3);
        Check("fall 25 ramp 0.575", Near(info.Intensity, 0.575f));
        info = TransitionSchedule.Get(Season.Fall, 28, 7, 3);
        Check("fall 28 ramp end 1.0", Near(info.Intensity, 1f) && info.FromSeason == Season.Fall && info.ToSeason == Season.Winter);
        info = TransitionSchedule.Get(Season.Fall, 21, 7, 3);
        Check("fall 21 none", info.Phase == TransitionPhase.None && !info.IsActive);
        info = TransitionSchedule.Get(Season.Winter, 1, 7, 3);
        Check("winter 1 linger 0.6 fall->winter", info.Phase == TransitionPhase.Linger && info.Kind == TransitionKind.FallToWinter && Near(info.Intensity, 0.6f) && info.FromSeason == Season.Fall);
        info = TransitionSchedule.Get(Season.Winter, 2, 7, 3);
        Check("winter 2 linger 0.375", Near(info.Intensity, 0.375f));
        info = TransitionSchedule.Get(Season.Winter, 3, 7, 3);
        Check("winter 3 linger 0.15", Near(info.Intensity, 0.15f));
        info = TransitionSchedule.Get(Season.Winter, 4, 7, 3);
        Check("winter 4 none", !info.IsActive);
        info = TransitionSchedule.Get(Season.Spring, 1, 7, 3);
        Check("spring 1 linger winter->spring", info.Kind == TransitionKind.WinterToSpring && info.FromSeason == Season.Winter && info.ToSeason == Season.Spring);
        info = TransitionSchedule.Get(Season.Winter, 28, 7, 3);
        Check("winter 28 ramp winter->spring", info.Kind == TransitionKind.WinterToSpring && info.Phase == TransitionPhase.Ramp && info.ToSeason == Season.Spring);

        // Seasons of Stardew: three 28-day months per season; only the end of month 3 and the start of month 1 are transitions
        Check("3-month seasons: fall 25 of month 1 and 2 is no transition", !TransitionSchedule.Get(Season.Fall, 25, 1, 3, 7, 3).IsActive && !TransitionSchedule.Get(Season.Fall, 25, 2, 3, 7, 3).IsActive);
        info = TransitionSchedule.Get(Season.Fall, 25, 3, 3, 7, 3);
        Check("3-month seasons: fall 25 of month 3 ramps into winter like vanilla fall 25", info.Phase == TransitionPhase.Ramp && info.ToSeason == Season.Winter && Near(info.Intensity, TransitionSchedule.Get(Season.Fall, 25, 7, 3).Intensity));
        info = TransitionSchedule.Get(Season.Winter, 2, 1, 3, 7, 3);
        Check("3-month seasons: winter 2 of month 1 lingers, of month 2 and 3 doesn't", info.Phase == TransitionPhase.Linger && info.FromSeason == Season.Fall && !TransitionSchedule.Get(Season.Winter, 2, 2, 3, 7, 3).IsActive && !TransitionSchedule.Get(Season.Winter, 2, 3, 3, 7, 3).IsActive);
        Check("3-month seasons: one month per season is the same as vanilla", TransitionSchedule.Get(Season.Fall, 25, 1, 1, 7, 3).Phase == TransitionPhase.Ramp && TransitionSchedule.Get(Season.Winter, 2, 1, 1, 7, 3).Phase == TransitionPhase.Linger);

        // edge lengths: no divide by zero, no NaN
        bool inRange = true;
        for (int ramp = -2; ramp <= 20; ramp++)
            for (int linger = -2; linger <= 10; linger++)
                for (int season = 0; season < 4; season++)
                    for (int day = 0; day <= 29; day++)
                    {
                        info = TransitionSchedule.Get((Season)season, day, ramp, linger);
                        float share = TransitionSchedule.GetBlendShare(info, ramp, linger);
                        inRange &= !float.IsNaN(info.Intensity) && info.Intensity >= 0f && info.Intensity <= 1f && !float.IsNaN(share) && share >= 0f && share <= 1f;
                    }
        Check("no NaN or out-of-range intensity or blend share for any length", inRange);
        Check("ramp 0 disables ramp", !TransitionSchedule.Get(Season.Summer, 28, 0, 3).IsActive);
        Check("linger 0 disables linger", !TransitionSchedule.Get(Season.Summer, 1, 7, 0).IsActive);
        Check("ramp 1 only day 28 = 1.0", Near(TransitionSchedule.Get(Season.Summer, 28, 1, 3).Intensity, 1f) && !TransitionSchedule.Get(Season.Summer, 27, 1, 3).IsActive);
        Check("linger 1 only day 1 = 0.6", Near(TransitionSchedule.Get(Season.Summer, 1, 7, 1).Intensity, 0.6f) && !TransitionSchedule.Get(Season.Summer, 2, 7, 1).IsActive);
        Check("ramp 14 starts day 15 at 0.15", Near(TransitionSchedule.Get(Season.Summer, 15, 14, 7).Intensity, 0.15f) && !TransitionSchedule.Get(Season.Summer, 14, 14, 7).IsActive);
        Check("linger 7 ends day 7 at 0.15", Near(TransitionSchedule.Get(Season.Summer, 7, 14, 7).Intensity, 0.15f) && !TransitionSchedule.Get(Season.Summer, 8, 14, 7).IsActive);
        Check("ramp 99 clamps to 14", TransitionSchedule.Get(Season.Summer, 15, 99, 3).IsActive && !TransitionSchedule.Get(Season.Summer, 14, 99, 3).IsActive);
        Check("day 0 and 29 are none", !TransitionSchedule.Get(Season.Summer, 0, 7, 3).IsActive && !TransitionSchedule.Get(Season.Summer, 29, 7, 3).IsActive);
        Check("season parse", TransitionSchedule.TryParseSeason("Autumn", out Season parsed) && parsed == Season.Fall && !TransitionSchedule.TryParseSeason("monsoon", out _));

        // config clamping
        ModConfig wild = new() { RampDays = 50, LingerDays = -3, Strength = float.NaN, MaxParticles = 99999 };
        Check("config clamp reports change", wild.Clamp());
        Check("config clamp values", wild.RampDays == 14 && wild.LingerDays == 0 && wild.Strength == 1f && wild.MaxParticles == 1000);
        Check("default config unchanged by clamp", !new ModConfig().Clamp());
        Check("map, tree and roof snow changes on by default", new ModConfig().EnableTreeAndBuildingChanges && new ModConfig().EnableMapChanges && new ModConfig().EnableRoofSnow);

        // 3. particle rules (MaxParticles 150, Strength 1)
        ModConfig config = new();
        VanillaWeather sun = new(raining: false, snowing: false, greenRain: false, debrisType: VanillaWeather.NoDebris, ignoresDebris: false);
        VanillaWeather rain = new(raining: true, snowing: false, greenRain: false, debrisType: VanillaWeather.NoDebris, ignoresDebris: false);
        VanillaWeather snow = new(raining: false, snowing: true, greenRain: false, debrisType: VanillaWeather.NoDebris, ignoresDebris: false);
        VanillaWeather greenRain = new(raining: true, snowing: false, greenRain: true, debrisType: VanillaWeather.NoDebris, ignoresDebris: false);
        VanillaWeather windSpring = new(raining: false, snowing: false, greenRain: false, debrisType: WeatherDebris.pinkPetals, ignoresDebris: false);
        VanillaWeather windSummer = new(raining: false, snowing: false, greenRain: false, debrisType: WeatherDebris.greenLeaves, ignoresDebris: false);
        VanillaWeather windFall = new(raining: false, snowing: false, greenRain: false, debrisType: WeatherDebris.fallLeaves, ignoresDebris: false);
        VanillaWeather sunNoDebrisLocation = new(raining: false, snowing: false, greenRain: false, debrisType: VanillaWeather.NoDebris, ignoresDebris: true);

        TransitionInfo fall28 = TransitionSchedule.Get(Season.Fall, 28, 7, 3);
        Expect("late fall sun -> 150 flurries", fall28, config, sun, snowCount: 150);
        Expect("late fall rain -> 150 sleet", fall28, config, rain, sleet: 150);
        Expect("late fall real snow day -> nothing extra", fall28, config, snow);
        Expect("late fall windy (vanilla leaves) -> flurries, no extra leaves", fall28, config, windFall, snowCount: 150);
        Expect("late fall day 22 sun -> light flurries", TransitionSchedule.Get(Season.Fall, 22, 7, 3), config, sun, snowCount: (int)MathF.Round(150 * 0.15f));
        TransitionInfo winter1 = TransitionSchedule.Get(Season.Winter, 1, 7, 3);
        Expect("early winter sun -> brown/orange leaves", winter1, config, sun, leaves: 30, palette: LeafPalette.LastLeaves);
        Expect("early winter snow -> nothing", winter1, config, snow);
        TransitionInfo winter26 = TransitionSchedule.Get(Season.Winter, 26, 7, 3);
        Expect("late winter rain -> sleet", winter26, config, rain, sleet: (int)MathF.Round(150 * winter26.Intensity));
        Expect("late winter sun -> nothing", winter26, config, sun);
        TransitionInfo spring2 = TransitionSchedule.Get(Season.Spring, 2, 7, 3);
        Expect("early spring sun -> fading flurries", spring2, config, sun, snowCount: (int)MathF.Round(150 * 0.375f));
        Expect("early spring windy (vanilla petals) -> flurries", spring2, config, windSpring, snowCount: (int)MathF.Round(150 * 0.375f));
        {
            var noSpringSnow = new ModConfig { EnableSpringSnowfall = false };
            TransitionInfo lateWinter = TransitionSchedule.Get(Season.Winter, 26, 7, 3);
            Check("snowfall in early spring: on by default; off, no flurries in early spring but late-fall flurries and late-winter sleet stay",
                new ModConfig().EnableSpringSnowfall
                && ParticleLayer.ComputeTargets(spring2, noSpringSnow, sun).Snow == 0 && ParticleLayer.ComputeTargets(spring2, config, sun).Snow > 0
                && ParticleLayer.ComputeTargets(TransitionSchedule.Get(Season.Fall, 26, 7, 3), noSpringSnow, sun).Snow > 0
                && ParticleLayer.ComputeTargets(lateWinter, noSpringSnow, rain).Sleet == ParticleLayer.ComputeTargets(lateWinter, config, rain).Sleet);
            Check("snowfall in early spring: off stops the early-spring cold snaps (rain to snow) but not the late-winter thaw (snow to rain)",
                WeatherNudger.GetTurnedOffReason(noSpringSnow, TransitionKind.WinterToSpring, TransitionPhase.Linger, Game1.weather_snow) != null
                && WeatherNudger.GetTurnedOffReason(noSpringSnow, TransitionKind.WinterToSpring, TransitionPhase.Ramp, Game1.weather_rain) == null
                && WeatherNudger.GetTurnedOffReason(config, TransitionKind.WinterToSpring, TransitionPhase.Linger, Game1.weather_snow) == null);
        }
        TransitionInfo summer1 = TransitionSchedule.Get(Season.Summer, 1, 7, 3);
        Expect("early summer sun -> petals", summer1, config, sun, petals: 30);
        Expect("early summer windy (vanilla green leaves) -> petals", summer1, config, windSummer, petals: 30);
        Expect("early summer, location without debris -> no petals", summer1, config, sunNoDebrisLocation);
        TransitionInfo summer25 = TransitionSchedule.Get(Season.Summer, 25, 7, 3);
        int lateSummerLeaves = (int)MathF.Round(MathF.Round(150 * 0.575f) / 3f);
        Expect("late summer sun -> autumn leaves", summer25, config, sun, leaves: lateSummerLeaves, palette: LeafPalette.Autumn);
        Expect("late summer windy (vanilla leaves) -> no extra leaves", summer25, config, windSummer);
        Expect("late summer green rain -> nothing", summer25, config, greenRain);
        ModConfig strong = new() { Strength = 2f };
        Expect("strength 2 caps at MaxParticles", TransitionSchedule.Get(Season.Fall, 25, 7, 3), strong, sun, snowCount: 150);
        Expect("strength 0 -> nothing", fall28, new ModConfig { Strength = 0f }, sun);

        // 4. ground decorations (leaves, petals, flowers only; snow and thaw use the game's own tiles)
        ExpectGround("late fall -> no decorations (snow comes from tiles)", fall28, config, sun, GroundCoverKind.None, 0f);
        ExpectGround("early winter -> last leaves", winter1, config, sun, GroundCoverKind.FallenLeaves, 0.6f * 0.5f, LeafPalette.LastLeaves);
        ExpectGround("early winter fresh snow buries leaves", winter1, config, snow, GroundCoverKind.FallenLeaves, 0.6f * 0.5f * 0.4f, LeafPalette.LastLeaves);
        ExpectGround("late winter -> no decorations", TransitionSchedule.Get(Season.Winter, 28, 7, 3), config, sun, GroundCoverKind.None, 0f);
        ExpectGround("early spring -> no decorations", TransitionSchedule.Get(Season.Spring, 1, 7, 3), config, sun, GroundCoverKind.None, 0f);
        ExpectGround("late spring -> summer flowers", TransitionSchedule.Get(Season.Spring, 28, 7, 3), config, sun, GroundCoverKind.SummerFlowers, 0.3f);
        ExpectGround("early summer -> fallen petals", summer1, config, sun, GroundCoverKind.FallenPetals, 0.6f * 0.45f);
        ExpectGround("late summer -> fallen autumn leaves", TransitionSchedule.Get(Season.Summer, 28, 7, 3), config, sun, GroundCoverKind.FallenLeaves, 0.55f, LeafPalette.Autumn);
        ExpectGround("early fall -> no decorations", TransitionSchedule.Get(Season.Fall, 1, 7, 3), config, sun, GroundCoverKind.None, 0f);
        ExpectGround("strength 0 -> nothing", fall28, new ModConfig { Strength = 0f }, sun, GroundCoverKind.None, 0f);
        Check("scatter counts", GroundLayer.GetScatterCount(0.001f, 4) == 1 && GroundLayer.GetScatterCount(0.1f, 4) == 2 && GroundLayer.GetScatterCount(0.9f, 4) == 4 && GroundLayer.GetScatterCount(0.9f, 3) == 3);

        // 5. map tiles (the game's own next-season tiles in patches)
        ExpectTiles("fall 22 -> 1/11 winter", TransitionSchedule.Get(Season.Fall, 22, 7, 3), config, sun, Season.Winter, true, 1f / 11f, 1f / 11f, 0.08f, true);
        ExpectTiles("fall 28 -> 7/11 winter", fall28, config, sun, Season.Winter, true, 7f / 11f, 7f / 11f, 0.08f, true);
        ExpectTiles("winter 1 -> 3/11 fall lingering (no jump back)", winter1, config, sun, Season.Fall, false, 8f / 11f, 3f / 11f, 0f, false);
        ExpectTiles("spring 1 -> 3/11 snow left, paths melt first", TransitionSchedule.Get(Season.Spring, 1, 7, 3), config, sun, Season.Winter, false, 8f / 11f, 3f / 11f, -0.08f, true);
        ExpectTiles("late fall snow day -> more snow", fall28, config, snow, Season.Winter, true, 7f / 11f + 0.08f, 7f / 11f + 0.08f, 0.08f, true);
        ExpectTiles("early spring rain -> melts faster", TransitionSchedule.Get(Season.Spring, 1, 7, 3), config, rain, Season.Winter, false, 8f / 11f + 0.05f, 3f / 11f - 0.05f, -0.08f, true);
        ExpectTiles("late summer -> fall ground creeping in", TransitionSchedule.Get(Season.Summer, 28, 7, 3), config, sun, Season.Fall, true, 7f / 11f, 7f / 11f, 0f, false);
        ExpectTiles("late winter -> spring ground (the thaw)", TransitionSchedule.Get(Season.Winter, 28, 7, 3), config, sun, Season.Spring, true, 7f / 11f, 7f / 11f, 0f, false);
        Check("map tiles: strength 0 -> none", !SeasonTileLayer.ComputeTarget(fall28, new ModConfig { Strength = 0f }, sun).Active);
        Check("map tiles: mid-season -> none", !SeasonTileLayer.ComputeTarget(TransitionSchedule.Get(Season.Fall, 12, 7, 3), config, sun).Active);
        Check("map tiles: strength 2 at fall 28 -> all winter", Near(SeasonTileLayer.ComputeTarget(fall28, strong, sun).OverlayShare, 1f));
        Check("map tiles: buildings, cliffs and map trees change by default, and can be left to switch on day 1 (only the ground changes)",
            new ModConfig().EnableMapBuildingsAndTrees && SeasonTileLayer.ComputeTarget(fall28, config, sun).StandingChanges
            && !SeasonTileLayer.ComputeTarget(fall28, new ModConfig { EnableMapBuildingsAndTrees = false }, sun).StandingChanges
            && SeasonTileLayer.ComputeTarget(fall28, new ModConfig { EnableMapBuildingsAndTrees = false }, sun).Active);
        foreach (float share in new[] { 0.1f, 0.3f, 0.5f, 0.7f, 0.9f })
        {
            float measured = SeasonTileLayer.MeasureCoverage(share, GroundLayer.StableHash("Farm"));
            Check($"map tiles: share {share:0.0} covers about that much of the map (measured {measured:0.000})", MathF.Abs(measured - share) < 0.07f);
        }
        float lastCover = -1f;
        bool grows = true;
        foreach (float share in new[] { 0.05f, 0.2f, 0.4f, 0.6f, 0.8f, 0.95f })
        {
            float measured = SeasonTileLayer.MeasureCoverage(share, 1234u);
            grows &= measured > lastCover;
            lastCover = measured;
        }
        Check("map tiles: coverage grows with the share", grows);

        // the tile composer: seamless across tile edges (even beside a stone path), the same on every layer, right at the extremes
        {
            Microsoft.Xna.Framework.Color[] sheet = new Microsoft.Xna.Framework.Color[32 * 16];
            for (int i = 0; i < sheet.Length; i++)
                sheet[i] = new Microsoft.Xna.Framework.Color(200, 220, 255, 255);
            bool[] maskA = new bool[18 * 18];
            bool[] maskB = new bool[18 * 18];
            Microsoft.Xna.Framework.Color[] outA = new Microsoft.Xna.Framework.Color[256];
            Microsoft.Xna.Framework.Color[] outB = new Microsoft.Xna.Framework.Color[256];
            uint farmSeed = GroundLayer.StableHash("Farm");
            float half = SeasonTileLayer.GetThreshold(0.5f);

            // tile A at (10, 10) and tile B at (11, 10), where only B is a stone path
            float[] biasA = { 0f, 0f, 0f, 0f, 0f, 0.08f, 0f, 0f, 0f };
            float[] biasB = { 0f, 0f, 0f, 0f, 0.08f, 0f, 0f, 0f, 0f };
            SeasonTileLayer.ComposeTile(sheet, 32, 0, 0, null, null, 0, 10, 10, farmSeed, half, true, 0f, biasA, maskA, true, outA, out _, out _);
            SeasonTileLayer.ComposeTile(sheet, 32, 16, 0, null, null, 0, 11, 10, farmSeed, half, true, 0f, biasB, maskB, true, outB, out _, out _);
            bool seamless = true;
            for (int row = 0; row < 18; row++)
            {
                seamless &= maskA[row * 18 + 17] == maskB[row * 18 + 1]; // A's right border is B's first column
                seamless &= maskA[row * 18 + 16] == maskB[row * 18 + 0]; // A's last column is B's left border
            }
            Check("map tiles: patches continue across tile edges, even beside a stone path", seamless);

            // (on a tile a patch edge crosses, so the comparison means something)
            int edgeTile = 10;
            for (int tx = 0; tx < 300; tx++)
            {
                int shownHere = SeasonTileLayer.ComposeTile(sheet, 32, 0, 0, null, null, 0, tx, 10, farmSeed, half, true, 0f, biasA, maskA, true, outA, out _, out _);
                if (shownHere > 32 && shownHere < 224)
                {
                    edgeTile = tx;
                    break;
                }
            }
            SeasonTileLayer.ComposeTile(sheet, 32, 0, 0, null, null, 0, edgeTile, 10, farmSeed, half, true, 0f, biasA, maskA, true, outA, out _, out _);
            int sameTileShown = SeasonTileLayer.ComposeTile(sheet, 32, 16, 0, null, null, 0, edgeTile, 10, farmSeed, half, true, 0f, biasA, maskB, true, outB, out _, out _);
            bool sameMask = sameTileShown > 0 && sameTileShown < 256;
            for (int i = 0; i < maskA.Length; i++)
                sameMask &= maskA[i] == maskB[i];
            Check("map tiles: every layer gets the same pattern at the same spot (so cliffs and banks turn with the ground)", sameMask);

            int all = SeasonTileLayer.ComposeTile(sheet, 32, 0, 0, null, null, 0, 10, 10, farmSeed, SeasonTileLayer.GetThreshold(1f), true, 0f, null, maskA, true, outA, out _, out _);
            int none = SeasonTileLayer.ComposeTile(sheet, 32, 0, 0, null, null, 0, 10, 10, farmSeed, SeasonTileLayer.GetThreshold(0f), true, 0f, null, maskA, true, outA, out _, out _);
            Check("map tiles: a fully turned tile shows all of the new season, an untouched one none", all == 256 && none == 0);

            int arriving = SeasonTileLayer.ComposeTile(sheet, 32, 0, 0, null, null, 0, 10, 10, farmSeed, half, true, 0f, null, maskA, true, outA, out _, out _);
            int leaving = SeasonTileLayer.ComposeTile(sheet, 32, 0, 0, null, null, 0, 10, 10, farmSeed, half, false, 0f, null, maskB, true, outB, out _, out _);
            bool opposite = arriving + leaving == 256;
            for (int i = 0; i < maskA.Length; i++)
                opposite &= maskA[i] != maskB[i];
            Check("map tiles: the fading season shows exactly where the new one hasn't arrived", opposite);
        }

        // 5b. tiles SMAPI draws flipped or turned (every tile from a .tmx map has @Flip/@Rotation, usually 0)
        {
            xTile.Map map = new("test");
            xTile.Tiles.TileSheet tileSheet = new("sheet", map, "Maps/spring_test", new xTile.Dimensions.Size(2, 1), new xTile.Dimensions.Size(16, 16));
            map.AddTileSheet(tileSheet);
            xTile.Layers.Layer layer = new("Back", map, new xTile.Dimensions.Size(4, 4), new xTile.Dimensions.Size(16, 16));
            map.AddLayer(layer);
            int OrientationOf(object? flip, object? rotation)
            {
                xTile.Tiles.StaticTile tile = new(layer, tileSheet, xTile.Tiles.BlendMode.Alpha, 0);
                if (flip != null)
                    tile.Properties["@Flip"] = flip is int f ? new xTile.ObjectModel.PropertyValue(f) : new xTile.ObjectModel.PropertyValue((string)flip);
                if (rotation != null)
                    tile.Properties["@Rotation"] = rotation is int r ? new xTile.ObjectModel.PropertyValue(r) : new xTile.ObjectModel.PropertyValue((string)rotation);
                return SeasonTileLayer.TryGetOrientation(tile, out int orientation) ? orientation : -1;
            }
            Check("tmx tiles: no properties = drawn as-is", OrientationOf(null, null) == 0);
            Check("tmx tiles: @Flip=0 and @Rotation=0 (every .tmx tile) = drawn as-is, so they change like the rest of the map", OrientationOf(0, 0) == 0 && OrientationOf("0", "0") == 0);
            Check("tmx tiles: @Rotation=90 is one clockwise quarter turn", OrientationOf(0, 90) == 1 << 2);
            Check("tmx tiles: @Rotation=-90 and 630 are three quarter turns, 360 is none", OrientationOf(0, -90) == 3 << 2 && OrientationOf(0, 630) == 3 << 2 && OrientationOf(0, 360) == 0);
            Check("tmx tiles: @Flip=1/2/3 flips horizontally/vertically/both, with a turn too", OrientationOf(1, 0) == 1 && OrientationOf(2, 0) == 2 && OrientationOf(3, 180) == (3 | 2 << 2));
            Check("tmx tiles: a turn that isn't a quarter turn is skipped", OrientationOf(0, 45) == -1);

            // GetSpritePixel must match what MonoGame's SpriteBatch shows when SMAPI draws the tile (SDisplayDevice.DrawImpl):
            // origin at the sprite centre, position moved by origin * zoom, sprite flipped, then turned clockwise around the centre
            bool matchesSpriteBatch = true;
            bool bijective = true;
            const float Zoom = 4f;
            for (int orientation = 0; orientation < 16; orientation++)
            {
                float angle = (orientation >> 2) * MathF.PI / 2f;
                float sin = MathF.Sin(angle), cos = MathF.Cos(angle);
                bool[] seen = new bool[256];
                for (int qy = 0; qy < 16; qy++)
                {
                    for (int qx = 0; qx < 16; qx++)
                    {
                        // the quad pixel (qx, qy) shows this texel of the flipped sprite
                        int texelX = (orientation & 1) != 0 ? 15 - qx : qx;
                        int texelY = (orientation & 2) != 0 ? 15 - qy : qy;

                        // SpriteBatchItem.Set: position + rotate(-origin + point in the quad)
                        float dx = -8f * Zoom + (qx + 0.5f) * Zoom;
                        float dy = -8f * Zoom + (qy + 0.5f) * Zoom;
                        float screenX = 8f * Zoom + dx * cos - dy * sin;
                        float screenY = 8f * Zoom + dx * sin + dy * cos;
                        int column = (int)MathF.Floor(screenX / Zoom);
                        int row = (int)MathF.Floor(screenY / Zoom);

                        SeasonTileLayer.GetSpritePixel(orientation, column, row, out int spriteColumn, out int spriteRow);
                        matchesSpriteBatch &= spriteColumn == texelX && spriteRow == texelY;
                        if (column is >= 0 and < 16 && row is >= 0 and < 16)
                            seen[row * 16 + column] = true;
                    }
                }
                foreach (bool hit in seen)
                    bijective &= hit;
            }
            Check("tmx tiles: the overlay pixel for every flip and quarter turn matches where SpriteBatch draws that sprite pixel", matchesSpriteBatch);
            Check("tmx tiles: every flip and quarter turn covers the whole tile", bijective);

            // a flipped/turned tile's overlay is built the way round it's drawn
            Microsoft.Xna.Framework.Color[] sprite = new Microsoft.Xna.Framework.Color[16 * 16];
            for (int i = 0; i < sprite.Length; i++)
                sprite[i] = new Microsoft.Xna.Framework.Color(i % 16 * 16, i / 16 * 16, 99, 255);
            bool[] maskT = new bool[18 * 18];
            Microsoft.Xna.Framework.Color[] outT = new Microsoft.Xna.Framework.Color[256];
            int shownT = SeasonTileLayer.ComposeTile(sprite, 16, 0, 0, null, null, 1 << 2, 10, 10, GroundLayer.StableHash("Beach"), SeasonTileLayer.GetThreshold(1f), true, 0f, null, maskT, true, outT, out bool edgeT, out _);
            Check("tmx tiles: a quarter-turned tile's overlay has the sprite's top-left pixel at its top-right", shownT == 256 && !edgeT && outT[15] == sprite[0] && outT[0] == sprite[15 * 16]);
        }

        // 5d. ground that looks the same in both seasons gets no patch (so no dark edge lines across it)
        {
            Microsoft.Xna.Framework.Color sand = new(240, 220, 160, 255);
            Microsoft.Xna.Framework.Color[] other = new Microsoft.Xna.Framework.Color[16 * 16];
            Microsoft.Xna.Framework.Color[] current = new Microsoft.Xna.Framework.Color[16 * 16];
            for (int i = 0; i < other.Length; i++)
            {
                other[i] = new Microsoft.Xna.Framework.Color(sand.R - 4, sand.G + 3, sand.B, 255); // a tiny recolour difference
                current[i] = sand;
            }
            bool[] maskS = new bool[18 * 18];
            Microsoft.Xna.Framework.Color[] outS = new Microsoft.Xna.Framework.Color[256];
            float half = SeasonTileLayer.GetThreshold(0.5f);
            uint seed = GroundLayer.StableHash("Farm");

            // find a tile that's partly inside a patch, so it has edges
            int tileX = 0;
            int coveredS = 0;
            for (; tileX < 200; tileX++)
            {
                SeasonTileLayer.ComposeTile(other, 16, 0, 0, null, null, 0, tileX, 7, seed, half, true, 0f, null, maskS, true, outS, out bool edged, out coveredS);
                if (edged && coveredS > 40 && coveredS < 216)
                    break;
            }
            int sameShown = SeasonTileLayer.ComposeTile(other, 16, 0, 0, current, null, 0, tileX, 7, seed, half, true, 0f, null, maskS, true, outS, out bool sameEdge, out int sameCovered);
            bool allClear = true;
            foreach (Microsoft.Xna.Framework.Color c in outS)
                allClear &= c.A == 0;
            Check($"unchanged ground: a patch over ground that looks the same in both seasons draws nothing, not even its edge (tile {tileX}, covered {sameCovered})", sameShown == 0 && !sameEdge && allClear && sameCovered == coveredS);

            // half the tile changes (left), half doesn't (right): only the changed half is drawn
            for (int i = 0; i < other.Length; i++)
                other[i] = i % 16 < 8 ? new Microsoft.Xna.Framework.Color(250, 252, 255, 255) : current[i];
            int halfShown = SeasonTileLayer.ComposeTile(other, 16, 0, 0, current, null, 0, tileX, 7, seed, SeasonTileLayer.GetThreshold(1f), true, 0f, null, maskS, true, outS, out _, out int halfCovered);
            bool rightClear = true;
            for (int i = 0; i < outS.Length; i++)
                rightClear &= i % 16 < 8 || outS[i].A == 0;
            Check($"unchanged ground: only the pixels that differ between seasons are drawn (got {halfShown} of {halfCovered})", halfShown == 128 && halfCovered == 256 && rightClear);

            // patch edges are only shaded darker for snow; other changes have no dark outline
            for (int i = 0; i < other.Length; i++)
                other[i] = new Microsoft.Xna.Framework.Color(200, 120, 40, 255); // orange fall ground
            SeasonTileLayer.ComposeTile(other, 16, 0, 0, current, null, 0, tileX, 7, seed, half, true, 0f, null, maskS, true, outS, out bool shadedWithSnow, out _);
            SeasonTileLayer.ComposeTile(other, 16, 0, 0, current, null, 0, tileX, 7, seed, half, true, 0f, null, maskS, false, outS, out bool shadedWithout, out _);
            bool noDarkPixels = true;
            foreach (Microsoft.Xna.Framework.Color c in outS)
                noDarkPixels &= c.A == 0 || c == other[0];
            Check("patch edges: shaded darker for snow, but no dark outline for other changes", shadedWithSnow && !shadedWithout && noDarkPixels);
        }

        // SVE paints a few fallen leaves on its autumn roofs (not on the other seasons): on a roof of six or more tiles those
        // added details change with the season like the rest of the roof, instead of being held back tile by tile as red squares
        // until the season changes; a roof another mod redraws for this season only is still held back
        {
            const int RW = 48, RH = 32;
            Microsoft.Xna.Framework.Color roofFall = new(170, 70, 50, 255), roofWinter = new(235, 240, 250, 255), roofSpring = new(150, 60, 60, 255), roofSummer = new(140, 55, 55, 255);
            Microsoft.Xna.Framework.Color[] RoofFill(Microsoft.Xna.Framework.Color c) { var a = new Microsoft.Xna.Framework.Color[RW * RH]; Array.Fill(a, c); return a; }
            SeasonArt RoofArt(Microsoft.Xna.Framework.Color[] pixels, Microsoft.Xna.Framework.Color[] vanilla) => new(pixels, RW, RH, vanilla, RW, RH);
            var leafy = RoofFill(roofFall);
            for (int i = 0; i < leafy.Length; i += 10)
                leafy[i] = new Microsoft.Xna.Framework.Color(230, 140, 20, 255);
            SeasonArt[] plainRoofRest = { RoofArt(RoofFill(roofSpring), RoofFill(roofSpring)), RoofArt(RoofFill(roofSummer), RoofFill(roofSummer)) };
            KeptPixels? leaves = KeptPixels.Find(RoofArt(leafy, RoofFill(roofFall)), RoofArt(RoofFill(roofWinter), RoofFill(roofWinter)), plainRoofRest, mapTiles: true);
            var redrawn = RoofFill(new Microsoft.Xna.Framework.Color(60, 90, 160, 255));
            KeptPixels? redrawnRoof = KeptPixels.Find(RoofArt(redrawn, RoofFill(roofFall)), RoofArt(RoofFill(roofWinter), RoofFill(roofWinter)), plainRoofRest, mapTiles: true);
            Check($"roof leaves: a few leaves another mod adds to this season's roof change with it (got {leaves?.Count ?? 0}); a roof redrawn for this season only is still held back (got {redrawnRoof?.Count ?? 0})",
                (leaves is null || leaves.Count == 0) && redrawnRoof != null && redrawnRoof.Count == RW * RH);
        }

        foreach (bool mapTiles in new[] { false, true })
        {
            MapTilesMode = mapTiles;
            Prefix = mapTiles ? "[map tiles] " : "";
            // 5b2. another mod's art for this season only (like a {{season}} Content Patcher edit) stays until the season changes
            {
                static Microsoft.Xna.Framework.Color[] Fill(int w, int h, Microsoft.Xna.Framework.Color c)
                {
                    var a = new Microsoft.Xna.Framework.Color[w * h];
                    Array.Fill(a, c);
                    return a;
                }
                Microsoft.Xna.Framework.Color spring = new(90, 170, 60, 255);
                Microsoft.Xna.Framework.Color summer = new(60, 150, 40, 255);
                Microsoft.Xna.Framework.Color fall = new(200, 120, 40, 255);
                Microsoft.Xna.Framework.Color winter = new(240, 240, 250, 255);
                Microsoft.Xna.Framework.Color blue = new(40, 60, 200, 255);
                Microsoft.Xna.Framework.Color purple = new(150, 60, 160, 255);
                Microsoft.Xna.Framework.Color brown = new(120, 90, 60, 255);
                const int W = 32;
                const int H = 16;
                var vCur = Fill(W, H, fall);
                var vOther = Fill(W, H, winter);
                static SeasonArt Art(Microsoft.Xna.Framework.Color[] pixels, Microsoft.Xna.Framework.Color[] vanilla, int w = W, int h = H, int vw = W, int vh = H) => new(pixels, w, h, vanilla, vw, vh);

                // the remaining seasons (spring, summer) as the game ships them, or recoloured
                SeasonArt[] plainRest = { Art(Fill(W, H, spring), Fill(W, H, spring)), Art(Fill(W, H, summer), Fill(W, H, summer)) };
                SeasonArt[] recolouredRest = { Art(Fill(W, H, new Microsoft.Xna.Framework.Color(40, 170, 160, 255)), Fill(W, H, spring)), Art(Fill(W, H, new Microsoft.Xna.Framework.Color(30, 140, 150, 255)), Fill(W, H, summer)) };

                Check("kept pixels: no mods -> nothing kept", FindKept(Art(Fill(W, H, fall), vCur), Art(Fill(W, H, winter), vOther), plainRest) is null);
                Check("kept pixels: a recolour of every season -> nothing kept (it changes gradually in its own colours)", FindKept(Art(Fill(W, H, purple), vCur), Art(Fill(W, H, new Microsoft.Xna.Framework.Color(210, 190, 230, 255)), vOther), recolouredRest) is null);

                var cur = Fill(W, H, fall);
                for (int y = 2; y < 6; y++)
                    for (int x = 2; x < 6; x++)
                        cur[y * W + x] = blue;
                KeptPixels? edit = FindKept(Art(cur, vCur), Art(Fill(W, H, winter), vOther), plainRest);
                bool exact = edit != null && edit.Count == 16;
                if (edit != null)
                    for (int y = 0; y < H; y++)
                        for (int x = 0; x < W; x++)
                            exact &= edit.Pixels[y * W + x] == (x >= 2 && x < 6 && y >= 2 && y < 6);
                Check($"kept pixels: a this-season-only edit keeps exactly its pixels (got {edit?.Count})", exact);
                Check("kept pixels: tile share counts only that tile", edit != null && Near(edit.GetTileShare(0, 0, cur), 16f / 256f) && edit.GetTileShare(16, 0, cur) == 0f);

                var nextOnly = Fill(W, H, winter);
                for (int i = 0; i < 40; i++)
                    nextOnly[i] = new Microsoft.Xna.Framework.Color(10, 200, 10, 255);
                Check("kept pixels: an edit to the other season only -> nothing kept (it creeps in like the rest)", FindKept(Art(Fill(W, H, fall), vCur), Art(nextOnly, vOther), plainRest) is null);

                // a recolour that covers the other season too (nearly all of its sheet), but leaves one tile there as the game's own, lets
                // this season's change to that tile follow the season (like Earthy Recolour's winter-only snow and rock)
                var recolouredOther = Fill(W, H, purple);
                var vOtherCopy = Fill(W, H, winter);
                for (int y = 0; y < H; y++)
                    for (int x = 0; x < 4 && x < W; x++)
                        recolouredOther[y * W + x] = vOtherCopy[y * W + x];
                if (MapTilesMode) // (textures that aren't map tile sheets keep the older rule)
                    Check("kept pixels: a recolour of the other season too lets a tile it left plain there follow", W >= 16 && FindKept(Art(Fill(W, H, blue), vCur), Art(recolouredOther, vOther), plainRest) is null);

                KeptPixels? recolour = FindKept(Art(Fill(W, H, purple), vCur), Art(Fill(W, H, winter), vOther), plainRest);
                Check("kept pixels: a recolour of this season only keeps whole tiles", recolour != null && recolour.Count == W * H && recolour.GetTileShare(0, 0, Fill(W, H, purple)) == 1f && recolour.GetTileShare(16, 0, Fill(W, H, purple)) == 1f);

                var dither = Fill(W, H, fall);
                for (int i = 0; i < dither.Length; i += 3)
                    dither[i] = new Microsoft.Xna.Framework.Color(203, 118, 42, 255);
                Check("kept pixels: tiny colour differences (dithering) don't count", FindKept(Art(dither, vCur), Art(Fill(W, H, winter), vOther), plainRest) is null);

                KeptPixels? extended = FindKept(Art(Fill(W, 32, blue), vCur, h: 32), Art(Fill(W, 32, winter), vOther, h: 32), plainRest);
                bool lowerKept = false;
                if (extended != null)
                    for (int i = W * H; i < W * 32; i++)
                        lowerKept |= extended.Pixels[i];
                Check("kept pixels: only the game's own part of a tile sheet a mod made bigger is compared", extended != null && extended.Count == W * H && !lowerKept);

                // a recolour of every season leaves some colours (like white snow) exactly as they were: still followed, no holes
                var whiteLeftAlone = Fill(W, H, winter);
                for (int i = 0; i < whiteLeftAlone.Length; i++)
                    if (i % 10 < 7)
                        whiteLeftAlone[i] = new Microsoft.Xna.Framework.Color(225, 210, 250, 255);
                Check("kept pixels: a recolour of every season that leaves white as it is -> nothing kept", FindKept(Art(Fill(W, H, purple), vCur), Art(whiteLeftAlone, vOther), recolouredRest) is null);
                Check("kept pixels: ... even a tile it left exactly as the game's in the other season (no square holes)", FindKept(Art(Fill(W, H, purple), vCur), Art(Fill(W, H, winter), vOther), recolouredRest) is null);

                // an expansion that changes every season's sheet in one area (like SVE) doesn't stop a this-season-only edit in
                // another spot (like a seasonal special order board) being kept
                var expansionWinter = Fill(W, H, winter);
                var expansionSpring = Fill(W, H, spring);
                var expansionSummer = Fill(W, H, summer);
                var boardAndExpansion = (Microsoft.Xna.Framework.Color[])cur.Clone();
                for (int y = 0; y < H; y++)
                {
                    for (int x = 16; x < W; x++)
                    {
                        expansionWinter[y * W + x] = brown;
                        expansionSpring[y * W + x] = brown;
                        expansionSummer[y * W + x] = brown;
                        boardAndExpansion[y * W + x] = brown;
                    }
                }
                SeasonArt[] expansionRest = { Art(expansionSpring, Fill(W, H, spring)), Art(expansionSummer, Fill(W, H, summer)) };
                KeptPixels? board = FindKept(Art(boardAndExpansion, vCur), Art(expansionWinter, vOther), expansionRest);
                Check($"kept pixels: a this-season-only edit is kept even where an expansion changes every season elsewhere (got {board?.Count})", board != null && board.Count == 16 && board.GetTileShare(16, 0, boardAndExpansion) == 0f);

                // another mod's small additions to the other season (snow on a few roofs) don't stop a this-season-only edit being kept
                var smallWinterAdditions = Fill(W, H, winter);
                for (int i = 0; i < 8; i++)
                    smallWinterAdditions[W * 15 + 24 + i] = new Microsoft.Xna.Framework.Color(90, 90, 90, 255);
                KeptPixels? withAdditions = FindKept(Art(cur, vCur), Art(smallWinterAdditions, vOther), plainRest);
                Check($"kept pixels: small additions to the other season still let this season's edit be kept (got {withAdditions?.Count})", withAdditions != null && withAdditions.Count == 16);

                // a few details another mod adds to a remaining season (fallen leaves on a roof) don't stop the rest of this season's
                // edit there being kept, so a roof isn't split into squares
                var sparseLeaves = Fill(W, H, summer);
                for (int i = 0; i < sparseLeaves.Length; i += 9)
                    sparseLeaves[i] = new Microsoft.Xna.Framework.Color(210, 80, 30, 255);
                SeasonArt[] leafyRest = { Art(Fill(W, H, spring), Fill(W, H, spring)), Art(sparseLeaves, Fill(W, H, summer)) };
                KeptPixels? roof = FindKept(Art(Fill(W, H, purple), vCur), Art(Fill(W, H, winter), vOther), leafyRest);
                Check($"kept pixels: sparse details in a remaining season don't split a kept area into squares (got {roof?.Count})", roof != null && roof.Count == W * H);
                SeasonArt[] halfRecoloured = { Art(Fill(W, H, new Microsoft.Xna.Framework.Color(40, 170, 160, 255)), Fill(W, H, spring)), Art(Fill(W, H, summer), Fill(W, H, summer)) };
                Check("kept pixels: only a change in every remaining season counts as covering every season", FindKept(Art(Fill(W, H, purple), vCur), Art(Fill(W, H, winter), vOther), halfRecoloured) != null);

                // seasonal textures can differ in size (the winter oak is narrower): pixels are matched by position
                KeptPixels? narrowOther = FindKept(Art(Fill(W, H, purple), vCur), Art(Fill(16, H, winter), Fill(16, H, winter), 16, H, 16, H), plainRest);
                bool onlyLeft = narrowOther != null && narrowOther.Pixels.Length == W * H;
                if (narrowOther != null)
                    for (int y = 0; y < H; y++)
                        for (int x = 0; x < W; x++)
                            onlyLeft &= narrowOther.Pixels[y * W + x] == (x < 16);
                Check($"kept pixels: a narrower other-season texture is matched by position (got {narrowOther?.Count})", onlyLeft && narrowOther!.Count == 16 * H);

                // the kept pixels are left out of the overlay; the rest of the tile still turns
                bool[] maskK = new bool[18 * 18];
                var outK = new Microsoft.Xna.Framework.Color[256];
                int shownK = SeasonTileLayer.ComposeTile(Fill(W, H, winter), W, 0, 0, cur, edit?.Pixels, 0, 10, 10, 12345u, SeasonTileLayer.GetThreshold(1f), true, 0f, null, maskK, false, outK, out _, out int coveredK);
                bool blockClear = true;
                for (int y = 2; y < 6; y++)
                    for (int x = 2; x < 6; x++)
                        blockClear &= outK[y * 16 + x].A == 0;
                Check($"kept pixels: left out of the overlay, the rest of the tile turns (got {shownK} of {coveredK})", shownK == 240 && coveredK == 256 && blockClear && outK[0] == winter);
            }

            // 5b2b. snow and ice another mod adds to its winter art (like Elle's frozen fountain or SVE's snowy roofs) melt with the season
            {
                static Microsoft.Xna.Framework.Color[] WsFill(int w, int h, Microsoft.Xna.Framework.Color c)
                {
                    var a = new Microsoft.Xna.Framework.Color[w * h];
                    Array.Fill(a, c);
                    return a;
                }
                static void WsPaint(Microsoft.Xna.Framework.Color[] a, int w, int left, int top, int width, int height, Microsoft.Xna.Framework.Color c)
                {
                    for (int y = top; y < top + height; y++)
                        for (int x = left; x < left + width; x++)
                            a[y * w + x] = c;
                }
                const int WsW = 64; // four tiles side by side
                const int WsH = 16;
                static SeasonArt WsArt(Microsoft.Xna.Framework.Color[] pixels, Microsoft.Xna.Framework.Color[] vanilla) => new(pixels, WsW, WsH, vanilla, WsW, WsH);
                Microsoft.Xna.Framework.Color wsRoof = new(110, 60, 50, 255);        // a roof with no snow in the game's own winter art
                Microsoft.Xna.Framework.Color wsSnow = new(250, 250, 255, 255);
                Microsoft.Xna.Framework.Color wsIce = new(159, 239, 255, 255);       // Elle's pale blue ice
                Microsoft.Xna.Framework.Color wsWood = new(150, 100, 60, 255);       // a mod's own winter wood tone
                Microsoft.Xna.Framework.Color wsWater = new(20, 110, 200, 255);
                Microsoft.Xna.Framework.Color wsGrass = new(90, 170, 60, 255);
                var wsVanillaWinter = WsFill(WsW, WsH, wsRoof);
                var wsSpring = WsFill(WsW, WsH, wsGrass);
                SeasonArt[] wsRest = { WsArt(WsFill(WsW, WsH, new(60, 150, 40, 255)), WsFill(WsW, WsH, new(60, 150, 40, 255))), WsArt(WsFill(WsW, WsH, new(200, 120, 40, 255)), WsFill(WsW, WsH, new(200, 120, 40, 255))) };

                Check("wintry: the ice and snow colours count, water and wood don't", KeptPixels.LooksWintry(wsSnow) && KeptPixels.LooksWintry(wsIce) && !KeptPixels.LooksWintry(wsWater) && !KeptPixels.LooksWintry(wsWood) && !KeptPixels.LooksWintry(wsGrass));

                // snow a mod adds to a roof in winter melts with the season (nothing kept)
                var wsSnowy = WsFill(WsW, WsH, wsSnow);
                Check("wintry: snow a mod adds to its winter art isn't kept", FindKept(WsArt(wsSnowy, wsVanillaWinter), WsArt(wsSpring, wsSpring), wsRest) is null);

                // a tile the game leaves see-through in winter that a mod fills with ice (Elle's fountain) thaws too
                var wsClear = WsFill(WsW, WsH, Microsoft.Xna.Framework.Color.Transparent);
                var wsFrozen = WsFill(WsW, WsH, Microsoft.Xna.Framework.Color.Transparent);
                WsPaint(wsFrozen, WsW, 16, 0, 16, 13, wsSnow);
                WsPaint(wsFrozen, WsW, 16, 13, 16, 3, wsIce);
                var wsFountainSpring = WsFill(WsW, WsH, wsWater);
                Check("wintry: an ice tile a mod adds over the fountain thaws with the season", FindKept(WsArt(wsFrozen, wsClear), WsArt(wsFountainSpring, wsFountainSpring), wsRest) is null);

                // a roof (snow) touching its eaves (wood tone): the whole group follows, so the eaves aren't left as squares
                var wsRoofAndEaves = WsFill(WsW, WsH, wsSnow);
                WsPaint(wsRoofAndEaves, WsW, 48, 0, 16, 16, wsWood);
                Check("wintry: eaves touching a mostly snowy roof follow it (no squares)", FindKept(WsArt(wsRoofAndEaves, wsVanillaWinter), WsArt(wsSpring, wsSpring), wsRest) is null);

                // mostly the mod's own wood with a little snow on top (like a seasonal board): kept as a whole
                var wsBoard = WsFill(WsW, WsH, wsWood);
                WsPaint(wsBoard, WsW, 0, 0, WsW, 3, wsSnow);
                KeptPixels? wsBoardKept = FindKept(WsArt(wsBoard, wsVanillaWinter), WsArt(wsSpring, wsSpring), wsRest);
                Check($"wintry: art that's mostly not snow (like a seasonal board) is still kept whole (kept {wsBoardKept?.Count})", wsBoardKept != null && wsBoardKept.Count == WsW * WsH && wsBoardKept.Pixels[0]);

                // snow and a separate board that don't touch: the snow follows, the board is kept
                var wsApart = WsFill(WsW, WsH, wsRoof);
                WsPaint(wsApart, WsW, 0, 0, 16, 16, wsSnow);
                WsPaint(wsApart, WsW, 48, 0, 16, 16, wsWood);
                KeptPixels? wsApartKept = FindKept(WsArt(wsApart, wsVanillaWinter), WsArt(wsSpring, wsSpring), wsRest);
                Check($"wintry: separate snow follows while a separate board is kept (kept {wsApartKept?.Count})", wsApartKept != null && wsApartKept.Count == 256 && !wsApartKept.Pixels[0] && wsApartKept.Pixels[48]);

                // snow that's in both seasons (a recolour of snow, say) isn't counted as melting snow
                var wsSnowBoth = WsFill(WsW, WsH, wsSnow);
                var wsVanillaSnow = WsFill(WsW, WsH, new(200, 210, 230, 255));
                Check("wintry: art that's snow in both seasons is decided as before", FindKept(WsArt(wsSnowBoth, wsVanillaSnow), WsArt(WsFill(WsW, WsH, new(200, 210, 230, 255)), WsFill(WsW, WsH, new(200, 210, 230, 255))), wsRest) != null);
            }

            Prefix = "";
            MapTilesMode = false;
        }

        // 5b2c. map tile sheets: a retexture that redraws buildings for this season only (like Way Back Pelican Town) is kept
        // whole, even with a recolour of every season installed, and so are parts of it that happen to match the game's own art
        {
            const int TW = 48; // three tiles side by side
            const int TH = 16;
            static Microsoft.Xna.Framework.Color Rgb(int r, int g, int b) => new(r, g, b, 255);

            // the game's art: diagonal stripes in each season's own colours (a layout a recolour keeps)
            static Microsoft.Xna.Framework.Color[] Stripes(int w, int h, Microsoft.Xna.Framework.Color a, Microsoft.Xna.Framework.Color b, Microsoft.Xna.Framework.Color c)
            {
                Microsoft.Xna.Framework.Color[] palette = { a, b, c };
                var pixels = new Microsoft.Xna.Framework.Color[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        pixels[y * w + x] = palette[(x + y) % 3];
                return pixels;
            }

            // a recolour: each of the game's colours gets its own new colour (a different palette per season)
            static Microsoft.Xna.Framework.Color[] Recolour(Microsoft.Xna.Framework.Color[] pixels, int shift)
            {
                var result = new Microsoft.Xna.Framework.Color[pixels.Length];
                for (int i = 0; i < pixels.Length; i++)
                    result[i] = pixels[i].A == 0 ? pixels[i] : new Microsoft.Xna.Framework.Color((pixels[i].G + shift) % 256, (pixels[i].B + 2 * shift) % 256, (pixels[i].R + 3 * shift) % 256, 255);
                return result;
            }

            // redrawn art: a different pattern in the retexture's own colours
            static void Redraw(Microsoft.Xna.Framework.Color[] pixels, int w, int left, int top)
            {
                Microsoft.Xna.Framework.Color[] palette = { Rgb(120, 70, 40), Rgb(90, 50, 30), Rgb(160, 120, 80), Rgb(60, 40, 20) };
                for (int y = top; y < top + 16; y++)
                    for (int x = left; x < left + 16; x++)
                        pixels[y * w + x] = palette[(x * 3 + y * y) % 4];
            }

            static SeasonArt T(Microsoft.Xna.Framework.Color[] pixels, Microsoft.Xna.Framework.Color[] vanilla) => new(pixels, TW, TH, vanilla, TW, TH);

            var vSpring = Stripes(TW, TH, Rgb(80, 160, 60), Rgb(60, 130, 50), Rgb(40, 90, 30));
            var vSummer = Stripes(TW, TH, Rgb(70, 150, 40), Rgb(50, 120, 30), Rgb(30, 80, 20));
            var vFall = Stripes(TW, TH, Rgb(200, 120, 40), Rgb(170, 90, 30), Rgb(120, 60, 20));
            var vWinter = Stripes(TW, TH, Rgb(240, 240, 250), Rgb(210, 220, 240), Rgb(170, 180, 210));
            var rFall = Recolour(vFall, 60);
            var rWinter = Recolour(vWinter, 70);
            SeasonArt[] recolouredRest = { T(Recolour(vSpring, 40), vSpring), T(Recolour(vSummer, 50), vSummer) };

            Check("redrawn: a recolour of every season (each with its own palette) -> nothing kept", KeptPixels.Find(T(rFall, vFall), T(rWinter, vWinter), recolouredRest, mapTiles: true) is null);

            var redrawnFall = (Microsoft.Xna.Framework.Color[])rFall.Clone();
            Redraw(redrawnFall, TW, 16, 0);
            KeptPixels? building = KeptPixels.Find(T(redrawnFall, vFall), T(rWinter, vWinter), recolouredRest, mapTiles: true);
            Check($"redrawn: a tile redrawn for this season only is kept whole, even with a recolour of every season (kept {building?.Count})", building != null && building.Count == 256 && building.GetTileShare(16, 0, redrawnFall) == 1f && building.GetTileShare(0, 0, redrawnFall) == 0f && building.GetTileShare(32, 0, redrawnFall) == 0f);
            Check("redrawn: textures that aren't map tile sheets keep the 1.0.2 rule", KeptPixels.Find(T(redrawnFall, vFall), T(rWinter, vWinter), recolouredRest) is null);

            var redrawnWinter = (Microsoft.Xna.Framework.Color[])rWinter.Clone();
            Redraw(redrawnWinter, TW, 16, 0);
            Check("redrawn: a tile the other season redrew too (an expansion's own art for every season) changes gradually", KeptPixels.Find(T(redrawnFall, vFall), T(redrawnWinter, vWinter), recolouredRest, mapTiles: true) is null);

            // a recolour painted by hand (darker lower rows in every season, its own shading) isn't mistaken for redrawn art,
            // even where the other season's tile is nearly empty
            static Microsoft.Xna.Framework.Color[] Shade(Microsoft.Xna.Framework.Color[] pixels)
            {
                var result = (Microsoft.Xna.Framework.Color[])pixels.Clone();
                for (int i = 0; i < result.Length; i++)
                    if (i / TW % 16 >= 11 && result[i].A > 0)
                        result[i] = new Microsoft.Xna.Framework.Color(result[i].R * 4 / 5, result[i].G * 4 / 5, result[i].B * 4 / 5, 255);
                return result;
            }
            var sparseWinter = (Microsoft.Xna.Framework.Color[])vWinter.Clone();
            for (int y = 1; y < TH; y++)
                for (int x = 16; x < 32; x++)
                    sparseWinter[y * TW + x] = Microsoft.Xna.Framework.Color.Transparent; // only one row of tile 1 shows anything in winter
            KeptPixels? handPainted = KeptPixels.Find(T(Shade(rFall), vFall), T(Shade(Recolour(sparseWinter, 70)), sparseWinter), new[] { T(Shade(Recolour(vSpring, 40)), vSpring), T(Shade(Recolour(vSummer, 50)), vSummer) }, mapTiles: true);
            Check($"redrawn: a recolour painted by hand (its own shading in every season) isn't mistaken for redrawn art, even where the other season's tile is nearly empty (kept {handPainted?.Count ?? 0})", handPainted is null);

            Check($"redrawn: the game's own art and any recolour of it score 0 (got {KeptPixels.GetRedrawnShare(T(vFall, vFall), 0, 0, new KeptPixels.TileScratch(), out _):0.00} and {KeptPixels.GetRedrawnShare(T(rFall, vFall), 0, 0, new KeptPixels.TileScratch(), out _):0.00}), a redrawn tile scores high (got {KeptPixels.GetRedrawnShare(T(redrawnFall, vFall), 16, 0, new KeptPixels.TileScratch(), out _):0.00})",
                KeptPixels.GetRedrawnShare(T(vFall, vFall), 0, 0, new KeptPixels.TileScratch(), out _) == 0f
                && KeptPixels.GetRedrawnShare(T(rFall, vFall), 0, 0, new KeptPixels.TileScratch(), out _) == 0f
                && KeptPixels.GetRedrawnShare(T(redrawnFall, vFall), 16, 0, new KeptPixels.TileScratch(), out _) >= 0.5f);

            // snow another mod adds over the game's own building in winter (like Elle's) still melts with the season
            var eVanilla = Stripes(TW, TH, Rgb(150, 100, 70), Rgb(120, 80, 60), Rgb(90, 60, 40)); // the same building in every season
            var eSnowy = (Microsoft.Xna.Framework.Color[])eVanilla.Clone();
            for (int y = 0; y < 10; y++)
                for (int x = 0; x < TW; x++)
                    eSnowy[y * TW + x] = Rgb(250, 250, 255);
            Check("redrawn: snow another mod adds over the game's own building in winter still melts with the season", KeptPixels.Find(T(eSnowy, eVanilla), T(eVanilla, eVanilla), new[] { T(eVanilla, eVanilla), T(eVanilla, eVanilla) }, mapTiles: true) is null);

            // a redrawn building (3x3 tiles, no recolour) with a flat snowy tile in the middle that matches the game's own winter
            // art; beside it, a tree from the game's art with empty space around it
            const int BW = 80;
            const int BH = 48;
            static SeasonArt B(Microsoft.Xna.Framework.Color[] pixels, Microsoft.Xna.Framework.Color[] vanilla) => new(pixels, BW, BH, vanilla, BW, BH);
            static Microsoft.Xna.Framework.Color[] Scene(Microsoft.Xna.Framework.Color[] building, Microsoft.Xna.Framework.Color[] tree)
            {
                var pixels = new Microsoft.Xna.Framework.Color[BW * BH]; // empty except the building (left 3x3 tiles) and the tree (tile 3,1)
                for (int y = 0; y < BH; y++)
                {
                    for (int x = 0; x < BW; x++)
                    {
                        if (x < 48)
                            pixels[y * BW + x] = building[y * BW + x];
                        else if (x >= 48 && x < 64 && y >= 16 && y < 32)
                            pixels[y * BW + x] = tree[y * BW + x];
                    }
                }
                return pixels;
            }
            var flatSnow = new Microsoft.Xna.Framework.Color[BW * BH];
            Array.Fill(flatSnow, Rgb(245, 248, 255));
            var bVanillaWinter = Scene(flatSnow, Stripes(BW, BH, Rgb(90, 70, 60), Rgb(230, 235, 245), Rgb(60, 50, 40)));
            var bFall = Scene(Stripes(BW, BH, Rgb(200, 120, 40), Rgb(170, 90, 30), Rgb(120, 60, 20)), Stripes(BW, BH, Rgb(220, 120, 30), Rgb(190, 80, 20), Rgb(90, 60, 40)));
            var bSpring = Scene(Stripes(BW, BH, Rgb(80, 160, 60), Rgb(60, 130, 50), Rgb(40, 90, 30)), Stripes(BW, BH, Rgb(90, 170, 60), Rgb(70, 140, 50), Rgb(90, 60, 40)));
            var bSummer = Scene(Stripes(BW, BH, Rgb(70, 150, 40), Rgb(50, 120, 30), Rgb(30, 80, 20)), Stripes(BW, BH, Rgb(80, 160, 40), Rgb(60, 130, 30), Rgb(90, 60, 40)));
            var bWinter = (Microsoft.Xna.Framework.Color[])bVanillaWinter.Clone();
            for (int ty = 0; ty < 3; ty++)
                for (int tx = 0; tx < 3; tx++)
                    if (tx != 1 || ty != 1)
                        Redraw(bWinter, BW, tx * 16, ty * 16);
            SeasonArt[] bRest = { B(bSpring, bSpring), B(bSummer, bSummer) };
            KeptPixels? wayBack = KeptPixels.Find(B(bWinter, bVanillaWinter), B(bFall, bFall), bRest, mapTiles: true);
            bool wholeBuilding = wayBack != null && wayBack.Count == 9 * 256;
            for (int ty = 0; ty < 3 && wayBack != null; ty++)
                for (int tx = 0; tx < 5; tx++)
                    wholeBuilding &= wayBack.GetTileShare(tx * 16, ty * 16, bWinter) == (tx < 3 ? 1f : 0f);
            Check($"redrawn: a redrawn building is kept whole, with the snowy tile in it that matches the game's art, while the game's tree beside it still changes (kept {wayBack?.Count})", wholeBuilding);
            KeptPixels? oldRule = KeptPixels.Find(B(bWinter, bVanillaWinter), B(bFall, bFall), bRest);
            Check("redrawn: (the 1.0.2 rule left that snowy tile out, so the game's own fall roof showed through it)", oldRule != null && oldRule.GetTileShare(16, 16, bWinter) == 0f);

            // a retexture for this season only (like Elle's Town Buildings) over another mod that changes the other season too
            // (like Elle's Seasonal Vanilla Buildings' snowier winter town): the other season's tiles are the game's building with
            // more snow, so they mustn't show through the redrawn one, not even where they're all snow
            var gBuilding = Stripes(TW, TH, Rgb(150, 100, 70), Rgb(120, 80, 60), Rgb(90, 60, 40)); // the game's building, alike in every season
            var gSnow = Rgb(245, 248, 255);
            var gWinter = (Microsoft.Xna.Framework.Color[])gBuilding.Clone();
            for (int y = 0; y < 6; y++)
                for (int x = 0; x < TW; x++)
                    gWinter[y * TW + x] = gSnow; // the game's own snowy roof
            var svbWinter = (Microsoft.Xna.Framework.Color[])gWinter.Clone();
            for (int y = 0; y < TH; y++)
                for (int x = 0; x < TW; x++)
                    if ((y >= 6 && y < 10) || x >= 32)
                        svbWinter[y * TW + x] = gSnow; // the other mod's extra snow (tile 2 is all snow)
            var tbFall = (Microsoft.Xna.Framework.Color[])gBuilding.Clone();
            Redraw(tbFall, TW, 16, 0);
            Redraw(tbFall, TW, 32, 0);
            SeasonArt[] gRest = { T(gBuilding, gBuilding), T(gBuilding, gBuilding) };
            KeptPixels? overOther = KeptPixels.Find(T(tbFall, gBuilding), T(svbWinter, gWinter), gRest, mapTiles: true);
            Check($"redrawn: a building redrawn for this season only stays whole when another mod changes the other season too, even its all-snow tile (kept {overOther?.Count}; tiles {overOther?.GetTileShare(0, 0, tbFall):0.00} {overOther?.GetTileShare(16, 0, tbFall):0.00} {overOther?.GetTileShare(32, 0, tbFall):0.00})",
                overOther != null && overOther.GetTileShare(0, 0, tbFall) == 0f && overOther.GetTileShare(16, 0, tbFall) == 1f && overOther.GetTileShare(32, 0, tbFall) == 1f);

            // the same mod's art in both seasons (the game's drawing, like Seasonal Vanilla Buildings alone) still changes gradually
            var svbFall = Recolour(gBuilding, 30);
            Check("redrawn: one mod's own art in both seasons, drawn like the game's, still changes gradually", KeptPixels.Find(T(svbFall, gBuilding), T(Recolour(svbWinter, 30), gWinter), gRest, mapTiles: true) is null);

            // that retexture's own winter building, mostly snowy roof, keeps its look through the thaw instead of melting into the
            // game's spring building (its snow lies on another drawing)
            var tbWinter = (Microsoft.Xna.Framework.Color[])gWinter.Clone();
            for (int tile = 0; tile < 3; tile++)
                Redraw(tbWinter, TW, tile * 16, 0);
            for (int y = 0; y < 12; y++)
                for (int x = 0; x < TW; x++)
                    tbWinter[y * TW + x] = gSnow;
            KeptPixels? thaw = KeptPixels.Find(T(tbWinter, gWinter), T(gBuilding, gBuilding), gRest, mapTiles: true);
            Check($"redrawn: a retexture's own snowy winter building keeps its look through the thaw (kept {thaw?.Count} of {3 * 256})", thaw != null && thaw.Count == 3 * 256);

            // a building wall redrawn for winter only (tile 0,0), with the snowy edge of its roof beside it (tile 1,0) and a snowy
            // town square tile under it in the tile sheet (tile 0,1); a recolour paints the roof edge's trim and the square's
            // cobbles by hand in every season, so neither can be judged on its own: the roof edge, whose drawing carries on from the
            // wall, is kept with it, but the square isn't (with Vibrant Pastoral, the square's edges sat under Harvey's clinic and
            // SVE's fountain square kept a tile-shaped ring of snow until spring)
            {
                const int SW = 32;
                const int SH = 32;
                static SeasonArt Q(Microsoft.Xna.Framework.Color[] pixels, Microsoft.Xna.Framework.Color[] vanilla) => new(pixels, SW, SH, vanilla, SW, SH);
                static void Paint(Microsoft.Xna.Framework.Color[] pixels, int x0, int y0, int x1, int y1)
                {
                    Microsoft.Xna.Framework.Color[] palette = { Rgb(120, 70, 40), Rgb(90, 50, 30), Rgb(160, 120, 80), Rgb(60, 40, 20) };
                    for (int y = y0; y < y1; y++)
                        for (int x = x0; x < x1; x++)
                            pixels[y * SW + x] = palette[(x * 3 + y * y) % 4]; // (one drawing across tile edges)
                }
                Microsoft.Xna.Framework.Color[] Sheet(Microsoft.Xna.Framework.Color ground, bool modded, bool wallRedrawn)
                {
                    var pixels = new Microsoft.Xna.Framework.Color[SW * SH]; // tile 1,1 is empty
                    var wall = Stripes(SW, SH, Rgb(150, 100, 70), Rgb(120, 80, 60), Rgb(90, 60, 40)); // the game's wall, alike in every season
                    for (int y = 0; y < 16; y++)
                        for (int x = 0; x < SW; x++)
                            pixels[y * SW + x] = x < 20 ? wall[y * SW + x] : ground;
                    for (int y = 16; y < SH; y++)
                        for (int x = 0; x < 16; x++)
                            pixels[y * SW + x] = y < 28 ? ground : wall[y * SW + x];
                    if (wallRedrawn)
                        Paint(pixels, 0, 0, 16, 16);
                    if (modded)
                    {
                        Paint(pixels, 16, 0, 20, 16); // the roof edge's trim
                        Paint(pixels, 0, 28, 16, 32); // the square's cobbles
                    }
                    return pixels;
                }
                var squareSnow = Rgb(245, 248, 255);
                var squareGrass = Rgb(80, 160, 60);
                SeasonArt[] squareRest = { Q(Sheet(squareGrass, true, false), Sheet(squareGrass, false, false)), Q(Sheet(squareGrass, true, false), Sheet(squareGrass, false, false)) };
                var squareWinter = Sheet(squareSnow, true, true);
                KeptPixels? square = KeptPixels.Find(Q(squareWinter, Sheet(squareSnow, false, false)), Q(Sheet(squareGrass, true, false), Sheet(squareGrass, false, false)), squareRest, mapTiles: true);
                Check($"redrawn: a redrawn building's kept look carries on into the tiles its drawing carries on into, not into unrelated art under it in the tile sheet (wall {square?.GetTileShare(0, 0, squareWinter):0.00}, roof edge {square?.GetTileShare(16, 0, squareWinter):0.00}, square {square?.GetTileShare(0, 16, squareWinter):0.00})",
                    square != null && square.GetTileShare(0, 0, squareWinter) == 1f && square.GetTileShare(16, 0, squareWinter) == 1f && square.GetTileShare(0, 16, squareWinter) == 0f);
            }
        }
        // 5b2e. a new game starts in spring with no winter before it: no winter lingering in the first spring
        {
            TransitionInfo firstDays = TransitionSchedule.Get(Season.Spring, 3, 7, 7);
            TransitionInfo lateSpring = TransitionSchedule.Get(Season.Spring, 26, 7, 7);
            ModConfig plain = new(), winterOn = new() { WinterInFirstSpring = true };
            Check($"first spring: no winter lingering in year 1 (phase {firstDays.Phase}), but it does from year 2, and late spring still changes in year 1",
                firstDays.Phase == TransitionPhase.Linger
                && SeasonCalendar.NotBeforeTheStart(firstDays, 1, plain).Kind == TransitionKind.None
                && SeasonCalendar.NotBeforeTheStart(firstDays, 2, plain).Kind == firstDays.Kind
                && SeasonCalendar.NotBeforeTheStart(lateSpring, 1, plain).Kind == lateSpring.Kind && lateSpring.Kind != TransitionKind.None);
            Check("first spring: WinterInFirstSpring (off by default) keeps winter lingering in year 1",
                !plain.WinterInFirstSpring
                && SeasonCalendar.NotBeforeTheStart(firstDays, 1, winterOn).Kind == firstDays.Kind && firstDays.Kind != TransitionKind.None);
        }

        // 5b2f. paths worn into the snow: steps build them up, nights and fresh snow fade them, they survive a save, and only show
        // once a way has been walked a few times
        {
            var paths = new SnowPaths();
            for (int pass = 0; pass < 6; pass++)
                paths.StepOn("Test", 10, 10, 81, 81, SnowPaths.PersonWear);
            float here = paths.SampleOn("Test", 81, 81);
            float away = paths.SampleOn("Test", 20, 20);
            Check($"snow paths: six steps on one spot wear a path there ({here:0.0}) and nowhere else ({away:0.0})", here >= SnowPaths.ShowFrom && away == 0f);

            var white = new Microsoft.Xna.Framework.Color(253, 255, 255);
            var trodden = SnowPaths.Darken(white, 1);
            var dent = SnowPaths.Darken(white, 2);
            Check($"snow paths: trodden white snow is the light cyan of the game's own snowy paths ({trodden.R},{trodden.G},{trodden.B}), a dent a shade darker ({dent.R},{dent.G},{dent.B})",
                trodden == new Microsoft.Xna.Framework.Color(198, 243, 255) && Math.Abs(dent.R - 155) <= 1 && Math.Abs(dent.G - 232) <= 1 && dent.B == 255);

            int fresh = 0, walked = 0, walkedDents = 0, busyDents = 0, once = 0;
            for (int y = 0; y < 32; y++)
            {
                for (int x = 0; x < 32; x++)
                {
                    fresh += SnowPaths.GetShades(0f, x, y, 1u);
                    int shades = SnowPaths.GetShades(SnowPaths.ShowFrom * 4f, x, y, 1u);
                    walked += shades > 0 ? 1 : 0;
                    walkedDents += shades == 2 ? 1 : 0;
                    busyDents += SnowPaths.GetShades(SnowPaths.MaxWear, x, y, 1u) == 2 ? 1 : 0;
                    once += SnowPaths.GetShades(SnowPaths.ShowFrom * 1.05f, x, y, 1u) > 0 ? 1 : 0;
                }
            }
            Check($"snow paths: fresh snow shows nothing ({fresh}), a way walked once only a few scattered pixels ({once}/1024), a walked way is trodden all over ({walked}/1024) with few dents ({walkedDents}), the busiest way mostly a shade darker ({busyDents})",
                fresh == 0 && once is > 0 and < 300 && walked == 1024 && walkedDents < 100 && busyDents > 700);

            SnowPathData saved = paths.ToData();
            var loaded = new SnowPaths();
            loaded.FromData(saved);
            float reloaded = loaded.SampleOn("Test", 81, 81);
            Check($"snow paths: they come back from the save ({here:0.00} -> {reloaded:0.00})", Math.Abs(reloaded - here) <= 0.25f);

            for (int pass = 0; pass < 14; pass++)
                paths.StepOn("Test", 10, 10, 81, 81, SnowPaths.PersonWear); // (a busier way, so it outlasts a snowy night)
            here = paths.SampleOn("Test", 81, 81);
            paths.StartDay(freshSnow: false);
            float night = paths.SampleOn("Test", 81, 81);
            paths.StartDay(freshSnow: true);
            float snowNight = paths.SampleOn("Test", 81, 81);
            Check($"snow paths: a night fades them a little ({night / here:0.00}), a night of snowfall a lot ({snowNight / night:0.00})",
                Math.Abs(night / here - SnowPaths.NightlyKeep) < 0.01f && Math.Abs(snowNight / night - SnowPaths.NightlyKeep * SnowPaths.FreshSnowKeep) < 0.01f);

            for (int day = 0; day < 10; day++)
                paths.StartDay(freshSnow: false);
            Check("snow paths: a way nobody walks any more is gone after a few days", paths.SampleOn("Test", 81, 81) == 0f);
        }

        // 5b3c. the pattern worked out a block at a time (as each tile is built) is exactly the same as pixel by pixel
        {
            bool same = true;
            int compared = 0;
            foreach (uint seed in new uint[] { 12345u, GroundLayer.StableHash("Town"), GroundLayer.StableHash("Farm") })
            {
                foreach ((int left, int top) in new[] { (-1, -1), (159, 463), (-341, 77), (1023, -17), (2047, 1039), (-1601, -2001) })
                {
                    Span<float> block = stackalloc float[18 * 18];
                    PatchField.GetBlock(seed, left, top, 18, block);
                    for (int row = 0; row < 18; row++)
                        for (int column = 0; column < 18; column++)
                        {
                            compared++;
                            same &= block[row * 18 + column] == PatchField.Get(seed, left + column, top + row);
                        }
                }
            }
            Check($"pattern: a whole block at once is exactly the same as pixel by pixel ({compared} pixels)", same);
        }

        // 5b3b. the patch pattern built ahead of time on another thread is exactly the same as built on the spot
        {
            uint aheadSeed = GroundLayer.StableHash("AheadTest");
            PatchField.Clear();
            float[] direct = new float[9];
            for (int i = 0; i < 9; i++)
                direct[i] = PatchField.Get(aheadSeed, 3000 + i * 97, 4000 + i * 53);
            PatchField.Clear();
            PatchField.BuildAhead(aheadSeed, 3000, 4000, 3800, 4500);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (PatchField.BuildingAhead && watch.ElapsedMilliseconds < 10000)
                System.Threading.Thread.Sleep(10);
            int built = PatchField.BuiltAheadCount;
            bool same = true;
            for (int i = 0; i < 9; i++)
                same &= PatchField.Get(aheadSeed, 3000 + i * 97, 4000 + i * 53) == direct[i];
            int left = PatchField.BuiltAheadCount;
            Check($"patch pattern: built ahead on another thread ({built} chunks in {watch.ElapsedMilliseconds} ms), picked up when needed ({built - left} so far), and exactly the same as built on the spot",
                built > 0 && left < built && same);
            PatchField.Clear();
        }

        // 5b3a. paved areas: untyped tiles inside the paving (like tire tracks on a road) fade with it, while a few stone tiles on
        // their own (like the stepping stones in front of Marnie's ranch) follow the patches like the ground around them
        {
            var map = new xTile.Map("Test");
            var sheet = new xTile.Tiles.TileSheet("t", map, "Maps/spring_outdoorsTileSheet", new xTile.Dimensions.Size(10, 10), new xTile.Dimensions.Size(16, 16));
            map.AddTileSheet(sheet);
            var back = new xTile.Layers.Layer("Back", map, new xTile.Dimensions.Size(24, 12), new xTile.Dimensions.Size(16, 16));
            map.AddLayer(back);
            void Put(int x, int y, string? type)
            {
                var tile = new xTile.Tiles.StaticTile(back, sheet, xTile.Tiles.BlendMode.Alpha, 0);
                if (type != null)
                    tile.Properties["Type"] = type;
                back.Tiles[x, y] = tile;
            }
            for (int y = 0; y < 12; y++)
            {
                for (int x = 0; x < 24; x++)
                    Put(x, y, "Grass");
            }
            // a road (rows 2-4) with tire tracks (no type) at x 5-7 on row 3, and a gap of 8 untyped tiles at x 12-19 on row 2
            for (int y = 2; y <= 4; y++)
            {
                for (int x = 0; x < 24; x++)
                    Put(x, y, (y == 3 && x >= 5 && x <= 7) || (y == 2 && x >= 12 && x <= 19) ? null : "Stone");
            }
            // a line of stepping stones one tile wide, leading away from the road (x 20, rows 5-11)
            for (int y = 5; y <= 11; y++)
                Put(20, y, "Stone");
            // two stepping stones side by side (a 2x2) in the dirt
            for (int y = 7; y <= 8; y++)
            {
                for (int x = 15; x <= 16; x++)
                    Put(x, y, "Stone");
            }
            byte[] paved = SeasonTileLayer.FindPavedAreas(back);
            bool At(int x, int y) => paved[y * 24 + x] == SeasonTileLayer.PavedTile;
            bool Path(int x, int y) => paved[y * 24 + x] == SeasonTileLayer.PathTile;
            Check("paved areas: the road is paved, and so are the tire tracks inside it", At(0, 2) && At(10, 4) && At(5, 3) && At(6, 3) && At(7, 3));
            Check("paved areas: a long gap of untyped tiles in the road isn't (it's something else, not a tire track)", !At(12, 2) && !At(15, 2) && !At(19, 2));
            Check("paved areas: a few stone tiles on their own aren't (their colour follows the patches), though snow still comes to them later like a path", !At(15, 7) && !At(16, 8) && Path(15, 7) && Path(16, 8));
            Check("paved areas: the grass is neither", paved[0] == 0 && paved[10 * 24 + 10] == 0 && paved[2 * 24 + 15] == 0);
            Check("paved areas: a line of stepping stones one tile wide isn't, even where it touches the road (it's mostly the ground it lies on)", Path(20, 5) && Path(20, 8) && Path(20, 11) && At(20, 4) && At(19, 4));
        }

        // 5b3. stone paths: the paving's own colour shift fades evenly, while snow or grass on it follows the ground's patches
        {
            static Microsoft.Xna.Framework.Color[] FillTile(Microsoft.Xna.Framework.Color c)
            {
                var a = new Microsoft.Xna.Framework.Color[16 * 16];
                Array.Fill(a, c);
                return a;
            }
            Microsoft.Xna.Framework.Color paving = new(150, 140, 130, 255);
            Microsoft.Xna.Framework.Color pavingNextSeason = new(140, 130, 110, 255); // a 40-point tint
            Microsoft.Xna.Framework.Color snowOnPaving = new(235, 240, 250, 255);      // a big change
            var cur = FillTile(paving);
            var next = FillTile(pavingNextSeason);
            for (int i = 0; i < 128; i++)
                next[i] = snowOnPaving; // top half snowy next season
            next[200] = paving;        // one pixel the same in both seasons
            var outP = FillTile(Microsoft.Xna.Framework.Color.Transparent);
            int fadedP = SeasonTileLayer.FadePavingShift(next, 16, 0, 0, cur, null, 0, 0.5f, outP);
            bool tintFaded = outP[255] == new Microsoft.Xna.Framework.Color((byte)70, (byte)65, (byte)55, (byte)127);
            bool snowLeft = outP[0].A == 0;      // left to the patches (ComposeTile)
            bool sameLeft = outP[200].A == 0;
            Check($"paving: only the colour shift fades evenly; snow and unchanged pixels are left to the patches (faded {fadedP})", fadedP == 127 && tintFaded && snowLeft && sameLeft);

            bool[] keepP = new bool[256];
            keepP[255] = true;
            var outK2 = FillTile(Microsoft.Xna.Framework.Color.Transparent);
            int fadedK = SeasonTileLayer.FadePavingShift(next, 16, 0, 0, cur, keepP, 0, 0.5f, outK2);
            Check("paving: another mod's kept art isn't faded", fadedK == 126 && outK2[255].A == 0);

            // a big change of the paving itself (like a town square a recolour makes much lighter in winter) also fades evenly;
            // grass growing through it still follows the patches
            var darkFall = FillTile(new Microsoft.Xna.Framework.Color(90, 80, 80, 255));
            var beigeWinter = FillTile(new Microsoft.Xna.Framework.Color(200, 180, 150, 255));
            beigeWinter[0] = new Microsoft.Xna.Framework.Color(60, 160, 60, 255); // a grass pixel
            var outBig = FillTile(Microsoft.Xna.Framework.Color.Transparent);
            int fadedBig = SeasonTileLayer.FadePavingShift(beigeWinter, 16, 0, 0, darkFall, null, 0, 0.5f, outBig);
            Check($"paving: a big change of the paving itself fades evenly too, grass on it doesn't (faded {fadedBig})", fadedBig == 255 && outBig[0].A == 0 && outBig[5].A > 0);

            // only the colour changes that belong to the map's paving fade evenly: the ground drawn on a paved tile (like the earth
            // and pebbles of stepping stones that touch a bridge) follows the patches with the ground around it
            Microsoft.Xna.Framework.Color stoneSummer = new(120, 115, 110, 255);
            Microsoft.Xna.Framework.Color stoneFall = new(110, 100, 105, 255);
            Microsoft.Xna.Framework.Color sandSummer = new(230, 170, 60, 255);
            Microsoft.Xna.Framework.Color earthFall = new(200, 120, 70, 255);
            var edgeNow = FillTile(stoneSummer);
            var edgeNext = FillTile(stoneFall);
            for (int i = 128; i < 256; i++)
            {
                edgeNow[i] = sandSummer; // the bottom half is the ground the paving ends on
                edgeNext[i] = earthFall;
            }
            var pavingColours = new HashSet<ulong> { SeasonTileLayer.PackPair(stoneSummer, stoneFall) };
            var outEdge = FillTile(Microsoft.Xna.Framework.Color.Transparent);
            int fadedEdge = SeasonTileLayer.FadePavingShift(edgeNext, 16, 0, 0, edgeNow, null, 0, 0.5f, outEdge, pavingColours);
            var outAll = FillTile(Microsoft.Xna.Framework.Color.Transparent);
            int fadedAll = SeasonTileLayer.FadePavingShift(edgeNext, 16, 0, 0, edgeNow, null, 0, 0.5f, outAll);
            Check($"paving: only the paving's own colour changes fade evenly, the ground drawn on its tile follows the patches (faded {fadedEdge}, or {fadedAll} without the map's paving colours)",
                fadedEdge == 128 && outEdge[0].A > 0 && outEdge[200].A == 0 && fadedAll == 256);

            // which colour changes belong to the paving: those seen more on paved tiles than elsewhere on the map
            Microsoft.Xna.Framework.Color pebbleSummer = new(200, 190, 150, 255);
            Microsoft.Xna.Framework.Color pebbleFall = new(220, 180, 170, 255);
            var stoneTile = (FillTile(stoneSummer), FillTile(stoneFall), 10, 1);   // the paving, used 10 times on it and once elsewhere
            var earthTile = (FillTile(sandSummer), FillTile(earthFall), 2, 30);    // earth, on 2 paved tiles (the edge) and 30 elsewhere
            var mixedNow = FillTile(stoneSummer);
            var mixedNext = FillTile(stoneFall);
            for (int i = 128; i < 256; i++)
            {
                mixedNow[i] = sandSummer;
                mixedNext[i] = earthFall;
            }
            var mixedTile = (mixedNow, mixedNext, 3, 0);                          // the paving's edge, half paving and half earth
            var pebbleTile = (FillTile(pebbleSummer), FillTile(pebbleFall), 0, 5); // stepping stones, never on the paving
            var voted = SeasonTileLayer.VotePavingColours(new[] { stoneTile, earthTile, mixedTile, pebbleTile });
            Check($"paving: the colour changes seen more on paved tiles belong to the paving, the earth around it and stepping stones don't ({voted.Count} found)",
                voted.Count == 1 && voted.Contains(SeasonTileLayer.PackPair(stoneSummer, stoneFall)));
        }

        // 5b3b. a decoration drawn on the ground in one season only (a towel on the beach in summer) comes and goes whole on day 1
        {
            static Microsoft.Xna.Framework.Color[] FillTile(Microsoft.Xna.Framework.Color c)
            {
                var a = new Microsoft.Xna.Framework.Color[16 * 16];
                Array.Fill(a, c);
                return a;
            }
            Microsoft.Xna.Framework.Color sandSummer = new(240, 200, 110, 255);
            Microsoft.Xna.Framework.Color sandFall = new(230, 180, 140, 255);
            Microsoft.Xna.Framework.Color towelBlue = new(90, 190, 230, 255);
            Microsoft.Xna.Framework.Color grassSummer = new(120, 180, 40, 255);
            Microsoft.Xna.Framework.Color tuftSummer = new(90, 150, 30, 255);
            Microsoft.Xna.Framework.Color grassFall = new(200, 110, 50, 255);
            Microsoft.Xna.Framework.Color tuftFall = new(170, 90, 40, 255);
            Microsoft.Xna.Framework.Color ribbonRed = new(220, 40, 40, 255);

            var sand = (FillTile(sandSummer), FillTile(sandFall), 100);
            var towelNow = FillTile(sandSummer);
            for (int y = 4; y < 12; y++)
                for (int x = 4; x < 12; x++)
                    towelNow[y * 16 + x] = towelBlue; // an 8x8 towel in the middle, in summer only
            var towel = (towelNow, FillTile(sandFall), 2);
            var tuftNow = FillTile(grassSummer);
            var tuftNext = FillTile(grassFall);
            for (int i = 0; i < 16; i++)
            {
                tuftNow[i * 16 + i] = tuftSummer; // grass tufts drawn differently each season, in the ground's own colours
                tuftNext[i * 16 + (15 - i)] = tuftFall;
            }
            var tufts = (tuftNow, tuftNext, 60);
            var grass = (FillTile(grassSummer), FillTile(grassFall), 200);
            var ribbonNow = FillTile(sandSummer);
            for (int x = 0; x < 16; x++)
                ribbonNow[8 * 16 + x] = ribbonRed; // a thin line of an odd colour isn't a solid shape
            var ribbon = (ribbonNow, FillTile(sandFall), 1);

            var found = SeasonTileLayer.FindGroundDecorations(new[] { sand, towel, tufts, grass, ribbon });
            bool towelStays = found[1] != null && found[1]![5 * 16 + 5] == towelBlue && found[1]![0] == sandFall;
            Check($"decorations: a towel drawn on the sand in summer only stays whole in the other season's version, the sand around it still changes; grass tufts, plain ground and a thin line don't count (found {Array.FindAll(found, f => f != null).Length})",
                towelStays && found[0] is null && found[2] is null && found[3] is null && found[4] is null);

            // the other way round (fall's map, with summer's towel coming): the towel's pixels show the sand the other season has there
            var back = SeasonTileLayer.FindGroundDecorations(new[] { (sand.Item2, sand.Item1, 100), (towel.Item2, towel.Item1, 2), (tufts.Item2, tufts.Item1, 60), (grass.Item2, grass.Item1, 200) });
            Check("decorations: a towel the other season has shows as that season's sand until day 1",
                back[1] != null && back[1]![5 * 16 + 5] == sandSummer && back[1]![0] == sandSummer && back[0] is null && back[2] is null);
        }

        // 5b4. snow on an upper layer that the other season doesn't have (like a drift beside a tree) melts in the ground's patches
        {
            static Microsoft.Xna.Framework.Color[] FillTile(Microsoft.Xna.Framework.Color c)
            {
                var a = new Microsoft.Xna.Framework.Color[16 * 16];
                Array.Fill(a, c);
                return a;
            }
            Microsoft.Xna.Framework.Color meltSnow = new(240, 245, 255, 255);
            Microsoft.Xna.Framework.Color meltLeaves = new(200, 90, 30, 255);
            Microsoft.Xna.Framework.Color meltGrass = new(60, 150, 50, 255);
            Microsoft.Xna.Framework.Color meltClear = Microsoft.Xna.Framework.Color.Transparent;

            var meltDrift = FillTile(meltClear);
            for (int i = 0; i < 128; i++)
                meltDrift[i] = meltSnow; // a drift on the top half
            var meltGone = FillTile(meltClear);
            var meltLeafy = FillTile(meltClear);
            for (int i = 0; i < 128; i++)
                meltLeafy[i] = meltLeaves;
            bool[] keepAll = new bool[256];
            Array.Fill(keepAll, true);
            Check("melt: a drift the other season doesn't have counts as melting snow", SeasonTileLayer.TakesAwaySnow(meltGone, 16, 0, 0, meltDrift, null));
            Check("melt: leaves the other season doesn't have stay as before (the overlay can't show what's behind them)", !SeasonTileLayer.TakesAwaySnow(meltGone, 16, 0, 0, meltLeafy, null));
            Check("melt: another mod's kept art doesn't melt", !SeasonTileLayer.TakesAwaySnow(meltGone, 16, 0, 0, meltDrift, keepAll));
            Check("melt: snow the other season still has doesn't melt", !SeasonTileLayer.TakesAwaySnow(meltDrift, 16, 0, 0, meltDrift, null));

            // premultiplied blending, like the game's
            var halfRed = new Microsoft.Xna.Framework.Color((byte)100, (byte)0, (byte)0, (byte)128);
            var blue = new Microsoft.Xna.Framework.Color((byte)0, (byte)0, (byte)200, (byte)255);
            var blended = SeasonTileLayer.Over(halfRed, blue);
            Check($"melt: pixels blend like the game's alpha blending (got {blended})", SeasonTileLayer.Over(meltClear, blue) == blue && SeasonTileLayer.Over(meltSnow, blue) == meltSnow && blended.R == 100 && blended.B == 100 && blended.A == 255);

            // fully melted: the ground underneath shows where the drift was; nothing changes where there's no drift
            var meltBelow = FillTile(meltGrass);
            bool[] maskM = new bool[18 * 18];
            var outM = FillTile(meltClear);
            int shownM = SeasonTileLayer.ComposeTile(meltGone, 16, 0, 0, meltDrift, null, 0, 10, 10, 777u, SeasonTileLayer.GetThreshold(1f), true, 0f, null, maskM, false, outM, out _, out _, meltBelow);
            Check($"melt: a melted drift shows the ground underneath (shown {shownM})", shownM == 128 && outM[0] == meltGrass && outM[127] == meltGrass && outM[128].A == 0 && outM[255].A == 0);

            // without the layers underneath, the old behaviour: nothing is drawn over the drift
            var outN = FillTile(meltClear);
            SeasonTileLayer.ComposeTile(meltGone, 16, 0, 0, meltDrift, null, 0, 10, 10, 777u, SeasonTileLayer.GetThreshold(1f), true, 0f, null, maskM, false, outN, out _, out _);
            Check("melt: without the layers underneath nothing covers the drift", outN[0].A == 0);

            // half way: the drift melts in the same patches as everything else (no square edge), on a tile a patch edge crosses
            var outH = FillTile(meltClear);
            var outGround = FillTile(meltClear);
            float meltHalf = SeasonTileLayer.GetThreshold(0.5f);
            bool[] maskG = new bool[18 * 18];
            var springGround = FillTile(meltGrass);
            var winterGround = FillTile(meltSnow);
            int edgeX = 10;
            for (int tx = 0; tx < 200; tx++)
            {
                SeasonTileLayer.ComposeTile(springGround, 16, 0, 0, winterGround, null, 0, tx, 10, 777u, meltHalf, true, 0f, null, maskG, false, outGround, out _, out _);
                int top = 0;
                for (int i = 0; i < 128; i++)
                    top += outGround[i].A > 0 ? 1 : 0;
                if (top > 16 && top < 112)
                {
                    edgeX = tx;
                    break;
                }
            }
            SeasonTileLayer.ComposeTile(meltGone, 16, 0, 0, meltDrift, null, 0, edgeX, 10, 777u, meltHalf, true, 0f, null, maskM, false, outH, out _, out _, meltBelow);
            SeasonTileLayer.ComposeTile(springGround, 16, 0, 0, winterGround, null, 0, edgeX, 10, 777u, meltHalf, true, 0f, null, maskG, false, outGround, out _, out _);
            bool samePatches = true;
            int melted = 0;
            for (int i = 0; i < 128; i++)
            {
                samePatches &= (outH[i].A > 0) == (outGround[i].A > 0);
                if (outH[i].A > 0)
                    melted++;
            }
            Check($"melt: part way, the drift melts in the ground's own patches ({melted} of 128 pixels)", samePatches && melted > 0 && melted < 128);

            // a pixel that's only fainter in the other season is drawn over what's underneath, not over the snow
            var faint = FillTile(meltClear);
            faint[0] = halfRed;
            var outF = FillTile(meltClear);
            SeasonTileLayer.ComposeTile(faint, 16, 0, 0, meltDrift, null, 0, 10, 10, 777u, SeasonTileLayer.GetThreshold(1f), true, 0f, null, maskM, false, outF, out _, out _, meltBelow);
            Check($"melt: a fainter pixel is blended over the ground underneath (got {outF[0]})", outF[0] == SeasonTileLayer.Over(halfRed, meltGrass) && outF[0].A == 255);
        }

        // 5c. modded areas: climates that never rain or snow, and building textures that already look snowy
        {
            static System.Collections.Generic.List<StardewValley.GameData.LocationContexts.WeatherCondition> Weathers(params string[] ids)
            {
                System.Collections.Generic.List<StardewValley.GameData.LocationContexts.WeatherCondition> list = new();
                foreach (string id in ids)
                    list.Add(new StardewValley.GameData.LocationContexts.WeatherCondition { Id = id, Weather = id });
                return list;
            }
            Check("climate: no weather list, or only sun (like the Desert), never rains or snows", SeasonLock.IsDryClimate(null) && SeasonLock.IsDryClimate(Weathers()) && SeasonLock.IsDryClimate(Weathers("Sun")) && SeasonLock.IsDryClimate(Weathers("sunny", "Festival", "Wedding")));
            Check("climate: anything with rain, storms, snow, wind or Green Rain isn't dry", !SeasonLock.IsDryClimate(Weathers("Sun", "Rain")) && !SeasonLock.IsDryClimate(Weathers("Snow")) && !SeasonLock.IsDryClimate(Weathers("Storm")) && !SeasonLock.IsDryClimate(Weathers("Wind")) && !SeasonLock.IsDryClimate(Weathers("GreenRain")));
            Check("climate: another mod's custom weather might be rain or snow, so it isn't dry", !SeasonLock.IsDryClimate(Weathers("Sun", "SomeMod_Blizzard")));

            Microsoft.Xna.Framework.Color[] roofPixels = new Microsoft.Xna.Framework.Color[10];
            bool[] roofArea = new bool[10];
            for (int i = 0; i < 10; i++)
            {
                roofArea[i] = i < 8;
                roofPixels[i] = new Microsoft.Xna.Framework.Color(180, 60, 50, 255); // red roof
            }
            float red = RoofSnow.GetSnowyShare(roofPixels, roofArea);
            for (int i = 0; i < 4; i++)
                roofPixels[i] = i % 2 == 0 ? new Microsoft.Xna.Framework.Color(255, 255, 255, 255) : new Microsoft.Xna.Framework.Color(186, 207, 239, 255); // snow and its light shade
            float half = RoofSnow.GetSnowyShare(roofPixels, roofArea);
            roofPixels[4] = new Microsoft.Xna.Framework.Color(180, 186, 200, 200); // premultiplied pale blue-white at 78% alpha
            float halfPlus = RoofSnow.GetSnowyShare(roofPixels, roofArea);
            roofPixels[5] = new Microsoft.Xna.Framework.Color(240, 220, 160, 255); // warm cream isn't snow
            Check($"roof snow: a red roof isn't snowy, half snow is half, premultiplied pale pixels count, cream doesn't (got {red:0.00}, {half:0.00}, {halfPlus:0.000}, {RoofSnow.GetSnowyShare(roofPixels, roofArea):0.000})", red == 0f && Near(half, 0.5f) && Near(halfPlus, 5f / 8f) && Near(RoofSnow.GetSnowyShare(roofPixels, roofArea), 5f / 8f));
        }

        // 6. blend share (trees, buildings, map): rises through the whole window, across the season change
        Check("blend share fall 22 = 1/11", Near(TransitionSchedule.GetBlendShare(TransitionSchedule.Get(Season.Fall, 22, 7, 3), 7, 3), 1f / 11f));
        Check("blend share fall 28 = 7/11", Near(TransitionSchedule.GetBlendShare(fall28, 7, 3), 7f / 11f));
        Check("blend share winter 1 = 8/11 (no jump back)", Near(TransitionSchedule.GetBlendShare(winter1, 7, 3), 8f / 11f));
        Check("blend share winter 3 = 10/11", Near(TransitionSchedule.GetBlendShare(TransitionSchedule.Get(Season.Winter, 3, 7, 3), 7, 3), 10f / 11f));
        Check("blend share mid-season = 0", TransitionSchedule.GetBlendShare(TransitionSchedule.Get(Season.Winter, 10, 7, 3), 7, 3) == 0f);
        Check("blend share without ramp: day 1 = 1/4", Near(TransitionSchedule.GetBlendShare(TransitionSchedule.Get(Season.Winter, 1, 0, 3), 0, 3), 0.25f));
        Check("blend share without linger: day 28 = 7/8", Near(TransitionSchedule.GetBlendShare(TransitionSchedule.Get(Season.Fall, 28, 7, 0), 7, 0), 7f / 8f));

        // 7. tree and building blending: smooth, clumpy, and the right amount
        Check("tree presence: none at share 0, all at share 1", TextureBlender.GetNextPresence(9u, 3, 4, 0f) == 0f && TextureBlender.GetNextPresence(9u, 3, 4, 1f) == 1f);
        foreach (float share in new[] { 0.2f, 0.5f, 0.8f })
        {
            float total = 0f;
            int count = 0;
            int partial = 0;
            for (int y = 0; y < 120; y++)
            {
                for (int x = 0; x < 120; x++)
                {
                    float presence = TextureBlender.GetNextPresence(77u, x, y, share);
                    total += presence;
                    count++;
                    if (presence > 0.05f && presence < 0.95f)
                        partial++;
                }
            }
            float average = total / count;
            Check($"tree presence averages about the share at {share:0.0} (got {average:0.000}, {partial * 100 / count}% mid-fade)", MathF.Abs(average - share) < 0.06f && partial < count / 2);
        }
        int jumps = 0;
        for (int y = 0; y < 100; y++)
        {
            for (int x = 1; x < 100; x++)
            {
                if (MathF.Abs(TextureBlender.GetNextPresence(5u, x, y, 0.5f) - TextureBlender.GetNextPresence(5u, x - 1, y, 0.5f)) > 0.5f)
                    jumps++;
            }
        }
        Check($"tree presence changes in clumps, not speckles ({jumps} hard jumps in 9900 neighbours)", jumps < 400);

        // 7b. roof snow: when, where, and how it builds up
        {
            float Snow(Season season, int day, ModConfig c) => TextureBlender.GetRoofSnow(TransitionSchedule.Get(season, day, c.RampDays, c.LingerDays), season, c);
            Check("roof snow: none in mid fall", Snow(Season.Fall, 21, config) == 0f);
            Check("roof snow: settles through late fall (1/11 on day 22, 7/11 on day 28)", Near(Snow(Season.Fall, 22, config), 1f / 11f) && Near(Snow(Season.Fall, 28, config), 7f / 11f));
            Check("roof snow: keeps building in early winter (8/11 on day 1) and covers the roofs all winter", Near(Snow(Season.Winter, 1, config), 8f / 11f) && Snow(Season.Winter, 10, config) == 1f && Snow(Season.Winter, 21, config) == 1f);
            Check("roof snow: melts through late winter and early spring (10/11 on winter 22, 3/11 on spring 1, gone by spring 4)", Near(Snow(Season.Winter, 22, config), 10f / 11f) && Near(Snow(Season.Spring, 1, config), 3f / 11f) && Snow(Season.Spring, 4, config) == 0f);
            Check("roof snow: none in spring, summer or early fall", Snow(Season.Spring, 12, config) == 0f && Snow(Season.Summer, 28, config) == 0f && Snow(Season.Fall, 2, config) == 0f);

            // a 4x4 sprite: the top two rows are roof in the mask (one marked snowy already), the rest wall
            Microsoft.Xna.Framework.Color brick = new(170, 60, 40, 255);
            Microsoft.Xna.Framework.Color wall = new(200, 160, 100, 255);
            Microsoft.Xna.Framework.Color[] sprite = new Microsoft.Xna.Framework.Color[16];
            Microsoft.Xna.Framework.Color[] mask = new Microsoft.Xna.Framework.Color[16];
            for (int i = 0; i < 16; i++)
            {
                sprite[i] = i < 8 ? brick : wall;
                mask[i] = i < 8 ? Microsoft.Xna.Framework.Color.Lime : Microsoft.Xna.Framework.Color.Blue;
            }
            mask[3] = RoofSnow.SnowyRoofMaskColor;
            bool[] roof = RoofSnow.FindRoof(sprite, 4, 4, mask, Microsoft.Xna.Framework.Rectangle.Empty, 1u, 0.9f, out int mismatchedFrames);
            Check("roof snow: a mask that fits its building is trusted", mismatchedFrames == 0);
            bool roofRight = true;
            for (int i = 0; i < 16; i++)
                roofRight &= roof[i] == (i < 8);
            Check("roof snow: the paint mask's lime pixels (and ones already marked snowy) are the roof, walls aren't", roofRight);

            Microsoft.Xna.Framework.Color[] covered = (Microsoft.Xna.Framework.Color[])sprite.Clone();
            int changedAll = RoofSnow.Apply(covered, 4, roof, 1u, 1f);
            bool wallsKept = true;
            for (int i = 8; i < 16; i++)
                wallsKept &= covered[i] == wall;
            bool roofWhite = true;
            for (int i = 0; i < 8; i++)
                roofWhite &= covered[i].B > covered[i].R && covered[i].B >= 140;
            Check("roof snow: a fully covered roof turns snow-coloured and the walls don't change", changedAll == 8 && wallsKept && roofWhite);
            Check("roof snow: nothing changes when there's no snow", RoofSnow.Apply((Microsoft.Xna.Framework.Color[])sprite.Clone(), 4, roof, 1u, 0f) == 0);

            // no mask: a cap a few pixels deep along the top of the building, nothing below it
            Microsoft.Xna.Framework.Color[] tall = new Microsoft.Xna.Framework.Color[3 * 12];
            for (int i = 0; i < tall.Length; i++)
                tall[i] = i >= 3 * 2 ? brick : Microsoft.Xna.Framework.Color.Transparent; // building starts at row 2
            bool[] cap = RoofSnow.FindRoof(tall, 3, 12, null, Microsoft.Xna.Framework.Rectangle.Empty, 1u, 0.9f, out _);
            bool capRight = true;
            for (int x = 0; x < 3; x++)
            {
                int depth = 0;
                for (int y = 0; y < 12; y++)
                {
                    if (cap[y * 3 + x])
                    {
                        capRight &= y >= 2;
                        depth++;
                    }
                }
                capRight &= depth >= 3 && depth <= 6;
            }
            Check("roof snow: buildings without a mask get a 3-6 pixel cap along their top", capRight);

            // a mask made for a different-looking building (its roof mostly over empty pixels here) isn't trusted: cap instead
            Microsoft.Xna.Framework.Color[] wrongMask = new Microsoft.Xna.Framework.Color[3 * 12];
            for (int i = 0; i < wrongMask.Length; i++)
                wrongMask[i] = i < 3 * 4 ? Microsoft.Xna.Framework.Color.Lime : Microsoft.Xna.Framework.Color.Transparent; // roof in rows 0-3, but the building starts at row 2
            bool[] fallback = RoofSnow.FindRoof(tall, 3, 12, wrongMask, Microsoft.Xna.Framework.Rectangle.Empty, 1u, 0.9f, out int wrongFrames);
            bool fallbackIsCap = wrongFrames == 1;
            for (int i = 0; i < fallback.Length; i++)
                fallbackIsCap &= fallback[i] == cap[i];
            Check("roof snow: a mask that doesn't fit the building (changed by another mod) falls back to a snow cap", fallbackIsCap);

            // snow builds up: every pixel snowy at 40% is still snowy at 70%
            bool buildsUp = true;
            int at40 = 0, at70 = 0;
            for (int y = 0; y < 60; y++)
            {
                for (int x = 0; x < 60; x++)
                {
                    float low = TextureBlender.GetNextPresence(42u, x, y, 0.4f);
                    float high = TextureBlender.GetNextPresence(42u, x, y, 0.7f);
                    buildsUp &= high >= low;
                    if (low >= 0.5f)
                        at40++;
                    if (high >= 0.5f)
                        at70++;
                }
            }
            Check($"roof snow: builds up in the same clumps day after day ({at40} -> {at70} of 3600 pixels)", buildsUp && at70 > at40);

            // painted buildings: snowy roof pixels are taken out of the paint mask so the game doesn't tint the snow
            Microsoft.Xna.Framework.Color[] paintMask = new Microsoft.Xna.Framework.Color[16];
            for (int i = 0; i < 16; i++)
                paintMask[i] = i < 8 ? Microsoft.Xna.Framework.Color.Lime : Microsoft.Xna.Framework.Color.Blue;
            int marked = RoofSnow.MarkSnowyRoof(paintMask, 4, roof, 1u, 1f);
            bool noLime = true;
            for (int i = 0; i < 8; i++)
                noLime &= paintMask[i] != Microsoft.Xna.Framework.Color.Lime && RoofSnow.IsRoof(paintMask[i]);
            bool wallsPaintable = true;
            for (int i = 8; i < 16; i++)
                wallsPaintable &= paintMask[i] == Microsoft.Xna.Framework.Color.Blue;
            Check("roof snow: the snowy roof leaves the paint mask's lime (so paint can't tint it) but walls stay paintable", marked == 8 && noLime && wallsPaintable);
        }

        // 9. 1.1.2: leaves and petals follow the trees, particles in the weather's light, subtle tile differences
        {
            static Microsoft.Xna.Framework.Color C(int r, int g, int b, int a = 255) => new(r, g, b, a);

            // spreading a tree's leaves around it
            const int w = 41, h = 41;
            float[] cover = new float[w * h];
            GroundLayer.AddAround(cover, w, h, new Microsoft.Xna.Framework.Vector2(20, 20), 1f);
            float At(int x, int y) => cover[y * w + x];
            int reach = GroundLayer.TreeReach;
            float near1 = 1f - 1f / (reach + 1f);
            Check("tree cover: full under the tree", Near(At(20, 20), 1f));
            Check("tree cover: thins out with the distance", Near(At(21, 20), near1 * near1) && At(20 + reach, 20) > 0f && At(20 + reach, 20) < At(21, 20));
            Check("tree cover: nothing past the reach", At(20 + reach + 1, 20) == 0f && At(20 + reach, 20 + reach) == 0f);
            Check("tree cover: the same in every direction", Near(At(17, 20), At(23, 20)) && Near(At(20, 17), At(20, 23)) && Near(At(17, 20), At(20, 23)));
            float[] corner = new float[9];
            GroundLayer.AddAround(corner, 3, 3, new Microsoft.Xna.Framework.Vector2(0, 0), 0.5f);
            Check("tree cover: a tree at the map edge is cut off there, not an error", Near(corner[0], 0.5f) && corner[8] > 0f && corner[8] < 0.5f);
            Check("tree cover: a few leaves still blow everywhere", GroundLayer.WindblownShare > 0f && GroundLayer.WindblownShare < 0.5f);

            // how wooded the screen is
            float[] shares = { 0.2f, 1f, 1f, 0.4f };
            byte[] flags = { GroundLayer.LyingFlag, 0, 0, GroundLayer.LyingFlag };
            Check("tree share: only the open ground on screen counts (not water or cliffs)", Near(GroundLayer.GetAverageCover(shares, flags, 2, 0, 0, 1, 1), 0.3f));
            Check("tree share: with no open ground on screen, every tile counts", Near(GroundLayer.GetAverageCover(shares, new byte[4], 2, 0, 0, 1, 1), 0.65f));
            Check("tree share: an empty area counts as wooded (no change)", Near(GroundLayer.GetAverageCover(shares, flags, 2, 1, 1, 0, 0), 1f));

            // finding trees drawn into the map: deep leaf greens, not grass, water or tree trunks
            static Microsoft.Xna.Framework.Color[] Sheet(Microsoft.Xna.Framework.Color first, int firstCount, Microsoft.Xna.Framework.Color rest, int restCount)
            {
                var px = new Microsoft.Xna.Framework.Color[16 * 16];
                for (int i = 0; i < px.Length; i++)
                    px[i] = i < firstCount ? first : i < firstCount + restCount ? rest : Microsoft.Xna.Framework.Color.Transparent;
                return px;
            }
            static bool Leafy(Microsoft.Xna.Framework.Color[] px) => GroundLayer.IsLeafyTile(px, 16, 16, 0, 0, 16, 16);
            Microsoft.Xna.Framework.Color canopy = C(24, 163, 99), darkCanopy = C(17, 80, 55), pine = C(23, 114, 0), grass = C(159, 203, 2), darkGrass = C(80, 122, 52), water = C(60, 140, 200), trunk = C(110, 80, 19);
            Check("leafy tiles: tree tops in the game's greens", Leafy(Sheet(canopy, 256, canopy, 0)) && Leafy(Sheet(darkCanopy, 256, canopy, 0)) && Leafy(Sheet(pine, 256, canopy, 0)));
            Check("leafy tiles: not grass (a yellower green), even dark grass", !Leafy(Sheet(grass, 256, grass, 0)) && !Leafy(Sheet(darkGrass, 256, grass, 0)));
            Check("leafy tiles: not water or tree trunks", !Leafy(Sheet(water, 256, water, 0)) && !Leafy(Sheet(trunk, 256, trunk, 0)));
            Check("leafy tiles: half leaves is enough, less isn't", Leafy(Sheet(canopy, 128, trunk, 128)) && !Leafy(Sheet(canopy, 100, trunk, 156)));
            Check("leafy tiles: a few stray pixels aren't a tree", !Leafy(Sheet(canopy, 32, canopy, 0)) && Leafy(Sheet(canopy, 64, canopy, 0)));
            Check("leafy tiles: premultiplied see-through leaves count, faint ones don't", Leafy(Sheet(C(24 * 200 / 255, 163 * 200 / 255, 99 * 200 / 255, 200), 256, canopy, 0)) && !Leafy(Sheet(C(9, 64, 39, 100), 256, canopy, 0)));
            Check("leafy tiles: a tile outside the image is skipped", !GroundLayer.IsLeafyTile(Sheet(canopy, 256, canopy, 0), 16, 16, 8, 0, 16, 16) && !GroundLayer.IsLeafyTile(new Microsoft.Xna.Framework.Color[4], 16, 16, 0, 0, 16, 16));

            // falling leaves and petals: fewer where there are few trees, snow unchanged
            ParticleTargets wooded = ParticleLayer.ComputeTargets(summer1, config, sun, 1f);
            ParticleTargets beach = ParticleLayer.ComputeTargets(summer1, config, sun, 0.5f);
            Check($"falling petals: half as many where the screen is half as wooded (got {wooded.Petals} -> {beach.Petals})", wooded.Petals == 30 && beach.Petals == 15);
            ParticleTargets lastLeaves = ParticleLayer.ComputeTargets(winter1, config, sun, 0.2f);
            Check($"falling leaves: scaled by the trees on screen (got {lastLeaves.Leaves})", lastLeaves.Leaves == 6);
            ParticleTargets flurries = ParticleLayer.ComputeTargets(fall28, config, sun, 0.15f);
            Check($"falling snow: not scaled by the trees (got {flurries.Snow})", flurries.Snow == 150);
            Check("falling particles: a tree share above 1 or below 0 is clamped", ParticleLayer.ComputeTargets(summer1, config, sun, 3f).Petals == 30 && ParticleLayer.ComputeTargets(summer1, config, sun, -1f).Petals == 0);

            // the whole-tile shortcut isn't used when only some pixels differ by a shade (they'd show as a hard tile edge)
            var other = new Microsoft.Xna.Framework.Color[32 * 16];
            var now = new Microsoft.Xna.Framework.Color[32 * 16];
            for (int i = 0; i < other.Length; i++)
                other[i] = now[i] = C(120, 90, 60);
            Check("subtle differences: identical tiles have none", !SeasonTileLayer.HasSubtleDifferences(other, 32, 0, 0, now));
            now[5 * 32 + 3] = C(126, 96, 66); // 18 points off in total: looks the same
            Check("subtle differences: one pixel a shade off is found", SeasonTileLayer.HasSubtleDifferences(other, 32, 0, 0, now));
            Check("subtle differences: only the tile asked about is checked", !SeasonTileLayer.HasSubtleDifferences(other, 32, 16, 0, now));
            now[5 * 32 + 3] = C(200, 40, 60); // a real change, not a shade
            Check("subtle differences: a real change isn't subtle", !SeasonTileLayer.HasSubtleDifferences(other, 32, 0, 0, now));
            Check("subtle differences: a current image that's too small is skipped", !SeasonTileLayer.HasSubtleDifferences(other, 32, 0, 0, new Microsoft.Xna.Framework.Color[16]));
        }

        // 10. 1.1.2: less snow in winter (LessSnowyWinter, WinterSnowCover)
        {
            ModConfig patchy = new() { LessSnowyWinter = true, WinterSnowCover = 0.7f };
            VanillaWeather snowDay = new(raining: false, snowing: true, greenRain: false, debrisType: VanillaWeather.NoDebris, ignoresDebris: false);
            TransitionInfo midWinter = TransitionSchedule.Get(Season.Winter, 10, 7, 3);
            SeasonTileTarget normal = SeasonTileLayer.ComputeTarget(midWinter, config, sun);
            SeasonTileTarget bare = SeasonTileLayer.ComputeTarget(midWinter, patchy, sun);
            Check("snow cover: 'Less snowy winter' is off by default (70% when turned on), and then the middle of winter is left alone", !normal.Active && !config.LessSnowyWinter && config.WinterSnowCover == 0.7f);
            Check("snow cover: with 'Less snowy winter' off, the snow cover % does nothing", !SeasonTileLayer.ComputeTarget(midWinter, new ModConfig { LessSnowyWinter = false, WinterSnowCover = 0.3f }, sun).Active
                && SeasonTileLayer.GetWinterBareShare(new ModConfig { LessSnowyWinter = false, WinterSnowCover = 0f }, sun) == 0f);
            Check($"snow cover: 70% shows bare late-fall ground on 30% of the ground in midwinter, ground only (got {bare.OverlaySeason}, bare {bare.BareShare:0.00}, ground only {bare.GroundOnly})",
                bare.Active && bare.OverlaySeason == Season.Fall && bare.GroundOnly && Near(bare.BareShare, 0.3f) && Near(bare.OverlayShare, 0f));
            Check("snow cover: fresh snow covers half the bare ground on a snow day", Near(SeasonTileLayer.ComputeTarget(midWinter, patchy, snowDay).BareShare, 0.15f));
            Check("snow cover: other seasons are left alone", !SeasonTileLayer.ComputeTarget(TransitionSchedule.Get(Season.Summer, 10, 7, 3), patchy, sun).Active);

            SeasonTileTarget lateFall = SeasonTileLayer.ComputeTarget(TransitionSchedule.Get(Season.Fall, 28, 7, 3), patchy, sun);
            SeasonTileTarget earlyWinter = SeasonTileLayer.ComputeTarget(TransitionSchedule.Get(Season.Winter, 2, 7, 3), patchy, sun);
            SeasonTileTarget thaw = SeasonTileLayer.ComputeTarget(TransitionSchedule.Get(Season.Winter, 26, 7, 3), patchy, sun);
            SeasonTileTarget earlySpring = SeasonTileLayer.ComputeTarget(TransitionSchedule.Get(Season.Spring, 2, 7, 3), patchy, sun);
            SeasonTileTarget lateSummer = SeasonTileLayer.ComputeTarget(TransitionSchedule.Get(Season.Summer, 26, 7, 3), patchy, sun);
            Check("snow cover: the same bare patches through late fall, winter, the thaw and early spring (on every layer group's ground)",
                Near(lateFall.BareShare, 0.3f) && Near(earlyWinter.BareShare, 0.3f) && Near(thaw.BareShare, 0.3f) && Near(earlySpring.BareShare, 0.3f)
                && !lateFall.GroundOnly && !earlyWinter.GroundOnly && !thaw.GroundOnly && !earlySpring.GroundOnly);
            Check("snow cover: transitions without snow don't get bare patches", lateSummer.Active && lateSummer.BareShare == 0f);
            Check("snow cover: with transitions off (strength 0) the winter patches still show, but nothing else",
                SeasonTileLayer.ComputeTarget(TransitionSchedule.Get(Season.Winter, 2, 7, 3), new ModConfig { LessSnowyWinter = true, WinterSnowCover = 0.7f, Strength = 0f }, sun).GroundOnly
                && !SeasonTileLayer.ComputeTarget(TransitionSchedule.Get(Season.Fall, 28, 7, 3), new ModConfig { LessSnowyWinter = true, WinterSnowCover = 0.7f, Strength = 0f }, sun).Active);
            Check("snow cover: the console text mentions the bare ground", SeasonTileLayer.Describe(bare).Contains("bare ground") && SeasonTileLayer.Describe(lateFall).Contains("clear of snow"));

            ModConfig odd = new() { WinterSnowCover = 5f };
            ModConfig nan = new() { WinterSnowCover = float.NaN };
            ModConfig negative = new() { WinterSnowCover = -1f };
            Check("snow cover: out-of-range values are clamped (5 -> 100%, NaN -> 70%, -1 -> 0%)", odd.Clamp() && odd.WinterSnowCover == 1f && nan.Clamp() && nan.WinterSnowCover == 0.7f && negative.Clamp() && negative.WinterSnowCover == 0f);
            Check("snow cover: no snow at all (0%) leaves the whole ground bare", Near(SeasonTileLayer.GetWinterBareShare(new ModConfig { LessSnowyWinter = true, WinterSnowCover = 0f }, sun), 1f));

            // the bare ground fades from orange autumn ground to dry winter grass over the first days of winter (and only then)
            SeasonTileTarget firstDay = SeasonTileLayer.ComputeTarget(TransitionSchedule.Get(Season.Winter, 1, 7, 3), patchy, sun);
            Check($"dry grass: fades in over the first four days of winter (day 1 {firstDay.DryGrass:0.00}, day 2 {earlyWinter.DryGrass:0.00}, day 10 {bare.DryGrass:0.00})",
                Near(firstDay.DryGrass, 0.25f) && Near(earlyWinter.DryGrass, 0.5f) && Near(bare.DryGrass, 1f));
            Check("dry grass: not in late fall or early spring, only on the bare patches spring hasn't reached in the thaw, and not when turned off or in a normal winter",
                lateFall.DryGrass == 0f && thaw.DryGrass == 1f && thaw.DryGrassBareOnly && !bare.DryGrassBareOnly && earlySpring.DryGrass == 0f
                && SeasonTileLayer.ComputeTarget(midWinter, new ModConfig { LessSnowyWinter = true, BareGround = ModConfig.AutumnGround }, sun).DryGrass == 0f
                && SeasonTileLayer.ComputeTarget(TransitionSchedule.Get(Season.Winter, 2, 7, 3), config, sun).DryGrass == 0f);
            var autumnOrange = new Microsoft.Xna.Framework.Color(227, 138, 43, 255);
            var dried = SeasonTileLayer.ToDryGrass(autumnOrange, 1f);
            var halfDried = SeasonTileLayer.ToDryGrass(autumnOrange, 0.5f);
            int Spread(Microsoft.Xna.Framework.Color c) => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));
            Check($"dry grass: bright autumn orange becomes a dull straw brown (got {dried}, half way {halfDried})",
                Spread(dried) < Spread(autumnOrange) / 2 && dried.R > dried.G && dried.G > dried.B && dried.R < autumnOrange.R && Spread(halfDried) < Spread(autumnOrange) && Spread(halfDried) > Spread(dried)
                && SeasonTileLayer.ToDryGrass(autumnOrange, 0f) == autumnOrange && SeasonTileLayer.ToDryGrass(Microsoft.Xna.Framework.Color.Transparent, 1f) == Microsoft.Xna.Framework.Color.Transparent);
            var halfAlpha = new Microsoft.Xna.Framework.Color((byte)113, (byte)69, (byte)21, (byte)128); // premultiplied
            var driedHalfAlpha = SeasonTileLayer.ToDryGrass(halfAlpha, 1f);
            Check($"dry grass: see-through pixels stay premultiplied (got {driedHalfAlpha})", driedHalfAlpha.A == 128 && driedHalfAlpha.R <= 128 && driedHalfAlpha.G <= 128 && driedHalfAlpha.B <= 128);

            // green grass: spring's ground in the bare patches (all winter long, under the last of the autumn ground in early winter,
            // and in the thaw), a little muted, and never on spring's own patches or in late fall
            ModConfig greenConfig = new() { LessSnowyWinter = true, BareGround = ModConfig.GreenGrass };
            SeasonTileTarget greenMid = SeasonTileLayer.ComputeTarget(midWinter, greenConfig, sun);
            SeasonTileTarget greenEarly = SeasonTileLayer.ComputeTarget(TransitionSchedule.Get(Season.Winter, 2, 7, 3), greenConfig, sun);
            SeasonTileTarget greenThaw = SeasonTileLayer.ComputeTarget(TransitionSchedule.Get(Season.Winter, 26, 7, 3), greenConfig, sun);
            SeasonTileTarget greenLateFall = SeasonTileLayer.ComputeTarget(TransitionSchedule.Get(Season.Fall, 28, 7, 3), greenConfig, sun);
            Check($"green grass: spring's ground in the bare patches all winter (midwinter shows {greenMid.OverlaySeason}, early winter's bare patches {greenEarly.BareSeason} under {greenEarly.OverlaySeason}, the thaw {greenThaw.BareSeason})",
                greenMid.GroundOnly && greenMid.OverlaySeason == Season.Spring && greenMid.GreenGrass && greenMid.DryGrass == 0f
                && greenEarly.OverlaySeason == Season.Fall && greenEarly.BareSeason == Season.Spring && greenEarly.GreenGrass && greenEarly.DryGrass == 0f
                && greenThaw.BareSeason == Season.Spring && greenThaw.GreenGrass
                && !greenLateFall.GreenGrass && greenLateFall.BareSeason == Season.Winter);
            var springGrass = new Microsoft.Xna.Framework.Color(96, 168, 40, 255);
            var winterGreen = SeasonTileLayer.ToWinterGreen(springGrass);
            Check($"green grass: muted for winter, the same green (got {winterGreen})", winterGreen.G > winterGreen.R && winterGreen.R > winterGreen.B && winterGreen.G < springGrass.G && Spread(winterGreen) < Spread(springGrass) && Spread(winterGreen) > Spread(springGrass) / 2
                && SeasonTileLayer.ToWinterGreen(Microsoft.Xna.Framework.Color.Transparent) == Microsoft.Xna.Framework.Color.Transparent);
            ModConfig oddGround = new() { BareGround = "greengrass" };
            ModConfig badGround = new() { BareGround = "purple" };
            Check("bare ground: the setting accepts any capitalisation and falls back to dead grass", oddGround.Clamp() && oddGround.BareGround == ModConfig.GreenGrass && badGround.Clamp() && badGround.BareGround == ModConfig.DeadGrass && new ModConfig().BareGround == ModConfig.DeadGrass && !new ModConfig().SnowDusting);

            // the green grass comes from the bare patches' own sheet in early winter, and a light dusting keeps snow on some of the bare
            // ground (about 30%), but only the bare ground
            {
                var fallSheet = new Microsoft.Xna.Framework.Color[256];
                var springSheet = new Microsoft.Xna.Framework.Color[256];
                var winterSheet = new Microsoft.Xna.Framework.Color[256];
                Array.Fill(fallSheet, new Microsoft.Xna.Framework.Color(200, 110, 40, 255));
                Array.Fill(springSheet, new Microsoft.Xna.Framework.Color(96, 168, 40, 255));
                Array.Fill(winterSheet, new Microsoft.Xna.Framework.Color(240, 248, 255, 255));
                var m = new bool[18 * 18];
                var o = new Microsoft.Xna.Framework.Color[256];
                uint s = GroundLayer.StableHash("Forest");
                float bareCut = SeasonTileLayer.GetThreshold(0.7f);
                long bareCount = 0, dusted = 0, greenFromSpring = 0, shownTotal = 0;
                for (int ty = 0; ty < 40; ty++)
                    for (int tx = 0; tx < 40; tx++)
                    {
                        // midwinter-style: everything turned, only the bare band shows
                        int plain = SeasonTileLayer.ComposeTile(fallSheet, 16, 0, 0, winterSheet, null, 0, tx, ty, s, SeasonTileLayer.GetThreshold(1f), false, 0f, null, m, false, o, out _, out _, null, bareCut, true, bareSource: springSheet, greenGrass: true);
                        for (int i = 0; i < 256; i++)
                            if (o[i].A > 0 && o[i].G > o[i].R)
                                greenFromSpring++;
                        shownTotal += plain;
                        int withDust = SeasonTileLayer.ComposeTile(fallSheet, 16, 0, 0, winterSheet, null, 0, tx, ty, s, SeasonTileLayer.GetThreshold(1f), false, 0f, null, m, false, o, out _, out _, null, bareCut, true, dusting: true);
                        bareCount += plain;
                        dusted += plain - withDust;
                    }
                float dustShare = bareCount > 0 ? dusted / (float)bareCount : 0f;
                Check($"green grass: the bare patches show the green sheet ({greenFromSpring} of {shownTotal} pixels green)", shownTotal > 0 && greenFromSpring == shownTotal);
                Check($"light snow: about 30% of the bare ground keeps a dusting of snow (got {dustShare:0.000})", MathF.Abs(dustShare - 0.3f) < 0.03f);
            }

            // weather changes can be turned off by kind
            {
                ModConfig noFallSnow = new() { WeatherSnowInLateFall = false };
                ModConfig noColdSnaps = new() { WeatherThawAndColdSnaps = false };
                ModConfig noStorms = new() { WeatherStorms = false };
                ModConfig allOn = new();
                Check("weather: late-fall snow, the thaw and cold snaps, and storms each turn off on their own (all on by default)",
                    WeatherNudger.GetTurnedOffReason(noFallSnow, TransitionKind.FallToWinter) != null && WeatherNudger.GetTurnedOffReason(noFallSnow, TransitionKind.WinterToSpring) == null && WeatherNudger.GetTurnedOffReason(noFallSnow, TransitionKind.SpringToSummer) == null
                    && WeatherNudger.GetTurnedOffReason(noColdSnaps, TransitionKind.WinterToSpring) != null && WeatherNudger.GetTurnedOffReason(noColdSnaps, TransitionKind.FallToWinter) == null
                    && WeatherNudger.GetTurnedOffReason(noStorms, TransitionKind.SpringToSummer) != null && WeatherNudger.GetTurnedOffReason(noStorms, TransitionKind.SummerToFall) != null && WeatherNudger.GetTurnedOffReason(noStorms, TransitionKind.FallToWinter) == null
                    && WeatherNudger.GetTurnedOffReason(allOn, TransitionKind.FallToWinter) == null && WeatherNudger.GetTurnedOffReason(allOn, TransitionKind.WinterToSpring) == null && WeatherNudger.GetTurnedOffReason(allOn, TransitionKind.SpringToSummer) == null);
            }

            // ramp and linger days for one season change (a longer autumn), the others as usual
            {
                ModConfig longFall = new() { RampDaysByChange = new() { ["FallToWinter"] = 10 }, LingerDaysByChange = new() { ["FallToWinter"] = 5, ["WinterToSpring"] = 99 } };
                TransitionInfo fall19 = TransitionSchedule.Get(Season.Fall, 19, TransitionSchedule.RampDaysFor(Season.Fall, longFall), TransitionSchedule.LingerDaysFor(Season.Fall, longFall));
                TransitionInfo summer19 = TransitionSchedule.Get(Season.Summer, 19, TransitionSchedule.RampDaysFor(Season.Summer, longFall), TransitionSchedule.LingerDaysFor(Season.Summer, longFall));
                TransitionInfo winter5 = TransitionSchedule.Get(Season.Winter, 5, TransitionSchedule.RampDaysFor(Season.Winter, longFall), TransitionSchedule.LingerDaysFor(Season.Winter, longFall));
                TransitionInfo summer4 = TransitionSchedule.Get(Season.Summer, 4, TransitionSchedule.RampDaysFor(Season.Summer, longFall), TransitionSchedule.LingerDaysFor(Season.Summer, longFall));
                float fallShare = TransitionSchedule.GetBlendShare(fall19, longFall);
                Check($"timing: one season change can have its own days (fall 19 {fall19.Phase} step {fall19.Step}/{fall19.Length}, summer 19 {summer19.Phase}, winter 5 {winter5.Phase} {winter5.Step}/{winter5.Length}, blend {fallShare:0.000})",
                    fall19.Phase == TransitionPhase.Ramp && fall19.Step == 1 && fall19.Length == 10 && fall19.Kind == TransitionKind.FallToWinter
                    && summer19.Phase == TransitionPhase.None
                    && winter5.Phase == TransitionPhase.Linger && winter5.Length == 5
                    && summer4.Phase == TransitionPhase.None
                    && Near(fallShare, 1f / 16f)
                    && longFall.GetLingerDays(TransitionKind.WinterToSpring) == ModConfig.MaxLingerDays && longFall.GetRampDays(TransitionKind.SpringToSummer) == 7);
            }

            // places to leave alone, and settings missing from config.json
            {
                HashSet<string> skipped = new ModConfig { SkipLocations = " Mountain, custom_ESNorth ;Town,, " }.GetSkippedLocations();
                Check($"skip places: names separated by commas or semicolons, any capitalisation ({skipped.Count} names)", skipped.Count == 3 && skipped.Contains("mountain") && skipped.Contains("Custom_ESNorth") && skipped.Contains("TOWN") && new ModConfig().GetSkippedLocations().Count == 0);
                ModConfig broken = new() { RampDaysByChange = null!, LingerDaysByChange = null!, SkipLocations = null!, HideChangesKey = null! };
                Check("settings: missing values in config.json fall back safely (and the farm changes, with no hide key, by default)",
                    broken.Clamp() && broken.RampDaysByChange != null && broken.LingerDaysByChange != null && broken.SkipLocations == string.Empty && broken.HideChangesKey != null && !broken.HideChangesKey.IsBound
                    && new ModConfig().EnableFarmChanges && !new ModConfig().HideChangesKey.IsBound);
            }

            // the snow at a patch's edge gets a pale blue outline over the winter map, only next to the tile's own patch pixels
            {
                var rimSource = new Microsoft.Xna.Framework.Color[256];
                var rimCurrent = new Microsoft.Xna.Framework.Color[256];
                Array.Fill(rimSource, new Microsoft.Xna.Framework.Color(200, 60, 30, 255));
                Array.Fill(rimCurrent, new Microsoft.Xna.Framework.Color(250, 252, 255, 255));
                var rimMask = new bool[18 * 18];
                var rimOut = new Microsoft.Xna.Framework.Color[256];
                var noRimOut = new Microsoft.Xna.Framework.Color[256];
                uint rimSeed = GroundLayer.StableHash("Forest");
                float half = SeasonTileLayer.GetThreshold(0.5f);
                int rimTiles = 0, rimPixels = 0;
                bool onlyAtEdges = true, unchangedElsewhere = true;
                for (int tx = 0; tx < 60; tx++)
                {
                    SeasonTileLayer.ComposeTile(rimSource, 16, 0, 0, rimCurrent, null, 0, tx, 5, rimSeed, half, true, 0f, null, rimMask, false, noRimOut, out _, out _);
                    SeasonTileLayer.ComposeTile(rimSource, 16, 0, 0, rimCurrent, null, 0, tx, 5, rimSeed, half, true, 0f, null, rimMask, false, rimOut, out _, out _, snowRim: true);
                    int here = 0;
                    for (int row = 0; row < 16; row++)
                    {
                        for (int column = 0; column < 16; column++)
                        {
                            int i = row * 16 + column;
                            if (noRimOut[i].A > 0)
                            {
                                unchangedElsewhere &= rimOut[i] == noRimOut[i];
                                continue;
                            }
                            if (rimOut[i].A == 0)
                                continue;
                            here++;
                            bool nextToPatch = (row > 0 && noRimOut[i - 16].A > 0) || (row < 15 && noRimOut[i + 16].A > 0) || (column > 0 && noRimOut[i - 1].A > 0) || (column < 15 && noRimOut[i + 1].A > 0);
                            onlyAtEdges &= nextToPatch && rimOut[i].B == 255 && rimOut[i].R < rimOut[i].G && rimOut[i].G < rimOut[i].B;
                        }
                    }
                    rimPixels += here;
                    rimTiles += here > 0 ? 1 : 0;
                }
                Check($"snow rim: a pale blue outline along the snow next to each patch, and nowhere else ({rimPixels} pixels on {rimTiles} tiles)", rimTiles > 0 && onlyAtEdges && unchangedElsewhere);

                // where both seasons look the same, like Ridgeside's light blue sky (bluer than green, so it passes for snow), no outline
                var sky = new Microsoft.Xna.Framework.Color[256];
                Array.Fill(sky, new Microsoft.Xna.Framework.Color(29, 176, 255, 255));
                int skyLines = 0;
                for (int tx = 0; tx < 60; tx++)
                {
                    SeasonTileLayer.ComposeTile(sky, 16, 0, 0, sky, null, 0, tx, 5, rimSeed, half, true, 0f, null, rimMask, false, rimOut, out _, out _, snowRim: true);
                    foreach (var pixel in rimOut)
                        skyLines += pixel.A > 0 ? 1 : 0;
                }
                Check($"snow rim: no outline where both seasons look the same, like a mod's sky ({skyLines} pixels drawn)", skyLines == 0 && SeasonTileLayer.IsClearSnowPixel(sky[0]));
            }

            // the patch pattern has no thin strips or flecks: cut at any level, almost every pixel survives an opening with a disk 5 pixels
            // across in radius (strips and flecks thinner than about 10 pixels don't), while the old pattern lost far more
            {
                const int Side = 384;
                uint stripSeed = GroundLayer.StableHash("EastScarp_Village");
                float[] now = new float[Side * Side];
                float[] old = new float[Side * Side];
                for (int py = 0; py < Side; py++)
                    for (int px = 0; px < Side; px++)
                    {
                        now[py * Side + px] = PatchField.Get(stripSeed, px + 1000, py + 2000);
                        old[py * Side + px] = 0.55f * GroundLayer.ValueNoise(stripSeed, px + 1000, py + 2000, 46f, 11) + 0.30f * GroundLayer.ValueNoise(stripSeed, px + 1000, py + 2000, 15f, 12) + 0.15f * GroundLayer.ValueNoise(stripSeed, px + 1000, py + 2000, 5f, 13);
                    }
                float LostToOpening(float[] field, float cut, bool low)
                {
                    bool[] m = new bool[Side * Side];
                    int count = 0;
                    for (int i = 0; i < m.Length; i++)
                    {
                        m[i] = low ? field[i] < cut : field[i] >= cut;
                        count += m[i] ? 1 : 0;
                    }
                    const int R = 5;
                    var disk = new System.Collections.Generic.List<(int X, int Y)>();
                    for (int dy = -R; dy <= R; dy++)
                        for (int dx = -R; dx <= R; dx++)
                            if (dx * dx + dy * dy <= R * R)
                                disk.Add((dx, dy));
                    bool[] eroded = new bool[Side * Side];
                    for (int py = R; py < Side - R; py++)
                        for (int px = R; px < Side - R; px++)
                        {
                            bool all = true;
                            foreach (var (dx, dy) in disk)
                                if (!m[(py + dy) * Side + px + dx]) { all = false; break; }
                            eroded[py * Side + px] = all;
                        }
                    int kept = 0, inside = 0;
                    for (int py = 2 * R; py < Side - 2 * R; py++)
                        for (int px = 2 * R; px < Side - 2 * R; px++)
                        {
                            if (!m[py * Side + px])
                                continue;
                            inside++;
                            bool any = false;
                            foreach (var (dx, dy) in disk)
                                if (eroded[(py + dy) * Side + px + dx]) { any = true; break; }
                            kept += any ? 1 : 0;
                        }
                    return inside == 0 ? 0f : 1f - kept / (float)inside;
                }
                float[] sortedNow = (float[])now.Clone();
                float[] sortedOld = (float[])old.Clone();
                Array.Sort(sortedNow);
                Array.Sort(sortedOld);
                var report = new System.Text.StringBuilder();
                bool thin = true;
                foreach (float share in new[] { 0.3f, 0.5f, 0.7f })
                {
                    float cutNow = sortedNow[(int)(share * (sortedNow.Length - 1))];
                    float cutOld = sortedOld[(int)(share * (sortedOld.Length - 1))];
                    float snowNow = LostToOpening(now, cutNow, true), bareNow = LostToOpening(now, cutNow, false);
                    float snowOld = LostToOpening(old, cutOld, true), bareOld = LostToOpening(old, cutOld, false);
                    report.Append($" {share:0%}: snow {snowNow:0.0%} (old {snowOld:0.0%}), other {bareNow:0.0%} (old {bareOld:0.0%});");
                    thin &= snowNow < 0.03f && bareNow < 0.03f && snowNow < snowOld && bareNow < bareOld;
                }
                Check($"patch pattern: no strips or flecks thinner than about 10 pixels at any level (share lost to an opening:{report})", thin);

                // no seams where the grid's chunks meet: the cells they share are exactly the same, and the pattern is smooth across them
                float[] chunkA = PatchField.BuildChunk(stripSeed, 0, 0);
                float[] chunkB = PatchField.BuildChunk(stripSeed, 1, 0);
                float[] chunkC = PatchField.BuildChunk(stripSeed, 0, 1);
                bool seamless = true;
                for (int i = 0; i <= 64; i++)
                {
                    seamless &= chunkA[i * 65 + 64] == chunkB[i * 65];
                    seamless &= chunkA[64 * 65 + i] == chunkC[i];
                }
                float worst = 0f;
                for (int py = 0; py < 600; py += 3)
                    for (int px = 200; px < 800; px++)
                        worst = MathF.Max(worst, MathF.Abs(PatchField.Get(stripSeed, px + 1, py) - PatchField.Get(stripSeed, px, py)));
                Check($"patch pattern: no seams between chunks, and smooth everywhere (largest step between neighbouring pixels {worst:0.000})", seamless && worst < 0.2f);

                // no edges along the tile grid: hardly any patch edge runs straight along a pixel column or row for a tile and a half
                long straightRun = 0, edgePixels = 0;
                foreach (float share in new[] { 0.3f, 0.45f, 0.55f, 0.7f })
                {
                    float cut = sortedNow[(int)(share * (sortedNow.Length - 1))];
                    for (int column = 0; column < Side - 1; column++)
                    {
                        int run = 0;
                        for (int row = 0; row < Side; row++)
                        {
                            bool edge = (now[row * Side + column] >= cut) != (now[row * Side + column + 1] >= cut);
                            edgePixels += edge ? 1 : 0;
                            run = edge ? run + 1 : 0;
                            if (run == 24)
                                straightRun += 24;
                            else if (run > 24)
                                straightRun++;
                        }
                    }
                }
                Check($"patch pattern: no long straight edges along the tile grid ({straightRun} of {edgePixels} vertical edge pixels in runs of 24+)", straightRun * 500 < edgePixels);
            }

            // the patches: bare spots always show the other season over the winter map, and never show snow
            var srcPixels = new Microsoft.Xna.Framework.Color[16 * 16];
            var curPixels = new Microsoft.Xna.Framework.Color[16 * 16];
            Array.Fill(srcPixels, new Microsoft.Xna.Framework.Color(200, 60, 30, 255));
            Array.Fill(curPixels, new Microsoft.Xna.Framework.Color(240, 240, 255, 255));
            var bandMask = new bool[18 * 18];
            var bandOut = new Microsoft.Xna.Framework.Color[256];
            uint fieldSeed = GroundLayer.StableHash("Town");
            float bareThreshold = SeasonTileLayer.GetThreshold(1f - 0.3f);
            long includeCovered = 0, excludeCovered = 0, total = 0;
            bool complementary = true;
            for (int ty = 0; ty < 100; ty++)
            {
                for (int tx = 0; tx < 100; tx++)
                {
                    // midwinter: the linger is over (everything turned), only the bare spots show the late-fall ground
                    SeasonTileLayer.ComposeTile(srcPixels, 16, 0, 0, curPixels, null, 0, tx, ty, fieldSeed, SeasonTileLayer.GetThreshold(1f), false, 0f, null, bandMask, false, bandOut, out _, out int inc, null, bareThreshold, true);
                    // late fall with all of the snow arrived: the bare spots still don't get it
                    SeasonTileLayer.ComposeTile(srcPixels, 16, 0, 0, curPixels, null, 0, tx, ty, fieldSeed, SeasonTileLayer.GetThreshold(1f), true, 0f, null, bandMask, true, bandOut, out _, out int exc, null, bareThreshold, false);
                    includeCovered += inc;
                    excludeCovered += exc;
                    total += 256;
                    complementary &= inc + exc == 256;
                }
            }
            float bareMeasured = includeCovered / (float)total;
            Check($"snow cover: bare patches cover about the bare share of the ground (measured {bareMeasured:0.000} for 0.3)", MathF.Abs(bareMeasured - 0.3f) < 0.07f);
            Check("snow cover: the bare spots are exactly the ones snow never reaches (the two cases split every pixel)", complementary);

            // the thaw: spring starts at the bare patches, so the last snow is one area, not thin bands between spring and the bare spots
            Check("thaw: with bare patches, spring starts from their end of the pattern (and not at 100% snow cover or in late fall)",
                thaw.FromHighEnd && earlySpring.FromHighEnd && !lateFall.FromHighEnd && !earlyWinter.FromHighEnd
                && !SeasonTileLayer.ComputeTarget(TransitionSchedule.Get(Season.Spring, 2, 7, 3), config, sun).FromHighEnd);
            var springPixels = new Microsoft.Xna.Framework.Color[16 * 16];
            Array.Fill(springPixels, new Microsoft.Xna.Framework.Color(60, 160, 60, 255));
            long snowLeftFlipped = 0, snowLeftNoBare = 0, snowLeftOld = 0;
            for (int ty = 0; ty < 100; ty++)
                for (int tx = 0; tx < 100; tx++)
                {
                    // early spring, 60% of the map turned: the last snow (the overlay, over the spring map)
                    SeasonTileLayer.ComposeTile(curPixels, 16, 0, 0, springPixels, null, 0, tx, ty, fieldSeed, SeasonTileLayer.GetThreshold(0.4f), false, 0f, null, bandMask, true, bandOut, out _, out int left, null, bareThreshold, false, false, fromHighEnd: true);
                    SeasonTileLayer.ComposeTile(curPixels, 16, 0, 0, springPixels, null, 0, tx, ty, fieldSeed, SeasonTileLayer.GetThreshold(0.4f), false, 0f, null, bandMask, true, bandOut, out _, out int leftNoBare, null, float.PositiveInfinity, false, false, fromHighEnd: true);
                    SeasonTileLayer.ComposeTile(curPixels, 16, 0, 0, springPixels, null, 0, tx, ty, fieldSeed, SeasonTileLayer.GetThreshold(0.6f), false, 0f, null, bandMask, true, bandOut, out _, out int leftOld, null, bareThreshold, false, false);
                    snowLeftFlipped += left;
                    snowLeftNoBare += leftNoBare;
                    snowLeftOld += leftOld;
                }
            float flippedShare = snowLeftFlipped / (float)total, oldShare = snowLeftOld / (float)total;
            Check($"thaw: the last snow covers what's left of the winter (about 40%), not a thin band (got {flippedShare:0.000}; the old way left {oldShare:0.000})",
                MathF.Abs(flippedShare - 0.4f) < 0.07f && snowLeftFlipped == snowLeftNoBare && oldShare < 0.2f);

            // ground that isn't snowy in winter (like the town square's paving) keeps its winter look in a bare patch
            var cobbles = new Microsoft.Xna.Framework.Color[16 * 16];
            Array.Fill(cobbles, new Microsoft.Xna.Framework.Color(150, 120, 90, 255));
            long paved = 0;
            for (int ty = 0; ty < 100; ty++)
                for (int tx = 0; tx < 100; tx++)
                {
                    SeasonTileLayer.ComposeTile(srcPixels, 16, 0, 0, cobbles, null, 0, tx, ty, fieldSeed, SeasonTileLayer.GetThreshold(1f), false, 0f, null, bandMask, false, bandOut, out _, out int onPaving, null, bareThreshold, true);
                    paved += onPaving;
                }
            Check("snow cover: a bare patch only clears snow (paving that's clear in winter isn't touched)", paved == 0);

            // ponds and rivers: the water fades evenly, the bank at its edge follows the patches (no tile-shaped rim)
            static Microsoft.Xna.Framework.Color P(int r, int g, int bl) => new(r, g, bl, 255);
            Check("water colours: the game's pond water in fall and winter is water", SeasonTileLayer.IsWaterColor(P(56, 152, 202)) && SeasonTileLayer.IsWaterColor(P(28, 82, 92)) && SeasonTileLayer.IsWaterColor(P(50, 117, 141)) && SeasonTileLayer.IsWaterColor(P(25, 69, 73)));
            Check("water colours: snow, light ice, bank rock, dirt and grass aren't", !SeasonTileLayer.IsWaterColor(P(253, 255, 255)) && !SeasonTileLayer.IsWaterColor(P(163, 244, 255)) && !SeasonTileLayer.IsWaterColor(P(109, 170, 237)) && !SeasonTileLayer.IsWaterColor(P(94, 87, 80)) && !SeasonTileLayer.IsWaterColor(P(107, 64, 12)) && !SeasonTileLayer.IsWaterColor(P(159, 203, 2)));
            var shoreOther = new Microsoft.Xna.Framework.Color[256];
            var shoreNow = new Microsoft.Xna.Framework.Color[256];
            var shoreOut = new Microsoft.Xna.Framework.Color[256];
            for (int i = 0; i < 256; i++)
            {
                bool wet = i % 16 >= 8; // right half water, left half bank
                shoreNow[i] = wet ? P(56, 152, 202) : P(107, 64, 12);
                shoreOther[i] = wet ? P(50, 117, 141) : P(253, 255, 255);
                shoreOut[i] = Microsoft.Xna.Framework.Color.Transparent;
            }
            int fadedWater = SeasonTileLayer.FadeWaterPixels(shoreOther, 16, 0, 0, shoreNow, 0, 0.5f, shoreOut);
            bool evenWater = true, bankLeft = true;
            for (int i = 0; i < 256; i++)
            {
                if (i % 16 >= 8)
                    evenWater &= shoreOut[i] == new Microsoft.Xna.Framework.Color(25, 58, 70, 127);
                else
                    bankLeft &= shoreOut[i] == Microsoft.Xna.Framework.Color.Transparent;
            }
            Check($"water edge: the water half fades evenly, the bank half is left to the patches (faded {fadedWater})", fadedWater == 128 && evenWater && bankLeft);
            Array.Fill(shoreOut, Microsoft.Xna.Framework.Color.Transparent);
            Check("water edge: in the middle of winter the water keeps its winter look", SeasonTileLayer.FadeWaterPixels(shoreOther, 16, 0, 0, shoreNow, 0, 0f, shoreOut) == 128 && shoreOut[8] == Microsoft.Xna.Framework.Color.Transparent);
            var iceOther = new Microsoft.Xna.Framework.Color[256];
            Array.Fill(iceOther, P(109, 170, 237));
            Check("water edge: ice forming on the water isn't faded evenly (it forms in the patches)", SeasonTileLayer.FadeWaterPixels(iceOther, 16, 0, 0, shoreNow, 0, 0.5f, shoreOut) == 0);
            {
                // a recolour's water that's too grey to tell in one season (Earthy Recolour's spring water) still fades evenly; its bank doesn't
                var greyNow = new Microsoft.Xna.Framework.Color[256];
                var tealOther = new Microsoft.Xna.Framework.Color[256];
                var greyOut = new Microsoft.Xna.Framework.Color[256];
                for (int i = 0; i < 256; i++)
                {
                    bool wet = i % 16 >= 8;
                    greyNow[i] = wet ? P(109, 124, 133) : P(107, 64, 12);
                    tealOther[i] = wet ? P(53, 162, 147) : P(90, 120, 40);
                }
                Check("water edge: grey spring water from a recolour fades evenly into its summer water, the bank doesn't", SeasonTileLayer.FadeWaterPixels(tealOther, 16, 0, 0, greyNow, 0, 0.5f, greyOut) == 128 && greyOut[8] != Microsoft.Xna.Framework.Color.Transparent && greyOut[0] == Microsoft.Xna.Framework.Color.Transparent);
                // the catch-all for recolours and mods' own tile sheets: murky water that's water in the tile sheet's other seasons fades
                // evenly even in colours the water check doesn't know; snow a recolour tints is still snow, a dark redrawn pixel isn't
                var murkyNow = new Microsoft.Xna.Framework.Color[256];
                var murkyOther = new Microsoft.Xna.Framework.Color[256];
                var murkyOut = new Microsoft.Xna.Framework.Color[256];
                var waterKinds = new bool[256];
                for (int i = 0; i < 256; i++)
                {
                    bool wet = i % 16 >= 8;
                    murkyNow[i] = wet ? P(80, 90, 60) : P(107, 64, 12);
                    murkyOther[i] = wet ? P(70, 95, 55) : P(90, 120, 40);
                    waterKinds[i] = wet;
                }
                Check("catch-all: murky water a mod paints its own colour fades evenly where its other seasons say it's water (and only then)",
                    SeasonTileLayer.FadeWaterPixels(murkyOther, 16, 0, 0, murkyNow, 0, 0.5f, murkyOut, waterKinds) == 128 && murkyOut[0] == Microsoft.Xna.Framework.Color.Transparent
                    && SeasonTileLayer.FadeWaterPixels(murkyOther, 16, 0, 0, murkyNow, 0, 0.5f, new Microsoft.Xna.Framework.Color[256]) == 0);
                bool[] snowKinds = { true, false };
                Check("catch-all: snow a recolour tints is still snow where a winter version has snow there; a dark redrawn pixel isn't",
                    SeasonTileLayer.IsSnowAt(P(240, 225, 200), snowKinds, 0) && !SeasonTileLayer.IsSnowAt(P(240, 225, 200), snowKinds, 1) && !SeasonTileLayer.IsSnowAt(P(90, 60, 40), snowKinds, 0) && SeasonTileLayer.IsSnowAt(P(253, 255, 255), null, 0));
                {
                    // the catch-all's own rule: water where two seasons say so (one vote per season however many versions it has,
                    // winter not counted, since rocks turn blue then), and snow where a winter version has it
                    Microsoft.Xna.Framework.Color kindWater = P(50, 117, 141), kindSnow = P(253, 255, 255), kindGrass = P(90, 120, 40);
                    Microsoft.Xna.Framework.Color[] KindVersion(params int[] waterPixels)
                    {
                        var pixels = new Microsoft.Xna.Framework.Color[256];
                        for (int i = 0; i < 256; i++)
                            pixels[i] = Array.IndexOf(waterPixels, i) >= 0 ? kindWater : kindGrass;
                        return pixels;
                    }
                    var pixelKinds = new SeasonTileLayer.PixelKinds(16, 16);
                    pixelKinds.Versions.Add((KindVersion(0, 1), 16, 16, StardewValley.Season.Spring));   // spring as the game uses it
                    pixelKinds.Versions.Add((KindVersion(1), 16, 16, StardewValley.Season.Spring));      // the game's own spring
                    pixelKinds.Versions.Add((KindVersion(0), 16, 16, StardewValley.Season.Summer));
                    var winterVersion = KindVersion(2);
                    winterVersion[3] = kindSnow;
                    pixelKinds.Versions.Add((winterVersion, 16, 16, StardewValley.Season.Winter));
                    pixelKinds.Prepare(0, 0);
                    Check("pixel kinds: water in two seasons is water; one season's two versions, or winter alone, isn't; winter snow is snow",
                        pixelKinds.Water[0] && !pixelKinds.Water[1] && !pixelKinds.Water[2] && !pixelKinds.Water[3] && pixelKinds.WinterSnow[3] && !pixelKinds.WinterSnow[0]);
                }
            }

            // on a water tile only the bright snow on the bank is cleared by a bare patch: the ice on the water stays
            var iceNow = new Microsoft.Xna.Framework.Color[256];
            var rimFall = new Microsoft.Xna.Framework.Color[256];
            for (int i = 0; i < 256; i++)
            {
                iceNow[i] = i % 16 < 8 ? P(135, 215, 255) : P(109, 170, 237); // left half snowy bank (light blue snow), right half ice
                rimFall[i] = i % 16 < 8 ? P(120, 60, 50) : P(56, 152, 202);   // in fall: the bank, and the water
            }
            long bankCleared = 0, iceCleared = 0;
            for (int ty = 0; ty < 30; ty++)
                for (int tx = 0; tx < 30; tx++)
                {
                    SeasonTileLayer.ComposeTile(rimFall, 16, 0, 0, iceNow, null, 0, tx, ty, fieldSeed, SeasonTileLayer.GetThreshold(1f), false, 0f, null, bandMask, false, bandOut, out _, out _, null, bareThreshold, true, true);
                    for (int i = 0; i < 256; i++)
                    {
                        if (bandOut[i].A == 0)
                            continue;
                        if (i % 16 < 8) bankCleared++; else iceCleared++;
                    }
                }
            Check($"water edge: a bare patch clears the snow on the bank (even light blue snow) but not the ice on the water (bank {bankCleared}, ice {iceCleared})", bankCleared > 0 && iceCleared == 0);
            var whiteOnWater = new Microsoft.Xna.Framework.Color[256];
            var waterFall = new Microsoft.Xna.Framework.Color[256];
            Array.Fill(whiteOnWater, P(253, 255, 255));
            Array.Fill(waterFall, P(56, 152, 202));
            long whiteCleared = 0;
            for (int ty = 0; ty < 30; ty++)
                for (int tx = 0; tx < 30; tx++)
                {
                    SeasonTileLayer.ComposeTile(waterFall, 16, 0, 0, whiteOnWater, null, 0, tx, ty, fieldSeed, SeasonTileLayer.GetThreshold(1f), false, 0f, null, bandMask, false, bandOut, out _, out int c2, null, bareThreshold, true, true);
                    whiteCleared += c2;
                }
            Check($"water edge: white snow lying on the water is cleared too, so a patch reaches the ice instead of stopping on a tile row ({whiteCleared})", whiteCleared > 0);

            // snowy ground edges on the Buildings layer (ledges, banks) join the bare patches; roofs and rock faces don't
            static Microsoft.Xna.Framework.Color[] Fill16(Microsoft.Xna.Framework.Color first, int firstCount, Microsoft.Xna.Framework.Color rest)
            {
                var px = new Microsoft.Xna.Framework.Color[256];
                for (int i = 0; i < 256; i++) px[i] = i < firstCount ? first : rest;
                return px;
            }
            var ledgeWinter = Fill16(P(253, 255, 255), 200, P(135, 215, 255)); // snow with its blue edge line
            var ledgeFall = Fill16(P(200, 120, 40), 256, P(0, 0, 0));          // the fall ground and ledge
            var roofWinter = Fill16(P(253, 255, 255), 130, P(60, 90, 160));    // snow on blue winter shingles
            var roofFall = Fill16(P(170, 60, 40), 256, P(0, 0, 0));            // red fall shingles
            var rockWinter = Fill16(P(72, 115, 182), 256, P(0, 0, 0));          // a blue-grey winter rock face
            var rockFall = Fill16(P(120, 90, 60), 256, P(0, 0, 0));
            var groundFall = Fill16(P(200, 120, 40), 128, P(180, 110, 30)); // the fall ground under them
            var groundPalette = new System.Collections.Generic.List<Microsoft.Xna.Framework.Color> { P(200, 120, 40), P(180, 110, 30) };
            Check("snowy edges: a snowy ledge made of the ground's own colours counts, and so does a snowy bank over water", SeasonTileLayer.IsSnowyEdgeTile(ledgeWinter, ledgeFall, 16, 0, 0, groundPalette) && SeasonTileLayer.IsSnowyEdgeTile(ledgeWinter, ledgeFall, 16, 0, 0));
            Check("snowy edges: a snowy roof (shingles, not ground) and a rock face don't", !SeasonTileLayer.IsSnowyEdgeTile(roofWinter, roofFall, 16, 0, 0, groundPalette) && !SeasonTileLayer.IsSnowyEdgeTile(rockWinter, rockFall, 16, 0, 0, groundPalette));
            Check("snow pixels: the dull blue-grey of quarry stone isn't snow, the game's snow shading is", !SeasonTileLayer.IsSnowPixel(P(60, 70, 90)) && SeasonTileLayer.IsSnowPixel(P(61, 144, 209)) && SeasonTileLayer.IsSnowPixel(P(0, 71, 126)) && SeasonTileLayer.IsSnowPixel(P(253, 255, 255)));

            // ground drawn on the Buildings layer (like a path's edge) is made of the ground's colours in both seasons; a tree trunk isn't
            var winterGroundSet = new System.Collections.Generic.HashSet<Microsoft.Xna.Framework.Color> { P(253, 255, 255), P(135, 215, 255) };
            var fallGroundSet = new System.Collections.Generic.HashSet<Microsoft.Xna.Framework.Color> { P(200, 120, 40), P(180, 110, 30) };
            var pathEdgeWinter = Fill16(P(253, 255, 255), 160, P(135, 215, 255));
            var pathEdgeFall = Fill16(P(200, 120, 40), 180, P(180, 110, 30));
            var trunkWinter = Fill16(P(120, 80, 60), 200, P(135, 215, 255)); // bark with a little snow
            var trunkFall = Fill16(P(120, 80, 60), 256, P(0, 0, 0));
            Check("ground on the Buildings layer: a path edge made of the ground's colours in both seasons counts, a tree trunk doesn't",
                SeasonTileLayer.IsMostlyFrom(pathEdgeWinter, 16, 0, 0, winterGroundSet) && SeasonTileLayer.IsMostlyFrom(pathEdgeFall, 16, 0, 0, fallGroundSet)
                && !(SeasonTileLayer.IsMostlyFrom(trunkWinter, 16, 0, 0, winterGroundSet) && SeasonTileLayer.IsMostlyFrom(trunkFall, 16, 0, 0, fallGroundSet))
                && !SeasonTileLayer.IsMostlyFrom(pathEdgeWinter, 16, 0, 0, new System.Collections.Generic.HashSet<Microsoft.Xna.Framework.Color>()));
            Check("banks: a quarter snow is enough beside the water, but not a few specks", SeasonTileLayer.HasSomeSnow(Fill16(P(135, 215, 255), 64, P(120, 80, 60)), 16, 0, 0) && !SeasonTileLayer.HasSomeSnow(Fill16(P(135, 215, 255), 40, P(120, 80, 60)), 16, 0, 0));
            Check("paths: a path buried in snow counts as buried, one whose paving or rails show doesn't",
                SeasonTileLayer.IsAllSnow(Fill16(P(253, 255, 255), 200, P(135, 215, 255)), 16, 0, 0)
                && !SeasonTileLayer.IsAllSnow(Fill16(P(253, 255, 255), 180, P(120, 80, 60)), 16, 0, 0)
                && !SeasonTileLayer.IsAllSnow(Fill16(P(253, 255, 255), 100, Microsoft.Xna.Framework.Color.Transparent), 16, 0, 0)
                && !SeasonTileLayer.IsAllSnow(Fill16(P(70, 120, 170), 200, P(90, 140, 190)), 16, 0, 0)); // a bridge's planks, tinted blue in winter
            Check("clear snow: white, light blue and the game's blue snow outlines are clearly snow; the teal of winter leaves isn't",
                SeasonTileLayer.IsClearSnowPixel(P(253, 255, 255)) && SeasonTileLayer.IsClearSnowPixel(P(135, 215, 255)) && SeasonTileLayer.IsClearSnowPixel(P(130, 237, 255))
                && SeasonTileLayer.IsClearSnowPixel(P(20, 98, 161)) && SeasonTileLayer.IsClearSnowPixel(P(61, 144, 209)) && SeasonTileLayer.IsClearSnowPixel(P(92, 165, 217))
                && !SeasonTileLayer.IsClearSnowPixel(P(66, 134, 157)) && !SeasonTileLayer.IsClearSnowPixel(P(56, 95, 114)) && !SeasonTileLayer.IsClearSnowPixel(P(66, 156, 189))
                && SeasonTileLayer.IsMostlyClearSnow(Fill16(P(253, 255, 255), 160, P(66, 134, 157)), 16, 0, 0)
                && !SeasonTileLayer.IsMostlyClearSnow(Fill16(P(253, 255, 255), 60, P(66, 134, 157)), 16, 0, 0));
            Check("light snow: white, light blue snow and ice count; the darker blue of snow outlines and of rock faces in winter don't",
                SeasonTileLayer.IsLightSnowPixel(P(253, 255, 255)) && SeasonTileLayer.IsLightSnowPixel(P(135, 215, 255)) && SeasonTileLayer.IsLightSnowPixel(P(109, 170, 237))
                && !SeasonTileLayer.IsLightSnowPixel(P(72, 115, 182)) && !SeasonTileLayer.IsLightSnowPixel(P(20, 98, 161)) && !SeasonTileLayer.IsLightSnowPixel(P(66, 134, 157)));
            Check("light snow: a blue rock face by the water isn't 'a fair amount of snow', a snowy bank is",
                !SeasonTileLayer.HasSomeSnow(Fill16(P(72, 115, 182), 220, P(253, 255, 255)), 16, 0, 0) && SeasonTileLayer.HasSomeSnow(Fill16(P(135, 215, 255), 120, P(72, 115, 182)), 16, 0, 0));
            {
                // a cliff top: the bare patch clears only the snow lip (the top rows), the rock face keeps its winter look
                var cliffWinter = Fill16(P(253, 255, 255), 64, P(72, 115, 182));
                var cliffFall = Fill16(P(200, 150, 60), 64, P(120, 80, 50));
                var lipMask = new bool[256];
                for (int i = 0; i < 64; i++) lipMask[i] = true;
                var lipOut = new Microsoft.Xna.Framework.Color[256];
                long lipDrawn = 0, rockDrawn = 0;
                for (int ty = 0; ty < 30; ty++)
                    for (int tx = 0; tx < 30; tx++)
                    {
                        SeasonTileLayer.ComposeTile(cliffFall, 16, 0, 0, cliffWinter, null, 0, tx, ty, fieldSeed, SeasonTileLayer.GetThreshold(1f), false, 0f, null, bandMask, false, lipOut, out _, out _, null, bareThreshold, true, false, bareMask: lipMask);
                        for (int i = 0; i < 256; i++)
                            if (lipOut[i].A > 0) { if (i < 64) lipDrawn++; else rockDrawn++; }
                    }
                Check($"cliff tops: a bare patch clears the snow lip but not the rock face (lip pixels {lipDrawn}, rock pixels {rockDrawn})", lipDrawn > 0 && rockDrawn == 0);
            }
            Check("fountain: a tile the other season leaves out (the fountain's moving water in winter) counts as taken away; a tile that only changes colour doesn't",
                SeasonTileLayer.TakesAwayMost(new Microsoft.Xna.Framework.Color[256], 16, 0, 0, Fill16(P(3, 100, 183), 256, P(0, 0, 0)), null)
                && !SeasonTileLayer.TakesAwayMost(Fill16(P(253, 255, 255), 256, P(0, 0, 0)), 16, 0, 0, Fill16(P(3, 100, 183), 256, P(0, 0, 0)), null));
            Check("water pieces: a waterfall (mostly water) is water, a roof isn't",
                SeasonTileLayer.IsMostlyWater(Fill16(P(56, 152, 202), 160, P(253, 255, 255)), 16, 0, 0)
                && !SeasonTileLayer.IsMostlyWater(Fill16(P(170, 60, 40), 256, P(0, 0, 0)), 16, 0, 0));
        }

        // 11. 1.1.2: more settings to turn things on and off
        {
            ModConfig defaults = new();
            Check("settings: everything is on by default", defaults.EnableSpringToSummer && defaults.EnableSummerToFall && defaults.EnableFallToWinter && defaults.EnableWinterToSpring
                && defaults.EnableFallingSnow && defaults.EnableFallingLeaves && defaults.EnableFallingPetals && defaults.EnableWaterChanges && defaults.EnableFallenLeaves && defaults.EnableSummerFlowers);

            ModConfig noWinter = new() { EnableFallToWinter = false };
            TransitionInfo fall26 = TransitionSchedule.Get(Season.Fall, 26, 7, 3);
            TransitionInfo winter2 = TransitionSchedule.Get(Season.Winter, 2, 7, 3);
            TransitionInfo summer26 = TransitionSchedule.Get(Season.Summer, 26, 7, 3);
            Check("settings: turning off fall into winter stops both its halves (late fall and early winter), and nothing else",
                !SeasonCalendar.OnlyIfEnabled(fall26, noWinter).IsActive && !SeasonCalendar.OnlyIfEnabled(winter2, noWinter).IsActive
                && SeasonCalendar.OnlyIfEnabled(summer26, noWinter).IsActive && SeasonCalendar.OnlyIfEnabled(fall26, defaults).IsActive
                && SeasonCalendar.OnlyIfEnabled(fall26, noWinter).Season == Season.Fall && SeasonCalendar.OnlyIfEnabled(fall26, noWinter).Day == 26);
            Check("settings: each season change has its own switch",
                !SeasonCalendar.OnlyIfEnabled(TransitionSchedule.Get(Season.Spring, 26, 7, 3), new ModConfig { EnableSpringToSummer = false }).IsActive
                && !SeasonCalendar.OnlyIfEnabled(summer26, new ModConfig { EnableSummerToFall = false }).IsActive
                && !SeasonCalendar.OnlyIfEnabled(TransitionSchedule.Get(Season.Winter, 26, 7, 3), new ModConfig { EnableWinterToSpring = false }).IsActive);

            Check("settings: falling snow off -> no snow or sleet particles in late fall",
                ParticleLayer.ComputeTargets(fall26, config, sun).Snow > 0 && ParticleLayer.ComputeTargets(fall26, new ModConfig { EnableFallingSnow = false }, sun).Snow == 0);
            Check("settings: falling leaves off -> no leaves in late summer; petals off -> no petals in early summer",
                ParticleLayer.ComputeTargets(summer26, config, sun).Leaves > 0 && ParticleLayer.ComputeTargets(summer26, new ModConfig { EnableFallingLeaves = false }, sun).Leaves == 0
                && ParticleLayer.ComputeTargets(TransitionSchedule.Get(Season.Summer, 2, 7, 3), config, sun).Petals > 0
                && ParticleLayer.ComputeTargets(TransitionSchedule.Get(Season.Summer, 2, 7, 3), new ModConfig { EnableFallingPetals = false }, sun).Petals == 0);
            Check("settings: fallen leaves off -> no leaves on the ground; summer flowers off -> no flowers in late spring",
                GroundLayer.ComputeTarget(summer26, config, sun).Kind == GroundCoverKind.FallenLeaves
                && GroundLayer.ComputeTarget(summer26, new ModConfig { EnableFallenLeaves = false }, sun).Kind == GroundCoverKind.None
                && GroundLayer.ComputeTarget(TransitionSchedule.Get(Season.Spring, 26, 7, 3), config, sun).Kind == GroundCoverKind.SummerFlowers
                && GroundLayer.ComputeTarget(TransitionSchedule.Get(Season.Spring, 26, 7, 3), new ModConfig { EnableSummerFlowers = false }, sun).Kind == GroundCoverKind.None
                && GroundLayer.ComputeTarget(TransitionSchedule.Get(Season.Spring, 26, 7, 3), new ModConfig { EnableFallenLeaves = false }, sun).Kind == GroundCoverKind.SummerFlowers);
            Check("settings: water colour off is passed to the map overlay",
                SeasonTileLayer.ComputeTarget(fall26, config, sun).WaterChanges && !SeasonTileLayer.ComputeTarget(fall26, new ModConfig { EnableWaterChanges = false }, sun).WaterChanges);
        }

        // 12. trees and small things drawn on the map change on their own, bit by bit in leaf-sized clumps (bushes, stalls, signs, rocks)
        {
            static Microsoft.Xna.Framework.Color C(int r, int g, int bl) => new(r, g, bl, 255);
            var clear = Microsoft.Xna.Framework.Color.Transparent;
            var grass = C(200, 120, 40);
            var rock = C(120, 120, 120);
            var snowWhite = C(253, 255, 255);
            var fallGround = new System.Collections.Generic.HashSet<Microsoft.Xna.Framework.Color> { grass, C(180, 110, 30) };
            var winterGround = new System.Collections.Generic.HashSet<Microsoft.Xna.Framework.Color> { snowWhite, C(135, 215, 255) };

            // a rock: grey in rows 6-15 (columns 3-12), grass drawn beside its foot (row 15, columns 0-2); in winter a snow cap on top
            // (rows 4-6), a five-pixel-high drift over column 12 that's mostly too thick to be its cap, snow on the ground at its foot
            // and beside it, and snow on the ground far behind it (row 0)
            var rockFall = new Microsoft.Xna.Framework.Color[256];
            var rockWinter = new Microsoft.Xna.Framework.Color[256];
            for (int row = 0; row < 16; row++)
                for (int column = 0; column < 16; column++)
                {
                    int i = row * 16 + column;
                    bool isRock = row >= 6 && column >= 3 && column <= 12;
                    rockFall[i] = isRock ? rock : row == 15 && column <= 2 ? grass : clear;
                    bool cap = (row is 4 or 5 && column >= 3 && column <= 11) || (column == 12 && row >= 1 && row <= 5);
                    bool groundSnow = (row >= 13 && column >= 13) || (row == 15 && column <= 2) || (row == 0 && column >= 3 && column <= 11);
                    rockWinter[i] = isRock ? (row == 6 ? snowWhite : rock) : cap || groundSnow ? snowWhite : clear;
                }
            var objectMask = new bool[256];
            var groundSnowMask = new bool[256];
            int groundSnowCount = SeasonTileLayer.SortObjectPixels(rockFall, rockWinter, 16, 0, 0, false, true, fallGround, winterGround, objectMask, groundSnowMask);
            bool rockIsObject = true, capIsObject = true, groundIsGround = true;
            for (int row = 0; row < 16; row++)
                for (int column = 0; column < 16; column++)
                {
                    int i = row * 16 + column;
                    if (row >= 6 && column >= 3 && column <= 12) rockIsObject &= objectMask[i];
                    if (row is 4 or 5 && column >= 3 && column <= 11) capIsObject &= objectMask[i];
                    if ((row >= 13 && column >= 13) || (row == 15 && column <= 2) || (row == 0 && column >= 3 && column <= 11)) groundIsGround &= !objectMask[i] && groundSnowMask[i];
                }
            Check("small objects: the rock and the snow cap lying on it are the object", rockIsObject && capIsObject);
            Check($"small objects: snow on the ground at its foot, beside it and far behind it, and grass drawn beside it, go with the ground ({groundSnowCount} pixels of snow on the ground)", groundIsGround && groundSnowCount == 9 + 3 + 9 + 2);
            Check("small objects: a snow drift more than three pixels high above it goes with the ground, only its bottom three pixels with the object",
                objectMask[5 * 16 + 12] && objectMask[4 * 16 + 12] && objectMask[3 * 16 + 12] && !objectMask[2 * 16 + 12] && !objectMask[1 * 16 + 12]);
            var sameMask = new bool[256];
            var sameSnow = new bool[256];
            SeasonTileLayer.SortObjectPixels(rockWinter, rockFall, 16, 0, 0, true, false, winterGround, fallGround, sameMask, sameSnow);
            bool sameBothWays = true;
            for (int i = 0; i < 256; i++) sameBothWays &= sameMask[i] == objectMask[i] && sameSnow[i] == groundSnowMask[i];
            Check("small objects: the pixels sort the same way in the thaw (winter now, spring next) as in late fall", sameBothWays);

            // a bush in summer and fall: its leaves are the object, the grass drawn around it is ground
            var leafSummer = C(60, 140, 50);
            var leafFall = C(190, 70, 40);
            var bushSummer = new Microsoft.Xna.Framework.Color[256];
            var bushFall = new Microsoft.Xna.Framework.Color[256];
            var summerGround = new System.Collections.Generic.HashSet<Microsoft.Xna.Framework.Color> { C(110, 170, 40) };
            for (int i = 0; i < 256; i++)
            {
                bool leaf = i / 16 >= 4 && i % 16 >= 2 && i % 16 <= 13;
                bool tuft = i / 16 <= 1;
                bushSummer[i] = leaf ? leafSummer : tuft ? C(110, 170, 40) : clear;
                bushFall[i] = leaf ? leafFall : tuft ? grass : clear;
            }
            var bushMask = new bool[256];
            int bushSnow = SeasonTileLayer.SortObjectPixels(bushSummer, bushFall, 16, 0, 0, false, false, summerGround, fallGround, bushMask, new bool[256]);
            bool leavesObject = true, tuftsGround = true;
            for (int i = 0; i < 256; i++)
            {
                if (i / 16 >= 4 && i % 16 >= 2 && i % 16 <= 13) leavesObject &= bushMask[i];
                if (i / 16 <= 1) tuftsGround &= !bushMask[i];
            }
            Check("small objects: a bush's leaves are the object in summer and fall, grass drawn around it is ground, and there's no snow", leavesObject && tuftsGround && bushSnow == 0);

            // drawing: the object changes bit by bit in leaf-sized clumps around when the patches reach its middle (here at half the
            // season change), on its own timing rather than wherever a patch edge happens to cross it; the ground around it keeps
            // following the patches
            uint seed = GroundLayer.StableHash("Town");
            var mask18 = new bool[18 * 18];
            var withObject = new Microsoft.Xna.Framework.Color[256];
            var withoutObject = new Microsoft.Xna.Framework.Color[256];
            int groundDiffers = 0, shadedObject = 0, partEarly = 0, partLate = 0, splitBefore = 0;
            long middleShown = 0, middleTotal = 0, specks = 0;
            foreach (float share in new[] { 0.25f, 0.5f, 0.75f })
            {
                float threshold = SeasonTileLayer.GetThreshold(share);
                for (int ty = 0; ty < 20; ty++)
                    for (int tx = 0; tx < 20; tx++)
                    {
                        SeasonTileLayer.ComposeTile(rockWinter, 16, 0, 0, rockFall, null, 0, tx, ty, seed, threshold, true, 0f, null, mask18, true, withObject, out _, out _, objectMask: objectMask, objectShare: 0.5f);
                        SeasonTileLayer.ComposeTile(rockWinter, 16, 0, 0, rockFall, null, 0, tx, ty, seed, threshold, true, 0f, null, mask18, true, withoutObject, out _, out _);
                        int objectShown = 0, objectTotal = 0, beforeShown = 0;
                        for (int i = 0; i < 256; i++)
                        {
                            bool differs = !SeasonTileLayer.LooksSame(rockWinter[i], rockFall[i]);
                            if (objectMask[i] && differs)
                            {
                                objectTotal++;
                                if (withObject[i].A > 0) objectShown++;
                                if (withoutObject[i].A > 0) beforeShown++;
                                if (withObject[i].A > 0 && withObject[i] != rockWinter[i]) shadedObject++;
                                if (share == 0.5f && withObject[i].A > 0)
                                {
                                    // a turned pixel with no turned neighbour on the object is a speck
                                    int column = i % 16, row = i / 16;
                                    bool neighbour = false;
                                    foreach ((int nx, int ny) in new[] { (column - 1, row), (column + 1, row), (column, row - 1), (column, row + 1) })
                                        neighbour |= nx >= 0 && nx < 16 && ny >= 0 && ny < 16 && objectMask[ny * 16 + nx] && withObject[ny * 16 + nx].A > 0;
                                    if (!neighbour) specks++;
                                }
                            }
                            else if (!objectMask[i] && withObject[i] != withoutObject[i])
                                groundDiffers++;
                        }
                        if (share == 0.25f && objectShown > 0) partEarly++;
                        if (share == 0.75f && objectShown < objectTotal) partLate++;
                        if (share == 0.5f)
                        {
                            middleShown += objectShown;
                            middleTotal += objectTotal;
                            if (beforeShown > 0 && beforeShown < objectTotal) splitBefore++;
                        }
                    }
            }
            Check($"small objects: nothing of it has turned well before the patches reach its middle ({partEarly} of 400 tiles), all of it well after ({partLate} not done)", partEarly == 0 && partLate == 0);
            Check($"small objects: when the patches reach its middle, about half of it has turned ({middleShown * 100 / Math.Max(1, middleTotal)}%), on its own timing (a patch edge cut it in {splitBefore} of 400 tiles before)", middleShown * 10 >= middleTotal * 3 && middleShown * 10 <= middleTotal * 7 && splitBefore > 0);
            Check($"small objects: it turns in clumps, not specks ({specks} lone pixels of {middleShown})", specks * 20 <= middleShown);
            Check($"small objects: the ground around it in the tile still follows the patches exactly as before ({groundDiffers} pixels differ)", groundDiffers == 0);
            Check($"small objects: no darker patch edge across the object ({shadedObject} shaded pixels)", shadedObject == 0);

            // a part the object loses as it changes (like the leaves of a bush) shows the ground the way it is now, not changed early
            var potNow = new Microsoft.Xna.Framework.Color[256];
            var potNext = new Microsoft.Xna.Framework.Color[256];
            var potMask = new bool[256];
            var below = new Microsoft.Xna.Framework.Color[256];
            var belowNow = new Microsoft.Xna.Framework.Color[256];
            for (int i = 0; i < 256; i++)
            {
                potNow[i] = leafFall; // all of it goes in winter
                potNext[i] = clear;
                potMask[i] = true;
                below[i] = snowWhite;   // the ground in its winter look
                belowNow[i] = grass;    // the ground as it is now
            }
            var potOut = new Microsoft.Xna.Framework.Color[256];
            float potThreshold = SeasonTileLayer.GetThreshold(0.3f); // the whole pot has turned (its clumps turn by 0.2), the ground partly
            bool groundRight = true;
            int groundTurned = 0;
            for (int ty = 0; ty < 6; ty++)
                for (int tx = 0; tx < 6; tx++)
                {
                    SeasonTileLayer.ComposeTile(potNext, 16, 0, 0, potNow, null, 0, tx, ty, seed, potThreshold, true, 0f, null, mask18, false, potOut, out _, out _, below, objectMask: potMask, objectShare: 0f, belowNow: belowNow);
                    for (int i = 0; i < 256; i++)
                    {
                        bool groundShows = PatchField.Get(seed, tx * 16 + i % 16, ty * 16 + i / 16) < potThreshold;
                        if (groundShows) groundTurned++;
                        groundRight &= potOut[i] == (groundShows ? snowWhite : grass);
                    }
                }
            Check($"small objects: a part it loses shows the ground as it is now where the patches haven't reached, and changed where they have ({groundTurned} of {36 * 256} pixels changed)", groundRight && groundTurned > 0 && groundTurned < 36 * 256);

            // late fall with a less snowy winter: in a bare patch, a snowy edge's rock face still gets its snow; only the snow lying on
            // the ground stays away (it used to stay autumn until winter 1, then jump)
            var lipWinter = new Microsoft.Xna.Framework.Color[256];
            var lipFall = new Microsoft.Xna.Framework.Color[256];
            var lipMask = new bool[256];
            for (int i = 0; i < 256; i++)
            {
                lipMask[i] = i < 64;
                lipWinter[i] = i < 64 ? snowWhite : C(72, 115, 182);
                lipFall[i] = i < 64 ? grass : C(120, 80, 50);
            }
            float bareAt = SeasonTileLayer.GetThreshold(1f - 0.3f);
            var lipOut = new Microsoft.Xna.Framework.Color[256];
            long faceInBare = 0, faceInBareShown = 0, lipInBareShown = 0;
            for (int ty = 0; ty < 30; ty++)
                for (int tx = 0; tx < 30; tx++)
                {
                    SeasonTileLayer.ComposeTile(lipWinter, 16, 0, 0, lipFall, null, 0, tx, ty, seed, SeasonTileLayer.GetThreshold(1f) + 1f, true, 0f, null, mask18, false, lipOut, out _, out _, null, bareAt, false, false, bareMask: lipMask);
                    for (int i = 0; i < 256; i++)
                    {
                        bool bareHere = PatchField.Get(seed, tx * 16 + i % 16, ty * 16 + i / 16) >= bareAt;
                        if (!bareHere) continue;
                        if (i >= 64) { faceInBare++; if (lipOut[i].A > 0) faceInBareShown++; }
                        else if (lipOut[i].A > 0) lipInBareShown++;
                    }
                }
            Check($"late fall, less snowy winter: in a bare patch the rock face of a snowy edge gets its snow ({faceInBareShown} of {faceInBare} pixels) and the snow on the ground doesn't ({lipInBareShown})", faceInBare > 0 && faceInBareShown == faceInBare && lipInBareShown == 0);

            // the setting
            ModConfig settings = new();
            TransitionInfo fall26 = TransitionSchedule.Get(Season.Fall, 26, 7, 3);
            VanillaWeather sunny = default;
            Check("settings: trees and small things change bit by bit by default, and the setting is passed to the map overlay",
                settings.ChangeObjectsBitByBit && SeasonTileLayer.ComputeTarget(fall26, settings, sunny).ObjectClumps
                && !SeasonTileLayer.ComputeTarget(fall26, new ModConfig { ChangeObjectsBitByBit = false }, sunny).ObjectClumps);
            Check("settings: in the middle of a less snowy winter (only bare patches) no small things change",
                !SeasonTileLayer.ComputeTarget(TransitionSchedule.Get(Season.Winter, 10, 7, 3), new ModConfig { LessSnowyWinter = true }, sunny).ObjectClumps);
        }

        // 13. footprints in the snow
        {
            // walking right one game pixel a tick: a print every stride, alternating feet either side of the trail
            float distance = 0f;
            bool left = false;
            var prints = new System.Collections.Generic.List<(Microsoft.Xna.Framework.Point At, bool Sideways, bool Left)>();
            var feet = new Microsoft.Xna.Framework.Vector2(100f, 200f);
            for (int tick = 0; tick < 60; tick++)
            {
                var move = new Microsoft.Xna.Framework.Vector2(1f, 0f);
                feet += move;
                if (FootprintLayer.TryStep(feet, move, ref distance, ref left, FootprintLayer.PersonStride, out Microsoft.Xna.Framework.Point at, out bool sideways))
                    prints.Add((at, sideways, left));
            }
            bool spaced = prints.Count == 6;
            for (int i = 1; i < prints.Count; i++)
                spaced &= Math.Abs(prints[i].At.X - prints[i - 1].At.X - (int)FootprintLayer.PersonStride) <= 1;
            bool alternating = prints.Count > 1;
            for (int i = 0; i < prints.Count; i++)
                alternating &= prints[i].Sideways && prints[i].At.Y == 200 + (prints[i].Left ? -2 : 2) && (i == 0 || prints[i].Left != prints[i - 1].Left);
            Check($"footprints: walking 60 pixels leaves a print every {FootprintLayer.PersonStride} pixels ({prints.Count} prints)", spaced);
            Check("footprints: the prints alternate feet, either side of the trail", alternating);

            // walking mostly down counts as walking down; a long jump (a warp) leaves no burst of prints
            distance = 0f;
            bool downLeft = false;
            FootprintLayer.TryStep(new Microsoft.Xna.Framework.Vector2(50f, 50f), new Microsoft.Xna.Framework.Vector2(3f, 9f), ref distance, ref downLeft, FootprintLayer.PersonStride, out Microsoft.Xna.Framework.Point downAt, out bool downSideways);
            float burst = 0f;
            bool burstLeft = false;
            int burstPrints = 0;
            if (FootprintLayer.TryStep(new Microsoft.Xna.Framework.Vector2(0f, 0f), new Microsoft.Xna.Framework.Vector2(15f, 0f), ref burst, ref burstLeft, FootprintLayer.PersonStride, out _, out _)) burstPrints++;
            if (FootprintLayer.TryStep(new Microsoft.Xna.Framework.Vector2(1f, 0f), new Microsoft.Xna.Framework.Vector2(1f, 0f), ref burst, ref burstLeft, FootprintLayer.PersonStride, out _, out _)) burstPrints++;
            Check($"footprints: walking mostly down makes up-and-down prints; a long step doesn't leave a burst (prints {burstPrints})", !downSideways && burstPrints == 1);

            // fading: fresh for most of their life, then fading out
            Check("footprints: a fresh print is clearly visible, fades over its last hours, and is gone at the end of its life",
                Near(FootprintLayer.GetOpacity(0f), FootprintLayer.FreshOpacity)
                && Near(FootprintLayer.GetOpacity(FootprintLayer.LifeMinutes - FootprintLayer.FadeMinutes), FootprintLayer.FreshOpacity)
                && Near(FootprintLayer.GetOpacity(FootprintLayer.LifeMinutes - FootprintLayer.FadeMinutes / 2f), FootprintLayer.FreshOpacity / 2f)
                && FootprintLayer.GetOpacity(FootprintLayer.LifeMinutes) == 0f);

            // the snow test agrees with the patches the map draws (ComposeTile's mask, without specks)
            uint printSeed = GroundLayer.StableHash("Forest");
            var printMask = new bool[18 * 18];
            var printSource = new Microsoft.Xna.Framework.Color[256];
            var printOut = new Microsoft.Xna.Framework.Color[256];
            for (int i = 0; i < 256; i++) printSource[i] = new Microsoft.Xna.Framework.Color(253, 255, 255, 255);
            int agree = 0, disagree = 0;
            var targets = new[]
            {
                new SeasonTileTarget(Season.Winter, ramp: true, nextShare: 0.4f, pathBias: 0f, speckles: false),                                                   // late fall: snow arriving
                new SeasonTileTarget(Season.Spring, ramp: true, nextShare: 0.3f, pathBias: 0f, speckles: false),                                                   // the thaw
                new SeasonTileTarget(Season.Fall, ramp: false, nextShare: 1f, pathBias: 0f, speckles: false, bareShare: 0.3f, groundOnly: true),                  // less snowy winter
                new SeasonTileTarget(Season.Winter, ramp: false, nextShare: 0.6f, pathBias: 0f, speckles: false, bareShare: 0.3f),                                // early spring, last snow
            };
            foreach (SeasonTileTarget target in targets)
            {
                float threshold = target.FromHighEnd ? SeasonTileLayer.GetThreshold(1f - target.NextShare) : SeasonTileLayer.GetThreshold(target.NextShare);
                float bareAt = target.BareShare > 0f ? SeasonTileLayer.GetThreshold(1f - target.BareShare) : float.PositiveInfinity;
                for (int ty = 0; ty < 12; ty++)
                    for (int tx = 0; tx < 12; tx++)
                    {
                        SeasonTileLayer.ComposeTile(printSource, 16, 0, 0, null, null, 0, tx, ty, printSeed, threshold, target.Ramp, 0f, null, printMask, false, printOut, out _, out _, null, bareAt, bareShows: target.OverlaySeason != Season.Winter);
                        for (int row = 0; row < 16; row++)
                            for (int column = 0; column < 16; column++)
                            {
                                bool drawn = printMask[(row + 1) * 18 + column + 1];
                                bool predicted = SeasonTileLayer.IsOverlayShownAt(printSeed, tx * 16 + column, ty * 16 + row, target, bareHere: target.BareShare > 0f);
                                if (drawn == predicted) agree++; else disagree++;
                            }
                    }
            }
            Check($"footprints: the snow test matches the map's own patches exactly ({agree} pixels agree, {disagree} don't)", disagree == 0 && agree > 0);
            Check("footprints: nothing shows the other season without a seasonal change", !SeasonTileLayer.IsOverlayShownAt(printSeed, 5, 5, SeasonTileTarget.None, bareHere: true));

            // the setting and the sprites
            Check("settings: footprints are on by default", new ModConfig().EnableFootprints);
            Check("settings: worn paths in the snow are on by default", new ModConfig().EnableSnowPaths);
            Check("ground sheet has the three print sprites (80x16)", SpriteFactory.Ground.Width == 80 && SpriteFactory.Ground.CellCount == 5
                && SpriteFactory.Ground.GetSourceRect(SpriteFactory.GroundFootprintUp) == new Microsoft.Xna.Framework.Rectangle(32, 0, 16, 16)
                && SpriteFactory.Ground.GetSourceRect(SpriteFactory.GroundPawPrint) == new Microsoft.Xna.Framework.Rectangle(64, 0, 16, 16));
        }

        // 8. stable hashing
        Check("hash is deterministic", GroundLayer.Hash(123u, 4, 5, 0) == GroundLayer.Hash(123u, 4, 5, 0) && GroundLayer.Hash(123u, 4, 5, 0) != GroundLayer.Hash(123u, 5, 4, 0));
        Console.WriteLine($"parity: StableHash(Farm)={GroundLayer.StableHash("Farm")} Hash(seed,3,7,0)={GroundLayer.Hash(GroundLayer.StableHash("Farm"), 3, 7, 0)} Hash(seed,-2,11,99)={GroundLayer.Hash(GroundLayer.StableHash("Farm"), -2, 11, 99)}");

        // describe helpers don't throw
        Console.WriteLine("describe: " + fall28.Describe() + " | " + SeasonTileLayer.Describe(SeasonTileLayer.ComputeTarget(fall28, config, sun)) + " | " + SeasonTileLayer.Describe(SeasonTileLayer.ComputeTarget(winter1, config, sun)));

        Console.WriteLine($"{Checks - Failures}/{Checks} checks passed");
        return Failures == 0 ? 0 : 1;
    }

    private static void Expect(string name, in TransitionInfo info, ModConfig config, in VanillaWeather weather, int snowCount = 0, int sleet = 0, int leaves = 0, int petals = 0, LeafPalette? palette = null)
    {
        ParticleTargets t = ParticleLayer.ComputeTargets(info, config, weather);
        bool ok = t.Snow == snowCount && t.Sleet == sleet && t.Leaves == leaves && t.Petals == petals && (palette is null || t.LeafPalette == palette.Value);
        Check($"{name} (got snow {t.Snow}, sleet {t.Sleet}, leaves {t.Leaves} {t.LeafPalette}, petals {t.Petals})", ok);
    }

    private static void ExpectGround(string name, in TransitionInfo info, ModConfig config, in VanillaWeather weather, GroundCoverKind kind, float coverage, LeafPalette? palette = null)
    {
        GroundCoverTarget target = GroundLayer.ComputeTarget(info, config, weather);
        bool ok = target.Kind == kind && MathF.Abs(target.Coverage - coverage) < 0.001f && (palette is null || target.LeafPalette == palette.Value);
        Check($"{name} (got {target.Kind} {target.Coverage:0.000})", ok);
    }

    private static void ExpectTiles(string name, in TransitionInfo info, ModConfig config, in VanillaWeather weather, Season overlay, bool ramp, float nextShare, float overlayShare, float pathBias, bool speckles)
    {
        SeasonTileTarget target = SeasonTileLayer.ComputeTarget(info, config, weather);
        bool ok = target.Active && target.OverlaySeason == overlay && target.Ramp == ramp && Near(target.NextShare, nextShare) && Near(target.OverlayShare, overlayShare) && Near(target.PathBias, pathBias) && target.Speckles == speckles;
        Check($"{name} (got {target.OverlaySeason} ramp={target.Ramp} next={target.NextShare:0.000} overlay={target.OverlayShare:0.000} path={target.PathBias:0.00} speckles={target.Speckles})", ok);
    }

    private static bool Near(float a, float b)
    {
        return MathF.Abs(a - b) < 0.0005f;
    }

    private static void Check(string name, bool ok)
    {
        Checks++;
        if (!ok)
        {
            Failures++;
            Console.WriteLine("FAIL " + Prefix + name);
        }
        else
            Console.WriteLine("ok   " + Prefix + name);
    }
}
