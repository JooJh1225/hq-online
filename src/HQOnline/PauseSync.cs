// One pause for both games.
//
// The fight scene's PauseMenu/Pause::FSM (recording of 12-06 04:01):
//   "Pause?" waits for the pause key, a pad being unplugged or the window losing focus, then
//   "Freeze" broadcasts toPauseGlobal (fighters' input to 0, ragdolls kinematic, slow-motion FSM
//   to time scale 0), sets the time scale to 0 and shows the pause menu.
//   Resuming is the event "toUnpause": Freeze -> Wait 2 -> UnpauseGlobal (broadcasts
//   toUnpauseGlobal) -> Pause?.
// Here: whenever either game enters Freeze during an online fight, the other is put into Freeze
// too (same menu, same frozen fight); whenever either leaves it, the other gets "toUnpause".
// Leaving the fight from the guest's pause menu ends the match for both (Msg.Quit).
using System.Collections.Generic;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HQOnline
{
    public static class PauseSync
    {
        const string Frozen = "Freeze", Idle = "Pause?";
        static void Log(string s) { Boot.Log("[pause] " + s); }
        static float Now { get { return Time.realtimeSinceStartup; } }

        static PlayMakerFSM fsm;
        static string sceneOf;
        static bool shared;            // the pause both games should be in, as last agreed
        static bool wasPaused;
        static float hideCheckAt = -1f;
        static float pausedAt = -1f, resumeAt = -1f, frozenSince = -1f, lastActivity = -100f;
        static bool guest;
        // Freeze sends the slow-motion FSM into "Timescale0" for about 1 s; a resume that comes
        // before it is over is missed there and the time scale stays 0 (0.7.1 test, 11:14:39).
        const float MinPause = 1.1f;
        static readonly List<KeyValuePair<GameObject, bool>> shown = new List<KeyValuePair<GameObject, bool>>();
        static readonly Wire tx = new Wire(16);

        // This game's pause menu is up (the time scale belongs to it then, not to the host's snapshots).
        public static bool Paused { get { return fsm && fsm.ActiveStateName == Frozen; } }

        public static string Line()
        {
            return "Pause: menu here " + (fsm ? "'" + fsm.ActiveStateName + "'" : "(none)") + ", agreed " + (shared ? "paused" : "running");
        }

        public static void OnSceneLoaded()
        {
            fsm = null; sceneOf = null; wasPaused = false; shared = false; hideCheckAt = -1f; shown.Clear();
            pausedAt = -1f; resumeAt = -1f;
        }

        static PlayMakerFSM Find()
        {
            string scene = SceneManager.GetActiveScene().name;
            if (fsm && sceneOf == scene) return fsm;
            fsm = null;
            foreach (var pf in PlayMakerFSM.FsmList)
                if (pf && pf.FsmName == "FSM" && pf.gameObject.name == "Pause" && pf.transform.parent && pf.transform.parent.name == "PauseMenu")
                { fsm = pf; sceneOf = scene; break; }
            return fsm;
        }

        public static void Update(SteamLink net)
        {
            if (!NetInput.Online(net) || !Match.Linked) { wasPaused = false; frozenSince = -1f; return; }
            var pf = Find();
            if (!pf) return;
            bool paused = pf.ActiveStateName == Frozen;
            guest = net.Role == NetRole.Guest;
            Watchdog(paused);
            if (resumeAt >= 0f && Now >= resumeAt)
            {
                resumeAt = -1f;
                if (!shared && paused) { pf.SendEvent("toUnpause"); hideCheckAt = Now + 0.3f; Log("friend resumed: resuming here (held until the pause had settled)"); }
            }
            if (paused != wasPaused)
            {
                wasPaused = paused;
                lastActivity = Now;
                if (paused) { Remember(pf); pausedAt = Now; }
                if (paused != shared)
                {
                    shared = paused;
                    tx.Reset(); tx.U8(Msg.Pause); tx.U8((byte)(paused ? 1 : 0));
                    net.Send(tx, 1, true);
                    Log((paused ? "paused here" : "resumed here") + ": telling " + net.PeerName);
                }
            }
            // Resumed by the friend: if this game's menu did not close with the unpause, close it.
            if (hideCheckAt >= 0f && Now >= hideCheckAt)
            {
                hideCheckAt = -1f;
                if (!Paused)
                {
                    int n = 0;
                    foreach (var kv in shown)
                        if (kv.Key && kv.Key.activeSelf == kv.Value) { kv.Key.SetActive(!kv.Value); n++; }
                    if (n > 0) Log("closed what the pause had opened (" + n + " objects)");
                }
            }
        }

        // Not paused, yet the time scale has been 0 for over 1.5 s: an unpause was missed somewhere
        // and the fight would stay frozen (time scale carries over scene loads). Run the game's own
        // unpause broadcast and put time back.
        static void Watchdog(bool paused)
        {
            // The host's own game may hold time at 0 on purpose (a "press any key" wait): there
            // only right after a pause. The guest's time always follows the host's fight.
            if (paused || Match.StartHold || Time.timeScale >= 0.01f || (!guest && Now - lastActivity > 60f)) { frozenSince = -1f; return; }
            if (frozenSince < 0f) { frozenSince = Now; return; }
            if (Now - frozenSince < 1.5f) return;
            frozenSince = -1f;
            Log("time scale stuck at " + Time.timeScale + " without a pause menu: restoring (fixed dt " + Time.fixedDeltaTime + ", physics " + Physics.simulationMode + ")");
            Time.timeScale = 1f;
            var ts = FsmVariables.GlobalVariables.FindFsmFloat("TimeStep");
            Time.fixedDeltaTime = ts != null && ts.Value > 0.002f && ts.Value < 0.05f ? ts.Value : 1f / 60f;
            Physics.simulationMode = SimulationMode.FixedUpdate;
            PlayMakerFSM.BroadcastEvent("toUnpauseGlobal");
            Match.TimeRestored();
        }

        // What Freeze switched on or off, to undo it if the menu stays up after a remote resume.
        static void Remember(PlayMakerFSM pf)
        {
            shown.Clear();
            foreach (var st in pf.FsmStates)
            {
                if (st.Name != Frozen || st.Actions == null) continue;
                foreach (var a in st.Actions)
                {
                    var ag = a as ActivateGameObject;
                    if (ag == null || ag.activate == null) continue;
                    var go = pf.Fsm.GetOwnerDefaultTarget(ag.gameObject);
                    if (go) shown.Add(new KeyValuePair<GameObject, bool>(go, ag.activate.Value));
                }
            }
        }

        public static void OnMessage(SteamLink net, byte type, Wire r)
        {
            if (type == Msg.Pause)
            {
                bool want = r.RU8() != 0;
                lastActivity = Now;
                shared = want;
                var pf = Find();
                if (!pf || !Match.Linked) { Log("friend " + (want ? "paused" : "resumed") + " (no fight here)"); return; }
                string st = pf.ActiveStateName;
                if (want && st == Idle)
                {
                    pf.Fsm.SetState(Frozen);
                    Log("friend paused: pause menu opened here");
                }
                else if (!want && st == Frozen)
                {
                    float left = pausedAt < 0f ? 0f : MinPause - (Now - pausedAt);
                    if (left > 0f) { resumeAt = Now + left; Log("friend resumed: resuming here in " + left.ToString("0.0") + " s (pause still settling)"); }
                    else { pf.SendEvent("toUnpause"); hideCheckAt = Now + 0.3f; Log("friend resumed: resuming here"); }
                }
                else if (want) resumeAt = -1f;
                else Log("friend " + (want ? "paused" : "resumed") + "; pause here is in '" + st + "', left as it is");
            }
            else if (type == Msg.Quit && net.Role == NetRole.Host && Rotation.Taking)
            {
                // Others are waiting: the lobby goes on. The player leaves the lobby next, and
                // Rotation seats the next one and goes back to the character select.
                Log(Rotation.Name(net, net.From) + " left the match from the pause menu: the next player takes the seat");
            }
            else if (type == Msg.Quit && net.Role == NetRole.Host)
            {
                Log("friend left the match from the pause menu: back to the main menu");
                if (Plugin.Inst != null) Plugin.Inst.Say(net.PeerName + " left the match", 6f);
                Time.timeScale = 1f;
                if (SceneManager.GetActiveScene().name != "TempMenu") SceneManager.LoadScene("TempMenu", LoadSceneMode.Single);
            }
            else if (type == Msg.Note)
            {
                string s = r.RStr() ?? "";
                if (s.Length > 200) s = s.Substring(0, 200);
                Log("note from friend: " + s);
                if (Plugin.Inst != null) Plugin.Inst.Say(s, 8f);
            }
        }

        // Guest: this game left the fight for the main menu on its own (its pause menu).
        public static void GuestQuit(SteamLink net)
        {
            tx.Reset(); tx.U8(Msg.Quit);
            net.Send(tx, 1, true);
            Log("left the match from the pause menu: told the host");
        }

        public static void Note(SteamLink net, string s)
        {
            tx.Reset(); tx.U8(Msg.Note); tx.Str(s);
            net.Send(tx, 1, true);
        }
    }
}
