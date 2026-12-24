// Rough online match: the host plays the real fight, the guest's game shows the same fight.
//
// Flow (the host decides everything):
//   host loads LoadingLevelSpawnChars -> Setup(globals, seq): the guest sets the same globals and
//       loads LoadingLevelSpawnChars too, which brings it to the same fight scene.
//   host's camera/spawn FSM enters Restart, or its fight scene (re)loads -> FightLoad(seq, scene,
//       round counters): the guest reloads the fight scene (new round).
//   host leaves the fight for anything else -> MatchOver: the guest goes back to TempMenu.
// In the fight:
//   host: P1 reads local Rewired players 0+1 (keyboard or pad) through a feed, P2 reads the guest's
//       input (NetInput.Feed). Every physics step the host sends both inputs and, per fighter, the
//       root/puppet/target transforms and the 15 muscle bodies (hips position in full, the others
//       as 16-bit offsets from it, rotations as 16-bit quaternions: ~680 bytes, one packet).
//   guest: both fighters read those inputs (animations and FSMs follow), and every physics step
//       their bodies are snapped to the host's, played back 1 to 5 steps behind (adaptive) and interpolated;
//       body velocities come from the two snapshots around the playback point. When snapshots run
//       out the guest holds the newest one instead of running ahead.
//       Its own hit detectors and scene loads (RestartLevel/LoadLevel in FighterSetup FSMs) are
//       turned off so only the host decides hits and ends rounds; its time scale follows the
//       host's (so the host's slow motion shows too). Blood and hit sounds of the host's hits are
//       not reproduced yet.
using System;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using RootMotion.Dynamics;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HQOnline
{
    public static class Match
    {
        const string LoadingScene = "LoadingLevelSpawnChars", MenuScene = "TempMenu";
        // Guest playback, in physics steps behind the newest snapshot. Each time the snapshots run
        // out (a visible hitch) it grows by 0.5. Every 2 s it looks at the smallest margin it had
        // (newest - playback point) and gives back what was never needed, keeping 0.4 steps spare.
        // 0.8.0 kept 2.0 at least and gave back 0.25 per 5 s: 0.8.0 test, delay 2.0 = 71 ms input
        // delay, +14 ms per step, ping 4 ms, no gaps.
        // 0.9.1 test: delay 1.0 = 49 ms input delay, but 1 to 7 "holds" (a frozen step) in a quarter of
        // the 5 s windows with no packet gap at all: arrival jitter of under a step. Since 0.9.2 a
        // late snapshot is bridged by carrying the last motion on (up to MaxExtra steps); only a
        // longer gap holds and adds 0.5, and more than 3 bridged steps in 2 s add 0.25.
        const float MinDelay = 0.5f, StartDelay = 1f, MaxDelay = 5f, Spare = 0.4f, MaxExtra = 2f;
        static int shortMisses, extraps;
        static bool extrapolating;
        static float delay = StartDelay;
        static int calmSteps;
        static float minMargin = 99f;
        const float RelScale = 8000f;   // muscle offsets from the hips: 1/8 mm steps, up to 4 m
        const float StatsEvery = 5f;

        // The globals each message carries: the lists are also what a member accepts (Rules).
        static readonly string[] SetupGlobals = Rules.SetupGlobals, RuleGlobals = Rules.RuleGlobals, RoundGlobals = Rules.RoundGlobals;
        // Counters only the host may change during a fight. The guest's own FSMs added to them too
        // (camera FSM "Leftwon"/"RightWon" IntAdd after a replayed death), on top of the host's
        // values: its count ran ahead, "AnyoneWon?" fired every round and the guest got the
        // Rematch screen each round, battles won stuck (12-06 test). Now those adds are taken out
        // on the guest and the host sends the counters whenever one changes (Msg.Score).
        static readonly string[] ScoreGlobals = Rules.ScoreGlobals;
        static readonly HashSet<string> ScoreNames = new HashSet<string> { "RoundsLeftPlayer", "RoundsRightPlayer", "LeftBattlesWon", "RightBattlesWon",
            "LeftScore", "RightScore", "ScoreWooden", "RightScoreWooden" };
        static readonly int[] sentScore = new int[8];
        static bool scoreSent;
        static float scoreCheckAt;

        // Host, every frame while linked: send the counters when any of them changed.
        static void HostScore(SteamLink net)
        {
            if (Now < scoreCheckAt) return;
            scoreCheckAt = Now + 0.05f;
            var g = FsmVariables.GlobalVariables;
            bool changed = !scoreSent;
            int wasLeft = sentScore[2], wasRight = sentScore[3];
            for (int i = 0; i < ScoreGlobals.Length; i++)
            {
                var v = g.FindFsmInt(ScoreGlobals[i].Substring(2));
                int x = v != null ? v.Value : 0;
                if (x != sentScore[i]) { sentScore[i] = x; changed = true; }
            }
            if (!changed) return;
            if (sentScore[2] == wasLeft + 1) Rotation.BattleWon(net, 0);
            else if (sentScore[3] == wasRight + 1) Rotation.BattleWon(net, 1);
            scoreSent = true;
            tx.Reset(); tx.U8(Msg.Score); WriteGlobals(ScoreGlobals);
            net.Send(tx, 1, true);
            Log("score: rounds " + sentScore[0] + "-" + sentScore[1] + ", battles " + sentScore[2] + "-" + sentScore[3]);
        }

        // ---------- the guest picks its own character ----------
        // The guest chooses in the online panel; the host puts it in the P2 (right) slot when the
        // match loads, whatever was chosen for P2 on the host's own character screen.
        public static readonly string[] Characters = {
            "Dydynski", "Dynis", "Goral", "Hajduk", "Jakub", "Janusz", "Krzywonos", "Marfa", "Marie", "Maryna",
            "Prusak", "Sava", "Stary", "Szkot", "Tarnawski", "Turek", "Wloszka", "Zboro", "Zera" };
        public static string FriendPick = "";   // host: what the guest asked for
        static float fullAllowedAt;

        // A character name as in the resource "Characters\Character<name>": letters and digits only.
        public static bool ValidPick(string p) { return Rules.CharacterName(p); }

        public static void SendPick(SteamLink net)
        {
            if (!IsGuest(net)) return;
            tx.Reset(); tx.U8(Msg.Pick); tx.Str(Keys.Pick ?? "");
            net.Send(tx, 1, true);
            Log("sent character pick: " + (Keys.Pick.Length > 0 ? Keys.Pick : "(host chooses)"));
        }

        static void ApplyPick(string when)
        {
            if (FriendPick.Length == 0 || Select.Shared) return;   // Shared: the friend chose on the host's own screen
            var g = FsmVariables.GlobalVariables;
            var res = g.FindFsmString("FighterRightResource");
            if (res == null) return;
            string want = "Characters\\Character" + FriendPick;
            if (res.Value != want) Log("P2 character " + res.Value + " -> " + want + " (friend's pick, " + when + ")");
            else return;
            res.Value = want;
            var c = g.FindFsmBool("FighterRightIsCustom"); if (c != null) c.Value = false;
            var cs = g.FindFsmString("FighterRightCustomString"); if (cs != null) cs.Value = "Default";
            var sk = g.FindFsmObject("SkinBundleRight"); if (sk != null) sk.Value = null;
            var sw = g.FindFsmGameObject("SwordSkinRight"); if (sw != null) sw.Value = null;
        }

        static float Now { get { return Time.realtimeSinceStartup; } }
        static string Active { get { return SceneManager.GetActiveScene().name; } }
        static void Log(string s) { Boot.Log("[match] " + s); }
        static bool IsHost(SteamLink net) { return NetInput.Online(net) && net.Role == NetRole.Host; }
        static bool IsGuest(SteamLink net) { return NetInput.Online(net) && net.Role == NetRole.Guest; }

        static readonly Wire tx = new Wire(8192);
        static int errors;

        // Called from Plugin; one exception must not repeat every physics step.
        static void Guard(Action a, string what)
        {
            if (errors >= 5) return;
            try { a(); }
            catch (Exception e) { errors++; Log(what + " failed (" + errors + "/5): " + e); if (errors >= 5) Log("match sync stopped after repeated errors"); }
        }

        // ---------- fighters ----------
        sealed class Fighter
        {
            public Transform root, puppet, target;
            public PuppetMaster pm;
            public Rigidbody[] rbs;

            public bool Alive { get { return root != null && pm != null; } }

            public static Fighter Find(int playerId)
            {
                var fs = InputSwap.InputFsms(playerId);
                if (fs.Count == 0) return null;
                var root = fs[0].transform.root;
                var pm = root.GetComponentInChildren(typeof(PuppetMaster), true) as PuppetMaster;
                if (pm == null || pm.muscles == null || pm.muscles.Length == 0) return null;
                var f = new Fighter { root = root, pm = pm, puppet = pm.transform.parent, target = pm.targetRoot };
                if (f.puppet == root) f.puppet = null;
                f.rbs = new Rigidbody[pm.muscles.Length];
                for (int i = 0; i < f.rbs.Length; i++)
                {
                    var m = pm.muscles[i];
                    f.rbs[i] = m != null && m.joint ? m.joint.GetComponent<Rigidbody>() : null;
                }
                return f;
            }
        }

        // ---------- scene flow (tracked on both sides; acted on when hosting) ----------
        static bool hostInMatch;
        static string hostFightScene;
        static uint hostSeq, lastSentSeq;

        public static void OnSceneLoaded(SteamLink net, string name)
        {
            hostLinked = false; scoreSent = false; camFsm = null; spawnFsm = null; camState = null; spawnState = null;
            if (lastTimeScale >= 0f) lastTimeScale = 1f;   // until the new round's first snapshot
            guestLinked = false; gf[0] = gf[1] = null; lastSnapAt = -1f; gCam = null; endSince = -1f;
            FsmRemote.Reset();
            if (name == LoadingScene) { loadingSince = Now; fallbackDone = false; }
            if (name == "LevelSelect") { try { LearnStages(); } catch (Exception e) { Log("stage list not read: " + e.Message); } }
            BarrierScene();
            // The guest's own pause menu took it back to the main menu: end the match for both.
            if (IsGuest(net) && guestInMatch && name == MenuScene) { PauseSync.GuestQuit(net); StopAll(); net.EndSession("left the match"); return; }
            if (IsHost(net) && (name == LoadingScene || name == "LevelSelect")) ApplyPick(name);

            if (name == LoadingScene)
            {
                hostInMatch = true; hostFightScene = null;
                if (IsHost(net)) { ForceHuman(); SendSetup(net, hostSeq + 1); }
            }
            else if (hostInMatch && (hostFightScene == null || name == hostFightScene))
            {
                hostFightScene = name; hostSeq++;
                if (IsHost(net)) SendFightLoad(net, hostSeq, "loaded");
            }
            else if (hostInMatch)
            {
                hostInMatch = false; hostFightScene = null;
                if (IsHost(net))
                {
                    // 0.13.3: U8 1 = the host is going straight to the character select (next pair):
                    // members go there too instead of loading the main menu first. 0.13.2 and
                    // older members read no byte and take the main menu as before.
                    var nl = FsmVariables.GlobalVariables.FindFsmString("NewLevelName");
                    bool toSelect = name == "LoadingLevel" && nl != null && nl.Value == Select.Scene;
                    tx.Reset(); tx.U8(Msg.MatchOver); tx.U8((byte)(toSelect ? 1 : 0)); net.Send(tx, 1, true);
                    Log("sent match over (" + name + ")" + (toSelect ? "; next: the character select" : name == MenuScene ? "; the lobby stays open" : ""));
                }
            }
        }

        static void ForceHuman()
        {
            var g = FsmVariables.GlobalVariables;
            var a = g.FindFsmBool("FighterLeftIsAI"); if (a != null) a.Value = false;
            var b = g.FindFsmBool("FighteRightIsAI"); if (b != null) b.Value = false;
        }

        static void SendSetup(SteamLink net, uint seq)
        {
            tx.Reset(); tx.U8(Msg.Setup); tx.U32(seq);
            WriteGlobals(SetupGlobals);
            WriteGlobals(RuleGlobals);
            net.Send(tx, 1, true);
            lastSentSeq = Math.Max(lastSentSeq, seq);
            Log("sent setup (round seq " + seq + "): " + GS("FighterLeftResource") + " vs " + GS("FighterRightResource") + " -> " + GS("NewLevelName"));
        }

        // Host: a watcher's game is up (its Hello arrived). If a round is running, send it this
        // round only (Setup, and Go when the round has started), then the hit detector state and
        // score for everyone (harmless for those who have them).
        public static void WatcherJoined(SteamLink net, Steamworks.CSteamID who)
        {
            if (!IsHost(net) || !hostInMatch || hostFightScene == null || Active != hostFightScene) return;
            net.SendOnly(who, () =>
            {
                SendSetup(net, hostSeq);
                if (hostBarrier == 2) { tx.Reset(); tx.U8(Msg.Go); tx.U32(hostSeq); net.Send(tx, 1, true); }
            });
            FsmRemote.HostResendFull();
            scoreSent = false;
            Log("a watcher joined during round " + hostSeq + ": sent it this round");
        }

        static void SendFightLoad(SteamLink net, uint seq, string why)
        {
            tx.Reset(); tx.U8(Msg.FightLoad); tx.U32(seq); tx.Str(hostFightScene ?? Active);
            WriteGlobals(RoundGlobals);
            net.Send(tx, 1, true);
            lastSentSeq = seq;
            Log("sent fight load " + seq + " (" + why + ")");
        }

        // ---------- globals ----------
        static string GS(string n) { var v = FsmVariables.GlobalVariables.FindFsmString(n); return v != null ? v.Value : "?"; }

        static void WriteGlobals(string[] list)
        {
            var g = FsmVariables.GlobalVariables;
            tx.U8((byte)list.Length);
            foreach (var e in list)
            {
                char k = e[0]; string n = e.Substring(2);
                tx.U8((byte)k); tx.Str(n);
                switch (k)
                {
                    case 's': { var v = g.FindFsmString(n); tx.Str(v != null ? v.Value : null); break; }
                    case 'i': { var v = g.FindFsmInt(n); tx.U32((uint)(v != null ? v.Value : 0)); break; }
                    case 'b': { var v = g.FindFsmBool(n); tx.U8((byte)(v != null && v.Value ? 1 : 0)); break; }
                    default: { var v = g.FindFsmFloat(n); tx.F32(v != null ? v.Value : 0f); break; }
                }
            }
        }

        // The guest's own rule settings, taken before the host's replace them.
        static string[] savedRules;

        static void SaveRules()
        {
            if (savedRules != null) return;
            var g = FsmVariables.GlobalVariables;
            savedRules = new string[RuleGlobals.Length];
            for (int i = 0; i < RuleGlobals.Length; i++)
            {
                char k = RuleGlobals[i][0]; string n = RuleGlobals[i].Substring(2);
                switch (k)
                {
                    case 'i': { var v = g.FindFsmInt(n); savedRules[i] = v != null ? v.Value.ToString() : null; break; }
                    case 'b': { var v = g.FindFsmBool(n); savedRules[i] = v != null ? (v.Value ? "1" : "0") : null; break; }
                    default: { var v = g.FindFsmFloat(n); savedRules[i] = v != null ? v.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : null; break; }
                }
            }
        }

        static void RestoreRules()
        {
            if (savedRules == null) return;
            var g = FsmVariables.GlobalVariables;
            for (int i = 0; i < RuleGlobals.Length; i++)
            {
                if (savedRules[i] == null) continue;
                char k = RuleGlobals[i][0]; string n = RuleGlobals[i].Substring(2);
                switch (k)
                {
                    case 'i': { var v = g.FindFsmInt(n); if (v != null) v.Value = int.Parse(savedRules[i]); break; }
                    case 'b': { var v = g.FindFsmBool(n); if (v != null) v.Value = savedRules[i] == "1"; break; }
                    default: { var v = g.FindFsmFloat(n); if (v != null) v.Value = float.Parse(savedRules[i], System.Globalization.CultureInfo.InvariantCulture); break; }
                }
            }
            savedRules = null;
            Log("own rule settings restored");
        }

        // Only globals on the allow-list, with values that pass its checks (Rules); the rest is
        // skipped and counted.
        static readonly List<GlobalValue> globalsIn = new List<GlobalValue>();
        public static int Refused;
        static void ReadGlobals(Wire r)
        {
            Rules.ReadGlobals(r, globalsIn);
            var g = FsmVariables.GlobalVariables;
            foreach (var e in globalsIn)
            {
                if (!Rules.ValueOk(e))
                {
                    if (Refused++ < 20) Log("refused global from the host: " + e.Kind + ":" + Clip(e.Name) + (e.Kind == 's' ? " = '" + Clip(e.S) + "'" : ""));
                    continue;
                }
                switch (e.Kind)
                {
                    case 's': { var v = g.FindFsmString(e.Name); if (v != null) v.Value = e.S ?? ""; break; }
                    case 'i': { var v = g.FindFsmInt(e.Name); if (v != null) v.Value = e.I; break; }
                    case 'b': { var v = g.FindFsmBool(e.Name); if (v != null) v.Value = e.B; break; }
                    default: { var v = g.FindFsmFloat(e.Name); if (v != null) v.Value = e.F; break; }
                }
            }
        }

        static string Clip(string s) { s = s ?? ""; return s.Length > 40 ? s.Substring(0, 40) + "..." : s; }

        // This game's own stage select (LevelSelect) lists the stages it has: add any the built-in
        // list lacks (a game update), so they are allowed from a host as well.
        public static void LearnStages()
        {
            int added = 0;
            foreach (var pf in PlayMakerFSM.FsmList)
            {
                if (!pf || pf.FsmStates == null) continue;
                foreach (var st in pf.FsmStates)
                {
                    if (st.Actions == null) continue;
                    foreach (var a in st.Actions)
                    {
                        var set = a as HutongGames.PlayMaker.Actions.SetStringValue;
                        if (set == null || set.stringVariable == null || set.stringValue == null) continue;
                        string var = set.stringVariable.Name ?? "";
                        if (var != "LevelNameLocal" && var != "LevelName" && var != "NewLevelName") continue;
                        string v = set.stringValue.Value;
                        if (string.IsNullOrEmpty(v) || v == "CharacterSelect2" || v.StartsWith("Arcade") || v.StartsWith("Loading")) continue;
                        if (UnityEngine.Application.CanStreamedLevelBeLoaded(v) && Rules.AddStage(v)) { added++; Log("stage select offers '" + v + "': added to the allowed stages"); }
                    }
                }
            }
            if (added > 0) Log(Rules.StageCount + " stages allowed");
        }

        // Skin objects can't travel; the guest shows default skins.
        static void ClearSkins()
        {
            var g = FsmVariables.GlobalVariables;
            foreach (var n in new[] { "SkinBundleLeft", "SkinBundleRight" }) { var v = g.FindFsmObject(n); if (v != null) v.Value = null; }
            foreach (var n in new[] { "SwordSkinLeft", "SwordSkinRight" }) { var v = g.FindFsmGameObject(n); if (v != null) v.Value = null; }
        }

        // ---------- per frame ----------
        static bool wasOnline;

        public static void Update(SteamLink net) { Guard(() => DoUpdate(net), "update"); }
        public static void FixedUpdate(SteamLink net) { Guard(() => DoFixed(net), "physics step"); }
        public static void LateUpdate(SteamLink net) { Guard(() => DoLate(net), "late update"); }

        static void DoUpdate(SteamLink net)
        {
            Rates();
            Stats(net);
            bool online = NetInput.Online(net);
            if (online != wasOnline)
            {
                wasOnline = online;
                if (online)
                {
                    Application.runInBackground = true;
                    SendPick(net);   // the host starts the match from the lobby screen (MenuButton)
                    // Friend joined while the host is already fighting: bring them into this round.
                    if (net.Role == NetRole.Host && hostInMatch && hostFightScene != null && Active == hostFightScene) { net.SendOnly(net.Peer, () => SendSetup(net, hostSeq)); FsmRemote.HostResendFull(); }
                }
                else { StopAll(); FriendPick = ""; }
            }
            if (!online) return;
            if (net.Role == NetRole.Host)
            {
                HostLink(net);
                HostBarrier(net);
                if (hostLinked) { SampleHostLocal(net); HostScore(net); }
            }
            else if (net.Role == NetRole.Guest)
            {
                if (guestInMatch) { GuestLink(net); LoadingFallback(); GuestBarrier(net); }
                if (guestLinked)
                {
                    FsmRemote.GuestPump(haveNewest && play >= 1f, play);
                    BlackScreenCheck();
                    if (lastTimeScale >= 0f && !PauseSync.Paused && !guestHold) Time.timeScale = lastTimeScale;
                }
            }
        }

        static void DoFixed(SteamLink net)
        {
            if (IsGuest(net)) { GuestFixed(); if (guestLinked) FsmRemote.GuestPump(haveNewest && play >= 1f, play); }
        }

        // After each physics step the guest's own simulation has pushed the bodies away from the
        // host's pose (muscles pulling towards the local animation, contacts): put them back, so
        // what is drawn is the host's pose only. Without this the characters tremble.
        public static void AfterPhysics(SteamLink net) { Guard(() => { if (IsGuest(net)) GuestAfterPhysics(); else if (IsHost(net)) HostFixed(net); }, "after physics"); }

        static void DoLate(SteamLink net)
        {
            if (IsHost(net) && hostLinked)
            {
                Watch(net, camFsm, ref camState);
                Watch(net, spawnFsm, ref spawnState);
            }
            else if (IsGuest(net) && guestLinked && lastTimeScale >= 0f && !PauseSync.Paused && !guestHold) Time.timeScale = lastTimeScale;
            if (IsGuest(net)) RenderPoseLate();
        }

        static bool skipMenu;   // MatchOver said the character select comes next: no main menu in between
        static void StopAll()
        {
            if (hostLinked || guestLinked || guestInMatch) Log("online ended; fighters back to local control");
            InputSwap.Feeds[0] = null; InputSwap.Feeds[1] = null;
            hostLinked = false;
            guestLinked = false; gf[0] = gf[1] = null;
            FsmRemote.Reset(); FsmRemote.ClearQueue();
            RestoreRules();
            if (guestInMatch)
            {
                guestInMatch = false;
                if (Active != MenuScene && !skipMenu) SceneManager.LoadScene(MenuScene, LoadSceneMode.Single);
            }
            if (lastTimeScale >= 0f) { Time.timeScale = 1f; lastTimeScale = -1f; }
        }

        // ---------- host ----------
        static readonly Fighter[] hf = new Fighter[2];
        static bool hostLinked;
        static float hostNextTry;
        public static readonly InputFeed HostLocal = new InputFeed();
        static readonly InputSample hostSample = new InputSample();
        static uint tick;
        public static bool HostLinked { get { return hostLinked; } }
        public static bool GuestInMatch { get { return guestInMatch; } }
        public static bool HostInMatch { get { return hostInMatch; } }

        // The host's own controller, for the seat it has (Rotation). As P2 it faces left: mirrored
        // like a guest's. Seated nowhere: read anyway (nothing reads the feed then).
        public static int HostPresses;   // new presses of the host's own controller (Select.cs: who presses first)
        public static void SampleHostLocal(SteamLink net) { if (hostSample.Sample(HostLocal, Rotation.HostSeat(net) == 1)) HostPresses++; }

        // What drives each seat on the host: the host's own controller or that seat's member.
        static InputFeed SeatFeed(SteamLink net, int seat) { return Rotation.HostSeat(net) == seat ? HostLocal : NetInput.SeatFeed(seat); }
        static InputSample SeatSample(SteamLink net, int seat) { return Rotation.HostSeat(net) == seat ? hostSample : NetInput.SeatLatest(seat); }
        public static bool Linked { get { return hostLinked || guestLinked; } }
        public static uint HostSeq { get { return hostSeq; } }
        public static uint HostTick { get { return tick; } }
        static PlayMakerFSM camFsm, spawnFsm;
        static string camState, spawnState;

        static void HostLink(SteamLink net)
        {
            if (hostLinked || Now < hostNextTry) return;
            hostNextTry = Now + 0.25f;
            if (hostFightScene == null || Active != hostFightScene) return;
            var f0 = Fighter.Find(0); var f1 = Fighter.Find(1);
            if (f0 == null || f1 == null) return;
            int k = 0;
            foreach (var pf in InputSwap.FighterFsms(0)) k += InputSwap.Apply(pf);
            foreach (var pf in InputSwap.FighterFsms(1)) k += InputSwap.Apply(pf);
            HostLocal.Clear();
            InputSwap.Feeds[0] = SeatFeed(net, 0);
            InputSwap.Feeds[1] = SeatFeed(net, 1);
            int views = InputSwap.ApplyView(0) + InputSwap.ApplyView(1);
            hf[0] = f0; hf[1] = f1; hostLinked = true; statsAt = Now + StatsEvery; ResetStats();
            NetInput.LogMapsOnce();
            foreach (var pf in PlayMakerFSM.FsmList)
            {
                if (!pf || pf.transform.root.name != "FighterSetup") continue;
                if (pf.FsmName == "SpawningFSM") spawnFsm = pf;
                else if (pf.gameObject.name == "CameraBase" && pf.FsmName == "FSM") camFsm = pf;
            }
            FsmRemote.HostLink(net, f0.root, f1.root);
            Log("host linked, round seq " + hostSeq + ": P1 = " + Rotation.Name(net, Rotation.Seat[0]) + ", P2 = " + Rotation.Name(net, Rotation.Seat[1]) + " (host plays " + (Rotation.HostSeat(net) < 0 ? "no seat" : "P" + (Rotation.HostSeat(net) + 1)) + "); " + k + " reads swapped, " + views + " camera side reads per player, muscles "
                + f0.rbs.Length + "/" + f1.rbs.Length + ", camera fsm " + (camFsm ? "found" : "MISSING") + ", spawn fsm " + (spawnFsm ? "found" : "MISSING"));
        }

        // The round ends with the camera (or spawn) FSM entering Restart, a frame before the reload.
        // Telling the guest now lets both games load the next round at the same time.
        static void Watch(SteamLink net, PlayMakerFSM pf, ref string last)
        {
            if (!pf) return;
            var s = pf.ActiveStateName;
            if (s == last) return;
            last = s;
            if (s == "Restart" && lastSentSeq < hostSeq + 1) SendFightLoad(net, hostSeq + 1, pf.FsmName + " restart");
        }

        static void HostFixed(SteamLink net)
        {
            if (!hostLinked || hf[0] == null || !hf[0].Alive || hf[1] == null || !hf[1].Alive) return;
            tx.Reset();
            tx.U8(Msg.Snap); tx.U32(hostSeq); tx.U32(++tick);
            tx.F32(Time.timeScale); tx.F32(Time.fixedDeltaTime);
            // 1 = not in the middle of a fight here (intro, round end, match end): the guest must
            // not "recover" from its own round end then. Up to 0.6 only fade-out/restart counted,
            // and the match-end camera states set off a needless reload on the guest.
            tx.U8((byte)(camState != null && camState.StartsWith("FollowFighters") ? 0 : 1));
            tx.U32(NetInput.AckFor(0)); tx.U32(NetInput.AckFor(1));   // newest input packet of each seat's player this step was played with
            SeatSample(net, 0).Write(tx);
            SeatSample(net, 1).Write(tx);
            tx.U8(2);
            WritePose(hf[0]); WritePose(hf[1]);
            if (net.Send(tx, 0, false)) snapCount++;
        }

        // The round is over on this side: the camera is fading out or the level is about to reload.
        static bool Ending(string camStateName) { return camStateName == "Camera Fade Out" || camStateName == "Restart"; }

        static void WritePose(Fighter f)
        {
            tx.U8(1);
            WriteT(f.root); WriteT(f.puppet); WriteT(f.target);
            int mc = f.rbs.Length;
            tx.U8((byte)mc);
            var hips = mc > 0 && f.rbs[0] ? f.rbs[0].position : (f.puppet ? f.puppet.position : Vector3.zero);
            tx.V3(hips);
            for (int k = 0; k < mc; k++)
            {
                var rb = f.rbs[k];
                if (k > 0) tx.V16(rb ? rb.position - hips : Vector3.zero, RelScale);
                tx.Q16(rb ? rb.rotation : Quaternion.identity);
            }
        }

        static void WriteT(Transform t)
        {
            if (t) { tx.V3(t.position); tx.Q16(t.rotation); }
            else { tx.V3(Vector3.zero); tx.Q16(Quaternion.identity); }
        }

        // ---------- guest ----------
        sealed class Pose
        {
            public bool present;
            public readonly Vector3[] tp = new Vector3[3];
            public readonly Quaternion[] tq = new Quaternion[3];
            public int mc;
            public Vector3[] mp = new Vector3[16];
            public Quaternion[] mq = new Quaternion[16];
        }

        sealed class SnapData
        {
            public bool valid;
            public uint tick;
            public float timeScale, fixedDt;
            public bool ending;
            public uint ack;
            public readonly InputSample in0 = new InputSample(), in1 = new InputSample();
            public readonly Pose[] f = { new Pose(), new Pose() };
        }

        static bool guestInMatch, guestLinked, fallbackDone;
        static string guestFightScene;
        static float loadingSince;

        // The host is already in the fight but the guest's loading scene has not moved on (it may
        // wait for something only the host's menus set up): load the fight scene directly.
        static void LoadingFallback()
        {
            if (fallbackDone || Active != LoadingScene || guestFightScene == null || Now - loadingSince < 6f) return;
            fallbackDone = true;
            var sb = new System.Text.StringBuilder();
            int shown = 0;
            foreach (var pf in PlayMakerFSM.FsmList)
                if (pf && shown++ < 40) sb.Append(Environment.NewLine).Append("      ").Append(pf.gameObject.name).Append(" :: ").Append(pf.FsmName).Append(" @ ").Append(pf.ActiveStateName);
            Log("loading scene still here after 6 s (NewLevelName=" + GS("NewLevelName") + "); loading " + guestFightScene + " directly. Loading scene FSMs:" + sb);
            SceneManager.LoadScene(guestFightScene, LoadSceneMode.Single);
        }
        static uint guestSeq;
        static float guestNextTry;
        static readonly Fighter[] gf = new Fighter[2];
        static readonly InputFeed mirror0 = new InputFeed(), mirror1 = new InputFeed();
        static readonly InputSample prev0 = new InputSample(), prev1 = new InputSample();
        static bool prevValid;
        static readonly SnapData[] buf = new SnapData[64];
        static readonly Pose scratch = new Pose();
        static uint newest;
        static bool haveNewest;
        static float play = -1f, lastTimeScale = -1f;

        public static void OnMessage(SteamLink net, byte type, Wire r)
        {
            if (net.Role == NetRole.Host && type == Msg.Pick)
            {
                if (Rotation.SeatOf(net.From) != 1) return;   // the pick is for the P2 slot
                string p = r.RStr() ?? "";
                FriendPick = ValidPick(p) ? p : "";
                Log("friend's character pick: " + (FriendPick.Length > 0 ? FriendPick : "(host chooses)"));
                return;
            }
            if (net.Role == NetRole.Host && type == Msg.FsmFull)
            {
                // On the character select: where both cursors are now, to that member only.
                if (FsmRemote.SelectHosting) { FsmRemote.HostSelectSnapshot(net, net.From); return; }
                if (Active == Select.Scene || !hostLinked) return;   // cursors not up yet: the first entries will be complete anyway
                if (Now < fullAllowedAt) return;   // at most twice a second, whoever asks
                fullAllowedAt = Now + 0.5f;
                FsmRemote.HostResendFull(); Log(Rotation.Name(net, net.From) + " asked for complete hit detector state");
                return;
            }
            if (type == Msg.Ready || type == Msg.Go) { BarrierMessage(net, type, r); return; }
            if (net.Role != NetRole.Guest) return;
            switch (type)
            {
                case Msg.FsmEnter:
                    FsmRemote.OnMessage(r, guestSeq, guestInMatch);
                    break;
                case Msg.Setup:
                    {
                        uint seq = r.RU32();
                        Picker.Abort("the host started a match");
                        ReadGlobals(r);
                        SaveRules();
                        if (r.Left > 0) ReadGlobals(r);
                        string stage = GS("NewLevelName");
                        if (!Rules.IsStage(stage))
                        {
                            Log("refused setup " + seq + ": stage '" + Clip(stage) + "' is not one of the game's stages");
                            RestoreRules();
                            if (Plugin.Inst != null) Plugin.Inst.Say("The host picked a stage this game does not know (" + Clip(stage) + "). Update HQ Online or the game.", 8f);
                            break;
                        }
                        ClearSkins();
                        guestSeq = seq; guestInMatch = true; ResetMirror();
                        guestFightScene = null;
                        Log("setup from host (round seq " + seq + "): " + GS("FighterLeftResource") + " vs " + GS("FighterRightResource") + " -> " + GS("NewLevelName") + "; loading");
                        SceneManager.LoadScene(LoadingScene, LoadSceneMode.Single);
                        break;
                    }
                case Msg.FightLoad:
                    {
                        uint seq = r.RU32();
                        string scene = r.RStr();
                        ReadGlobals(r);
                        if (!guestInMatch) break;
                        if (!Rules.IsStage(scene)) { if (Refused++ < 20) Log("refused fight load " + seq + ": '" + Clip(scene) + "' is not a stage of the game"); break; }
                        if (seq == guestSeq) { guestFightScene = scene; break; }
                        if (seq < guestSeq) break;
                        guestFightScene = scene;
                        guestSeq = seq; ResetMirror();
                        if (Active == LoadingScene) { Log("fight load " + seq + " while still loading"); break; }
                        Log("fight load " + seq + ": " + scene);
                        SceneManager.LoadScene(scene, LoadSceneMode.Single);
                        break;
                    }
                case Msg.Score:
                    if (!guestInMatch) break;
                    ReadGlobals(r);
                    break;
                case Msg.MatchOver:
                {
                    bool toSelect = r.Left > 0 && r.RU8() == 1;
                    if (!guestInMatch) break;
                    Log("match over from host" + (toSelect ? ": next pair, straight to the character select" : ""));
                    skipMenu = toSelect;
                    StopAll();
                    skipMenu = false;
                    if (toSelect) Select.GuestOpen(net, "the next pair");
                    break;
                }
                case Msg.Snap:
                    ReadSnap(r);
                    break;
            }
        }

        public static void TimeRestored() { if (lastTimeScale >= 0f) lastTimeScale = 1f; }

        static void ResetMirror()
        {
            for (int i = 0; i < buf.Length; i++) if (buf[i] != null) buf[i].valid = false;
            haveNewest = false; play = -1f; prevValid = false; holding = false; extrapolating = false; lastSnapAt = -1f;
            mirror0.Clear(); mirror1.Clear();
            FsmRemote.ClearQueue(); recoveries = 0; needFull = false; hostEnding = false;
        }

        // ---------- guest: its own round end must not run ahead of the host's ----------
        static PlayMakerFSM gCam;
        static float endSince = -1f;
        static bool hostEnding, needFull;
        static int recoveries;

        // The guest's fighters react to the replayed hits with the guest's own FSMs. If they ever
        // decide the round is over while the host's goes on, the guest's camera fades to black and
        // stays there: load the fight again and carry on mirroring.
        static void BlackScreenCheck()
        {
            if (!gCam) return;
            bool hostAlive = lastSnapAt >= 0f && Now - lastSnapAt < 0.5f;
            if (!Ending(gCam.ActiveStateName) || hostEnding || !hostAlive) { endSince = -1f; return; }
            if (endSince < 0f) { endSince = Now; return; }
            if (Now - endSince < 3f || recoveries >= 3) return;
            recoveries++; endSince = -1f; needFull = true;
            Log("round ended here but not on the host (camera in " + gCam.ActiveStateName + "): reloading the fight (" + recoveries + "/3)");
            SceneManager.LoadScene(guestFightScene ?? Active, LoadSceneMode.Single);
        }

        static void GuestLink(SteamLink net)
        {
            if (guestLinked || Now < guestNextTry) return;
            guestNextTry = Now + 0.25f;
            if (Active == LoadingScene || Active == MenuScene) return;
            var f0 = Fighter.Find(0); var f1 = Fighter.Find(1);
            if (f0 == null || f1 == null) return;
            int k = 0;
            foreach (var pf in InputSwap.FighterFsms(0)) k += InputSwap.Apply(pf);
            foreach (var pf in InputSwap.FighterFsms(1)) k += InputSwap.Apply(pf);
            mirror0.Clear(); mirror1.Clear(); prevValid = false;
            InputSwap.Feeds[0] = mirror0;
            InputSwap.Feeds[1] = mirror1;
            int views = InputSwap.ApplyView(0) + InputSwap.ApplyView(1);
            int blocked = BlockSceneLoads();
            // Hits are decided on the host only. A hit the guest saw on its own would start its
            // death/fade-out flow while the host's round goes on, leaving the guest's screen black.
            // The detectors on the two weapon hands stay on and replay the host's (FsmRemote).
            FsmRemote.GuestLink(f0.root, f1.root);
            int detectors = 0;
            foreach (var pf in PlayMakerFSM.FsmList)
            {
                if (!pf) continue;
                if (pf.FsmName == "HitDetectorFSM" && pf.enabled && !FsmRemote.IsRemote(pf)) { pf.enabled = false; detectors++; }
                if (pf.transform.root.name == "FighterSetup" && pf.gameObject.name == "CameraBase" && pf.FsmName == "FSM") gCam = pf;
            }
            endSince = -1f;
            if (needFull) { needFull = false; tx.Reset(); tx.U8(Msg.FsmFull); net.Send(tx, 1, true); }
            gf[0] = f0; gf[1] = f1; guestLinked = true; statsAt = Now + StatsEvery; ResetStats();
            NetInput.LogMapsOnce();
            Log("guest mirror linked, round seq " + guestSeq + ": " + k + " reads swapped, " + views + " camera side reads per player, " + blocked + " scene loads blocked, "
                + detectors + " other hit detectors off, " + scoreAdds + " score adds off (host keeps score), camera fsm " + (gCam ? "found" : "MISSING") + ", muscles " + f0.rbs.Length + "/" + f1.rbs.Length);
        }

        // Only the host ends rounds and matches: drop the guest's own level loads in the fight scene.
        static int scoreAdds;
        static bool ScoreAdd(FsmStateAction a)
        {
            var add = a as HutongGames.PlayMaker.Actions.IntAdd;
            if (add != null) return add.intVariable != null && ScoreNames.Contains(add.intVariable.Name ?? "");
            var op = a as HutongGames.PlayMaker.Actions.IntOperator;
            if (op != null) return op.storeResult != null && ScoreNames.Contains(op.storeResult.Name ?? "");
            return false;
        }

        static int BlockSceneLoads()
        {
            int n = 0; scoreAdds = 0;
            // Scene loads: FighterSetup FSMs. Score adds: every FSM, the fighters' own VictoryFSM
            // ("Add1Flag Victory to Left/Right") adds the round flags too (0.9.4 test: one win
            // showed two flags on the guest).
            foreach (var pf in PlayMakerFSM.FsmList)
            {
                if (!pf) continue;
                bool setup = pf.transform.root.name == "FighterSetup";
                foreach (var st in pf.FsmStates)
                {
                    var acts = st.Actions;
                    if (acts == null) continue;
                    var keep = new List<FsmStateAction>(acts.Length);
                    foreach (var a in acts)
                    {
                        if (setup && (a is HutongGames.PlayMaker.Actions.RestartLevel || a is HutongGames.PlayMaker.Actions.LoadLevel)) { n++; continue; }
                        if (ScoreAdd(a)) { scoreAdds++; continue; }
                        keep.Add(a);
                    }
                    if (keep.Count == acts.Length) continue;
                    st.Actions = keep.ToArray();
                    foreach (var a in st.Actions) if (a != null) a.Init(st);
                }
            }
            return n;
        }

        static void ReadSnap(Wire r)
        {
            uint seq = r.RU32();
            if (!guestInMatch || seq != guestSeq) return;
            uint t = r.RU32();
            var s = buf[t & 63];
            if (s == null) buf[t & 63] = s = new SnapData();
            s.valid = false; s.tick = t;
            s.timeScale = Mathf.Clamp(r.RFinite(), 0f, 4f); s.fixedDt = Mathf.Clamp(r.RFinite(), 0.001f, 0.1f);
            s.ending = r.RU8() != 0;
            uint ack0 = r.RU32(), ack1 = r.RU32();
            s.ack = Rotation.MySeat == 0 ? ack0 : ack1;
            s.in0.Read(r, null); s.in1.Read(r, null);
            int nf = r.RU8();
            for (int i = 0; i < nf; i++) ReadPose(r, i < 2 ? s.f[i] : scratch);
            s.valid = true;
            if (!haveNewest || (int)(t - newest) > 0) { newest = t; haveNewest = true; }
            snapCount++;
            if (guestLinked && lastSnapAt >= 0f) { float gap = Now - lastSnapAt; if (gap > 0.25f) { snapGaps++; if (gap > longestSnapGap) longestSnapGap = gap; } }
            lastSnapAt = Now;
        }

        static void ReadPose(Wire r, Pose p)
        {
            p.present = r.RU8() != 0;
            if (!p.present) return;
            for (int j = 0; j < 3; j++) { p.tp[j] = r.RV3(); p.tq[j] = r.RQ16(); }
            int mc = r.RU8();
            if (mc > p.mp.Length) { p.mp = new Vector3[mc]; p.mq = new Quaternion[mc]; }
            p.mc = mc;
            var hips = r.RV3();
            for (int k = 0; k < mc; k++) { p.mp[k] = k == 0 ? hips : hips + r.RV16(RelScale); p.mq[k] = r.RQ16(); }
        }

        static SnapData Get(uint t)
        {
            var s = buf[t & 63];
            return s != null && s.valid && s.tick == t ? s : null;
        }

        static void GuestFixed()
        {
            stepTime = Time.time;   // in FixedUpdate: the time of this step
            if (!guestLinked || !haveNewest || !guestGo) return;
            if (gf[0] == null || !gf[0].Alive || gf[1] == null || !gf[1].Alive) return;
            float target = newest - delay;
            if (play < 0f || play < newest - 12f) play = target;
            else { play += 1f; play += (target - play) * 0.05f; }
            // Snapshot late: carry the last motion on for up to MaxExtra steps; past that hold the
            // furthest point rather than run away.
            if (play > newest)
            {
                if (!extrapolating) { extrapolating = true; shortMisses++; }
                extraps++;
                if (play > newest + MaxExtra)
                {
                    play = newest + MaxExtra;
                    if (!holding) { holding = true; holds++; delay = Mathf.Min(MaxDelay, delay + 0.5f); calmSteps = 0; minMargin = 99f; shortMisses = 0; }
                }
            }
            else { extrapolating = false; holding = false; }
            float margin = newest - play;
            if (margin < minMargin) minMargin = margin;
            if (++calmSteps >= 120)
            {
                float spare = minMargin - Spare;
                if (shortMisses > 3) delay = Mathf.Min(MaxDelay, delay + 0.25f);
                else if (spare > 0.05f && delay > MinDelay) delay = Mathf.Max(MinDelay, delay - Mathf.Min(0.5f, spare));
                calmSteps = 0; minMargin = 99f; shortMisses = 0;
            }
            if (play < 1f) return;

            // Past the newest: a = the one before it, b = newest, u above 1 (carried on).
            uint ta = (uint)Mathf.FloorToInt(Mathf.Min(play, newest - 0.001f));
            SnapData a = null;
            for (uint k = 0; k < 8 && a == null; k++) a = Get(ta - k);
            if (a == null) return;
            SnapData b = null;
            for (uint k = 1; k <= 4 && b == null; k++) b = Get(a.tick + k);
            float u = b != null ? Mathf.Clamp((play - a.tick) / (b.tick - a.tick), 0f, 1f + MaxExtra / (b.tick - a.tick)) : 0f;
            Buffered = (int)(newest - a.tick);

            hostEnding = a.ending || (b != null && b.ending);
            // A time scale near 0 is the host pausing (its pause ramps the scale down): the pause
            // itself comes through PauseSync. Following it here froze the guest for good (0.7.1).
            if (a.timeScale >= 0.05f)
            {
                lastTimeScale = a.timeScale;
                if (!PauseSync.Paused) Time.timeScale = a.timeScale;
                if (a.fixedDt > 0.002f && a.fixedDt < 0.05f) Time.fixedDeltaTime = a.fixedDt;
            }
            var inp = b != null && u >= 1f ? b : a;   // carrying on: the newest inputs
            inp.in0.ApplyTo(mirror0, prev0, prevValid);
            inp.in1.ApplyTo(mirror1, prev1, prevValid);
            NetInput.GuestShown(inp.ack);
            prevValid = true;

            for (int i = 0; i < 2; i++) PlaceTransforms(gf[i], a.f[i], b != null ? b.f[i] : null, u);
            Physics.SyncTransforms();
            float dt = b != null ? (b.tick - a.tick) * a.fixedDt : 0f;
            for (int i = 0; i < 2; i++) SetBodies(gf[i], a.f[i], b != null ? b.f[i] : null, u, dt);
            applied++;
            shownA = a; shownB = b; shownU = u; shownStep = true;
        }

        static SnapData shownA, shownB;
        static float shownU;
        static bool shownStep;

        static void GuestAfterPhysics()
        {
            if (!shownStep) return;
            shownStep = false;
            if (!guestLinked || shownA == null || !shownA.valid) return;
            if (gf[0] == null || !gf[0].Alive || gf[1] == null || !gf[1].Alive) return;
            var b = shownB != null && shownB.valid ? shownB : null;
            for (int i = 0; i < 2; i++) PlaceTransforms(gf[i], shownA.f[i], b != null ? b.f[i] : null, shownU);
            resnaps++;
        }

        static void PlaceTransforms(Fighter g, Pose a, Pose b, float u)
        {
            if (!a.present) return;
            if (b != null && (!b.present || b.mc != a.mc)) b = null;
            for (int j = 0; j < 3; j++)
            {
                var t = j == 0 ? g.root : j == 1 ? g.puppet : g.target;
                if (!t) continue;
                var p = b != null ? Vector3.LerpUnclamped(a.tp[j], b.tp[j], u) : a.tp[j];
                var q = b != null ? Quaternion.SlerpUnclamped(a.tq[j], b.tq[j], u) : a.tq[j];
                t.SetPositionAndRotation(p, q);
            }
            int n = Math.Min(a.mc, g.rbs.Length);
            for (int k = 0; k < n; k++)
            {
                var rb = g.rbs[k];
                if (!rb) continue;
                var p = b != null ? Vector3.LerpUnclamped(a.mp[k], b.mp[k], u) : a.mp[k];
                var q = b != null ? Quaternion.SlerpUnclamped(a.mq[k], b.mq[k], u) : a.mq[k];
                rb.transform.SetPositionAndRotation(p, q);
            }
        }

        // Velocities are not sent: they are the motion from snapshot a to b (dt = game seconds).
        static void SetBodies(Fighter g, Pose a, Pose b, float u, float dt)
        {
            if (!a.present) return;
            if (b != null && (!b.present || b.mc != a.mc)) b = null;
            int n = Math.Min(a.mc, g.rbs.Length);
            for (int k = 0; k < n; k++)
            {
                var rb = g.rbs[k];
                if (!rb) continue;
                rb.position = b != null ? Vector3.LerpUnclamped(a.mp[k], b.mp[k], u) : a.mp[k];
                rb.rotation = b != null ? Quaternion.SlerpUnclamped(a.mq[k], b.mq[k], u) : a.mq[k];
                if (!rb.isKinematic)
                {
                    bool moving = b != null && dt > 1e-5f;
                    rb.velocity = moving ? (b.mp[k] - a.mp[k]) / dt : Vector3.zero;
                    rb.angularVelocity = moving ? AngVel(a.mq[k], b.mq[k], dt) : Vector3.zero;
                }
            }
        }

        // World-space angular velocity that turns 'from' into 'to' in dt seconds.
        static Vector3 AngVel(Quaternion from, Quaternion to, float dt)
        {
            var d = to * Quaternion.Inverse(from);
            if (d.w < 0f) { d.x = -d.x; d.y = -d.y; d.z = -d.z; d.w = -d.w; }
            var v = new Vector3(d.x, d.y, d.z);
            float sin = v.magnitude;
            if (sin < 1e-6f) return Vector3.zero;
            return v * (2f * Mathf.Atan2(sin, d.w) / (sin * dt));
        }

        // ---------- HUD and stats log ----------
        public static int Buffered;
        static int snapCount, applied, snapsPerSec, appliedPerSec;
        static float rateAt;
        static bool holding;
        static int holds, snapGaps, frameStalls, resnaps;
        static float lastSnapAt = -1f, longestSnapGap, frameMax, statsAt;

        static void ResetStats()
        {
            holds = 0; extraps = 0; renderPlaced = 0; snapGaps = 0; longestSnapGap = 0f; frameStalls = 0; frameMax = 0f; resnaps = 0;
            NetInput.Gaps = 0; NetInput.LongestGap = 0f; NetInput.Stops = 0;
            NetInput.guestSample.UsedP0 = 0; NetInput.guestSample.UsedP1 = 0;
        }

        static int Ms(float s) { return Mathf.RoundToInt(s * 1000f); }

        // Every few seconds in a fight: is a stall the network (gaps while frames are fine) or a
        // slow frame on this PC (frames max)?
        static void Stats(SteamLink net)
        {
            float dt = Time.unscaledDeltaTime;
            if (dt > frameMax) frameMax = dt;
            if (dt > 0.2f) frameStalls++;
            if (!(hostLinked || guestLinked) || Now < statsAt) return;
            statsAt = Now + StatsEvery;
            string frames = "frames max " + Ms(frameMax) + " ms, " + frameStalls + " over 200 ms";
            if (hostLinked)
                Boot.Log("[stats] host round " + hostSeq + ": " + snapsPerSec + " snaps/s, friend input " + NetInput.RecvPerSec + "/s, input gaps " + NetInput.Gaps
                    + " (longest " + Ms(NetInput.LongestGap) + " ms), P2 stopped " + NetInput.Stops + "x; " + NetInput.FriendLatLine() + "; " + NetStats.Line(net) + "; " + frames + "; " + FsmRemote.Line() + " | " + net.StatsLine());
            else
                Boot.Log("[stats] guest round " + guestSeq + ": " + snapsPerSec + " snaps/s, " + appliedPerSec + " applied/s, buffer " + Buffered + ", delay " + delay.ToString("0.0") + ", snapshot gaps " + snapGaps
                    + " (longest " + Ms(longestSnapGap) + " ms), held " + holds + "x, carried on " + extraps + " steps" + (RenderPose ? ", render pose ON (" + renderPlaced + " draws)" : "") + "; " + frames + "; input " + NetInput.SentPerSec + "/s (P1 keys "
                    + NetInput.guestSample.UsedP0 + ", P2 keys " + NetInput.guestSample.UsedP1 + " frames), up/down " + (NetInput.FlipSideways ? "mirrored" : "as pressed")
                    + "; " + NetInput.LatLine() + "; " + FsmRemote.Line() + ", poses put back " + resnaps + ", camera " + (gCam ? gCam.ActiveStateName : "?") + " | " + net.StatsLine());
            ResetStats();
        }

        static void Rates()
        {
            if (Now < rateAt) return;
            rateAt = Now + 1f;
            snapsPerSec = snapCount; appliedPerSec = applied;
            snapCount = 0; applied = 0;
        }

        public static string Line(SteamLink net)
        {
            if (!net.Peer.IsValid()) return "";
            if (net.PeerProto == 0) return net.LastSendError.Length > 0 ? "  (send: " + net.LastSendError + ")" : "";
            if (net.PeerProto != Msg.Proto) return "  VERSION MISMATCH: both need HQ Online " + Boot.Version;
            if (net.Role == NetRole.Host)
                return "  P2 = " + net.PeerName + " (" + NetInput.RecvPerSec + " in/s)" + (hostLinked ? "  match: round " + hostSeq + ", " + snapsPerSec + " snaps/s" : "  (start a local versus fight; P2 = " + (FriendPick.Length > 0 ? FriendPick + ", friend's pick" : "your choice") + ")");
            if (net.Role == NetRole.Guest)
                return "  you are P2 (" + NetInput.SentPerSec + " in/s, F6 up/down " + (NetInput.FlipSideways ? "mirrored" : "as pressed") + ")" + (guestInMatch ? "  mirror: round " + guestSeq + ", " + snapsPerSec + " snaps/s, " + appliedPerSec + " applied/s, buffer " + Buffered + ", delay " + delay.ToString("0.0") : "  (waiting for the host to start a fight)");
            return "";
        }

        // ---------- start barrier ----------
        // Every round both games stall for 1.2 to 1.6 s right after the fight scene loads (spawning),
        // about 0.4 s apart (12-06 logs). The guest then jumped to the host's pose, which was 0.4 s
        // further into the intro: a teleport and a cut intro. Now each game freezes its round
        // (time scale 0) as soon as its own stall is over; the guest tells the host (Ready), the
        // host starts both (Go). The guest shows only its own intro until Go, then follows.
        static float sceneAt, lastLongAt, bigStallAt;
        static int hostBarrier;            // 0 not yet, 1 frozen and waiting, 2 running
        static float hostWaitUntil, savedScale = 1f;
        static readonly uint[] readySeq = new uint[2];   // per seat
        // Every seat played from another game has said Ready for this round.
        static bool AllReady(SteamLink net)
        {
            for (int i = 0; i < 2; i++)
                if (Rotation.HostSeat(net) != i && Rotation.Seat[i].IsValid() && readySeq[i] != hostSeq) return false;
            return true;
        }
        static bool guestHold, guestGo, readySent;
        static float guestHoldUntil;
        public static bool StartHold { get { return hostBarrier == 1 || guestHold; } }

        static void BarrierScene()
        {
            sceneAt = Now; lastLongAt = Now; bigStallAt = -1f;
            if (hostBarrier == 1 || guestHold) Time.timeScale = savedScale > 0.05f ? savedScale : 1f;
            hostBarrier = 0; guestHold = false; guestGo = false; readySent = false;
        }

        // This game's own load stall is over: a long frame happened (or 3.5 s passed) and the last
        // 0.25 s ran smoothly.
        static bool Settled()
        {
            float dt = Time.unscaledDeltaTime;
            if (dt > 0.1f) lastLongAt = Now;
            if (dt > 0.5f) bigStallAt = Now;
            if (Now - sceneAt < 0.5f || Now - lastLongAt < 0.25f) return false;
            return bigStallAt >= 0f || Now - sceneAt > 3.5f;
        }

        static void HostBarrier(SteamLink net)
        {
            bool settled = Settled();
            if (!hostLinked) return;
            if (hostBarrier == 0 && settled)
            {
                if (AllReady(net)) { hostBarrier = 2; SendGo(net, "the players were ready first"); return; }
                savedScale = Time.timeScale > 0.05f ? Time.timeScale : 1f;
                Time.timeScale = 0f; hostBarrier = 1; hostWaitUntil = Now + 5f;   // 3 s was short for the first round (0.10.2 test)
                Log("round " + hostSeq + " ready here: holding it for the players");
            }
            if (hostBarrier == 1)
            {
                Time.timeScale = 0f;
                bool ready = AllReady(net), late = Now >= hostWaitUntil;
                if (ready || late)
                {
                    Time.timeScale = savedScale; hostBarrier = 2;
                    SendGo(net, ready ? "all ready" : "a player not ready after 5 s, starting anyway");
                }
            }
        }

        static void SendGo(SteamLink net, string why)
        {
            tx.Reset(); tx.U8(Msg.Go); tx.U32(hostSeq); net.Send(tx, 1, true);
            Log("round " + hostSeq + " start: " + why);
        }

        static void GuestBarrier(SteamLink net)
        {
            bool settled = Settled();
            if (!guestLinked || guestGo) return;
            if (!readySent && settled)
            {
                readySent = true; guestHold = true; guestHoldUntil = Now + 7f;
                savedScale = Time.timeScale > 0.05f ? Time.timeScale : 1f;
                Time.timeScale = 0f;
                tx.Reset(); tx.U8(Msg.Ready); tx.U32(guestSeq); net.Send(tx, 1, true);
                Log("round " + guestSeq + " ready here: waiting for the host's start");
            }
            if (guestHold)
            {
                Time.timeScale = 0f;
                if (Now >= guestHoldUntil) { GuestStart("no start from the host after 7 s"); }
            }
        }

        static void GuestStart(string why)
        {
            guestHold = false; guestGo = true;
            Time.timeScale = lastTimeScale >= 0.05f ? lastTimeScale : savedScale;
            play = -1f;   // start from the host's present
            Log("round " + guestSeq + " start: " + why);
        }

        static void BarrierMessage(SteamLink net, byte type, Wire r)
        {
            uint seq = r.RU32();
            if (type == Msg.Ready && net.Role == NetRole.Host)
            {
                int st = Rotation.SeatOf(net.From);
                if (st < 0) return;
                readySeq[st] = seq;
                // Joined mid-round, or the guest reloaded: the round is already running.
                if (seq == hostSeq && hostBarrier == 2) SendGo(net, "friend joined a running round");
            }
            else if (type == Msg.Go && net.Role == NetRole.Guest && seq == guestSeq && !guestGo)
                GuestStart(guestHold ? "host started" : "host started before this game was ready");
        }

        // ---------- render-time pose (test, Home key on the guest) ----------
        // Between physics steps the screen is drawn several times (230 fps against 60 steps). With
        // this on, the guest puts the pose for the present moment on the fighters right before each
        // draw (LateUpdate), playback point advanced by the time since the last step, instead of
        // keeping the last step's pose. Can fight PuppetMaster's own LateUpdate mapping: a test.
        // 0.10.2 test (58 rounds): no flicker, no visible cost; on by default since 0.10.3.
        public static bool RenderPose = true;
        static int renderPlaced;
        static float stepTime;

        public static void ToggleRenderPose()
        {
            RenderPose = !RenderPose;
            Boot.Log("[match] render-time pose " + (RenderPose ? "ON (test)" : "off") + " (Home)");
            if (Plugin.Inst != null) Plugin.Inst.Say("Render-time pose (test): " + (RenderPose ? "ON" : "OFF"), 3f);
        }

        static void RenderPoseLate()
        {
            if (!RenderPose || !guestLinked || !guestGo || !haveNewest || play < 1f || PauseSync.Paused) return;
            if (gf[0] == null || !gf[0].Alive || gf[1] == null || !gf[1].Alive) return;
            float frac = Time.fixedDeltaTime > 0f ? Mathf.Clamp01((Time.time - stepTime) / Time.fixedDeltaTime) : 0f;
            float p = Mathf.Min(play + frac, newest + MaxExtra);
            uint ta = (uint)Mathf.FloorToInt(Mathf.Min(p, newest - 0.001f));
            SnapData a = null;
            for (uint k = 0; k < 8 && a == null; k++) a = Get(ta - k);
            if (a == null) return;
            SnapData b = null;
            for (uint k = 1; k <= 4 && b == null; k++) b = Get(a.tick + k);
            if (b == null) return;
            float u = Mathf.Clamp((p - a.tick) / (b.tick - a.tick), 0f, 1f + MaxExtra / (b.tick - a.tick));
            for (int i = 0; i < 2; i++) PlaceTransforms(gf[i], a.f[i], b.f[i], u);
            renderPlaced++;
        }
    }
}
