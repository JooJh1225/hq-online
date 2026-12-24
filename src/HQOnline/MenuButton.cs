// The online lobby screen inside the game's own main menu (scene TempMenu).
//
// Canvas_MainMenu/MainPanel holds the menu buttons at fixed positions, about 72 units apart, with
// automatic navigation (dump of 12-06). The "Remote Play" button is copied for everything here:
// its PlayMaker FSMs, event trigger and localisation are taken off each copy, so the copies keep
// the game's look and work with mouse, keyboard and pad.
//   - "Online Versus" goes under Remote Play; the buttons below move down one step.
//   - It opens the lobby screen: a panel next to MainPanel on the same canvas, laid out like it.
//     MainPanel is hidden while the lobby screen is up (and hidden again if the game's menu
//     logic turns it back on). Left: the title, a status line and the buttons (Create Lobby or
//     Invite Friend, Ready for the two seated players (ReadyCheck), Watch Instead / Join Players, Leave Lobby, Back).
//     Create Lobby makes a friends-only or public lobby (the Lobby: button switches; the host can
//     switch it later too). Find Lobby lists the public lobbies of this version on the right
//     (LobbyBrowser); selecting one joins it.
//     Right: who is in the lobby in two lists, Players (P1, P2, then the waiting line) and
//     Spectators, with ping and version. Anyone moves itself between the lists. The host also has
//     "Turns:" (Winner Stays or Host Picks), "Stage:" (who picks the stage: Host Picks, Loser
//     Picks or Take Turns between P1 and P2; Stage.cs), and selecting a name turns the left column into that
//     player's menu: Make P1, Make P2, Move to Spectators / Players, Skip Turn, Remove from Lobby
//     (select twice to confirm) and Back (Rotation, SteamLink.Kick). With developer keys the host
//     can add test players to try all of this alone (SteamLink.AddFake). Back, Esc or the pad's B
//     button closes the player menu, then the screen, and keeps the lobby.
//   - Joining a lobby from a Steam invite while in the main menu opens the lobby screen.
//   - Coming back to the main menu after a match with a lobby open shows the lobby screen again;
//     the host starts the next match from there.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace HQOnline
{
    public static class MenuButton
    {
        public const string Scene = "TempMenu";
        const string Source = "Button (1) online", Name = "Button HQOnline";
        const float ColumnX = 560f;      // the member list, right of the buttons
        const float Big = 0.88f;         // size of the lobby screen's buttons (the game's menu is 1)
        const float Small = 0.55f;       // size of the text rows
        const float RowStep = 38f;
        static readonly string[] Below = { "Button (1) training", "Button (1) Options", "Button Credits", "Button (2) quit" };
        const int MemberRows = 13;   // both lists with their headings

        static GameObject made, screen, mainPanel;
        // The main menu's ink drawings (GraphicsBlend: the changing pictures on the right) and the
        // sabre shadow (PanelBackground/ImageCienSzabli) sit behind the member list and made it hard
        // to read: hidden while the lobby screen is up, back when it closes. The parchment stays.
        static readonly GameObject[] art = new GameObject[2];
        static readonly bool[] artWasOn = new bool[2];
        static bool artHidden;

        static void HideArt(bool hide)
        {
            if (hide == artHidden) { if (hide) for (int i = 0; i < art.Length; i++) if (art[i] && art[i].activeSelf) art[i].SetActive(false); return; }
            artHidden = hide;
            for (int i = 0; i < art.Length; i++)
            {
                if (!art[i]) continue;
                if (hide) { artWasOn[i] = art[i].activeSelf; art[i].SetActive(false); }
                else if (artWasOn[i]) art[i].SetActive(true);
            }
        }
        // The main menu's painting sits right behind the lobby screen: every text of the screen gets
        // a light parchment outline so the dark letters stand out from the drawing (Halo).
        static readonly Color HaloColor = new Color(0.95f, 0.90f, 0.79f, 0.9f);
        static readonly Text[] memberLabels = new Text[MemberRows];
        static readonly Button[] memberBtns = new Button[MemberRows];
        static readonly Image[] memberImgs = new Image[MemberRows];
        static readonly Steamworks.CSteamID[] rowIds = new Steamworks.CSteamID[MemberRows];
        static readonly List<KeyValuePair<string, Steamworks.CSteamID>> rows = new List<KeyValuePair<string, Steamworks.CSteamID>>();
        static readonly List<Steamworks.CSteamID> lobbyMembers = new List<Steamworks.CSteamID>();
        static Text readyLabel, mainLabel, statusLabel, inviteLabel, countLabel, hintLabel, sideLabel, publicLabel, findLabel, directLabel, turnsLabel, stageLabel, subMoveLabel, subKickLabel;
        static Button inviteBtn, startBtn, sideBtn, leaveBtn, backBtn, onlineBtn, publicBtn, findBtn, directBtn, turnsBtn, stageBtn, testBtn;
        static Button subP1, subP2, subMove, subSkip, subKick, subBack;

        // Host: the player whose menu is in the left column (Nil = the normal buttons).
        static Steamworks.CSteamID subject = Steamworks.CSteamID.Nil, reselect = Steamworks.CSteamID.Nil;
        static Steamworks.CSteamID kickAsked = Steamworks.CSteamID.Nil;
        static float kickAskedAt;
        static float startWaitUntil = -1f;   // both ready (ReadyCheck): waiting for the players' routes to settle
        static Vector2 leftTop, stepDown;
        static bool browsing;
        static float nextBrowse;
        static readonly List<Button> navOrder = new List<Button>();
        static bool open, navDirty = true, wasInLobby;
        static float next;
        static bool gaveUp;

        // ---------- the game's own versus rules panel ----------
        static Button pendingClick;
        static float clickAt, verifyAt = -1f;
        static Transform optionsPanel;

        // Host, connected: show the game's Fight panel and press its "vs. Player" button, which
        // sets up a two-player fight and opens the rules panel (WoodenOrSharpPanel, dump of 12-06
        // 07:57). Choosing a weapon there goes on to the character select, where Select takes over.
        public static bool OpenVersusOptions(SteamLink net)
        {
            var scene = SceneManager.GetActiveScene();
            if (scene.name != Scene) return false;
            Transform canvas = null;
            foreach (var root in scene.GetRootGameObjects()) if (root && root.name == "Canvas_MainMenu") canvas = root.transform;
            if (!canvas) { Boot.Log("[menu] no Canvas_MainMenu: rules panel not opened"); return false; }
            var main = canvas.Find("MainPanel"); var fight = canvas.Find("FightPanel");
            optionsPanel = canvas.Find("WoodenOrSharpPanel");
            var vs = fight ? fight.Find("Button vs Player") : null;
            var btn = vs ? vs.GetComponent(typeof(Button)) as Button : null;
            if (!main || !btn || !optionsPanel) { Boot.Log("[menu] fight panel, vs. Player button or rules panel missing: rules panel not opened"); return false; }
            open = false;
            if (screen) screen.SetActive(false);
            HideArt(false);
            main.gameObject.SetActive(false);
            fight.gameObject.SetActive(true);
            pendingClick = btn; clickAt = Time.realtimeSinceStartup + 0.15f;
            Boot.Log("[menu] opening the game's versus rules panel");
            PauseSync.Note(net, "The host is choosing the rules. The character select opens next.");
            return true;
        }

        static void VersusUpdate()
        {
            float now = Time.realtimeSinceStartup;
            if (pendingClick != null && now >= clickAt)
            {
                var b = pendingClick; pendingClick = null;
                if (b && b.gameObject.activeInHierarchy) { b.onClick.Invoke(); verifyAt = now + 0.6f; }
                else { Boot.Log("[menu] vs. Player button not active: going straight to the character select"); Picker.DirectHost(Net); }
            }
            if (verifyAt >= 0f && now >= verifyAt)
            {
                verifyAt = -1f;
                if (optionsPanel && optionsPanel.gameObject.activeInHierarchy) Boot.Log("[menu] rules panel is up");
                else { Boot.Log("[menu] rules panel did not open: going straight to the character select"); Picker.DirectHost(Net); }
            }
        }

        public static void SceneChanged()
        {
            pendingClick = null; verifyAt = -1f; optionsPanel = null;
            art[0] = art[1] = null; artHidden = false;
            ReadyCheck.Rearm();
            gaveUp = false; made = null; screen = null; mainPanel = null; open = false; navDirty = true; Keys.Capture = -1;
            for (int i = 0; i < MemberRows; i++) { memberLabels[i] = null; memberBtns[i] = null; memberImgs[i] = null; rowIds[i] = Steamworks.CSteamID.Nil; }
            readyLabel = mainLabel = statusLabel = inviteLabel = countLabel = hintLabel = sideLabel = publicLabel = findLabel = directLabel = turnsLabel = stageLabel = subMoveLabel = subKickLabel = null;
            inviteBtn = startBtn = sideBtn = leaveBtn = backBtn = onlineBtn = publicBtn = findBtn = directBtn = turnsBtn = stageBtn = testBtn = null;
            subP1 = subP2 = subMove = subSkip = subKick = subBack = null;
            subject = reselect = kickAsked = Steamworks.CSteamID.Nil;
            browsing = false;
            navOrder.Clear();
        }

        static SteamLink Net { get { return Plugin.Net; } }

        static string Status()
        {
            var n = Net;
            if (n.Peer.IsValid())
            {
                if (n.PeerProto == 0) return "Connecting to " + n.PeerName + "...";
                if (n.PeerProto != Msg.Proto) return "Version mismatch: everyone needs " + Boot.Version;
                if (Match.Linked) return "Match running";
                if (startWaitUntil >= 0f) return "Settling the connection...";
                if (ReadyCheck.Active(n)) return ReadyLine(n);
                return Rotation.Seat[0].IsValid() && Rotation.Seat[1].IsValid() ? "Waiting for the fight to start" : "Waiting for two players";
            }
            if (ReadyCheck.Active(n)) return ReadyLine(n);
            if (n.Lobby.IsValid()) return n.Role == NetRole.Host ? (n.IsPublic ? "Public lobby open: invite friends or wait" : "Lobby open: invite friends") : "Joining the lobby...";
            if (browsing) return LobbyBrowser.Busy ? "Looking for lobbies..." : LobbyBrowser.Error.Length > 0 ? LobbyBrowser.Error : "Public lobbies (" + Boot.Version + ")";
            return n.Ready ? "No lobby yet: create or find one" : "Steam is not ready";
        }

        // "Ready: A yes, B -  (23 s)": both seated players press Ready to start (ReadyCheck).
        static string ReadyLine(SteamLink n)
        {
            string s = "Ready: ";
            for (int i = 0; i < 2; i++)
                s += (i > 0 ? ", " : "") + Rotation.Name(n, Rotation.Seat[i]) + (ReadyCheck.IsReady(n, i) ? " yes" : " -");
            int left = ReadyCheck.SecondsLeft(n);
            return left >= 0 ? s + "   (" + left + " s)" : s;
        }

        // Who plays next, once two are seated.
        static string Hint()
        {
            var n = Net;
            if (!n.Lobby.IsValid() && browsing) return "Select a lobby to join it. Find Lobby again to refresh.";
            if (!n.Lobby.IsValid()) return n.PublicPref ? "Create a public lobby: anyone with HQ Online " + Boot.Version + " can find and join it."
                : "Create a lobby, then invite friends from Steam. Or find a public lobby.";
            if (subject.IsValid()) return "What should happen to " + Rotation.Name(n, subject) + "?\nBack (Esc / B) returns to the lobby.";
            string second = (ReadyCheck.Active(n) ? "Both players press Ready to start.  " : "")
                + (n.Role == NetRole.Host ? "Host: select a name for that player's options." : "");
            string hostLine = second.Length > 0 ? "\n" + second : "";
            if (Rotation.Seat[0].IsValid() && Rotation.Seat[1].IsValid())
            {
                string pair = Rotation.Name(n, Rotation.Seat[0]) + " vs " + Rotation.Name(n, Rotation.Seat[1]);
                return (Match.Linked ? "Now: " : "Next: ") + pair
                    + (Rotation.Taking ? (Rotation.HostPicks ? "   The host picks each fight." : "   Winner stays, loser goes to the end of the line.") : "") + hostLine;
            }
            return "Up to " + SteamLink.MaxMembers + " in the lobby. Two players fight, the other players wait their turn." + hostLine;
        }

        public static void Update()
        {
            VersusUpdate();
            StartWhenSettled();
            if (made)
            {
                Set(mainLabel, Net.Lobby.IsValid() ? "Online Lobby" : "Online Versus");
                if (!screen) return;
                bool inLobby = Net.Lobby.IsValid();
                if (inLobby && !wasInLobby && !open && mainPanel && mainPanel.activeInHierarchy) Open();   // joined from a Steam invite
                wasInLobby = inLobby;
                if (open && !screen.activeSelf) { open = false; HideArt(false); }   // something else took over the menu
                if (!open) { Keys.Capture = -1; return; }
                if (mainPanel && mainPanel.activeSelf) mainPanel.SetActive(false);   // the game's menu logic turned it back on
                HideArt(true);
                Refresh();
                if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(KeyCode.JoystickButton1)) Back();
                return;
            }
            if (gaveUp || Time.realtimeSinceStartup < next) return;
            next = Time.realtimeSinceStartup + 0.5f;
            var scene = SceneManager.GetActiveScene();
            if (scene.name != Scene) return;
            try { Build(scene); }
            catch (Exception e) { gaveUp = true; Boot.Log("[menu] could not add the online menu: " + e); }
        }

        static void Refresh()
        {
            var n = Net;
            bool inLobby = n.Lobby.IsValid();
            bool hosting = inLobby && n.Role == NetRole.Host;
            if (subject.IsValid() && (!hosting || browsing || !StillHere(subject))) CloseMenu();
            bool menu = subject.IsValid();
            Set(statusLabel, menu ? "Player: " + Rotation.Name(n, subject) : Status());
            if (inLobby && !Plugin.DevKeys) browsing = false;
            if (browsing && !LobbyBrowser.Busy && Time.realtimeSinceStartup >= nextBrowse) Browse();
            Set(inviteLabel, inLobby ? "Invite Friend" : n.PublicPref ? "Create Public Lobby" : "Create Lobby");
            bool canSwitch = !inLobby || n.Role == NetRole.Host;
            Show(inviteBtn, !menu);
            Show(publicBtn, canSwitch && !menu);
            Set(publicLabel, (inLobby ? n.IsPublic : n.PublicPref) ? "Lobby: Public" : "Lobby: Friends Only");
            Show(findBtn, (!inLobby || Plugin.DevKeys) && !menu);
            Show(directBtn, !menu);
            Set(findLabel, browsing ? "Refresh List" : "Find Lobby");
            Set(directLabel, n.DirectWithFriends ? "Direct with Friends: On" : "Direct with Friends: Off");
            Show(leaveBtn, inLobby && !menu);
            bool readyUp = ReadyCheck.Active(n) && Rotation.SeatOf(n.Self) >= 0;
            Show(startBtn, readyUp && !menu);
            Set(readyLabel, readyUp && ReadyCheck.IsReady(n, Rotation.SeatOf(n.Self)) ? "Cancel Ready" : "Ready");
            Show(sideBtn, inLobby && !menu);
            Set(sideLabel, Rotation.IsSpectator(n.Self) ? "Join Players" : "Watch Instead");
            Show(turnsBtn, hosting && !menu);
            Set(turnsLabel, Rotation.HostPicks ? "Turns: Host Picks" : "Turns: Winner Stays");
            Show(stageBtn, hosting && !menu);
            Set(stageLabel, "Stage: " + Stage.ModeName);
            Show(testBtn, hosting && Plugin.DevKeys && !menu);
            Show(backBtn, !menu);
            if (kickAsked.IsValid() && Time.realtimeSinceStartup - kickAskedAt > 4f) kickAsked = Steamworks.CSteamID.Nil;
            // The player menu.
            bool spect = menu && Rotation.IsSpectator(subject);
            Show(subP1, menu && Rotation.SeatOf(subject) != 0);
            Show(subP2, menu && Rotation.SeatOf(subject) != 1);
            Show(subMove, menu);
            Set(subMoveLabel, spect ? "Move to Players" : "Move to Spectators");
            Show(subSkip, menu && !spect);
            Show(subKick, menu && subject != n.Self);
            Set(subKickLabel, kickAsked.IsValid() && kickAsked == subject ? "Remove: select again to confirm" : "Remove from Lobby");
            Show(subBack, menu);
            if (browsing) Lobbies(); else Members();
            Set(hintLabel, Hint());
            if (navDirty) { Layout(); Navigate(); }
            if (reselect.IsValid())
            {
                for (int i = 0; i < MemberRows; i++)
                    if (rowIds[i] == reselect && memberBtns[i] && memberBtns[i].enabled) { Select(memberBtns[i]); break; }
                reselect = Steamworks.CSteamID.Nil;
            }
            var es = EventSystem.current;
            if (es)
            {
                var sel = es.currentSelectedGameObject;
                var sb = sel ? sel.GetComponent(typeof(Button)) as Button : null;
                if (!sel || !sel.activeInHierarchy || !sel.transform.IsChildOf(screen.transform) || !sb || !sb.enabled) Select(menu ? FirstShown() : browsing ? findBtn : inviteBtn);
            }
        }

        // The shown buttons one under the other, the hint below them.
        static void Layout()
        {
            int shown = 0;
            foreach (var b in navOrder) if (b && b.gameObject.activeSelf) shown++;
            // Eight buttons at the menu's own step pushed the two-line hint off the bottom of the
            // screen (0.12.3, host in a lobby): closer together when there are more than six.
            float s = shown > 8 ? 0.78f : shown > 6 ? 0.85f : 1f, y = 2f;
            foreach (var b in navOrder)
                if (b && b.gameObject.activeSelf) { ((RectTransform)b.transform).anchoredPosition = leftTop - stepDown * y; y += s; }
            if (hintLabel && screen) RowOf(hintLabel).anchoredPosition = leftTop - stepDown * (y - s + 1f);
        }

        static RectTransform RowOf(Text t)
        {
            // TextRow's label sits inside a copied button object; move that object.
            var tr = t.transform;
            while (tr.parent && tr.parent != screen.transform) tr = tr.parent;
            return (RectTransform)tr;
        }

        static void Back()
        {
            if (subject.IsValid()) { CloseMenu(); return; }
            if (browsing) { browsing = false; navDirty = true; return; }
            Close();
        }

        // Find Lobby: (re)ask Steam for the open lobbies; the list shows on the right.
        static void Browse()
        {
            if (Net.Lobby.IsValid() && !Plugin.DevKeys) return;
            browsing = true; navDirty = true;
            nextBrowse = Time.realtimeSinceStartup + 15f;   // and again every 15 s while the list is up
            LobbyBrowser.Refresh(Net);
        }

        static readonly List<LobbyInfo> rowLobbies = new List<LobbyInfo>();

        // The public lobbies in place of the member lists.
        static void Lobbies()
        {
            rows.Clear(); rowLobbies.Clear();
            var nil = Steamworks.CSteamID.Nil;
            var found = LobbyBrowser.Found;
            Row(LobbyBrowser.Busy && found.Count == 0 ? "SEARCHING..." : "OPEN LOBBIES  " + found.Count, nil); rowLobbies.Add(null);
            foreach (var l in found) { Row(LobbyBrowser.Line(l), nil); rowLobbies.Add(l); }
            if (found.Count == 0 && !LobbyBrowser.Busy) { Row("      none right now: create a public lobby", nil); rowLobbies.Add(null); }
            Set(countLabel, "Find Lobby");
            for (int i = 0; i < MemberRows; i++)
            {
                if (!memberLabels[i]) continue;
                string text = i < rows.Count ? rows[i].Key : "";
                if (i == MemberRows - 1 && rows.Count > MemberRows) text = "... " + (rows.Count - MemberRows + 1) + " more";
                Set(memberLabels[i], text);
                rowIds[i] = nil;
                bool click = i < rowLobbies.Count && rowLobbies[i] != null && !(i == MemberRows - 1 && rows.Count > MemberRows);
                var b = memberBtns[i];
                if (b && b.enabled != click) { b.enabled = click; if (memberImgs[i]) memberImgs[i].enabled = click; navDirty = true; }
            }
        }

        static void Halo(GameObject root)
        {
            foreach (var c in root.GetComponentsInChildren(typeof(Text), true))
            {
                var t = (Text)c;
                // Two outlines: a wide soft one and a tight one, so thin strokes stay readable too.
                var wide = t.gameObject.AddComponent(typeof(Outline)) as Outline;
                if (wide) { wide.effectColor = new Color(HaloColor.r, HaloColor.g, HaloColor.b, 0.4f); wide.effectDistance = new Vector2(2f, -2f); }
                var tight = t.gameObject.AddComponent(typeof(Outline)) as Outline;
                if (tight) { tight.effectColor = HaloColor; tight.effectDistance = new Vector2(1f, -1f); }
            }
        }

        static void Show(Button b, bool on)
        {
            if (b && b.gameObject.activeSelf != on) { b.gameObject.SetActive(on); navDirty = true; }
        }

        // Up and down go through the buttons that are shown, wrapping around; right goes to the
        // names the host can move, left comes back.
        static void Navigate()
        {
            navDirty = false;
            var shown = new List<Button>();
            foreach (var b in navOrder) if (b && b.gameObject.activeSelf) shown.Add(b);
            var names = new List<Button>();
            foreach (var b in memberBtns) if (b && b.enabled && b.gameObject.activeSelf) names.Add(b);
            Chain(shown, names.Count > 0 ? names[0] : null, null);
            Chain(names, null, shown.Count > 0 ? shown[0] : null);
        }

        static void Chain(List<Button> list, Button right, Button left)
        {
            for (int i = 0; i < list.Count; i++)
            {
                var nav = new Navigation();
                nav.mode = Navigation.Mode.Explicit;
                nav.selectOnUp = list[(i + list.Count - 1) % list.Count];
                nav.selectOnDown = list[(i + 1) % list.Count];
                nav.selectOnRight = right;
                nav.selectOnLeft = left;
                list[i].navigation = nav;
            }
        }

        static void Select(Button b)
        {
            var es = EventSystem.current;
            if (es && b && b.gameObject.activeInHierarchy) es.SetSelectedGameObject(b.gameObject);
        }

        static void Open()
        {
            if (!screen) return;
            if (mainPanel) mainPanel.SetActive(false);
            screen.SetActive(true);
            HideArt(true);
            ReadyCheck.Rearm();
            open = true; navDirty = true;
            Refresh();
            Select(inviteBtn);
            Boot.Log("[menu] lobby screen open");
        }

        static void Close()
        {
            open = false; Keys.Capture = -1;
            if (screen) screen.SetActive(false);
            HideArt(false);
            if (mainPanel) mainPanel.SetActive(true);
            Select(onlineBtn);
        }

        static void Set(Text t, string s) { if (t && t.text != s) t.text = s; }

        // Who is in the lobby, in two lists: Players (P1, P2 and the waiting line once the host has
        // seated people, then members not placed yet) and Spectators (Rotation).
        static void Members()
        {
            var n = Net;
            var nil = Steamworks.CSteamID.Nil;
            rows.Clear();
            n.LobbyMembers(lobbyMembers);
            var shown = new HashSet<Steamworks.CSteamID>();
            rows.Add(new KeyValuePair<string, Steamworks.CSteamID>("", nil));   // heading, filled in below
            for (int s = 0; s < 2; s++)
                if (Rotation.Seat[s].IsValid()) { Row("P" + (s + 1) + "   " + Who(Rotation.Seat[s]), Rotation.Seat[s]); shown.Add(Rotation.Seat[s]); }
            for (int i = 0; i < Rotation.Line.Count; i++) { Row((i + 1) + ".   " + Who(Rotation.Line[i]), Rotation.Line[i]); shown.Add(Rotation.Line[i]); }
            foreach (var m in lobbyMembers)
                if (!shown.Contains(m) && !Rotation.IsSpectator(m)) { Row("      " + Who(m), m); shown.Add(m); }
            int players = rows.Count - 1;
            rows[0] = new KeyValuePair<string, Steamworks.CSteamID>("PLAYERS  " + players, nil);
            if (players == 0) Row("      -", nil);
            Row("", nil);
            int head = rows.Count;
            Row("", nil);
            int watching = 0;
            foreach (var m in lobbyMembers)
                if (!shown.Contains(m) && Rotation.IsSpectator(m)) { Row("      " + Who(m), m); shown.Add(m); watching++; }
            if (Rotation.IsSpectator(n.Self) && !shown.Contains(n.Self)) { Row("      " + Who(n.Self), n.Self); watching++; }
            rows[head] = new KeyValuePair<string, Steamworks.CSteamID>("SPECTATORS  " + watching, nil);
            if (watching == 0) Row("      -", nil);
            Set(countLabel, n.Lobby.IsValid() ? "Lobby " + lobbyMembers.Count + "/" + SteamLink.MaxMembers : "Lobby");
            bool host = n.Role == NetRole.Host && n.Lobby.IsValid();
            for (int i = 0; i < MemberRows; i++)
            {
                if (!memberLabels[i]) continue;
                var r = i < rows.Count ? rows[i] : new KeyValuePair<string, Steamworks.CSteamID>("", nil);
                if (i == MemberRows - 1 && rows.Count > MemberRows) r = new KeyValuePair<string, Steamworks.CSteamID>("... " + (rows.Count - MemberRows + 1) + " more", nil);
                Set(memberLabels[i], r.Key);
                rowIds[i] = r.Value;
                bool click = host && r.Value.IsValid() && !n.IsBanned(r.Value);
                var b = memberBtns[i];
                if (b && b.enabled != click) { b.enabled = click; if (memberImgs[i]) memberImgs[i].enabled = click; navDirty = true; }
            }
        }

        static void Row(string text, Steamworks.CSteamID id) { rows.Add(new KeyValuePair<string, Steamworks.CSteamID>(text, id)); }

        // Host: a name was selected; move that member to the other list.
        static void RowClick(int i)
        {
            var n = Net;
            if (browsing)
            {
                if (i < 0 || i >= rowLobbies.Count || rowLobbies[i] == null) return;
                LobbyBrowser.Join(n, rowLobbies[i]);
                return;
            }
            if (n.Role != NetRole.Host || i < 0 || i >= MemberRows || !rowIds[i].IsValid()) return;
            OpenMenu(rowIds[i]);
        }

        static void Say(string s) { if (Plugin.Inst != null) Plugin.Inst.Say(s, 4f); }

        // ---------- host: one player's menu in the left column ----------
        static void OpenMenu(Steamworks.CSteamID id)
        {
            if (subject != id) kickAsked = Steamworks.CSteamID.Nil;
            subject = id; navDirty = true;
            Refresh();
            Select(FirstShown());
        }

        static void CloseMenu()
        {
            if (!subject.IsValid()) return;
            reselect = subject;
            subject = Steamworks.CSteamID.Nil; kickAsked = Steamworks.CSteamID.Nil; navDirty = true;
        }

        static readonly List<Steamworks.CSteamID> hereTmp = new List<Steamworks.CSteamID>();
        static bool StillHere(Steamworks.CSteamID id)
        {
            var n = Net;
            if (id == n.Self) return true;
            if (n.IsBanned(id)) return false;
            n.LobbyMembers(hereTmp);
            return hereTmp.Contains(id);
        }

        static Button FirstShown()
        {
            foreach (var b in navOrder) if (b && b.gameObject.activeSelf) return b;
            return null;
        }

        // What the player menu's buttons do; each returns to the lobby list on that player's name.
        static void SubAct(int what)
        {
            var n = Net;
            var id = subject;
            if (n.Role != NetRole.Host || !id.IsValid()) { CloseMenu(); return; }
            switch (what)
            {
                case 0: Rotation.SetSeat(n, id, 0); break;
                case 1: Rotation.SetSeat(n, id, 1); break;
                case 2: Rotation.Request(n, id, !Rotation.IsSpectator(id)); break;
                case 3: Rotation.Skip(n, id); break;
                case 4:
                    if (id == n.Self) { Say("You are the host: Leave Lobby closes it."); return; }
                    if (kickAsked != id) { kickAsked = id; kickAskedAt = Time.realtimeSinceStartup; return; }
                    kickAsked = Steamworks.CSteamID.Nil;
                    n.Kick(id);
                    reselect = Steamworks.CSteamID.Nil;
                    subject = Steamworks.CSteamID.Nil; navDirty = true;
                    return;
            }
            CloseMenu();
        }

        static void AddTest()
        {
            if (!Net.AddFake()) Say(Net.Lobby.IsValid() ? "The lobby is full." : "Create a lobby first.");
        }

        static string Who(Steamworks.CSteamID id)
        {
            var n = Net;
            string s = Rotation.Name(n, id);
            if (id == n.LobbyOwner) s += " (host)";
            if (id == n.Self) { s += " (you)"; return s; }
            if (n.IsFake(id)) return s + "  test";
            if (n.IsBanned(id)) return s + "  removed";
            int proto = n.ProtoOf(id);
            if (proto == 0) s += "  connecting";
            else if (proto > 0 && proto != Msg.Proto) s += "  other version";
            else if (proto > 0)
            {
                int ms = n.PingTo(id);
                if (ms >= 0) s += "  " + ms + " ms";
            }
            return s;
        }

        public static bool Starting { get { return startWaitUntil >= 0f; } }

        public static void StartMatch()
        {
            var n = Net;
            if (n.Role != NetRole.Host) return;
            if (Match.Linked || Match.HostInMatch) return;
            if (!NetInput.Online(n)) { if (Plugin.Inst != null) Plugin.Inst.Say("Invite a friend first: the match starts once someone is connected.", 4f); return; }
            if (!Rotation.Seat[0].IsValid() || !Rotation.Seat[1].IsValid()) { if (Plugin.Inst != null) Plugin.Inst.Say("Two players are needed: move someone from Spectators to Players.", 4f); return; }
            if (n.IsFake(Rotation.Seat[0]) || n.IsFake(Rotation.Seat[1])) { Say("Test players cannot fight: make real players P1 and P2."); return; }
            Boot.Log("[menu] start match pressed: " + Rotation.Text(n));
            startWaitUntil = Time.realtimeSinceStartup + SettleLimit;
            StartWhenSettled();
        }

        // Steam can move a session from the relay to a direct route a few seconds after it opens;
        // in the middle of a round that stuttered input (0.4.3). Start once both players' routes
        // have stayed the same for SettleFor seconds, or after SettleLimit seconds anyway.
        const float SettleFor = 3f, SettleLimit = 10f;
        static void StartWhenSettled()
        {
            if (startWaitUntil < 0f) return;
            var n = Net;
            if (n.Role != NetRole.Host || Match.Linked || Match.HostInMatch) { startWaitUntil = -1f; return; }
            string why;
            bool settled = n.RoutesSettled(Rotation.Seat, SettleFor, out why);
            if (!settled && Time.realtimeSinceStartup < startWaitUntil) return;
            startWaitUntil = -1f;
            Boot.Log("[menu] starting the match: " + (settled ? "routes settled (" + n.RouteOf(Rotation.Seat[0]) + " / " + n.RouteOf(Rotation.Seat[1]) + ")" : "routes not settled after " + SettleLimit + " s (" + why + "), starting anyway"));
            Picker.Begin(n);
        }

        static void Click(Action a)
        {
            try { a(); }
            catch (Exception e) { Boot.Log("[menu] click failed: " + e); }
        }

        // A copy of the game's menu button without the game's behaviour. onClick null = a plain line of text.
        static Text Copy(RectTransform src, Transform parent, string name, Vector2 pos, float scale, string text, Action onClick, out Button button)
        {
            var go = (GameObject)UnityEngine.Object.Instantiate((UnityEngine.Object)src.gameObject, parent);
            go.name = name;
            var comps = new List<Component>();
            go.GetComponentsInChildren<Component>(true, comps);
            foreach (var c in comps)
            {
                if (c == null) continue;
                var pf = c as PlayMakerFSM;
                if (pf != null) { pf.enabled = false; UnityEngine.Object.Destroy(pf); continue; }
                string tn = c.GetType().Name;
                if (tn == "Localize") UnityEngine.Object.Destroy(c);
                else if (c is EventTrigger) KeepSounds((EventTrigger)c);
            }
            var rt = (RectTransform)go.transform;
            rt.anchoredPosition = pos;
            // Relative to the game button's own scale (it is not 1): forcing 1 made the text huge in 0.4.8.
            var ss = src.localScale;
            rt.localScale = new Vector3(ss.x * scale, ss.y * scale, ss.z);
            var label = go.GetComponentInChildren(typeof(Text), true) as Text;
            if (label && text != null) label.text = text;
            button = go.GetComponent(typeof(Button)) as Button;
            if (button)
            {
                if (onClick == null)
                {
                    button.enabled = false;
                    var img = go.GetComponent(typeof(Image)) as Image;
                    if (img) img.enabled = false;
                    button = null;
                }
                else
                {
                    button.onClick = new Button.ButtonClickedEvent();
                    button.onClick.AddListener(() => Click(onClick));
                }
            }
            go.SetActive(true);
            return label;
        }

        // The game's menu buttons make their hover/select sounds through an EventTrigger. Up to
        // 0.13.0 the copies lost it with the rest of the button's behaviour, so the lobby screen was
        // silent. Keep the trigger's hover and select entries (sounds, highlight) and drop the rest
        // (click / submit could start the game's own menu actions). This Unity build cannot read a
        // listener's target, so the kept entries are logged by method name once.
        static bool soundsLogged;
        static void KeepSounds(EventTrigger et)
        {
            var log = new System.Text.StringBuilder();
            for (int k = et.triggers.Count - 1; k >= 0; k--)
            {
                var entry = et.triggers[k];
                if (entry == null) { et.triggers.RemoveAt(k); continue; }
                var id = entry.eventID;
                bool keep = id == EventTriggerType.PointerEnter || id == EventTriggerType.PointerExit || id == EventTriggerType.Select || id == EventTriggerType.Deselect;
                if (!soundsLogged)
                {
                    log.Append(" " + id + (keep ? "(kept):" : "(dropped):"));
                    var cb = entry.callback;
                    if (cb != null) for (int i = 0; i < cb.GetPersistentEventCount(); i++) log.Append(" " + cb.GetPersistentMethodName(i));
                }
                if (!keep) et.triggers.RemoveAt(k);
            }
            if (!soundsLogged) { soundsLogged = true; Boot.Log("[menu] button trigger entries:" + log); }
        }

        static Text TextRow(RectTransform src, Transform parent, string name, Vector2 pos, float scale)
        {
            Button b;
            var label = Copy(src, parent, name, pos, scale, "", null, out b);
            if (label) { label.horizontalOverflow = HorizontalWrapMode.Overflow; label.verticalOverflow = VerticalWrapMode.Overflow; }
            return label;
        }

        // An empty panel laid over MainPanel: same anchors, size and scale, so the button positions match.
        static GameObject PanelLike(RectTransform like, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(like.parent, false);
            rt.anchorMin = like.anchorMin; rt.anchorMax = like.anchorMax; rt.pivot = like.pivot;
            rt.anchoredPosition = like.anchoredPosition; rt.sizeDelta = like.sizeDelta;
            rt.localScale = like.localScale; rt.localRotation = like.localRotation;
            rt.SetSiblingIndex(like.GetSiblingIndex() + 1);
            return go;
        }

        static void Build(Scene scene)
        {
            Transform panel = null;
            foreach (var root in scene.GetRootGameObjects())
                if (root && root.name == "Canvas_MainMenu") panel = root.transform.Find("MainPanel");
            if (!panel) return;   // not there yet
            var src = panel.Find(Source) as RectTransform;
            if (!src) { gaveUp = true; Boot.Log("[menu] main menu has no '" + Source + "' button; online menu not added"); return; }
            if (!(src.GetComponent(typeof(Button)) as Button)) { gaveUp = true; Boot.Log("[menu] '" + Source + "' is not a button; online menu not added"); return; }
            var srcLabel = src.GetComponentInChildren(typeof(Text), true) as Text;
            if (srcLabel && srcLabel.font) Hud.UseMenuFont(srcLabel.font, srcLabel.fontStyle);   // the banner in the menus' font

            // One step = the distance from the source button to the next one down.
            float step = 72f;
            var firstBelow = panel.Find(Below[0]) as RectTransform;
            if (firstBelow) step = Mathf.Clamp(src.anchoredPosition.y - firstBelow.anchoredPosition.y, 40f, 120f);
            var down = new Vector2(0f, step);
            // The lobby screen starts level with the top button of the game's menu.
            float topY = src.anchoredPosition.y;
            foreach (Transform c in panel)
            {
                var crt = c as RectTransform;
                if (crt && c.gameObject.activeSelf && c.GetComponent(typeof(Button)) != null) topY = Mathf.Max(topY, crt.anchoredPosition.y);
            }

            // The lobby screen, hidden until Online Versus is pressed.
            var scr = PanelLike((RectTransform)panel, "HQOnline Lobby");
            var t = scr.transform;
            var left = new Vector2(src.anchoredPosition.x, topY);
            var right = new Vector2(src.anchoredPosition.x + ColumnX, topY);
            Button b;
            Copy(src, t, "Title", left, 1.1f, "ONLINE LOBBY", null, out b);
            statusLabel = TextRow(src, t, "Status", left - down, Small);
            inviteLabel = Copy(src, t, "Button Invite", left - down * 2f, Big, "Create Lobby", () => { if (!Net.Lobby.IsValid()) Net.Host(); else Net.Invite(); }, out inviteBtn);
            publicLabel = Copy(src, t, "Button Public", left - down * 3f, Big, "Lobby: Friends Only", () => Net.SetPublic(!(Net.Lobby.IsValid() ? Net.IsPublic : Net.PublicPref)), out publicBtn);
            findLabel = Copy(src, t, "Button Find", left - down * 4f, Big, "Find Lobby", Browse, out findBtn);
            directLabel = Copy(src, t, "Button Direct", left - down * 5f, Big, "Direct with Friends: On", () => Net.DirectWithFriends = !Net.DirectWithFriends, out directBtn);
            readyLabel = Copy(src, t, "Button Start", left - down * 5f, Big, "Ready", () => ReadyCheck.Toggle(Net), out startBtn);
            turnsLabel = Copy(src, t, "Button Turns", left - down * 5f, Big, "Turns: Winner Stays", () => Rotation.HostPicks = !Rotation.HostPicks, out turnsBtn);
            stageLabel = Copy(src, t, "Button Stage", left - down * 5f, Big, "Stage: Host Picks", () => Stage.Mode = Stage.Mode + 1, out stageBtn);
            Copy(src, t, "Button Test", left - down * 5f, Big, "Add Test Player", AddTest, out testBtn);
            sideLabel = Copy(src, t, "Button Side", left - down * 6f, Big, "Watch Instead", () => Rotation.Request(Net, Net.Self, !Rotation.IsSpectator(Net.Self)), out sideBtn);
            Copy(src, t, "Button Leave", left - down * 7f, Big, "Leave Lobby", () => Net.Leave(), out leaveBtn);
            Copy(src, t, "Button Back", left - down * 8f, Big, "Back", Back, out backBtn);
            // The player menu (host), in the same column; Layout places whichever buttons are shown.
            Copy(src, t, "Button Sub P1", left - down * 2f, Big, "Make P1 (left)", () => SubAct(0), out subP1);
            Copy(src, t, "Button Sub P2", left - down * 2f, Big, "Make P2 (right)", () => SubAct(1), out subP2);
            subMoveLabel = Copy(src, t, "Button Sub Move", left - down * 2f, Big, "Move to Spectators", () => SubAct(2), out subMove);
            Copy(src, t, "Button Sub Skip", left - down * 2f, Big, "Skip Turn", () => SubAct(3), out subSkip);
            subKickLabel = Copy(src, t, "Button Sub Kick", left - down * 2f, Big, "Remove from Lobby", () => SubAct(4), out subKick);
            Copy(src, t, "Button Sub Back", left - down * 2f, Big, "Back", () => CloseMenu(), out subBack);
            foreach (var sb in new[] { subP1, subP2, subMove, subSkip, subKick, subBack }) if (sb) sb.gameObject.SetActive(false);
            navOrder.Clear(); navOrder.Add(inviteBtn); navOrder.Add(publicBtn); navOrder.Add(findBtn); navOrder.Add(directBtn); navOrder.Add(startBtn); navOrder.Add(turnsBtn); navOrder.Add(stageBtn); navOrder.Add(testBtn); navOrder.Add(sideBtn); navOrder.Add(leaveBtn); navOrder.Add(backBtn);
            navOrder.Add(subP1); navOrder.Add(subP2); navOrder.Add(subMove); navOrder.Add(subSkip); navOrder.Add(subKick); navOrder.Add(subBack);
            leftTop = left; stepDown = down;

            countLabel = Copy(src, t, "Lobby", right, Big, "Lobby", null, out b);
            var listTop = right - down;
            for (int i = 0; i < MemberRows; i++)
            {
                int idx = i;
                memberLabels[i] = Copy(src, t, "Member " + i, listTop - new Vector2(0f, RowStep * i), Small, "", () => RowClick(idx), out memberBtns[i]);
                if (memberLabels[i]) { memberLabels[i].horizontalOverflow = HorizontalWrapMode.Overflow; memberLabels[i].verticalOverflow = VerticalWrapMode.Overflow; }
                if (memberBtns[i]) { memberImgs[i] = memberBtns[i].GetComponent(typeof(Image)) as Image; memberBtns[i].enabled = false; if (memberImgs[i]) memberImgs[i].enabled = false; }
            }
            hintLabel = TextRow(src, t, "Hint", left - down * 9.5f, Small);
            Halo(scr);
            scr.SetActive(false);

            mainLabel = Copy(src, panel, Name, src.anchoredPosition - down, 1f, "Online Versus", Open, out onlineBtn);
            onlineBtn.transform.SetSiblingIndex(src.GetSiblingIndex() + 1);
            int moved = 0;
            foreach (var n in Below)
            {
                var r = panel.Find(n) as RectTransform;
                if (r) { r.anchoredPosition -= down; moved++; }
            }
            var canvasT = panel.parent;
            var g = canvasT.Find("GraphicsBlend"); art[0] = g ? g.gameObject : null;
            var sh = canvasT.Find("PanelBackground/ImageCienSzabli"); art[1] = sh ? sh.gameObject : null;
            screen = scr; mainPanel = panel.gameObject; made = onlineBtn.gameObject; wasInLobby = Net.Lobby.IsValid();
            Boot.Log("[menu] online menu added to the main menu (step " + step.ToString("0.0") + ", " + moved + " buttons moved down; background drawings " + (art[0] ? "found" : "missing") + ", sabre shadow " + (art[1] ? "found" : "missing") + ")");
            if (Net.Lobby.IsValid()) Open();   // back in the menu with a lobby open: show it
            Update();
        }
    }
}
