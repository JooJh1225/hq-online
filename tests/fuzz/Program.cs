// Tests for what reads network messages: Wire (the byte reader/writer) and Rules (the allow-list
// for what a host may change, and the parsers for globals and seats).
//
//   dotnet run -c Release -- [iterations] [seed]
//
// 1. Round trips: every value written reads back the same (floats bit for bit, NaN included).
// 2. FloatBits matches the real IEEE-754 bits for random and special floats.
// 3. Fuzzing: random bytes, and valid messages with bytes flipped, cut short or grown, go through
//    every parser. The only exception allowed is WireException (the message is dropped); anything
//    else (index out of range, null, overflow, out of memory) fails the run. Each parse must also
//    finish quickly and never read past the message.
// 4. The allow-list accepts what the game sends and refuses the rest.
// Exit code 0 = all passed.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using HQOnline;

static class Program
{
    static int failures;
    static Random rng;

    static void Check(bool ok, string what)
    {
        if (ok) return;
        failures++;
        if (failures <= 30) Console.WriteLine("FAIL " + what);
    }

    static int Main(string[] args)
    {
        int iterations = args.Length > 0 ? int.Parse(args[0]) : 200000;
        int seed = args.Length > 1 ? int.Parse(args[1]) : 12345;
        rng = new Random(seed);
        var sw = Stopwatch.StartNew();

        FloatBitsTests();
        RoundTrips(2000);
        RulesTests();
        Fuzz(iterations);

        Console.WriteLine((failures == 0 ? "PASS" : "FAILED: " + failures + " checks") + " (" + iterations + " fuzz cases, seed " + seed + ", " + sw.ElapsedMilliseconds + " ms)");
        return failures == 0 ? 0 : 1;
    }

    // ---------- 1, 2 ----------
    static void FloatBitsTests()
    {
        var specials = new List<float> { 0f, -0f, 1f, -1f, float.Epsilon, -float.Epsilon, float.MaxValue, float.MinValue,
            float.PositiveInfinity, float.NegativeInfinity, float.NaN, 1.17549435e-38f, 1.17549421e-38f, 3.4e-40f, 0.1f, 1e-45f, 16777217f };
        for (int i = 0; i < 200000; i++)
        {
            int bits = rng.Next() ^ (rng.Next() << 16);
            specials.Add(BitConverter.Int32BitsToSingle(bits));
        }
        foreach (var f in specials)
        {
            uint want = (uint)BitConverter.SingleToInt32Bits(f), got = Wire.FloatBits(f);
            if (float.IsNaN(f)) Check(float.IsNaN(BitConverter.Int32BitsToSingle((int)got)) && (got & 0x80000000u) == (want & 0x80000000u), "FloatBits NaN " + want.ToString("X8") + " -> " + got.ToString("X8"));
            else Check(want == got, "FloatBits " + f.ToString("R") + ": want " + want.ToString("X8") + ", got " + got.ToString("X8"));
        }
    }

    static void RoundTrips(int n)
    {
        for (int k = 0; k < n; k++)
        {
            var w = new Wire(8);
            byte a = (byte)rng.Next(256); ushort b = (ushort)rng.Next(65536); uint c = (uint)rng.Next() ^ ((uint)rng.Next() << 16);
            ulong d = ((ulong)c << 32) | (uint)rng.Next(); short e = (short)rng.Next(-32768, 32768);
            float f = BitConverter.Int32BitsToSingle(rng.Next()); double g = rng.NextDouble() * 1e6 - 5e5;
            string s = RandomString(rng.Next(0, 50));
            w.U8(a); w.U16(b); w.U32(c); w.U64(d); w.I16(e); w.F32(f); w.F64(g); w.Str(s);
            var r = new Wire(w.Buf) { Len = w.Pos };
            Check(r.RU8() == a, "U8"); Check(r.RU16() == b, "U16"); Check(r.RU32() == c, "U32"); Check(r.RU64() == d, "U64"); Check(r.RI16() == e, "I16");
            float rf = r.RF32();
            Check(BitConverter.SingleToInt32Bits(rf) == BitConverter.SingleToInt32Bits(f) || (float.IsNaN(rf) && float.IsNaN(f)), "F32 " + f.ToString("R"));
            Check(r.RF64() == g, "F64"); Check(r.RStr() == s, "Str"); Check(r.Left == 0, "Left after round trip");
        }
        // A string longer than MaxString is cut to MaxString.
        var lw = new Wire(16); lw.Str(new string('x', Wire.MaxString + 10));
        var lr = new Wire(lw.Buf) { Len = lw.Pos };
        Check(lr.RStr().Length == Wire.MaxString, "long string cut to MaxString");
        // Players' numbers: known values, unknown (-1) and out-of-range ones.
        var sw = new Wire(8);
        Rules.WriteStats(sw, new[] { new SeatStat { Id = 76561198000000001UL, Ping = 45, Loss = 3, Input = 82 }, new SeatStat { Id = 76561198000000002UL, Ping = -1, Loss = -1, Input = 100000 } });
        var sr = new Wire(sw.Buf) { Len = sw.Pos };
        Rules.ReadStats(sr, stats);
        Check(sr.Left == 0, "Left after stats");
        Check(stats[0].Id == 76561198000000001UL && stats[0].Ping == 45 && stats[0].Loss == 3 && stats[0].Input == 82, "stats P1");
        Check(stats[1].Id == 76561198000000002UL && stats[1].Ping == -1 && stats[1].Loss == -1 && stats[1].Input == 0xFFFE, "stats P2 unknown and clamped");
    }

    static string RandomString(int n)
    {
        var c = new char[n];
        for (int i = 0; i < n; i++) c[i] = (char)rng.Next(0, 0xD7FF);
        return new string(c);
    }

    // ---------- 4 ----------
    static void RulesTests()
    {
        Check(Rules.ValueOk(S("FighterLeftResource", "Characters\\CharacterMarfa")), "character resource accepted");
        Check(Rules.ValueOk(S("FighterRightResource", "")), "empty character accepted (the select empties it)");
        Check(!Rules.ValueOk(S("FighterLeftResource", "Characters\\..\\..\\Evil")), "path in character refused");
        Check(!Rules.ValueOk(S("FighterLeftResource", "Prefabs\\Bomb")), "other resource refused");
        Check(Rules.ValueOk(S("NewLevelName", "003SteppeScene")), "known stage accepted");
        Check(!Rules.ValueOk(S("NewLevelName", "TempMenu")), "menu as stage refused");
        Check(!Rules.ValueOk(S("NewLevelName", "Credits")), "unknown scene refused");
        Check(Rules.IsStage("DeskiArena") && !Rules.IsStage("LevelSelect"), "IsStage");
        Check(Rules.AddStage("016_NewStage") && Rules.IsStage("016_NewStage"), "AddStage");
        Check(!Rules.AddStage("bad/name") && !Rules.AddStage(""), "AddStage refuses odd names");
        Check(!Rules.ValueOk(new GlobalValue { Kind = 's', Name = "SomethingElse", S = "x" }), "unknown global refused");
        Check(!Rules.ValueOk(new GlobalValue { Kind = 'i', Name = "FighterLeftResource" }), "wrong kind refused");
        Check(Rules.ValueOk(new GlobalValue { Kind = 'f', Name = "GlobalDamageMulitplier", F = 1.5f }), "float rule accepted");
        Check(!Rules.ValueOk(new GlobalValue { Kind = 'f', Name = "GlobalDamageMulitplier", F = float.NaN }), "NaN refused");
        Check(!Rules.ValueOk(new GlobalValue { Kind = 'f', Name = "GlobalDamageMulitplier", F = float.PositiveInfinity }), "infinity refused");
        Check(Rules.ValueOk(new GlobalValue { Kind = 'i', Name = "Rounds", I = 3 }), "int accepted");
        Check(!Rules.ValueOk(new GlobalValue { Kind = 'i', Name = "Rounds", I = int.MaxValue }), "huge int refused");
        Check(Rules.ValueOk(S("FighterLeftCustomString", "Default")), "skin name accepted");
        Check(!Rules.ValueOk(S("FighterLeftCustomString", "a\u0001b")), "control character refused");
        Check(!Rules.ValueOk(S("AIType", new string('a', 65))), "long text refused");
        Check(Rules.CharacterName("Krzywonos") && !Rules.CharacterName("Krzy wonos") && !Rules.CharacterName(""), "CharacterName");
        foreach (var list in new[] { Rules.SetupGlobals, Rules.RuleGlobals, Rules.RoundGlobals, Rules.ScoreGlobals })
            foreach (var e in list) Check(Rules.GlobalAllowed(e[0], e.Substring(2)), "listed global allowed: " + e);
    }

    static GlobalValue S(string name, string v) { return new GlobalValue { Kind = 's', Name = name, S = v }; }

    // ---------- 3 ----------
    static readonly List<GlobalValue> globals = new List<GlobalValue>();
    static readonly ulong[] seats = new ulong[2];
    static readonly SeatStat[] stats = new SeatStat[2];
    static readonly List<ulong> line = new List<ulong>(), spec = new List<ulong>();

    // Valid messages to start mutating from.
    static byte[] ValidGlobals()
    {
        var w = new Wire(256);
        var all = new List<string>(Rules.SetupGlobals); all.AddRange(Rules.RuleGlobals);
        w.U8((byte)all.Count);
        foreach (var e in all)
        {
            char k = e[0]; w.U8((byte)k); w.Str(e.Substring(2));
            switch (k)
            {
                case 's': w.Str(e.Contains("Resource") ? "Characters\\CharacterSava" : e.Contains("Level") ? "004Podest" : "Default"); break;
                case 'i': w.U32((uint)rng.Next(0, 10)); break;
                case 'b': w.U8((byte)rng.Next(2)); break;
                default: w.F32((float)rng.NextDouble()); break;
            }
        }
        return Cut(w);
    }

    static byte[] ValidSeats()
    {
        var w = new Wire(64);
        w.U64(76561198000000001UL); w.U64(76561198000000002UL);
        int n = rng.Next(0, 7); w.U8((byte)n); for (int i = 0; i < n; i++) w.U64(76561198000000010UL + (ulong)i);
        int k = rng.Next(0, 3); w.U8((byte)k); for (int i = 0; i < k; i++) w.U64(76561198000000100UL + (ulong)i);
        return Cut(w);
    }

    static byte[] Cut(Wire w) { var b = new byte[w.Pos]; Array.Copy(w.Buf, b, w.Pos); return b; }

    static byte[] Mutate(byte[] src)
    {
        var b = (byte[])src.Clone();
        switch (rng.Next(5))
        {
            case 0: { int n = 1 + rng.Next(8); for (int i = 0; i < n && b.Length > 0; i++) b[rng.Next(b.Length)] = (byte)rng.Next(256); return b; }
            case 1: { if (b.Length == 0) return b; Array.Resize(ref b, rng.Next(b.Length)); return b; }   // cut short
            case 2: { int at = rng.Next(b.Length + 1); var extra = new byte[1 + rng.Next(64)]; rng.NextBytes(extra); var c = new byte[b.Length + extra.Length]; Array.Copy(b, c, at); Array.Copy(extra, 0, c, at, extra.Length); Array.Copy(b, at, c, at + extra.Length, b.Length - at); return c; }
            case 3: { if (b.Length > 0) b[rng.Next(b.Length)] = rng.Next(2) == 0 ? (byte)0xFF : (byte)0x7F; return b; }   // big counts and lengths
            default: { var r = new byte[rng.Next(0, 512)]; rng.NextBytes(r); return r; }
        }
    }

    static void Fuzz(int iterations)
    {
        var parsers = new List<KeyValuePair<string, Action<Wire>>>
        {
            new KeyValuePair<string, Action<Wire>>("globals", r => { Rules.ReadGlobals(r, globals); foreach (var g in globals) Rules.ValueOk(g); }),
            new KeyValuePair<string, Action<Wire>>("seats", r => Rules.ReadSeats(r, seats, line, spec)),
            new KeyValuePair<string, Action<Wire>>("stats", r => { Rules.ReadStats(r, stats); foreach (var s in stats) Check(s.Loss >= -1 && s.Loss <= 100 && s.Ping >= -1 && s.Input >= -1, "stats: out of range"); }),
            new KeyValuePair<string, Action<Wire>>("primitives", r => { while (r.Left > 0) { switch (r.RU8() % 9) { case 0: r.RStr(); break; case 1: r.RU32(); break; case 2: r.RF64(); break; case 3: r.RV3(); break; case 4: r.RQ16(); break; case 5: r.RCount(4, 64); break; case 6: r.RFinite(); break; case 7: r.RU64(); break; default: r.RV16(8000f); break; } } }),
        };
        var seeds = new List<byte[]> { ValidGlobals(), ValidSeats() };
        long longest = 0;
        var t = new Stopwatch();
        for (int i = 0; i < iterations; i++)
        {
            byte[] data = rng.Next(4) == 0 ? Mutate(new byte[0]) : Mutate(rng.Next(3) == 0 ? (rng.Next(2) == 0 ? ValidGlobals() : ValidSeats()) : seeds[rng.Next(seeds.Count)]);
            var p = parsers[rng.Next(parsers.Count)];
            // Read from a larger reused buffer with Len set, as SteamLink.Handle does: nothing past
            // Len may be read (the tail is filled with a marker that would show up).
            var buf = new byte[data.Length + 32];
            Array.Copy(data, buf, data.Length);
            for (int k = data.Length; k < buf.Length; k++) buf[k] = 0xEE;
            var r = new Wire(buf) { Len = data.Length };
            t.Restart();
            try { p.Value(r); }
            catch (WireException) { }
            catch (Exception e) { Check(false, p.Key + ": " + e.GetType().Name + ": " + e.Message + " on " + BitConverter.ToString(data, 0, Math.Min(data.Length, 48))); }
            t.Stop();
            Check(r.Pos <= data.Length, p.Key + ": read past the message (" + r.Pos + " > " + data.Length + ")");
            if (t.ElapsedMilliseconds > longest) longest = t.ElapsedMilliseconds;
            if (p.Key == "globals") foreach (var g in globals) Check(g.Name == null || g.Name.Length <= Wire.MaxString, "globals: name too long");
            if (p.Key == "seats") Check(line.Count <= 32 && spec.Count <= 32, "seats: too many");
        }
        Check(longest < 200, "a single parse took " + longest + " ms");
    }
}
