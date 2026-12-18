// The guest's hit detectors replay the host's.
//
// Everything a hit causes (clash and hit sounds, sparks, blood, wounds, death, the winner's victory
// animation, the score flags, the end-of-round camera) starts in the HitDetector FSMs on each
// fighter's weapon hand: they sphere-cast the blade and send events to the other FSMs. Only the
// host may decide hits, so the guest's detectors must not detect on their own.
//
// Host: a StateTap action is put in front of every state of those FSMs. Each time a state is
// entered it sends (reliable, in order) the state and the FSM variables that changed since the
// last send, as they are before the state's own actions run.
// Guest: once its copy of the FSM has finished loading (reached a detecting state) all its
// transitions are removed, so it never moves by itself. For every state the host entered it gets
// the host's variable values and is put into that state: the state's actions run with the same
// inputs as on the host and send the same events to the guest's own FSMs, which carry on from
// there (death animation, victory, flags...). Entries wait until the mirrored bodies have reached
// the physics step they belong to.
using System;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HQOnline
{
    // Host only: first action of every state of a mirrored FSM.
    public class StateTap : FsmStateAction
    {
        public RemoteFsm Remote;
        public int Index;

        public override void OnEnter()
        {
            if (Remote != null) FsmRemote.HostEntered(Remote, Index);
            Finish();
        }
    }

    public sealed class RemoteFsm
    {
        public int id;
        public string label;
        public PlayMakerFSM pf;
        public Fsm fsm;
        public FsmState[] states;
        public bool[] detect;      // states that sphere-cast or wait for collisions
        public bool ready;         // host: entries are being sent. guest: transitions removed
        public int last = -1;      // host: state sent last
        public bool full;          // host: a complete set of variables was sent. guest: one arrived
        public int entries, errors;
        // host: values last sent. guest: the host's values
        public float[] f; public int[] n; public bool[] b; public string[] s;
        public Vector3[] v; public Quaternion[] q; public GameObject[] g; public bool[] gKeep;
    }

    public static class FsmRemote
    {
        static float Now { get { return Time.realtimeSinceStartup; } }
        static void Log(string s) { Boot.Log("[hits] " + s); }

        static readonly List<RemoteFsm> remotes = new List<RemoteFsm>();
        static readonly Transform[] roots = new Transform[2];
        static bool hosting;
        static bool selectMode;   // the remotes are the character select cursors (Select.cs), not hit detectors
        static SteamLink hostNet;
        static readonly Wire tx = new Wire(4096);
        public static int Sent, Applied, Dropped;

        // The scene is gone. Queued entries stay: they may be for the round that is loading.
        public static void Reset()
        {
            remotes.Clear();
            roots[0] = roots[1] = null; hosting = false; hostNet = null; selectMode = false;
        }

        public static void ClearQueue() { queue.Clear(); }

        // ---------- shared ----------
        static bool Mirrored(PlayMakerFSM pf)
        {
            return pf.gameObject.name == "HitDetector" && (pf.FsmName == "HitDetectorFSM" || pf.FsmName == "FSM");
        }

        public static bool IsRemote(PlayMakerFSM pf)
        {
            foreach (var r in remotes) if (r.pf == pf) return true;
            return false;
        }

        static string PathOf(Transform t, Transform root)
        {
            if (t == root) return "";
            var sb = new System.Text.StringBuilder(t.name);
            for (var p = t.parent; p != null && p != root; p = p.parent) sb.Insert(0, p.name + "/");
            return sb.ToString();
        }

        static int Build(Transform r0, Transform r1)
        {
            remotes.Clear(); selectMode = false;
            roots[0] = r0; roots[1] = r1;
            for (int i = 0; i < 2; i++)
            {
                var found = new List<PlayMakerFSM>();
                foreach (var pf in PlayMakerFSM.FsmList)
                    if (pf && pf.Fsm != null && pf.transform.root == roots[i] && Mirrored(pf)) found.Add(pf);
                var keys = new List<string>();
                foreach (var pf in found) keys.Add(PathOf(pf.transform, roots[i]) + "::" + pf.FsmName);
                // Same order on both sides: by path, then name.
                for (int a = 0; a < found.Count; a++)
                    for (int c = a + 1; c < found.Count; c++)
                        if (string.CompareOrdinal(keys[c], keys[a]) < 0)
                        {
                            var tk = keys[a]; keys[a] = keys[c]; keys[c] = tk;
                            var tp = found[a]; found[a] = found[c]; found[c] = tp;
                        }
                for (int k = 0; k < found.Count && k < 16; k++)
                {
                    var pf = found[k];
                    remotes.Add(Make(i * 16 + k, pf, "P" + (i + 1) + " " + pf.FsmName, false));
                }
            }
            return remotes.Count;
        }

        static RemoteFsm Make(int id, PlayMakerFSM pf, string label, bool every)
        {
            {
                {
                    var r = new RemoteFsm { id = id, pf = pf, fsm = pf.Fsm, states = pf.FsmStates, label = label };
                    r.detect = new bool[r.states.Length];
                    for (int si = 0; si < r.states.Length; si++)
                    {
                        if (every) { r.detect[si] = true; continue; }
                        var acts = r.states[si].Actions;
                        if (acts == null) continue;
                        foreach (var a in acts)
                        {
                            if (a == null) continue;
                            var tn = a.GetType().Name;
                            if (tn == "SphereCast2" || tn == "CollisionEventAndInfo") { r.detect[si] = true; break; }
                        }
                    }
                    var vs = r.fsm.Variables;
                    r.f = new float[vs.FloatVariables.Length]; r.n = new int[vs.IntVariables.Length]; r.b = new bool[vs.BoolVariables.Length];
                    r.s = new string[vs.StringVariables.Length]; r.v = new Vector3[vs.Vector3Variables.Length]; r.q = new Quaternion[vs.QuaternionVariables.Length];
                    r.g = new GameObject[vs.GameObjectVariables.Length]; r.gKeep = new bool[r.g.Length];
                    for (int x = 0; x < r.gKeep.Length; x++) r.gKeep[x] = true;
                    return r;
                }
            }
        }

        // ---------- character select: the two cursor FSMs ----------
        static void BuildSelect(PlayMakerFSM p1, PlayMakerFSM p2)
        {
            remotes.Clear(); selectMode = true;
            roots[0] = roots[1] = null;
            remotes.Add(Make(0, p1, "select P1", true));
            remotes.Add(Make(1, p2, "select P2", true));
        }

        public static void HostLinkSelect(SteamLink net, PlayMakerFSM p1, PlayMakerFSM p2)
        {
            BuildSelect(p1, p2);
            Tap(net);
        }

        public static void GuestLinkSelect(PlayMakerFSM p1, PlayMakerFSM p2)
        {
            BuildSelect(p1, p2);
            hosting = false;
            SelectSound.Reset(); SelectSound.Note();
        }

        public static void OnSelectMessage(Wire r)
        {
            if (r.Left < 4) throw new WireException("select entry too short");   // id, state, full flag
            var data = new byte[r.Left];
            Array.Copy(r.Buf, r.Pos, data, 0, data.Length);
            queue.Add(new Pending { tick = 0, at = Now, data = data });
            if (queue.Count > 2000) { queue.RemoveAt(0); Dropped++; }
        }

        static int StateIndex(RemoteFsm r, FsmState st)
        {
            if (st == null) return -1;
            for (int i = 0; i < r.states.Length; i++) if (r.states[i] == st) return i;
            return -1;
        }

        static RemoteFsm ById(int id)
        {
            foreach (var r in remotes) if (r.id == id) return r;
            return null;
        }

        // ---------- host ----------
        public static void HostLink(SteamLink net, Transform r0, Transform r1)
        {
            int n = Build(r0, r1);
            int taps = Tap(net);
            Log("host: " + n + " hit detector FSMs tapped (" + taps + " states)");
        }

        static int Tap(SteamLink net)
        {
            hosting = true; hostNet = net;
            int taps = 0;
            foreach (var r in remotes)
            {
                for (int si = 0; si < r.states.Length; si++)
                {
                    var st = r.states[si];
                    var acts = st.Actions ?? new FsmStateAction[0];
                    if (acts.Length > 0 && acts[0] is StateTap) continue;
                    var copy = new FsmStateAction[acts.Length + 1];
                    var tap = new StateTap { Remote = r, Index = si };
                    copy[0] = tap;
                    Array.Copy(acts, 0, copy, 1, acts.Length);
                    st.Actions = copy;
                    tap.Init(st);
                    taps++;
                }
                int cur = StateIndex(r, r.fsm.ActiveState);
                r.ready = cur >= 0 && r.detect[cur];
            }
            return taps;
        }

        // The friend joined in the middle of a round: start again from a complete set of variables.
        public static void HostResendFull() { foreach (var r in remotes) r.full = false; }

        // ---------- character select: where the cursors are now ----------
        public static bool SelectHosting { get { return hosting && selectMode && hostNet != null; } }
        // Guest: a complete entry (the host's first, or its snapshot) has arrived for both cursors.
        public static bool SelectFull { get { if (!selectMode || remotes.Count == 0) return true; foreach (var r in remotes) if (!r.full) return false; return true; } }
        static readonly Dictionary<ulong, float> snapAt = new Dictionary<ulong, float>();

        // Host: each cursor's current state with all its variables, to one member only. The values
        // remembered for the deltas everyone else gets are not touched.
        public static void HostSelectSnapshot(SteamLink net, Steamworks.CSteamID to)
        {
            float last;
            if (snapAt.TryGetValue(to.m_SteamID, out last) && Now - last < 1f) return;   // at most once a second each
            snapAt[to.m_SteamID] = Now;
            int sent = 0;
            foreach (var r in remotes)
            {
                if (!r.pf || r.errors >= 5) continue;
                int idx = StateIndex(r, r.fsm.ActiveState);
                if (idx < 0) continue;
                tx.Reset();
                tx.U8(Msg.SelEnter); tx.U8((byte)r.id); tx.I16((short)idx); tx.U8(1);
                WriteVars(r, true, false);
                net.SendOnly(to, () => net.Send(tx, 1, true));
                sent++;
            }
            Log("sent where the " + sent + " select cursors are now to " + Rotation.Name(net, to));
        }

        public static void HostEntered(RemoteFsm r, int idx)
        {
            if (!hosting || hostNet == null || (!selectMode && !Match.HostLinked) || r.errors >= 5) return;
            try
            {
                if (!r.ready) { if (idx < 0 || idx >= r.detect.Length || !r.detect[idx]) return; r.ready = true; }
                // Re-entering the same detecting state changes nothing the guest needs.
                if (!selectMode && r.full && idx == r.last && r.detect[idx]) return;
                r.last = idx;
                tx.Reset();
                if (selectMode) tx.U8(Msg.SelEnter);
                else { tx.U8(Msg.FsmEnter); tx.U32(Match.HostSeq); tx.U32(Match.HostTick); }
                tx.U8((byte)r.id); tx.I16((short)idx); tx.U8((byte)(r.full ? 0 : 1));
                WriteVars(r, !r.full, true);
                r.full = true;
                if (hostNet.Send(tx, 1, true)) { Sent++; r.entries++; }
            }
            catch (Exception e)
            {
                r.errors++;
                Log("host " + r.label + " send failed (" + r.errors + "/5): " + e.Message);
            }
        }

        // all: every variable, not just those changed since the last send. remember: these are
        // now the values everyone has (false for a snapshot to one member).
        static void WriteVars(RemoteFsm r, bool all, bool remember)
        {
            var vs = r.fsm.Variables;
            int at, cnt;

            var fv = vs.FloatVariables; at = tx.Pos; tx.U8(0); cnt = 0;
            for (int i = 0; i < fv.Length && i < 255; i++)
            {
                float x = fv[i].Value;
                if (!all && (x == r.f[i] || (float.IsNaN(x) && float.IsNaN(r.f[i])))) continue;
                if (remember) r.f[i] = x; tx.U8((byte)i); tx.F32(x); cnt++;
            }
            tx.Buf[at] = (byte)cnt;

            var iv = vs.IntVariables; at = tx.Pos; tx.U8(0); cnt = 0;
            for (int i = 0; i < iv.Length && i < 255; i++)
            {
                int x = iv[i].Value;
                if (!all && x == r.n[i]) continue;
                if (remember) r.n[i] = x; tx.U8((byte)i); tx.U32((uint)x); cnt++;
            }
            tx.Buf[at] = (byte)cnt;

            var bv = vs.BoolVariables; at = tx.Pos; tx.U8(0); cnt = 0;
            for (int i = 0; i < bv.Length && i < 255; i++)
            {
                bool x = bv[i].Value;
                if (!all && x == r.b[i]) continue;
                if (remember) r.b[i] = x; tx.U8((byte)i); tx.U8((byte)(x ? 1 : 0)); cnt++;
            }
            tx.Buf[at] = (byte)cnt;

            var sv = vs.StringVariables; at = tx.Pos; tx.U8(0); cnt = 0;
            for (int i = 0; i < sv.Length && i < 255; i++)
            {
                string x = sv[i].Value ?? "";
                if (!all && x == r.s[i]) continue;
                if (remember) r.s[i] = x; tx.U8((byte)i); tx.Str(x); cnt++;
            }
            tx.Buf[at] = (byte)cnt;

            var vv = vs.Vector3Variables; at = tx.Pos; tx.U8(0); cnt = 0;
            for (int i = 0; i < vv.Length && i < 255; i++)
            {
                Vector3 x = vv[i].Value;
                if (!all && x.x == r.v[i].x && x.y == r.v[i].y && x.z == r.v[i].z) continue;
                if (remember) r.v[i] = x; tx.U8((byte)i); tx.V3(x); cnt++;
            }
            tx.Buf[at] = (byte)cnt;

            var qv = vs.QuaternionVariables; at = tx.Pos; tx.U8(0); cnt = 0;
            for (int i = 0; i < qv.Length && i < 255; i++)
            {
                Quaternion x = qv[i].Value;
                if (!all && x.x == r.q[i].x && x.y == r.q[i].y && x.z == r.q[i].z && x.w == r.q[i].w) continue;
                if (remember) r.q[i] = x; tx.U8((byte)i); tx.F32(x.x); tx.F32(x.y); tx.F32(x.z); tx.F32(x.w); cnt++;
            }
            tx.Buf[at] = (byte)cnt;

            var gv = vs.GameObjectVariables; at = tx.Pos; tx.U8(0); cnt = 0;
            for (int i = 0; i < gv.Length && i < 255; i++)
            {
                GameObject x = gv[i].Value;
                if (!x) x = null;
                if (!all && ReferenceEquals(x, r.g[i])) continue;
                if (remember) r.g[i] = x; tx.U8((byte)i); WriteRef(x); cnt++;
            }
            tx.Buf[at] = (byte)cnt;
        }

        // 0 none, 1/2 under fighter 1/2 (path from its root), 3 elsewhere in the scene (path from a
        // root object), 4 spawned at runtime (blood, decals): the guest keeps its own.
        static void WriteRef(GameObject go)
        {
            if (go == null) { tx.U8(0); return; }
            var t = go.transform; var root = t.root;
            for (int i = 0; i < 2; i++)
                if (root == roots[i]) { tx.U8((byte)(1 + i)); tx.Str(PathOf(t, root)); return; }
            if (root.name.EndsWith("(Clone)")) { tx.U8(4); return; }
            tx.U8(3); tx.Str(t == root ? root.name : root.name + "/" + PathOf(t, root));
        }

        // ---------- guest ----------
        sealed class Pending { public uint tick; public float at; public byte[] data; }
        static readonly List<Pending> queue = new List<Pending>();

        public static void GuestLink(Transform r0, Transform r1)
        {
            int n = Build(r0, r1);
            hosting = false;
            Log("guest: " + n + " hit detector FSMs follow the host");
        }

        public static void OnMessage(Wire r, uint guestSeq, bool inMatch)
        {
            uint seq = r.RU32();
            if (!inMatch || seq != guestSeq) return;
            uint tick = r.RU32();
            if (r.Left < 4) throw new WireException("hit entry too short");
            var data = new byte[r.Left];
            Array.Copy(r.Buf, r.Pos, data, 0, data.Length);
            queue.Add(new Pending { tick = tick, at = Now, data = data });
            if (queue.Count > 2000) { queue.RemoveAt(0); Dropped++; }
        }

        // Called every frame and physics step. play = the physics step the mirrored bodies show.
        public static void GuestPump(bool havePlay, float play)
        {
            if (remotes.Count == 0) return;
            foreach (var r in remotes)
            {
                if (r.ready || r.errors >= 5 || !r.pf) continue;
                int cur = StateIndex(r, r.fsm.ActiveState);
                if (cur >= 0 && r.detect[cur]) MakePassive(r);
            }
            int i = 0;
            while (i < queue.Count)
            {
                var p = queue[i];
                float age = Now - p.at;
                bool due = !havePlay || (int)(p.tick - (uint)Mathf.Max(0f, play)) <= 0 || age > 0.3f;
                if (!due) break;
                var r = ById(p.data[0]);
                if (r == null || !r.ready || !r.pf)
                {
                    if (age > 5f || (r != null && r.errors >= 5)) { queue.RemoveAt(i); Dropped++; }
                    else i++;
                    continue;
                }
                queue.RemoveAt(i);
                try { Apply(r, p.data); }
                catch (Exception e)
                {
                    r.errors++;
                    Log("guest " + r.label + " replay failed (" + r.errors + "/5): " + e);
                }
            }
        }

        static void MakePassive(RemoteFsm r)
        {
            var none = new FsmTransition[0];
            foreach (var st in r.states) st.Transitions = none;
            r.fsm.GlobalTransitions = none;
            r.ready = true;
            Log("guest " + r.label + " now follows the host (was in " + r.fsm.ActiveStateName + ")");
        }

        // Values of one entry, read completely before anything is changed: a damaged entry
        // (WireException) leaves the FSM as it was.
        sealed class Entry
        {
            public readonly List<KeyValuePair<int, float>> f = new List<KeyValuePair<int, float>>();
            public readonly List<KeyValuePair<int, int>> n = new List<KeyValuePair<int, int>>();
            public readonly List<KeyValuePair<int, bool>> b = new List<KeyValuePair<int, bool>>();
            public readonly List<KeyValuePair<int, string>> s = new List<KeyValuePair<int, string>>();
            public readonly List<KeyValuePair<int, Vector3>> v = new List<KeyValuePair<int, Vector3>>();
            public readonly List<KeyValuePair<int, Quaternion>> q = new List<KeyValuePair<int, Quaternion>>();
            public readonly List<KeyValuePair<int, GameObject>> g = new List<KeyValuePair<int, GameObject>>();
            public readonly List<int> gKeep = new List<int>();
            public void Clear() { f.Clear(); n.Clear(); b.Clear(); s.Clear(); v.Clear(); q.Clear(); g.Clear(); gKeep.Clear(); }
        }
        static readonly Entry entry = new Entry();

        static void Apply(RemoteFsm r, byte[] data)
        {
            var w = new Wire(data);
            w.RU8();
            int idx = w.RI16();
            bool full = w.RU8() != 0;
            if (!full && !r.full) { Dropped++; return; }   // joined mid-round: wait for a complete set
            var e = entry; e.Clear();
            int cnt;
            cnt = w.RCount(5, 255); for (int k = 0; k < cnt; k++) { int i = w.RU8(); e.f.Add(new KeyValuePair<int, float>(i, w.RF32())); }
            cnt = w.RCount(5, 255); for (int k = 0; k < cnt; k++) { int i = w.RU8(); e.n.Add(new KeyValuePair<int, int>(i, (int)w.RU32())); }
            cnt = w.RCount(2, 255); for (int k = 0; k < cnt; k++) { int i = w.RU8(); e.b.Add(new KeyValuePair<int, bool>(i, w.RU8() != 0)); }
            cnt = w.RCount(3, 255); for (int k = 0; k < cnt; k++) { int i = w.RU8(); e.s.Add(new KeyValuePair<int, string>(i, w.RStr())); }
            cnt = w.RCount(13, 255); for (int k = 0; k < cnt; k++) { int i = w.RU8(); float vx = w.RF32(), vy = w.RF32(), vz = w.RF32(); e.v.Add(new KeyValuePair<int, Vector3>(i, new Vector3(vx, vy, vz))); }
            cnt = w.RCount(17, 255);
            for (int k = 0; k < cnt; k++)
            {
                int i = w.RU8(); float x = w.RF32(), y = w.RF32(), z = w.RF32(), ww = w.RF32();
                e.q.Add(new KeyValuePair<int, Quaternion>(i, new Quaternion(x, y, z, ww)));
            }
            cnt = w.RCount(2, 255);
            for (int k = 0; k < cnt; k++)
            {
                int i = w.RU8();
                bool keep; var go = ReadRef(w, out keep);
                if (keep) e.gKeep.Add(i); else e.g.Add(new KeyValuePair<int, GameObject>(i, go));
            }

            // Read completely: now change the FSM.
            if (full) r.full = true;
            foreach (var x in e.f) if (x.Key < r.f.Length) r.f[x.Key] = x.Value;
            foreach (var x in e.n) if (x.Key < r.n.Length) r.n[x.Key] = x.Value;
            foreach (var x in e.b) if (x.Key < r.b.Length) r.b[x.Key] = x.Value;
            foreach (var x in e.s) if (x.Key < r.s.Length) r.s[x.Key] = x.Value;
            foreach (var x in e.v) if (x.Key < r.v.Length) r.v[x.Key] = x.Value;
            foreach (var x in e.q) if (x.Key < r.q.Length) r.q[x.Key] = x.Value;
            foreach (var x in e.g) if (x.Key < r.g.Length) { r.g[x.Key] = x.Value; r.gKeep[x.Key] = false; }
            foreach (var i in e.gKeep) if (i < r.g.Length) { r.g[i] = null; r.gKeep[i] = true; }

            var vs = r.fsm.Variables;
            var fv = vs.FloatVariables; for (int i = 0; i < fv.Length && i < r.f.Length; i++) fv[i].Value = r.f[i];
            var iv = vs.IntVariables; for (int i = 0; i < iv.Length && i < r.n.Length; i++) iv[i].Value = r.n[i];
            var bv = vs.BoolVariables; for (int i = 0; i < bv.Length && i < r.b.Length; i++) bv[i].Value = r.b[i];
            var sv = vs.StringVariables; for (int i = 0; i < sv.Length && i < r.s.Length; i++) sv[i].Value = r.s[i] ?? "";
            var vv = vs.Vector3Variables; for (int i = 0; i < vv.Length && i < r.v.Length; i++) vv[i].Value = r.v[i];
            var qv = vs.QuaternionVariables; for (int i = 0; i < qv.Length && i < r.q.Length; i++) qv[i].Value = r.q[i];
            var gv = vs.GameObjectVariables; for (int i = 0; i < gv.Length && i < r.g.Length; i++) if (!r.gKeep[i]) gv[i].Value = r.g[i];

            if (idx < 0 || idx >= r.states.Length || !r.pf.enabled || !r.pf.gameObject.activeInHierarchy) { Dropped++; return; }
            r.fsm.SetState(r.states[idx].Name);
            if (selectMode && !hosting) SelectSound.AfterEnter(r.fsm, r.states[idx], r.label);
            r.entries++; Applied++;
        }

        static GameObject ReadRef(Wire w, out bool keep)
        {
            keep = false;
            int kind = w.RU8();
            if (kind == 0) return null;
            if (kind == 4) { keep = true; return null; }
            string path = w.RStr();
            Transform t = null;
            if (kind == 1 || kind == 2)
            {
                var root = roots[kind - 1];
                if (root) t = path.Length == 0 ? root : root.Find(path);
            }
            else
            {
                int cut = path.IndexOf('/');
                string rootName = cut < 0 ? path : path.Substring(0, cut);
                Transform root = null;
                var go = GameObject.Find("/" + rootName);
                if (go) root = go.transform;
                else
                    foreach (var o in SceneManager.GetActiveScene().GetRootGameObjects())
                        if (o && o.name == rootName) { root = o.transform; break; }
                if (root) t = cut < 0 ? root : root.Find(path.Substring(cut + 1));
            }
            if (!t) { keep = true; return null; }   // not in this game: leave the guest's own value
            return t.gameObject;
        }

        public static string Line()
        {
            int ready = 0;
            foreach (var r in remotes) if (r.ready) ready++;
            return hosting ? "hit events sent " + Sent + " (" + ready + "/" + remotes.Count + " detectors live)"
                           : "hit events applied " + Applied + ", dropped " + Dropped + ", waiting " + queue.Count + " (" + ready + "/" + remotes.Count + " detectors following)"
                             + (selectMode ? ", cursor sounds " + SelectSound.Played + " + " + SelectSound.Helped + " by the mod" : "");
        }
    }
}
