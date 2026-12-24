// HQ Online. Debug/online panel (F11 by default, keys.txt Overlay=) (Steam lobby, invite, ping). Online, the guest's controller plays
// P2 on the host (NetInput). F10 P2 test drive: P2 is driven by a scripted input feed through
// InputSwap, to prove remote input can steer a fighter on one PC.
// Milestone 1 live inspector:
// F8 writes a snapshot of the running game (scenes, PuppetMaster rigs, loose rigidbodies,
// Rewired players/actions, every PlayMaker FSM). F9 starts/stops a recording of every
// PlayMaker state change (and PlayMaker's own event log when the build writes it), plus Rewired
// input changes. Loaded by Loader.cs through Doorstop. Output: <game>/HQOnline/out/
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using HutongGames.PlayMaker;
using Rewired;
using RootMotion.Dynamics;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HQOnline
{
    public class Plugin : MonoBehaviour
    {
        internal static Plugin Inst;
        internal static bool Recording;
        static readonly List<string> rec = new List<string>(1 << 16);
        static int recDropped;
        const int RecMax = 400000;

        string outDir;
        float recStart;
        string toast = "";
        float toastUntil;
        float[,] lastInput;
        GUIStyle box;

        static void Info(string s) { Boot.Log(s); Debug.Log("[HQOnline] " + s); }
        static void Error(string s) { Boot.Log("ERROR " + s); Debug.LogError("[HQOnline] " + s); }

        internal static readonly SteamLink Net = new SteamLink();
        bool panel;
        bool netInputBroken;
        bool cursorWasVisible;
        CursorLockMode cursorWasLock;

        void Awake()
        {
            Inst = this;
            outDir = Path.Combine(Boot.Dir, "out");
            Directory.CreateDirectory(outDir);
            SceneManager.sceneLoaded += (s, m) =>
            {
                InputSwap.Forget();
                MenuButton.SceneChanged();
                SafeRun(() => Picker.OnSceneLoaded(s.name), "character pick");
                SafeRun(() => AutoCapScene(s.name), "capture");
                SafeRun(() => Match.OnSceneLoaded(Net, s.name), "match scene");
                SafeRun(() => Select.OnSceneLoaded(Net, s.name), "character select");
                SafeRun(() => Stage.OnSceneLoaded(Net, s.name), "stage select");
                PauseSync.OnSceneLoaded();
                FramePerf.SceneLoaded(s.name);
                if (drive >= 0f) { drive = -1f; InputSwap.Feeds[1] = null; Info("P2 test drive stopped by scene load"); }
                Note("scene loaded: " + s.name + " (" + m + ", build " + s.buildIndex + ")");
            };
            Net.OnWatcherReady = who => { SafeRun(() => Select.WatcherJoined(Net, who), "watcher select"); SafeRun(() => Match.WatcherJoined(Net, who), "watcher match"); SafeRun(() => Stage.WatcherJoined(Net, who), "watcher stage"); };
            Net.Seated = Rotation.IsSeated;
            Net.OnMessage = (type, r, ch) => { NetInput.OnMessage(Net, type, r); if (type == Msg.Seats || type == Msg.Want || type == Msg.ReadyUp || type == Msg.ReadyState) Rotation.OnMessage(Net, type, r); else if (type == Msg.Banner) Hud.OnMessage(Net, r); else if (type == Msg.Stats) NetStats.OnMessage(Net, r); else if (type >= Msg.StageOpen && type <= Msg.StagePick) Stage.OnMessage(Net, type, r); else if (type >= Msg.SelOpen && type <= Msg.SelClose) Select.OnMessage(Net, type, r); else if (type >= Msg.Pause && type <= Msg.Note) PauseSync.OnMessage(Net, type, r); else Match.OnMessage(Net, type, r); };
            SafeRun(Net.Init, "steam init");
            Keys.Load();
            // Developer keys (F8 dump, F9 recording, F10 P2 test drive) are off in releases: F10
            // takes over P2's input and F8/F9 write large files. An empty file named devkeys.txt
            // next to HQOnline.dll turns them on.
            try { DevKeys = System.IO.File.Exists(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(Plugin).Assembly.Location), "devkeys.txt")); } catch { }
            Info(DevKeys ? "developer keys on. F8 = dump, F9 = start/stop recording, F10 = P2 test. Output: " + outDir : "developer keys off");
        }

        internal static bool DevKeys;

        void Note(string s)
        {
            Info(s);
            if (Recording) Add("NOTE " + s);
        }

        void Update()
        {
            FramePerf.FrameStart();
            FramePerf.Enter();
            try { UpdateMod(); } finally { FramePerf.Exit(); }
        }

        void UpdateMod()
        {
            SafeRun(Net.Pump, "net");
            SafeRun(() => Rotation.Update(Net), "lobby seats");
            SafeRun(() => ReadyCheck.Update(Net), "ready check");
            SafeRun(() => NetStats.Update(Net), "player stats");
            SafeRun(() => Hud.Update(Net), "hud");
            if (!netInputBroken)
            {
                try { NetInput.Update(Net); }
                catch (Exception e) { netInputBroken = true; Error("online input stopped: " + e); Toast("online input stopped after an error, see HQOnline/hq-online.log"); }
            }
            Match.Update(Net);
            InputSwap.SyncViews();
            SafeRun(() => Keys.Apply(Match.Linked), "keys");
            Keys.CaptureUpdate();
            MenuButton.Update();
            SafeRun(() => Picker.Update(Net), "character pick");
            SafeRun(() => Select.Update(Net), "character select");
            SafeRun(() => Stage.Update(Net), "stage select");
            SafeRun(() => PauseSync.Update(Net), "pause");
            AutoCapUpdate();
            if (Keys.OverlayKey != KeyCode.None && Keys.Capture < 0 && Input.GetKeyDown(Keys.OverlayKey)) TogglePanel();
            if (Keys.SkipKey != KeyCode.None && Keys.Capture < 0 && Net.Role == NetRole.Host && Input.GetKeyDown(Keys.SkipKey)
                && (Match.HostInMatch || SceneManager.GetActiveScene().name == Select.Scene)) SafeRun(() => Rotation.SkipAfk(Net), "skip turn");
            if (Input.GetKeyDown(KeyCode.F6) && Net.Role == NetRole.Guest) NetInput.ToggleSideways();
            if (Input.GetKeyDown(KeyCode.Home) && Net.Role == NetRole.Guest) Match.ToggleRenderPose();
            if (DevKeys && Input.GetKeyDown(KeyCode.F10)) SafeRun(ToggleDrive, "P2 test drive");
            if (drive >= 0f)
            {
                try { Drive(); }
                catch (Exception e) { Error("P2 test drive failed: " + e); StopDrive("failed"); }
            }
            if (DevKeys && Input.GetKeyDown(KeyCode.F8)) SafeRun(Dump, "dump");
            if (DevKeys && Input.GetKeyDown(KeyCode.F9)) SafeRun(ToggleRec, "recording");
            if (Recording) SafeRun(RecordInput, "input");
        }

        void FixedUpdate() { FramePerf.Step(); FramePerf.Enter(); if (afterPhysics == null) afterPhysics = StartCoroutine(AfterPhysics()); Net.ReceiveFast(); Match.FixedUpdate(Net); InputSwap.SyncViews(); if (Recording) SafeRun(PollFsms, "fsm poll"); FramePerf.Exit(); }
        Coroutine afterPhysics;
        static readonly WaitForFixedUpdate waitFixed = new WaitForFixedUpdate();

        // Runs after the physics simulation of every step.
        System.Collections.IEnumerator AfterPhysics()
        {
            while (true) { yield return waitFixed; FramePerf.Enter(); Match.AfterPhysics(Net); FramePerf.Exit(); }
        }

        void LateUpdate() { FramePerf.Enter(); Match.LateUpdate(Net); if (Recording) SafeRun(PollFsms, "fsm poll"); FramePerf.Exit(); }

        void OnApplicationQuit() { try { if (Net != null && Net.Ready) Net.Leave(); } catch { } Boot.Flush(); }

        void SafeRun(Action a, string what)
        {
            try { a(); }
            catch (Exception e) { Error(what + " failed: " + e); Toast(what + " failed, see HQOnline/hq-online.log"); }
        }

        // Steam's own ping (steady, measured by the network layer) when it has one; packet loss if any.
        string PingText()
        {
            if (Net.SteamPing >= 0)
            {
                float loss = Mathf.Max(1f - Net.QualLocal, 1f - Net.QualRemote);
                return " (" + Net.SteamPing + " ms" + (loss >= 0.01f ? ", loss " + Mathf.RoundToInt(loss * 100f) + "%" : "") + ")";
            }
            return Net.RttMs >= 0 ? " (" + Mathf.RoundToInt(Net.RttMs) + " ms)" : "";
        }

        // Below the fight's score display at the top of the screen (it covered it up to 0.7.2).
        static float Top { get { return 8f; } }   // top left, as before 0.8.0

        void Toast(string s) { toast = s; toastUntil = Time.realtimeSinceStartup + 6f; }
        internal void Say(string s, float seconds) { toast = s; toastUntil = Time.realtimeSinceStartup + seconds; }

        void OnGUI()
        {
            if (box == null) { box = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 13 }; box.normal.textColor = Color.white; }
            // The game's own menu has the online menu now (MenuButton). This overlay is for
            // tracking down problems: the overlay key (F11 by default) shows it; messages show for a few seconds on their own.
            bool msg = Time.realtimeSinceStartup < toastUntil;
            if (!panel && !msg && !Recording) return;
            var line = "HQ Online " + Boot.Version + " (unofficial mod)  " + Net.Status + PingText()
                + Match.Line(Net)
                + "  " + Keys.OverlayName + " hide" + (DevKeys ? "  F10 P2 test" + (drive >= 0f ? " ON" : "") + "  F8 dump  F9 rec " + (Recording ? "ON (" + rec.Count + ")" : "off") : "");
            if (msg) line += "\n" + toast;
            GUI.Box(new Rect(8, Top, 1100, msg ? 44 : 24), new GUIContent(line), box);
            if (panel)
            {
                DrawPanel();
                string dbg = Overlay.Text(Net);
                GUI.Box(new Rect(8, Top + 192, 1100, 10 + Overlay.Lines * 16.5f), new GUIContent(dbg), box);
            }
        }

        // ---------- online panel ----------
        internal void OpenPanel() { if (!panel) TogglePanel(); }

        void TogglePanel()
        {
            panel = !panel;
            if (panel) { cursorWasVisible = Cursor.visible; cursorWasLock = Cursor.lockState; Cursor.visible = true; Cursor.lockState = CursorLockMode.None; }
            else { Cursor.visible = cursorWasVisible; Cursor.lockState = cursorWasLock; }
        }

        void DrawPanel()
        {
            float y = Top + 48;
            var lobby = Net.Lobby.IsValid() ? Net.Lobby.ToString() : "-";
            var peer = Net.Peer.IsValid() ? Net.PeerName + (Net.PeerProto != 0 && Net.PeerProto != Msg.Proto ? " (VERSION MISMATCH)" : "") : "-";
            var heard = Net.LastHeard >= 0 ? (Time.realtimeSinceStartup - Net.LastHeard).ToString("0.0") + " s ago" : "-";
            var text = "Steam: " + (Net.Me.Length > 0 ? Net.Me : "-") + "   " + Net.Status
                + "\nRole: " + Net.Role + "   Lobby: " + lobby
                + "\nFriend: " + peer + "   Ping: " + (Net.RttMs >= 0 ? Mathf.RoundToInt(Net.RttMs) + " ms" : "-") + " (steam " + (Net.SteamPing >= 0 ? Net.SteamPing + " ms" : "-") + ")   Last heard: " + heard;
            GUI.Box(new Rect(8, y, 640, 104), new GUIContent(text), box);
            y += 72;
            if (GUI.Button(new Rect(16, y, 150, 26), "Host + invite")) SafeRun(Net.Host, "host");
            if (GUI.Button(new Rect(174, y, 150, 26), "Invite again")) SafeRun(Net.Invite, "invite");
            if (GUI.Button(new Rect(332, y, 100, 26), "Leave")) SafeRun(Net.Leave, "leave");
            if (GUI.Button(new Rect(440, y, 200, 26), "P2 test drive (F10)")) SafeRun(ToggleDrive, "P2 test drive");
            GUI.Box(new Rect(8, y + 40, 640, 24), new GUIContent("P2 character: " + (Match.FriendPick.Length > 0 ? Match.FriendPick + " (friend's pick)" : Net.Role == NetRole.Guest ? (Keys.Pick.Length > 0 ? Keys.Pick + " (your pick)" : "host chooses") : "your choice on the character screen")), box);
        }

        // ---------- P2 test drive (F10) ----------
        // Swaps P2's InputFSM reads for feed-aware twins and plays a fixed pattern into the feed:
        // walk forward, walk back, the four attacks, sidestep both ways. P2's real controller is
        // ignored meanwhile. Also logs whether Rewired custom controllers exist (route 1).
        float drive = -1f;
        int driveStep;
        readonly InputFeed driveFeed = new InputFeed();

        void ToggleDrive()
        {
            if (drive >= 0f) { StopDrive("stopped"); return; }
            if (InputSwap.Feeds[1] == NetInput.Feed) { Toast("P2 test drive: P2 is played by " + Net.PeerName + " online (press Leave first)"); return; }
            Info("route 1 probe: " + InputSwap.ProbeCustomControllers());
            var fsms = InputSwap.FighterFsms(1);
            if (fsms.Count == 0) { Toast("P2 test drive: no P2 fighter here (start a local versus fight)"); Info("P2 test drive: no InputFSM with PlayerID 1"); return; }
            int swapped = 0;
            foreach (var pf in fsms) { int k = InputSwap.Apply(pf); if (k > 0) Info("  swapped " + k + " in " + FsmLabel(pf.Fsm)); swapped += k; }
            driveFeed.Clear();
            InputSwap.Feeds[1] = driveFeed;
            drive = 0f; driveStep = 0;
            Info("P2 test drive started: " + fsms.Count + " FSMs on the P2 fighter, " + swapped + " Rewired reads swapped");
            Toast("P2 test drive: P2 now moves by itself for ~8 s (" + swapped + " reads swapped)");
        }

        void StopDrive(string why)
        {
            drive = -1f;
            InputSwap.Feeds[1] = null;
            driveFeed.Clear();
            InputSwap.RestoreAll();
            Info("P2 test drive " + why + "; P2 is back on its own controller");
            Toast("P2 test drive " + why);
        }

        void Drive()
        {
            drive += Time.unscaledDeltaTime;
            var f = driveFeed;
            // (time, what) steps; each runs once when its time is reached.
            while (true)
            {
                float at; string what;
                switch (driveStep)
                {
                    case 0: at = 0.0f; what = "walk forward"; break;
                    case 1: at = 1.2f; what = "walk back"; break;
                    case 2: at = 2.4f; what = "stop"; break;
                    case 3: at = 2.6f; what = "Attack1"; break;
                    case 4: at = 3.4f; what = "Attack2"; break;
                    case 5: at = 4.2f; what = "Attack3"; break;
                    case 6: at = 5.0f; what = "Attack4"; break;
                    case 7: at = 5.8f; what = "step right"; break;
                    case 8: at = 6.6f; what = "step left"; break;
                    case 9: at = 7.4f; what = "end"; break;
                    default: return;
                }
                if (drive < at) break;
                driveStep++;
                if (Recording) Add("NOTE P2 test drive: " + what);
                f.SetAxis("Forward", 0f); f.SetAxis("Right", 0f);
                if (what == "walk forward") f.SetAxis("Forward", 1f);
                else if (what == "walk back") f.SetAxis("Forward", -1f);
                else if (what == "step right") f.SetAxis("Right", 1f);
                else if (what == "step left") f.SetAxis("Right", -1f);
                else if (what.StartsWith("Attack")) { f.PulseDown(what); f.SetHeld(what, true); pressUntil = drive + 0.15f; pressed = what; }
                else if (what == "end") { StopDrive("finished"); return; }
            }
            if (pressed != null && drive >= pressUntil) { f.SetHeld(pressed, false); pressed = null; }
        }
        float pressUntil;
        string pressed;

        // ---------- event recording ----------
        internal static float Now => Time.realtimeSinceStartup - (Inst != null ? Inst.recStart : 0f);

        internal static void Add(string s)
        {
            if (rec.Count >= RecMax) { recDropped++; return; }
            rec.Add(Now.ToString("0.000") + " f" + Time.frameCount + " " + s);
        }

        void ToggleRec()
        {
            if (!Recording)
            {
                rec.Clear(); recDropped = 0; lastInput = null; lastState.Clear();
                recStart = Time.realtimeSinceStartup;
                logWasOn = FsmLog.LoggingEnabled;
                FsmLog.LoggingEnabled = true;
                ClearFsmLogs();
                Recording = true;
                Add("NOTE recording started; scenes: " + SceneList() + "; timeScale " + Time.timeScale);
                Toast("Recording PlayMaker events and input. Press F9 again to save.");
                return;
            }
            PollFsms();
            Recording = false;
            FsmLog.LoggingEnabled = logWasOn;
            var file = Path.Combine(outDir, "events-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
            using (var w = new StreamWriter(file, false, new UTF8Encoding(false)))
            {
                foreach (var s in rec) w.WriteLine(s);
                if (recDropped > 0) w.WriteLine("... " + recDropped + " more lines dropped (limit " + RecMax + ")");
            }
            Info("events saved: " + file + " (" + rec.Count + " lines)");
            Toast("Saved " + Path.GetFileName(file) + " (" + rec.Count + " lines)");
            rec.Clear();
        }

        // Without Harmony there is no hook on Fsm.ProcessEvent. Instead, at the end of every physics
        // step and every frame: (1) copy and clear each FSM's own PlayMaker log, which lists events,
        // transitions and state entries when FsmLog.LoggingEnabled is on (if this build writes it),
        // and (2) compare each FSM's active state with the last poll, naming the event of its
        // LastTransition. (2) misses states passed through within one poll; (1) does not.
        readonly Dictionary<Fsm, string> lastState = new Dictionary<Fsm, string>();
        bool logWasOn;

        static void ClearFsmLogs()
        {
            foreach (var pf in PlayMakerFSM.FsmList)
                if (pf && pf.Fsm != null && pf.Fsm.MyLog != null && pf.Fsm.MyLog.Entries != null) pf.Fsm.MyLog.Entries.Clear();
        }

        void PollFsms()
        {
            var list = PlayMakerFSM.FsmList;
            for (int i = 0; i < list.Count; i++)
            {
                var pf = list[i];
                if (!pf) continue;
                var f = pf.Fsm;
                if (f == null) continue;
                var log = f.MyLog;
                var es = log != null ? log.Entries : null;
                if (es != null && es.Count > 0)
                {
                    foreach (var e in es) if (e != null) Add("LOG " + FsmLabel(f) + "  " + Entry(e));
                    es.Clear();
                }
                var now = f.ActiveStateName;
                string was;
                if (lastState.TryGetValue(f, out was) && was != now)
                {
                    var t = f.LastTransition;
                    Add("STATE " + FsmLabel(f) + "  " + was + " -> " + now + (t != null ? "  on " + t.EventName : ""));
                }
                lastState[f] = now;
            }
        }

        static string Entry(FsmLogEntry e)
        {
            var sb = new StringBuilder(e.LogType.ToString());
            if (e.Event != null) sb.Append(" ev=").Append(e.Event.Name).Append(e.Event.IsGlobal ? "(global)" : "");
            if (e.State != null) sb.Append(" st=").Append(e.State.Name);
            if (e.Transition != null) sb.Append(" tr=").Append(e.Transition.EventName).Append("->").Append(e.Transition.ToState);
            if (e.SentByState != null) sb.Append(" from=").Append(e.SentByState.Name);
            if (!string.IsNullOrEmpty(e.Text)) sb.Append(" ").Append(e.Text);
            return sb.ToString();
        }

        void RecordInput()
        {
            if (!ReInput.isReady) return;
            var players = ReInput.players.AllPlayers;
            var actions = ReInput.mapping.Actions;
            if (lastInput == null || lastInput.GetLength(0) != players.Count || lastInput.GetLength(1) != actions.Count)
                lastInput = new float[players.Count, actions.Count];
            for (int p = 0; p < players.Count; p++)
            {
                var pl = players[p];
                for (int a = 0; a < actions.Count; a++)
                {
                    var act = actions[a];
                    float v = act.type == InputActionType.Button ? (pl.GetButton(act.id) ? 1f : 0f) : pl.GetAxis(act.id);
                    if (Mathf.Abs(v - lastInput[p, a]) >= 0.25f || (v == 0f && lastInput[p, a] != 0f))
                    {
                        Add("INPUT p" + pl.id + "(" + pl.name + ") " + act.name + " = " + v.ToString("0.00"));
                        lastInput[p, a] = v;
                    }
                }
            }
        }

        // ---------- snapshot ----------
        // The game build strips the generic FindObjectsOfType<T>(bool); the Type overload survives.
        static T[] FindAll<T>() where T : UnityEngine.Object
            => Array.ConvertAll(UnityEngine.Object.FindObjectsOfType(typeof(T), true), o => (T)o);

        void Dump()
        {
            var file = Path.Combine(outDir, "dump-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
            var sb = new StringBuilder(1 << 20);
            sb.AppendLine("HQ Online dump " + DateTime.Now.ToString("s") + "  Unity " + Application.unityVersion);
            sb.AppendLine("scenes: " + SceneList());
            sb.AppendLine("timeScale " + Time.timeScale + "  fixedDeltaTime " + Time.fixedDeltaTime + "  gravity " + Physics.gravity);

            var puppetBodies = new HashSet<Rigidbody>();
            var pms = FindAll<PuppetMaster>();
            sb.AppendLine().AppendLine("== PuppetMaster (" + pms.Length + ")");
            foreach (var pm in pms)
            {
                sb.AppendLine("PM " + PathOf(pm.transform) + "  active=" + pm.isActiveAndEnabled + "  mode=" + pm.mode + "  state=" + pm.state
                    + "  targetRoot=" + (pm.targetRoot ? PathOf(pm.targetRoot) : "null"));
                sb.AppendLine("   settings: " + Fields(pm, 40));
                var ms = pm.muscles ?? new Muscle[0];
                for (int i = 0; i < ms.Length; i++)
                {
                    var m = ms[i];
                    var rb = m.joint ? m.joint.GetComponent<Rigidbody>() : null;
                    if (rb) puppetBodies.Add(rb);
                    sb.AppendLine("   muscle " + i + " " + m.name + "  joint=" + (m.joint ? m.joint.name : "null")
                        + "  target=" + (m.target ? m.target.name : "null") + "  parents=[" + string.Join(",", Array.ConvertAll(m.parentIndexes ?? new int[0], x => x.ToString())) + "]"
                        + (rb ? "  mass=" + rb.mass + " kin=" + rb.isKinematic + " ccd=" + rb.collisionDetectionMode + " interp=" + rb.interpolation : "")
                        + (m.isPropMuscle ? "  PROP" : ""));
                    if (m.props != null) sb.AppendLine("      props: " + Fields(m.props, 20));
                }
                var props = pm.propMuscles;
                if (props != null)
                    foreach (var pr in props) sb.AppendLine("   propMuscle " + (pr == null ? "null" : pr.GetType().Name + " " + Fields(pr, 20)));
                if (pm.behaviours != null)
                    foreach (var b in pm.behaviours) if (b) sb.AppendLine("   behaviour " + b.GetType().FullName + " " + PathOf(b.transform));
            }

            var bodies = FindAll<Rigidbody>();
            sb.AppendLine().AppendLine("== Rigidbodies outside PuppetMaster muscles (" + (bodies.Length - puppetBodies.Count) + " of " + bodies.Length + ")");
            int shown = 0;
            foreach (var rb in bodies)
            {
                if (puppetBodies.Contains(rb)) continue;
                if (shown++ >= 200) { sb.AppendLine("   ..."); break; }
                var cols = rb.GetComponentsInChildren<Collider>(true);
                sb.AppendLine("RB " + PathOf(rb.transform) + "  active=" + rb.gameObject.activeInHierarchy + "  mass=" + rb.mass + " kin=" + rb.isKinematic
                    + " ccd=" + rb.collisionDetectionMode + " interp=" + rb.interpolation + " colliders=" + cols.Length
                    + " joint=" + (rb.GetComponent<Joint>() ? rb.GetComponent<Joint>().GetType().Name + "->" + (rb.GetComponent<Joint>().connectedBody ? rb.GetComponent<Joint>().connectedBody.name : "world") : "none"));
            }

            sb.AppendLine().AppendLine("== Rewired");
            if (ReInput.isReady)
            {
                foreach (var p in ReInput.players.AllPlayers)
                    sb.AppendLine("player " + p.id + " name=" + p.name + " desc=" + p.descriptiveName + " playing=" + p.isPlaying
                        + " joysticks=" + p.controllers.joystickCount + " keyboard=" + p.controllers.hasKeyboard + " mouse=" + p.controllers.hasMouse);
                foreach (var a in ReInput.mapping.Actions)
                    sb.AppendLine("action " + a.id + " " + a.name + " (" + a.type + ") " + a.descriptiveName);
            }
            else sb.AppendLine("ReInput not ready");

            sb.AppendLine().AppendLine("== PlayMaker global variables");
            foreach (var v in FsmVariables.GlobalVariables.GetAllNamedVariablesSorted())
                sb.AppendLine("   " + v.VariableType + " " + v.Name + " = " + Val(v));
            sb.AppendLine().AppendLine("== PlayMaker global events");
            var ge = new List<string>();
            foreach (var e in FsmEvent.EventList) if (e != null && e.IsGlobal) ge.Add(e.Name);
            ge.Sort(StringComparer.Ordinal);
            sb.AppendLine("   " + string.Join(" | ", ge.ToArray()));

            // All FSMs, also those on switched-off objects (FsmList has only the started ones).
            var fsms = FindAll<PlayMakerFSM>();
            sb.AppendLine().AppendLine("== PlayMaker FSMs (" + fsms.Length + ", " + PlayMakerFSM.FsmList.Count + " started)");
            foreach (var pf in fsms)
            {
                if (!pf) continue;
                try
                {
                    sb.AppendLine("FSM " + PathOf(pf.transform) + " :: " + pf.FsmName + "  enabled=" + pf.enabled + " activeGO=" + pf.gameObject.activeInHierarchy + "  state=" + pf.ActiveStateName);
                    foreach (var v in pf.FsmVariables.GetAllNamedVariablesSorted())
                        sb.AppendLine("   var " + v.VariableType + " " + v.Name + " = " + Val(v));
                    foreach (var st in pf.FsmStates)
                    {
                        var acts = new List<string>();
                        var details = new List<string>();
                        FsmStateAction[] list = null;
                        try { list = st.Actions; } catch { acts.Add("(actions not loadable)"); }
                        if (list != null)
                            foreach (var a in list)
                            {
                                if (a == null) continue;
                                string tn = a.GetType().Name;
                                acts.Add(tn);
                                // What the input and event actions are set to: needed to feed a remote player.
                                if (tn.StartsWith("Rewired") || tn.StartsWith("GetKey") || tn.StartsWith("SendEvent") || tn.StartsWith("SetStringValue") || tn.StartsWith("SetBoolValue") || tn == "LoadLevel" || tn.StartsWith("Ui"))
                                    details.Add(tn + "{" + ActionFields(a) + "}");
                            }
                        var tr = new List<string>();
                        if (st.Transitions != null) foreach (var t in st.Transitions) tr.Add(t.EventName + "->" + t.ToState);
                        sb.AppendLine("   state " + st.Name + "  actions[" + string.Join(",", acts.ToArray()) + "]  on[" + string.Join(", ", tr.ToArray()) + "]");
                        foreach (var d in details) sb.AppendLine("      " + d);
                    }
                }
                catch (Exception e) { sb.AppendLine("   (failed: " + e.Message + ")"); }
            }
            // Menus are Unity UI: everything under a Canvas, with size, position, components and text.
            sb.AppendLine().AppendLine("== UI (objects under a Canvas)");
            foreach (var c in UnityEngine.Object.FindObjectsOfType(typeof(Component), true))
            {
                var comp = c as Component;
                if (comp == null || comp.GetType().Name != "Canvas") continue;
                sb.AppendLine("CANVAS " + PathOf(comp.transform) + "  active=" + comp.gameObject.activeInHierarchy);
                int left = 8000;
                DumpUi(comp.transform, 1, sb, ref left);
                if (left <= 0) sb.AppendLine("   ...");
            }

            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
            Info("dump saved: " + file);
            Toast("Saved " + Path.GetFileName(file));
        }

        // Field values of a PlayMaker action, for the dump.
        static string ActionFields(FsmStateAction a)
        {
            var parts = new List<string>();
            foreach (var f in a.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                object v;
                try { v = f.GetValue(a); } catch { continue; }
                if (v == null) continue;
                var nv = v as NamedVariable;
                string s;
                if (nv != null) s = (nv.UseVariable || !string.IsNullOrEmpty(nv.Name) ? "$" + nv.Name + "=" : "") + Val(nv);
                else if (v is FsmEvent) s = ((FsmEvent)v).Name;
                else if (v is FsmEventTarget) { var et = (FsmEventTarget)v; s = et.target + (et.fsmName != null && !string.IsNullOrEmpty(et.fsmName.Value) ? ":" + et.fsmName.Value : ""); }
                else if (v is FsmOwnerDefault) { var od = (FsmOwnerDefault)v; s = od.OwnerOption + (od.GameObject != null && od.GameObject.Value ? ":" + od.GameObject.Value.name : ""); }
                else if (v.GetType().IsPrimitive || v.GetType().IsEnum || v is string) s = v.ToString();
                else continue;
                parts.Add(f.Name + "=" + s);
            }
            return string.Join(" ", parts.ToArray());
        }

        // ---------- automatic capture of the character select screen ----------
        // To let the friend move the P2 cursor there we must know what that screen reads. Whenever
        // it is open (and it is not the online pick), every FSM change and input is recorded, and
        // a dump is written at the start, after each choice and before leaving.
        bool autoCap, autoRec;
        float autoDumpAt = -1f;
        int autoDumps;
        string autoL = "", autoR = "";

        // Character select capture (dumps + recording) was for working out the select screen (0.4.x
        // to 0.6); it saved up to 6 dumps every time the screen opened. Off since 0.9.3.
        const bool AutoCapture = false;

        void AutoCapScene(string name)
        {
            if (!AutoCapture && !autoCap) return;
            if (autoCap && name != "CharacterSelect2")
            {
                autoCap = false;
                if (autoRec && Recording) SafeRun(ToggleRec, "recording");
                autoRec = false;
                Info("character select capture finished (" + autoDumps + " dumps)");
                return;
            }
            if (name != "CharacterSelect2") return;
            autoCap = true; autoDumps = 0; autoL = autoR = ""; autoDumpAt = Time.realtimeSinceStartup + 1.5f;
            if (!Recording) { SafeRun(ToggleRec, "recording"); autoRec = true; }
            Info("character select capture started");
        }

        void AutoCapUpdate()
        {
            if (!autoCap) return;
            var g = FsmVariables.GlobalVariables;
            var lv = g.FindFsmString("FighterLeftResource"); var rv = g.FindFsmString("FighterRightResource");
            string l = lv != null ? lv.Value ?? "" : "", r = rv != null ? rv.Value ?? "" : "";
            if (l != autoL || r != autoR)
            {
                autoL = l; autoR = r;
                Add("NOTE fighters: left '" + l + "' right '" + r + "'");
                if (autoDumpAt < 0f) autoDumpAt = Time.realtimeSinceStartup + 0.5f;
            }
            if (autoDumpAt >= 0f && Time.realtimeSinceStartup >= autoDumpAt && autoDumps < 6)
            {
                autoDumpAt = -1f; autoDumps++;
                SafeRun(Dump, "dump");
            }
        }

        static void DumpUi(Transform t, int depth, StringBuilder sb, ref int left)
        {
            foreach (Transform ch in t)
            {
                if (left-- <= 0) return;
                var line = new StringBuilder(new string(' ', depth * 2)).Append(ch.name).Append(ch.gameObject.activeSelf ? "" : " (off)");
                var rt = ch as RectTransform;
                if (ch.localScale != Vector3.one) line.Append("  scale=").Append(ch.localScale);
                if (rt != null) line.Append("  pos=").Append(rt.anchoredPosition).Append(" size=").Append(rt.rect.size).Append(" anchors=").Append(rt.anchorMin).Append(rt.anchorMax);
                var names = new List<string>();
                string text = null;
                var comps = new List<Component>(); ch.GetComponents<Component>(comps);
                foreach (var c in comps)
                {
                    if (c == null || c is Transform) continue;
                    var ty = c.GetType();
                    names.Add(c is PlayMakerFSM ? "FSM:" + ((PlayMakerFSM)c).FsmName : ty.Name);
                    if (text == null && (ty.Name == "Text" || ty.Name.StartsWith("TextMeshPro") || ty.Name == "TMP_Text"))
                    {
                        try { var p = ty.GetProperty("text"); if (p != null) text = p.GetValue(c, null) as string; } catch { }
                        try { names.Add("font=" + ty.GetProperty("fontSize").GetValue(c, null) + (ty.Name == "Text" && (bool)ty.GetProperty("resizeTextForBestFit").GetValue(c, null) ? " bestfit" : "")); } catch { }
                    }
                    if (ty.Name == "Button" || ty.Name == "Toggle" || ty.Name == "Selectable")
                    {
                        try
                        {
                            var nav = ty.GetProperty("navigation").GetValue(c, null);
                            names.Add("nav=" + nav.GetType().GetProperty("mode").GetValue(nav, null));
                        }
                        catch { }
                    }
                }
                line.Append("  [").Append(string.Join(",", names.ToArray())).Append("]");
                if (!string.IsNullOrEmpty(text)) line.Append("  text=\"").Append(text.Length > 60 ? text.Substring(0, 60) : text).Append("\"");
                sb.AppendLine(line.ToString());
                DumpUi(ch, depth + 1, sb, ref left);
            }
        }

        // ---------- helpers ----------
        static string SceneList()
        {
            var a = new List<string>();
            for (int i = 0; i < SceneManager.sceneCount; i++) a.Add(SceneManager.GetSceneAt(i).name);
            return string.Join(", ", a.ToArray());
        }

        static readonly Dictionary<int, string> pathCache = new Dictionary<int, string>();
        internal static string PathOf(Transform t)
        {
            if (!t) return "null";
            var sb = new StringBuilder(t.name);
            for (var p = t.parent; p; p = p.parent) sb.Insert(0, p.name + "/");
            return sb.ToString();
        }
        internal static string FsmLabel(Fsm f)
        {
            if (f == null) return "null";
            var go = f.GameObject;
            if (!go) return f.Name;
            int id = go.GetInstanceID();
            string p;
            if (!pathCache.TryGetValue(id, out p)) { p = PathOf(go.transform); pathCache[id] = p; }
            return p + "::" + f.Name;
        }

        static string Val(NamedVariable v)
        {
            object o;
            try { o = v.RawValue; } catch { return "?"; }
            if (o == null) return "null";
            var uo = o as UnityEngine.Object;
            if (uo != null) return uo ? uo.GetType().Name + ":" + uo.name : "null(" + o.GetType().Name + ")";
            if (o is Array) return o.GetType().Name + "[" + ((Array)o).Length + "]";
            var s = o.ToString();
            return s.Length > 80 ? s.Substring(0, 80) + "…" : s;
        }

        static string Fields(object o, int max)
        {
            var parts = new List<string>();
            foreach (var f in o.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (parts.Count >= max) break;
                var t = f.FieldType;
                if (!(t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(Vector3) || t == typeof(Quaternion))) continue;
                object v;
                try { v = f.GetValue(o); } catch { continue; }
                parts.Add(f.Name + "=" + v);
            }
            return string.Join(" ", parts.ToArray());
        }
    }
}
