// What the host may change on the other games: an allow-list.
//
// A member's game follows the host: it sets the host's match settings (PlayMaker global variables)
// and loads the host's stage. Up to 0.12.5 any global named in the message was set and any scene
// name was loaded. A modified host could not run code that way, but it could break or crash the
// other games. Now:
//   - only the globals in the lists below can be set, each only with its own type;
//   - text values are checked: characters must be "Characters\Character<letters/digits>", a stage
//     must be one of the game's stages (Stages, plus any the game's own stage select offers on this
//     PC, AddStage), other text is short and plain;
//   - numbers must be real numbers (no NaN/infinity) within a sane range.
// Anything else in a message is skipped and counted (Match logs it).
//
// Pure C#, no Unity: tests/fuzz checks it together with Wire.
using System;
using System.Collections.Generic;

namespace HQOnline
{
    public struct GlobalValue
    {
        public char Kind;     // s string, i int, b bool, f float
        public string Name;
        public string S;
        public int I;
        public bool B;
        public float F;
    }

    // One player's connection numbers (NetStats); -1 = unknown.
    public struct SeatStat
    {
        public ulong Id;      // Steam id of the player in the seat
        public int Ping;      // ms
        public int Loss;      // %
        public int Input;     // input delay, ms
    }

    public static class Rules
    {
        // kind:name. Match settings sent when a match loads (Setup).
        public static readonly string[] SetupGlobals = {
            "s:FighterLeftResource", "s:FighterRightResource", "s:FighterLeftCustomString", "s:FighterRightCustomString",
            "b:FighterLeftIsCustom", "b:FighterRightIsCustom", "b:FighterLeftIsAI", "b:FighteRightIsAI", "s:AIType",
            "s:NewLevelName", "s:LevelName", "i:SelectedLevel", "i:Rounds", "i:SwapSidesMode", "f:DistanceFighters",
            "i:BladeRigidbodyMode", "i:SimulationUpdateMode", "i:SimAttackDelayLevel", "b:EasyModeAttacks", "b:EasyModeDistance",
            "b:isArcade", "b:isArcadeMode", "b:isTrainingAI", "b:isBuildingMode",
            "i:RoundsLeftPlayer", "i:RoundsRightPlayer", "i:LeftBattlesWon", "i:RightBattlesWon" };
        // Rules and tuning that change what a hit does. The member's own values are put back when
        // the match ends (Match.RestoreRules).
        public static readonly string[] RuleGlobals = {
            "f:GlobalDamageMulitplier", "f:GlobalEnemyDamageMult", "f:RagdollStrength", "b:isBladeWeakMechanic", "b:isDynamicMuscles",
            "b:isROWRules", "b:isScoredDoubleKills", "b:isNoGrab", "b:isNoMutilation", "b:WoodenSwords", "b:WoodenSwordsPlastic",
            "b:WoodenSwordsSteel", "b:WoodenLarp", "b:NoSlomo", "b:OriginalFeeling", "f:AttackCancelCooldown", "b:isNoActiveCancel",
            "b:isOnActiveCancelRuleEnabled", "b:AlwaysHasBlockedDelay", "f:GlobalHasBlockedDelay", "f:GlobalImpactDelay", "f:SimAttackDelay",
            "b:InfiniteStamina", "b:isInfiniteDuels", "b:Endless", "f:ZeroMusclesTime", "b:isDoubleCheckBlades", "f:MaxVelocity",
            "b:isFeetStabilization", "i:RoundsWooden", "i:ScoreWooden", "i:RightScoreWooden", "i:LeftScore", "i:RightScore",
            "f:AttackHomingMultiplier", "f:WalkingHomingMultiplier", "f:SlomoCombatLimit", "f:SlomoCombatTime", "b:isSlomoCombat" };
        public static readonly string[] RoundGlobals = { "i:RoundsLeftPlayer", "i:RoundsRightPlayer", "i:LeftBattlesWon", "i:RightBattlesWon" };
        // Counters only the host changes during a fight (Msg.Score).
        public static readonly string[] ScoreGlobals = { "i:RoundsLeftPlayer", "i:RoundsRightPlayer", "i:LeftBattlesWon", "i:RightBattlesWon",
            "i:LeftScore", "i:RightScore", "i:ScoreWooden", "i:RightScoreWooden" };

        // The stages of the game's own stage select (its random-stage list, dump of 12-06).
        public static readonly string[] Stages = {
            "001RandomMeadowScene", "002SnowHutScene", "003SteppeScene", "004Podest", "006Zameczek", "010Highlands",
            "014_HamerniaFight", "015_GaleraScene", "03WisielcowScene", "07WilczycaScene", "09Cerkiew", "101TopMap_01",
            "ChrzeszczatyJar", "DeskiArena", "ExampleArena", "ExampleArena3", "MiniquestJacek_Przemysl", "PiwniczkaScene",
            "Stajnia", "SzkolaSzermierki" };
        public const string CharacterPrefix = "Characters\\Character";

        static readonly Dictionary<string, char> kinds = new Dictionary<string, char>();
        static readonly HashSet<string> stages = new HashSet<string>(StringComparer.Ordinal);

        static Rules()
        {
            foreach (var list in new[] { SetupGlobals, RuleGlobals, RoundGlobals, ScoreGlobals })
                foreach (var e in list) kinds[e.Substring(2)] = e[0];
            foreach (var s in Stages) stages.Add(s);
        }

        // A stage this game's own stage select offers (a game update may add some); true if new.
        public static bool AddStage(string name) { return Plain(name, 64) && stages.Add(name); }
        public static bool IsStage(string name) { return name != null && stages.Contains(name); }
        public static int StageCount { get { return stages.Count; } }

        public static bool GlobalAllowed(char kind, string name)
        {
            char k;
            return name != null && kinds.TryGetValue(name, out k) && k == kind;
        }

        // Letters, digits, '_' and spaces only, 1..max characters.
        public static bool Plain(string s, int max)
        {
            if (string.IsNullOrEmpty(s) || s.Length > max) return false;
            foreach (char c in s) if (!(char.IsLetterOrDigit(c) || c == '_' || c == ' ') || c > 0x7E) return false;
            return true;
        }

        // Any short text without control characters.
        public static bool Printable(string s, int max)
        {
            if (s == null || s.Length > max) return false;
            foreach (char c in s) if (c < 0x20 || c == 0x7F) return false;
            return true;
        }

        // A character name as in the resource "Characters\Character<name>".
        public static bool CharacterName(string p) { return Plain(p, 40) && p.IndexOf(' ') < 0; }

        public static bool CharacterResource(string s)
        {
            return s != null && s.StartsWith(CharacterPrefix, StringComparison.Ordinal) && CharacterName(s.Substring(CharacterPrefix.Length));
        }

        // Whether a value the host sent for an allowed global may be set. Empty texts are allowed
        // where the game itself empties them (the character select clears the fighters).
        public static bool ValueOk(GlobalValue v)
        {
            if (!GlobalAllowed(v.Kind, v.Name)) return false;
            switch (v.Kind)
            {
                case 's':
                    {
                        string s = v.S ?? "";
                        switch (v.Name)
                        {
                            case "FighterLeftResource":
                            case "FighterRightResource": return s.Length == 0 || CharacterResource(s);
                            case "NewLevelName":
                            case "LevelName": return s.Length == 0 || IsStage(s);
                            default: return Printable(s, 64);   // skin names, AI type
                        }
                    }
                case 'i': return v.I >= -1000000 && v.I <= 1000000;
                case 'f': return !float.IsNaN(v.F) && !float.IsInfinity(v.F) && v.F >= -1e6f && v.F <= 1e6f;
                default: return true;
            }
        }

        // Reads a globals block (count, then kind, name, value each) as WriteGlobals wrote it.
        // Reading checks only the layout; ValueOk decides what is set.
        public static int ReadGlobals(Wire r, List<GlobalValue> into)
        {
            into.Clear();
            int n = r.RCount(4, 255);   // each entry: kind + name length + value, at least 4 bytes
            for (int i = 0; i < n; i++)
            {
                var v = new GlobalValue { Kind = (char)r.RU8(), Name = r.RStr() };
                switch (v.Kind)
                {
                    case 's': v.S = r.RStr(); break;
                    case 'i': v.I = (int)r.RU32(); break;
                    case 'b': v.B = r.RU8() != 0; break;
                    case 'f': v.F = r.RF32(); break;
                    default: throw new WireException("unknown global kind " + (int)v.Kind);
                }
                into.Add(v);
            }
            return n;
        }

        // Msg.Seats: P1, P2, the waiting line and the spectators (Steam ids). Ids are 64-bit.
        public static void ReadSeats(Wire r, ulong[] seats, List<ulong> line, List<ulong> spectators)
        {
            line.Clear(); spectators.Clear();
            seats[0] = r.RU64(); seats[1] = r.RU64();
            int n = r.RCount(8, 32);
            for (int i = 0; i < n; i++) line.Add(r.RU64());
            if (r.Left >= 1) { int k = r.RCount(8, 32); for (int i = 0; i < k; i++) spectators.Add(r.RU64()); }
        }

        // Msg.Stats: P1's and P2's numbers. Unknown is all bits set.
        public static void WriteStats(Wire w, SeatStat[] seats)
        {
            for (int i = 0; i < 2; i++)
            {
                w.U64(seats[i].Id);
                w.U16(Ms(seats[i].Ping));
                w.U8((byte)(seats[i].Loss < 0 ? 255 : Math.Min(seats[i].Loss, 100)));
                w.U16(Ms(seats[i].Input));
            }
        }
        static ushort Ms(int v) { return (ushort)(v < 0 ? 0xFFFF : Math.Min(v, 0xFFFE)); }

        public static void ReadStats(Wire r, SeatStat[] seats)
        {
            for (int i = 0; i < 2; i++)
            {
                seats[i].Id = r.RU64();
                int ping = r.RU16(), loss = r.RU8(), input = r.RU16();
                seats[i].Ping = ping == 0xFFFF ? -1 : ping;
                seats[i].Loss = loss == 255 ? -1 : Math.Min(loss, 100);
                seats[i].Input = input == 0xFFFF ? -1 : input;
            }
        }
    }
}
