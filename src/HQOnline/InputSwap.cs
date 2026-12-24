// Feeding a fighter's input from somewhere other than its local Rewired player.
//
// Each fighter's CharScripts_*/Shared/Input :: InputFSM asks Rewired for one player (its PlayerID
// variable) through the Rewired PlayMaker actions RewiredPlayerGetAxis / GetButton / GetButtonDown /
// GetButtonDoublePressDown / GetNegativeButtonDoublePressDown, and copies the answers into the
// Move/Attack/Guards FSMs. We replace those action objects (FsmState.Actions is settable) with
// subclasses that answer from an InputFeed when one is set for that player id, and fall back to
// Rewired when none is. The host uses this for the guest's fighter; the guest uses it for both
// fighters (fed with what the host applied).
using System;
using System.Collections.Generic;
using System.Reflection;
using HutongGames.PlayMaker;
using Rewired;
using Rewired.Integration.PlayMaker;
using UnityEngine;

namespace HQOnline
{
    // What InputFSM asks for one player, as answered on the PC whose hands hold the controller.
    // "Down" style answers are true for a single frame where they are sampled; the receiving PC runs
    // at a different frame rate, so they are latched until a frame reads them.
    public sealed class InputFeed
    {
        sealed class Edge { public bool pending; public float at; public int frame = -1; }

        // A press nobody reads soon (e.g. during a death animation) must not fire much later.
        const float EdgeTtl = 0.2f;

        readonly Dictionary<string, float> axes = new Dictionary<string, float>();
        readonly Dictionary<string, bool> held = new Dictionary<string, bool>();
        readonly Dictionary<string, Edge> down = new Dictionary<string, Edge>();
        readonly Dictionary<string, Edge> dbl = new Dictionary<string, Edge>();
        readonly Dictionary<string, Edge> negDbl = new Dictionary<string, Edge>();

        // This player's own screen shows the fight from the other side (the game's F8). The game
        // turns the player's directions around for it: InputSwap.SyncViews.
        public bool Reversed;

        public void SetAxis(string a, float v) { axes[a] = v; }
        public void SetHeld(string a, bool v) { held[a] = v; }
        public void PulseDown(string a) { Pulse(Get(down, a)); }
        public void PulseDouble(string a) { Pulse(Get(dbl, a)); }
        public void PulseNegDouble(string a) { Pulse(Get(negDbl, a)); }
        static void Pulse(Edge e) { e.pending = true; e.at = Time.realtimeSinceStartup; }

        public float Axis(string a) { float v; return axes.TryGetValue(a, out v) ? v : 0f; }
        public bool Button(string a) { bool v; return held.TryGetValue(a, out v) && v; }
        public bool Down(string a) { return Take(down, a); }
        public bool Double(string a) { return Take(dbl, a); }
        public bool NegDouble(string a) { return Take(negDbl, a); }

        public void Clear() { axes.Clear(); held.Clear(); down.Clear(); dbl.Clear(); negDbl.Clear(); }

        static Edge Get(Dictionary<string, Edge> d, string a)
        {
            Edge e;
            if (!d.TryGetValue(a, out e)) { e = new Edge(); d[a] = e; }
            return e;
        }

        // Several actions in one frame may ask for the same edge; all of them see it.
        static bool Take(Dictionary<string, Edge> d, string a)
        {
            Edge e;
            if (!d.TryGetValue(a, out e)) return false;
            if (e.pending && Time.realtimeSinceStartup - e.at > EdgeTtl) e.pending = false;
            if (e.pending) { e.pending = false; e.frame = Time.frameCount; return true; }
            return e.frame == Time.frameCount;
        }
    }

    public static class InputSwap
    {
        // Indexed by Rewired player id (0 = P1, 1 = P2). Null = read Rewired as the game does.
        public static readonly InputFeed[] Feeds = new InputFeed[2];

        internal static InputFeed Feed(int playerId)
        {
            return playerId >= 0 && playerId < Feeds.Length ? Feeds[playerId] : null;
        }

        static readonly Dictionary<FsmState, FsmStateAction[]> originals = new Dictionary<FsmState, FsmStateAction[]>();

        // InputFSMs for the given Rewired player id in the loaded scene.
        public static List<PlayMakerFSM> InputFsms(int playerId)
        {
            var r = new List<PlayMakerFSM>();
            foreach (var pf in PlayMakerFSM.FsmList)
            {
                if (!pf || pf.FsmName != "InputFSM") continue;
                var v = pf.FsmVariables.GetFsmInt("PlayerID");
                if (v != null && v.Value == playerId) r.Add(pf);
            }
            return r;
        }

        // Every FSM on the fighter whose InputFSM reads this player (GuardsFSM also reads Rewired).
        // Swapping extra FSMs is harmless: a twin acts like the original unless a feed is set for
        // the player id it reads.
        public static List<PlayMakerFSM> FighterFsms(int playerId)
        {
            var roots = new HashSet<Transform>();
            foreach (var pf in InputFsms(playerId)) roots.Add(pf.transform.root);
            var r = new List<PlayMakerFSM>();
            foreach (var pf in PlayMakerFSM.FsmList)
                if (pf && roots.Contains(pf.transform.root)) r.Add(pf);
            return r;
        }

        // ---------- camera seen from the other side (the game's F8), per player ----------
        // F8 (or the game's side swaps option) turns this PC's camera around and sets the global
        // isCameraReversed. Each fighter's input FSMs look at it to turn the directions around, and
        // its AttackFSM to choose the high or low guard. One PC is one player in the game's own
        // versus mode; online the host's game runs both fighters, so the host's F8 turned the other
        // player's directions around too, and a friend's F8 turned only the friend's picture. Here
        // each fighter reads its own player's camera instead, which comes with the input
        // (InputSample.Reversed). The camera and the score display keep reading the global.
        const string ReversedName = "isCameraReversed";
        static readonly FsmBool[] views = { new FsmBool("HQOnlineReversedP1"), new FsmBool("HQOnlineReversedP2") };

        public static bool LocalReversed
        {
            get { var v = FsmVariables.GlobalVariables.FindFsmBool(ReversedName); return v != null && v.Value; }
        }

        // Every read of the global in the fighter's scripts gets that player's own value. Returns
        // how many were changed.
        public static int ApplyView(int playerId)
        {
            int n = 0;
            foreach (var pf in FighterFsms(playerId))
            {
                if (!InScripts(pf.transform)) continue;   // not the blood and face cameras on the body
                foreach (var st in pf.FsmStates)
                {
                    if (st.Actions == null) continue;
                    foreach (var a in st.Actions)
                    {
                        if (a == null) continue;
                        foreach (var f in a.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public))
                        {
                            if (f.FieldType == typeof(FsmBool))
                            {
                                if (IsReversedGlobal(f.GetValue(a) as FsmBool)) { f.SetValue(a, views[playerId]); n++; }
                            }
                            else if (f.FieldType == typeof(FsmBool[]))
                            {
                                var arr = f.GetValue(a) as FsmBool[];
                                for (int i = 0; arr != null && i < arr.Length; i++)
                                    if (IsReversedGlobal(arr[i])) { arr[i] = views[playerId]; n++; }
                            }
                        }
                    }
                }
            }
            SyncViews();
            return n;
        }

        static bool IsReversedGlobal(FsmBool b) { return b != null && b.Name == ReversedName; }

        static bool InScripts(Transform t)
        {
            for (; t != null; t = t.parent) if (t.name.StartsWith("CharScripts")) return true;
            return false;
        }

        // Every frame and physics step. Without a feed (offline) a fighter follows this PC's camera,
        // as in the game itself.
        public static void SyncViews()
        {
            for (int i = 0; i < views.Length; i++) views[i].Value = Feeds[i] != null ? Feeds[i].Reversed : LocalReversed;
        }

        // Swap every Rewired read in the FSM for its feed-aware twin. Returns how many were swapped.
        public static int Apply(PlayMakerFSM pf)
        {
            int n = 0;
            bool activeTouched = false;
            foreach (var st in pf.FsmStates)
            {
                var acts = st.Actions;
                if (acts == null || originals.ContainsKey(st)) continue;
                FsmStateAction[] copy = null;
                for (int i = 0; i < acts.Length; i++)
                {
                    var r = Twin(acts[i]);
                    if (r == null) continue;
                    if (copy == null) copy = (FsmStateAction[])acts.Clone();
                    copy[i] = r;
                    n++;
                }
                if (copy == null) continue;
                originals[st] = acts;
                st.Actions = copy;
                foreach (var a in copy) if (a != null) a.Init(st);
                if (pf.Fsm.ActiveState == st) activeTouched = true;
            }
            // The active state keeps running the action objects it entered with; re-enter it.
            if (activeTouched) pf.Fsm.SetState(pf.Fsm.ActiveStateName);
            return n;
        }

        public static void RestoreAll()
        {
            foreach (var kv in originals)
            {
                if (kv.Key == null) continue;
                kv.Key.Actions = kv.Value;
                foreach (var a in kv.Value) if (a != null) a.Init(kv.Key);
            }
            originals.Clear();
        }

        // Scene reloads build new FSMs; drop references to the old ones.
        public static void Forget() { originals.Clear(); }

        static FsmStateAction Twin(FsmStateAction a)
        {
            if (a == null) return null;
            var t = a.GetType();
            FsmStateAction n;
            if (t == typeof(RewiredPlayerGetAxis)) n = new NetGetAxis();
            else if (t == typeof(RewiredPlayerGetButton)) n = new NetGetButton();
            else if (t == typeof(RewiredPlayerGetButtonDown)) n = new NetGetButtonDown();
            else if (t == typeof(RewiredPlayerGetButtonDoublePressDown)) n = new NetGetButtonDoublePressDown();
            else if (t == typeof(RewiredPlayerGetNegativeButtonDoublePressDown)) n = new NetGetNegativeButtonDoublePressDown();
            else return null;
            for (var c = t; c != null && c != typeof(object); c = c.BaseType)
                foreach (var f in c.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    f.SetValue(n, f.GetValue(a));
            return n;
        }

        // ---------- route 1 probe: Rewired custom controllers ----------
        // Custom controllers only exist if the game's Rewired data defines them. Log what is there.
        public static string ProbeCustomControllers()
        {
            var sb = new System.Text.StringBuilder();
            if (!ReInput.isReady) return "Rewired not ready";
            var layouts = ReInput.mapping.CustomControllerLayouts;
            sb.Append("custom controller layouts: " + (layouts != null ? layouts.Count : 0));
            for (int id = 0; id < 4; id++)
            {
                CustomController cc = null;
                try { cc = ReInput.controllers.CreateCustomController(id); }
                catch (Exception e) { sb.Append("; source " + id + ": " + e.GetType().Name); continue; }
                if (cc == null) { sb.Append("; source " + id + ": none"); continue; }
                sb.Append("; source " + id + ": '" + cc.name + "' axes=" + cc.axisCount + " buttons=" + cc.buttonCount);
                ReInput.controllers.DestroyCustomController(cc);
            }
            return sb.ToString();
        }
    }

    // The twins. Each answers from the feed for its player id, or behaves exactly like the original.
    public class NetGetAxis : RewiredPlayerGetAxis
    {
        protected override void DoUpdate()
        {
            var f = InputSwap.Feed(playerId.Value);
            if (f == null) { base.DoUpdate(); return; }
            UpdateStoreValue(f.Axis(actionName.Value));
        }
    }

    public class NetGetButton : RewiredPlayerGetButton
    {
        protected override void DoUpdate()
        {
            var f = InputSwap.Feed(playerId.Value);
            if (f == null) { base.DoUpdate(); return; }
            UpdateStoreValue(f.Button(actionName.Value));
        }
    }

    public class NetGetButtonDown : RewiredPlayerGetButtonDown
    {
        protected override void DoUpdate()
        {
            var f = InputSwap.Feed(playerId.Value);
            if (f == null) { base.DoUpdate(); return; }
            UpdateStoreValue(f.Down(actionName.Value));
        }
    }

    public class NetGetButtonDoublePressDown : RewiredPlayerGetButtonDoublePressDown
    {
        protected override void DoUpdate()
        {
            var f = InputSwap.Feed(playerId.Value);
            if (f == null) { base.DoUpdate(); return; }
            UpdateStoreValue(f.Double(actionName.Value));
        }
    }

    public class NetGetNegativeButtonDoublePressDown : RewiredPlayerGetNegativeButtonDoublePressDown
    {
        protected override void DoUpdate()
        {
            var f = InputSwap.Feed(playerId.Value);
            if (f == null) { base.DoUpdate(); return; }
            UpdateStoreValue(f.NegDouble(actionName.Value));
        }
    }
}
