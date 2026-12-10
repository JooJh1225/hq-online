// One character select screen for both players.
//
// What the screen is made of (recording and dumps of 12-06, scene CharacterSelect2):
//   - AssignControllers::FSM asks each local player to press a button ("ListenToButton",
//     "ListenToButton 2"); the event "fail" in the second one is what a keyboard P2 causes and
//     leads on to the two-player select.
//   - CharSelect_models/CharSel_2players/CharacterSelectP1 and ...P2 :: CharSelectFSM are the two
//     cursors. They read Rewired player 0 / 1: axes UIHorizontal and UIVertical, buttons Attack4
//     (pick), Attack2 (skins) and UICancel, all through the Rewired PlayMaker actions InputSwap
//     already knows. They write FighterLeft/RightResource and the skin globals themselves.
//   - CharSel_2players::FSM loads LevelSelect once both are ready.
//
// Host: plays P1 as usual. The P2 prompt is answered by the mod and the P2 cursor reads the
// friend's input (InputSwap + NetInput.Feed), so the friend really chooses on the host's screen.
// Guest: opens the same screen when the host does. Its two cursor FSMs do not act on their own:
// they replay every state the host's enter, with the host's variable values (FsmRemote), so the
// guest sees both cursors move exactly as on the host. It stays there (faded out once both have
// chosen) until the host has picked the stage and the match loads.
using System;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HQOnline
{
    public static class Select
    {
        public const string Scene = "CharacterSelect2";
        const string LoadingScene = "LoadingLevel", MenuScene = "TempMenu";
        static float nextNote;
        static int skips;
        static float Now { get { return Time.realtimeSinceStartup; } }
        static void Log(string s) { Boot.Log("[select] " + s); }

        public static bool Shared;   // host: the friend chose P2 on this screen (no separate pick is applied)
        static bool linked, waitingShown, hostSession, guestOpening, guestHere, followingHost;
        static float nextTry, nextSkip;
        static PlayMakerFSM assign;
        static readonly Wire tx = new Wire(64);

        static bool Online(SteamLink net) { return NetInput.Online(net); }

        public static void OnSceneLoaded(SteamLink net, string name)
        {
            bool wasGuestHere = guestHere;
            linked = false; assign = null; guestHere = false; skips = 0; hostP1 = hostP2 = null;
            if (waitingShown || wasGuestHere) { waitingShown = false; if (Plugin.Inst != null) Plugin.Inst.Say("", 0f); }
            bool host = Online(net) && net.Role == NetRole.Host;
            if (name == Scene)
            {
                guestOpening = false;
                Shared = false;
                if (host) { hostSession = true; Send(net, Msg.SelOpen); Log("told the friend to open the character select"); }
                else if (Online(net) && net.Role == NetRole.Guest) guestHere = true;
            }
            else if (name == MenuScene && hostSession)
            {
                hostSession = false;
                if (host) { Send(net, Msg.SelClose); Log("back in the main menu: told the others; the lobby stays open"); }
            }
            // Left the character select on its own (not following the host): out of the lobby.
            else if (name == MenuScene && wasGuestHere && !followingHost && Online(net) && net.Role == NetRole.Guest && !Match.GuestInMatch)
                net.EndSession("left the character select");
            followingHost = false;
        }

        // Host: a watcher joined while this screen is open: open it there too.
        public static void WatcherJoined(SteamLink net, Steamworks.CSteamID who)
        {
            if (!hostSession || !Online(net) || net.Role != NetRole.Host || SceneManager.GetActiveScene().name != Scene) return;
            net.SendOnly(who, () => Send(net, Msg.SelOpen));
            Log("a watcher joined: told it to open the character select");
        }

        static PlayMakerFSM hostP1, hostP2;

        // Host: each cursor reads its seat's player; the host's own seat reads the game's own
        // input for P1 (as without the mod) or the host's feed for P2.
        static void SetFeeds(SteamLink net)
        {
            int hs = Rotation.HostSeat(net);
            InputSwap.Feeds[0] = hs == 0 ? null : NetInput.SeatFeed(0);
            InputSwap.Feeds[1] = hs == 1 ? Match.HostLocal : NetInput.SeatFeed(1);
        }

        // Rotation: the seats changed while this screen is up.
        public static void SeatsChanged(SteamLink net)
        {
            if (!linked || net.Role != NetRole.Host || !hostP1 || !hostP2 || SceneManager.GetActiveScene().name != Scene) return;
            SetFeeds(net);
            Log("seats changed on the character select: P1 " + Rotation.Name(net, Rotation.Seat[0]) + ", P2 " + Rotation.Name(net, Rotation.Seat[1]));
        }

        static void Send(SteamLink net, byte type)
        {
            tx.Reset(); tx.U8(type);
            net.Send(tx, 1, true);
        }

        public static void OnMessage(SteamLink net, byte type, Wire r)
        {
            if (net.Role != NetRole.Guest) return;
            if (type == Msg.SelEnter) { FsmRemote.OnSelectMessage(r); return; }
            string scene = SceneManager.GetActiveScene().name;
            if (type == Msg.SelClose)
            {
                if (scene == Scene && !Match.GuestInMatch) { Log("host went back to the main menu: following (still in the lobby)"); followingHost = true; SceneManager.LoadScene(MenuScene, LoadSceneMode.Single); }
                return;
            }
            if (type != Msg.SelOpen) return;
            if (Match.GuestInMatch || Match.Linked) { Log("host opened the character select, but a match is running here"); return; }
            // Everything the host's cursors do from here on is kept until this side has the screen up.
            FsmRemote.ClearQueue();
            if (guestOpening) return;
            Picker.Abort("the host opened the character select");
            var g = FsmVariables.GlobalVariables;
            var l = g.FindFsmBool("FighterLeftIsAI"); if (l != null) l.Value = false;
            var rr = g.FindFsmBool("FighteRightIsAI"); if (rr != null) rr.Value = false;
            var lv = g.FindFsmString("NewLevelName"); if (lv != null) lv.Value = Scene;
            guestOpening = true;
            Log("host opened the character select: opening it here (from " + scene + ")");
            SceneManager.LoadScene(LoadingScene, LoadSceneMode.Single);
        }

        static PlayMakerFSM Find(string objectName, string fsmName)
        {
            foreach (var pf in PlayMakerFSM.FsmList)
                if (pf && pf.FsmName == fsmName && pf.gameObject.name == objectName && pf.gameObject.activeInHierarchy) return pf;
            return null;
        }

        public static void Update(SteamLink net)
        {
            if (SceneManager.GetActiveScene().name != Scene) return;
            if (!Online(net))
            {
                // The cursors here only follow the host: without the host there is no way on.
                if (guestHere) { guestHere = false; Log("connection lost on the character select: back to the main menu"); SceneManager.LoadScene(MenuScene, LoadSceneMode.Single); }
                return;
            }

            // The second "press any button" is for a local P2; there is none.
            if (Now >= nextSkip)
            {
                nextSkip = Now + 0.2f;
                if (!assign) assign = Find("AssignControllers", "FSM");
                if (assign && assign.ActiveStateName == "ListenToButton 2")
                {
                    // "fail" is what moved it on in the recording; "cancel" is the keyboard way.
                    string ev = skips++ < 3 ? "fail" : "cancel";
                    Log("answering the P2 controller prompt (" + ev + ")");
                    assign.SendEvent(ev);
                }
            }

            if (!linked && Now >= nextTry)
            {
                nextTry = Now + 0.25f;
                var p1 = Find("CharacterSelectP1", "CharSelectFSM");
                var p2 = Find("CharacterSelectP2", "CharSelectFSM");
                if (p1 && p2)
                {
                    linked = true;
                    if (net.Role == NetRole.Host)
                    {
                        // Both cursors get feed-aware reads: which one the host's own controller
                        // drives depends on its seat (Rotation), and can change on this screen.
                        int k = InputSwap.Apply(p1) + InputSwap.Apply(p2);
                        hostP1 = p1; hostP2 = p2;
                        SetFeeds(net);
                        Shared = true;
                        FsmRemote.HostLinkSelect(net, p1, p2);
                        Log("host: cursors P1 " + Rotation.Name(net, Rotation.Seat[0]) + ", P2 " + Rotation.Name(net, Rotation.Seat[1]) + " (" + k + " reads swapped; P1 in " + p1.ActiveStateName + ", P2 in " + p2.ActiveStateName + ")");
                    }
                    else
                    {
                        int blocked = BlockLevelLoad();
                        FsmRemote.GuestLinkSelect(p1, p2);
                        Log("guest: both cursors follow the host (" + blocked + " level loads blocked; P1 in " + p1.ActiveStateName + ", P2 in " + p2.ActiveStateName + ")");
                    }
                }
                else if (Now >= nextNote)
                {
                    nextNote = Now + 5f;
                    var sb = new System.Text.StringBuilder("waiting for the two-player cursors; controller prompt in '" + (assign ? assign.ActiveStateName : "?") + "'");
                    foreach (var pf in PlayMakerFSM.FsmList)
                        if (pf && pf.gameObject.activeInHierarchy && (pf.FsmName == "CharSelectFSM" || pf.gameObject.name == "CharSelect_models"))
                            sb.Append("; ").Append(pf.gameObject.name).Append("::").Append(pf.FsmName).Append(" in ").Append(pf.ActiveStateName);
                    Log(sb.ToString());
                }
            }

            if (linked && net.Role == NetRole.Host && Rotation.HostSeat(net) == 1) Match.SampleHostLocal(net);
            if (linked && net.Role == NetRole.Guest)
            {
                FsmRemote.GuestPump(false, 0f);
                if (!waitingShown)
                {
                    var ready = Find("CharSel_2players", "FSM");
                    if (ready && ready.ActiveStateName != "Ready?")
                    {
                        waitingShown = true;
                        Log("both chosen (" + ready.ActiveStateName + "): waiting for the host's stage");
                        if (Plugin.Inst != null) Plugin.Inst.Say("Both characters chosen. Waiting for the host to pick the stage...", 600f);
                    }
                }
            }
        }

        static string St(string objectName, string fsmName)
        {
            foreach (var pf in PlayMakerFSM.FsmList)
                if (pf && pf.FsmName == fsmName && pf.gameObject.name == objectName)
                    return pf.gameObject.activeInHierarchy ? pf.ActiveStateName : "(off)";
            return "(none)";
        }

        public static string DebugLine()
        {
            return "Select " + (linked ? "linked" : "not linked") + (guestHere ? " guest" : hostSession ? " host" : "")
                + "  prompt '" + St("AssignControllers", "FSM") + "'  mode '" + St("CharSelect_models", "FSM") + "'"
                + "\n  P1 cursor '" + St("CharacterSelectP1", "CharSelectFSM") + "'  P2 cursor '" + St("CharacterSelectP2", "CharSelectFSM") + "'  ready '" + St("CharSel_2players", "FSM") + "'";
        }

        // Guest: only the host moves on to the level select.
        static int BlockLevelLoad()
        {
            int n = 0;
            var pf = Find("CharSel_2players", "FSM");
            if (!pf) return 0;
            foreach (var st in pf.FsmStates)
            {
                var acts = st.Actions;
                if (acts == null) continue;
                var keep = new List<FsmStateAction>(acts.Length);
                foreach (var a in acts)
                {
                    if (a is HutongGames.PlayMaker.Actions.LoadLevel) { n++; continue; }
                    keep.Add(a);
                }
                if (keep.Count == acts.Length) continue;
                st.Actions = keep.ToArray();
                foreach (var a in st.Actions) if (a != null) a.Init(st);
            }
            return n;
        }
    }
}
