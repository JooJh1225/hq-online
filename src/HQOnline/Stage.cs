// The stage select for everyone (0.14.0): every member sees the game's own LevelSelect screen,
// and the chosen player picks the stage there.
//
// What the screen is made of (dump of 12-06, scene LevelSelect): one uGUI Button per stage under
// Canvas ("Button Steppe", "Button Snowy", ..., "Button Random"). Each has
//   - VideoFSM: plays the stage's preview video while the EventSystem's selected object is that
//     button (UiGetSelectedGameObject), so a preview follows the selection on its own;
//   - ClickFSM: "State 3" waits for the click (UiButtonOnClickEvent), then "Camera Fade Out 2"
//     sets the level globals and fades, and "State 8" loads the level. A stage that is still
//     locked waits in "State 1" instead. Button Random picks one with SendRandomEvent first.
// Canvas::HideCursorFSM switches between gamepad and mouse and selects the last chosen stage.
//
// Host: on LevelSelect it decides who picks (Mode, lobby screen) and tells every member
// (Msg.StageOpen). When a remote player picks, the host's own input does nothing on this screen;
// the picker's highlight arrives as Msg.StageHover and is selected here (and passed on to the
// others), and the picker's choice arrives as Msg.StagePick: if that button is waiting for a
// click on the host's screen it is clicked here, so the game's own button sets the stage (Random
// is random on the host). From there the match starts as before (Match: Setup). No word from the
// picker's game in ReplyWait seconds (an older HQ Online, or it left) or no pick in PickWait:
// the host picks, or Random is pressed.
// Member: follows the host to LevelSelect from the character select. Its stage buttons never load
// anything (LoadLevel, the fade and its black screen are taken out of every ClickFSM). The picker's
// own input works as usual: what it highlights goes to the host, and a click sends the pick. The
// other members' input does nothing there; their highlight (and preview) follows the picker's.
using System;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using Steamworks;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace HQOnline
{
    public static class Stage
    {
        public const string Scene = "LevelSelect";
        const string MenuScene = "TempMenu";
        const float ReplyWait = 15f, PickWait = 45f, HoverGap = 0.05f;
        static float Now { get { return Time.realtimeSinceStartup; } }
        static void Log(string s) { Boot.Log("[stage] " + s); }
        static readonly Wire tx = new Wire(256);

        // ---------- who picks (host, lobby screen) ----------
        public const int ModeHost = 0, ModeLoser = 1, ModeTurns = 2;
        const string ModePref = "HQOnline.StagePicker";
        static bool modeLoaded;
        static int mode;
        public static int Mode
        {
            get { if (!modeLoaded) { modeLoaded = true; try { mode = Mathf.Clamp(PlayerPrefs.GetInt(ModePref, ModeHost), 0, 2); } catch (Exception) { } } return mode; }
            set
            {
                value = ((value % 3) + 3) % 3;
                if (Mode == value) return;
                mode = value;
                try { PlayerPrefs.SetInt(ModePref, value); PlayerPrefs.Save(); } catch (Exception) { }
                Log("stage: " + ModeName);
            }
        }
        public static string ModeName { get { return Mode == ModeLoser ? "Loser Picks" : Mode == ModeTurns ? "Take Turns" : "Host Picks"; } }

        static CSteamID lastWinner;
        static int turn;
        // Rotation.BattleWon: who won the last battle (Loser Picks).
        public static void BattleWon(CSteamID winner) { lastWinner = winner; }

        static CSteamID PickerFor(SteamLink net)
        {
            CSteamID p0 = Rotation.Seat[0], p1 = Rotation.Seat[1], who = net.Self;
            if (Mode == ModeLoser)
            {
                int w = Rotation.SeatOf(lastWinner);
                // The loser of the last battle; a new challenger counts as the loser.
                who = w == 0 ? p1 : w == 1 ? p0 : p1;
            }
            else if (Mode == ModeTurns) who = (turn & 1) == 0 ? p0 : p1;
            if (!who.IsValid() || who == net.Self || net.IsFake(who) || net.ProtoOf(who) != Msg.Proto) return net.Self;
            return who;
        }

        // ---------- the screen ----------
        sealed class Btn { public string Name; public GameObject Go; public Button B; public PlayMakerFSM Click; public bool WasReady; }
        static readonly Dictionary<string, Btn> buttons = new Dictionary<string, Btn>();
        static readonly List<BaseInputModule> offModules = new List<BaseInputModule>();
        static bool here, ready, done, followed, opening, heard, picked;
        static CSteamID picker;
        static float openedAt, nextHover, lastSendAt, hoverBudgetAt;
        static int hoverBudget;
        static string lastSent, target, pending;

        static bool Online(SteamLink net) { return NetInput.Online(net); }
        static bool IPick(SteamLink net) { return picker == net.Self || (net.Role == NetRole.Host && !picker.IsValid()); }

        public static void OnSceneLoaded(SteamLink net, string name)
        {
            RestoreInput();
            bool wasHere = here;
            here = false; ready = false; done = false; heard = false; picked = false;
            buttons.Clear(); lastSent = null; target = null; pending = null;
            if (wasHere && Plugin.Inst != null) Plugin.Inst.Say("", 0f);
            if (name != Scene) { opening = false; followed = false; return; }
            if (!Online(net)) return;
            if (net.Role == NetRole.Host)
            {
                here = true; openedAt = Now;
                picker = PickerFor(net);
                SendOpen(net);
                string who = Rotation.Name(net, picker);
                Log(picker == net.Self ? "the host picks the stage (" + ModeName + ")" : who + " picks the stage (" + ModeName + ")");
                if (picker != net.Self) Say(net, who + " picks the stage.", 5f);
            }
            else if (opening)
            {
                opening = false; followed = true; here = true; openedAt = Now;
                Log("on the stage select with the host; " + (picker == net.Self ? "this game picks" : Rotation.Name(net, picker) + " picks"));
            }
        }

        static void Say(SteamLink net, string s, float seconds)
        {
            Hud.Banner(s, seconds);
            if (net.Role == NetRole.Host) Hud.SendBanner(net, s, seconds);
        }

        static void SendOpen(SteamLink net)
        {
            tx.Reset(); tx.U8(Msg.StageOpen);
            ulong v = picker.IsValid() && picker != net.Self ? picker.m_SteamID : 0UL;
            tx.U32((uint)v); tx.U32((uint)(v >> 32));
            net.Send(tx, 1, true);
        }

        // Host: a member got here late (or the picker changed): tell it who picks.
        public static void WatcherJoined(SteamLink net, CSteamID who)
        {
            if (!here || done || net.Role != NetRole.Host || !Online(net)) return;
            net.SendOnly(who, () => SendOpen(net));
        }

        static void Collect(SteamLink net)
        {
            buttons.Clear();
            foreach (var pf in PlayMakerFSM.FsmList)
            {
                if (!pf || pf.FsmName != "ClickFSM" || !pf.gameObject.activeInHierarchy) continue;
                var b = pf.GetComponent(typeof(Button)) as Button;
                if (!b) continue;
                buttons[pf.gameObject.name] = new Btn { Name = pf.gameObject.name, Go = pf.gameObject, B = b, Click = pf };
            }
            int stripped = 0;
            if (net.Role != NetRole.Host) foreach (var x in buttons.Values) stripped += Strip(x.Click);
            Log(buttons.Count + " stage buttons" + (net.Role != NetRole.Host ? "; " + stripped + " level loads and fades taken out" : ""));
        }

        // Member: the button never loads a level here; the host does.
        static int Strip(PlayMakerFSM pf)
        {
            int n = 0;
            foreach (var st in pf.FsmStates)
            {
                var acts = st.Actions;
                if (acts == null) continue;
                var keep = new List<FsmStateAction>(acts.Length);
                foreach (var a in acts)
                {
                    string t = a != null ? a.GetType().Name : "";
                    if (t == "LoadLevel" || t == "CameraFadeOut" || t == "DrawFullscreenColor" || t == "LoadLevelNum") { n++; continue; }
                    keep.Add(a);
                }
                if (keep.Count == acts.Length) continue;
                st.Actions = keep.ToArray();
                foreach (var a in st.Actions) if (a != null) a.Init(st);
            }
            return n;
        }

        static bool Waiting(Btn b) { return b.Click && b.Click.enabled && b.Click.ActiveStateName == "State 3"; }

        static void BlockInput()
        {
            var es = EventSystem.current;
            if (!es) return;
            foreach (var m in es.GetComponents<BaseInputModule>())
            {
                var bm = m as BaseInputModule;
                if (bm && bm.enabled) { bm.enabled = false; offModules.Add(bm); }
            }
        }

        static void RestoreInput()
        {
            foreach (var m in offModules) if (m) m.enabled = true;
            offModules.Clear();
        }

        static string Selected()
        {
            var es = EventSystem.current;
            var go = es ? es.currentSelectedGameObject : null;
            return go && buttons.ContainsKey(go.name) ? go.name : null;
        }

        static void Highlight(string name)
        {
            Btn b;
            var es = EventSystem.current;
            if (!es || name == null || !buttons.TryGetValue(name, out b) || !b.Go) return;
            if (es.currentSelectedGameObject != b.Go) es.SetSelectedGameObject(b.Go);
        }

        static string FirstButton() { foreach (var k in buttons.Keys) return k; return null; }

        static string Shown(string button) { return button != null && button.StartsWith("Button ") ? button.Substring(7) : button; }

        public static void Update(SteamLink net)
        {
            if (opening && Now - openedAt > 20f) opening = false;
            if (!here) return;
            if (SceneManager.GetActiveScene().name != Scene) { here = false; RestoreInput(); return; }
            bool host = net.Role == NetRole.Host;
            if (!Online(net))
            {
                RestoreInput();
                if (!host && followed) { here = false; Log("connection lost on the stage select: back to the main menu"); SceneManager.LoadScene(MenuScene, LoadSceneMode.Single); }
                return;
            }
            if (!ready)
            {
                if (Now - openedAt < 0.3f) return;   // the screen's FSMs start
                Collect(net);
                if (buttons.Count == 0) { if (Now - openedAt > 5f) { here = false; Log("no stage buttons found: the stage select works as without the mod"); } return; }
                ready = true;
                if (!IPick(net)) BlockInput();
                if (!host) Plugin.Inst?.Say(IPick(net) ? "You pick the stage." : Rotation.Name(net, picker) + " is picking the stage...", 600f);
            }
            foreach (var b in buttons.Values) if (Waiting(b)) b.WasReady = true;

            if (IPick(net) && !done && !picked)
            {
                // What this game highlights goes to the host (or, on the host, to everyone).
                string sel = Selected();
                if (sel != null && sel != lastSent) pending = sel;
                // Now and then again: the host knows this game is here and picking.
                if (pending == null && Now - lastSendAt > 2f) pending = sel ?? lastSent ?? FirstButton();
                if (pending != null && Now >= nextHover)
                {
                    nextHover = Now + HoverGap;
                    tx.Reset(); tx.U8(Msg.StageHover); tx.Str(pending); net.Send(tx, 1, true);
                    lastSent = pending; pending = null; lastSendAt = Now;
                }
                if (!host)
                {
                    // A click: the button left "State 3". The pick goes to the host.
                    foreach (var b in buttons.Values)
                    {
                        if (!b.WasReady || !b.Click || b.Click.ActiveStateName == "State 3") continue;
                        picked = true;
                        tx.Reset(); tx.U8(Msg.StagePick); tx.Str(b.Name); net.Send(tx, 1, true);
                        Log("picked " + b.Name + ": sent to the host");
                        Plugin.Inst?.Say("You picked " + Shown(b.Name) + ". Starting...", 600f);
                        BlockInput();
                        break;
                    }
                }
                else
                {
                    foreach (var b in buttons.Values)
                        if (b.WasReady && b.Click && b.Click.ActiveStateName != "State 3") { done = true; if (Mode == ModeTurns) turn++; Log("the host picked " + b.Name); break; }
                }
            }
            else if (target != null) Highlight(target);   // keep following the picker (HideCursorFSM selects on its own too)

            if (!host || done) return;
            // Host: the remote picker's game never answered, left, or takes too long.
            if (picker != net.Self && picker.IsValid())
            {
                if (net.ProtoOf(picker) != Msg.Proto) { Fallback(net, Rotation.Name(net, picker) + " left: the host picks the stage."); return; }
                if (!heard && Now - openedAt > ReplyWait) { Fallback(net, Rotation.Name(net, picker) + "'s game did not answer: the host picks the stage."); return; }
                if (Now - openedAt > PickWait) { Log("no pick in " + PickWait + " s: random stage"); Say(net, "Time is up: random stage.", 3f); Click(net, "Button Random"); }
            }
        }

        static void Fallback(SteamLink net, string why)
        {
            Log(why);
            picker = net.Self; target = null;
            RestoreInput();
            SendOpen(net);
            Say(net, why, 4f);
        }

        // Host: press the button here; the game's own ClickFSM does the rest.
        static bool Click(SteamLink net, string name)
        {
            Btn b;
            if (!buttons.TryGetValue(name, out b) || !Waiting(b))
            {
                // Random as the last resort: any stage that can be clicked.
                if (name != "Button Random") return false;
                b = null;
                foreach (var x in buttons.Values) if (Waiting(x)) { b = x; break; }
                if (b == null) return false;
            }
            done = true;
            Highlight(b.Name);
            try { b.B.onClick.Invoke(); } catch (Exception e) { Log("click on " + b.Name + " failed: " + e.Message); done = false; return false; }
            if (Mode == ModeTurns) turn++;
            Log("clicked " + b.Name + " for " + Rotation.Name(net, picker));
            return true;
        }

        // ---------- messages ----------
        public static void OnMessage(SteamLink net, byte type, Wire r)
        {
            if (net.Role == NetRole.Host)
            {
                if (!here || !ready || done || net.From != picker || picker == net.Self) return;
                string name = r.RStr();
                if (name == null || !buttons.ContainsKey(name)) return;
                heard = true;
                if (type == Msg.StageHover)
                {
                    // At most 30 a second from the picker.
                    if (Now >= hoverBudgetAt) { hoverBudgetAt = Now + 1f; hoverBudget = 30; }
                    if (hoverBudget-- <= 0) return;
                    target = name; Highlight(name);
                    tx.Reset(); tx.U8(Msg.StageHover); tx.Str(name); net.Send(tx, 1, true);
                }
                else if (type == Msg.StagePick)
                {
                    target = name;
                    bool ok = Click(net, name);
                    tx.Reset(); tx.U8(Msg.StagePick); tx.U8((byte)(ok ? 1 : 0)); tx.Str(name); net.Send(tx, 1, true);
                    if (ok) Say(net, Rotation.Name(net, picker) + " picked " + Shown(name) + ".", 3f);
                    else Log(Rotation.Name(net, picker) + " picked " + name + ", which cannot be picked here (locked on the host's game?)");
                }
                return;
            }
            if (net.Role != NetRole.Guest) return;
            if (type == Msg.StageOpen)
            {
                ulong v = r.RU32(); v |= (ulong)r.RU32() << 32;
                picker = v != 0UL ? new CSteamID(v) : CSteamID.Nil;
                string scene = SceneManager.GetActiveScene().name;
                if (scene == Scene && here)
                {
                    picked = false; lastSent = null;
                    if (IPick(net)) RestoreInput(); else { target = null; BlockInput(); }
                    if (Plugin.Inst != null) Plugin.Inst.Say(IPick(net) ? "You pick the stage." : (picker.IsValid() ? Rotation.Name(net, picker) : "The host") + " is picking the stage...", 600f);
                    return;
                }
                if (scene != Select.Scene || Match.GuestInMatch || opening) return;
                opening = true; openedAt = Now;
                Log("the host is on the stage select: going there too");
                SceneManager.LoadScene(Scene, LoadSceneMode.Single);
                return;
            }
            if (!here) return;
            if (type == Msg.StageHover)
            {
                string name = r.RStr();
                if (IPick(net) || name == null || !buttons.ContainsKey(name)) return;
                target = name; Highlight(name);
            }
            else if (type == Msg.StagePick)
            {
                bool ok = r.RU8() == 1;
                string name = r.RStr();
                if (ok || !IPick(net) || !picked) return;
                // The host could not press it: pick again.
                picked = false;
                foreach (var b in buttons.Values)
                    if (b.WasReady && b.Click && b.Click.ActiveStateName != "State 3") { try { b.Click.Fsm.SetState("State 3"); } catch (Exception) { } }
                RestoreInput();
                Log("the host could not pick " + name + ": pick again");
                Plugin.Inst?.Say(Shown(name) + " is locked on the host's game. Pick another stage.", 600f);
            }
        }
    }
}
