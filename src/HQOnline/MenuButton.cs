// The online menu inside the game's own main menu (scene TempMenu).
//
// Canvas_MainMenu/MainPanel holds the menu buttons at fixed positions, about 72 units apart, with
// automatic navigation (dump of 12-06). The "Remote Play" button is copied for everything here:
// its PlayMaker FSMs, event trigger and localisation are taken off each copy, so the copies keep
// the game's look and work with mouse, keyboard and pad.
//   - "Online Versus" goes under Remote Play; the buttons below move down one step.
//   - It opens a column to the right of the menu: status line, Invite Friend and Leave Lobby.
//     Once the friend is connected both games go to the real character select screen (Picker);
//     pressing Online Versus while connected goes there again.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace HQOnline
{
    public static class MenuButton
    {
        const string Scene = "TempMenu", Source = "Button (1) online", Name = "Button HQOnline";
        const float ColumnX = 540f;      // right of the main column
        const float Small = 0.6f;        // size of the rows on the keys and character pages
        const float PageTop = 250f, RowStep = 46f, SecondColumn = 340f;
        static readonly string[] Below = { "Button (1) training", "Button (1) Options", "Button Credits", "Button (2) quit" };
        static GameObject made, sub, leaveGo;
        static readonly GameObject[] pages = new GameObject[3];   // main, keys, character
        static Text mainLabel, statusLabel, inviteLabel, keysToggle, charLabel;
        static readonly Text[] keyLabels = new Text[Keys.Count];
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
            if (sub) sub.SetActive(false);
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
            gaveUp = false; made = null; sub = null; leaveGo = null; Keys.Capture = -1;
            mainLabel = statusLabel = inviteLabel = keysToggle = charLabel = null;
        }

        static SteamLink Net { get { return Plugin.Net; } }

        static string Status()
        {
            var n = Net;
            if (n.Peer.IsValid())
            {
                if (n.PeerProto == 0) return "Connecting to " + n.PeerName + "...";
                if (n.PeerProto != Msg.Proto) return "Version mismatch: both need " + Boot.Version;
                return (n.Role == NetRole.Host ? "Hosting " : "Joined ") + n.PeerName + (n.SteamPing >= 0 ? "  " + n.SteamPing + " ms" : "");
            }
            if (n.Lobby.IsValid()) return "Lobby open, waiting for a friend";
            return n.Ready ? "Not connected" : "Steam is not ready";
        }

        static string PickText()
        {
            if (Net.Role == NetRole.Host)
                return "P2: " + (Match.FriendPick.Length > 0 ? Match.FriendPick + " (friend's pick)" : "your choice");
            return "You: " + (Keys.Pick.Length > 0 ? Keys.Pick : "host chooses");
        }

        public static void Update()
        {
            VersusUpdate();
            if (made)
            {
                Set(mainLabel, Net.Peer.IsValid() && Net.PeerProto != 0 ? "Online: " + Net.PeerName : Net.Lobby.IsValid() ? "Online (lobby open)" : "Online Versus");
                if (!sub || !sub.activeInHierarchy) { Keys.Capture = -1; return; }
                if (pages[0].activeSelf)
                {
                    Set(statusLabel, Status());
                    Set(inviteLabel, Net.Lobby.IsValid() ? "Invite Friend Again" : "Invite Friend");
                    bool inLobby = Net.Lobby.IsValid();
                    if (leaveGo && leaveGo.activeSelf != inLobby) leaveGo.SetActive(inLobby);
                }
                return;
            }
            if (gaveUp || Time.realtimeSinceStartup < next) return;
            next = Time.realtimeSinceStartup + 0.5f;
            var scene = SceneManager.GetActiveScene();
            if (scene.name != Scene) return;
            try { Build(scene); }
            catch (Exception e) { gaveUp = true; Boot.Log("[menu] could not add the online menu: " + e); }
        }

        static void Set(Text t, string s) { if (t && t.text != s) t.text = s; }

        static void Show(int page)
        {
            Keys.Capture = -1;
            for (int i = 0; i < pages.Length; i++) if (pages[i]) pages[i].SetActive(i == page);
        }

        static void Click(Action a)
        {
            try { a(); }
            catch (Exception e) { Boot.Log("[menu] click failed: " + e); }
        }

        // A copy of the game's menu button without the game's behaviour. onClick null = a plain line of text.
        static Text Copy(RectTransform src, Transform parent, string name, Vector2 pos, float scale, string text, Action onClick, out GameObject go)
        {
            go = (GameObject)UnityEngine.Object.Instantiate((UnityEngine.Object)src.gameObject, parent);
            go.name = name;
            var comps = new List<Component>();
            go.GetComponentsInChildren<Component>(true, comps);
            foreach (var c in comps)
            {
                if (c == null) continue;
                var pf = c as PlayMakerFSM;
                if (pf != null) { pf.enabled = false; UnityEngine.Object.Destroy(pf); continue; }
                string tn = c.GetType().Name;
                if (tn == "EventTrigger" || tn == "Localize") UnityEngine.Object.Destroy(c);
            }
            var rt = (RectTransform)go.transform;
            rt.anchoredPosition = pos;
            // Relative to the game button's own scale (it is not 1): forcing 1 made the text huge in 0.4.8.
            var ss = src.localScale;
            rt.localScale = new Vector3(ss.x * scale, ss.y * scale, ss.z);
            var label = go.GetComponentInChildren(typeof(Text), true) as Text;
            if (label && text != null) label.text = text;
            var button = go.GetComponent(typeof(Button)) as Button;
            if (button)
            {
                if (onClick == null)
                {
                    button.enabled = false;
                    var img = go.GetComponent(typeof(Image)) as Image;
                    if (img) img.enabled = false;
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

        static GameObject Page(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(100f, 100f);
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

            // One step = the distance from the source button to the next one down.
            float step = 72f;
            var firstBelow = panel.Find(Below[0]) as RectTransform;
            if (firstBelow) step = Mathf.Clamp(src.anchoredPosition.y - firstBelow.anchoredPosition.y, 40f, 120f);
            var down = new Vector2(0f, step);
            GameObject g;

            // The column, hidden until Online Versus is pressed.
            var subGo = Page(panel, "HQOnline Menu");
            float x = src.anchoredPosition.x + ColumnX;

            // main page
            pages[0] = Page(subGo.transform, "Main");
            var top = new Vector2(x, src.anchoredPosition.y - step);
            statusLabel = Copy(src, pages[0].transform, "Status", top, 1f, "", null, out g);
            inviteLabel = Copy(src, pages[0].transform, "Button Invite", top - down, 1f, "Invite Friend", () => { if (!Net.Lobby.IsValid()) Net.Host(); else Net.Invite(); }, out g);
            Copy(src, pages[0].transform, "Button Leave", top - down * 2f, 1f, "Leave Lobby", () => Net.Leave(), out leaveGo);

            Show(0);
            subGo.SetActive(Net.Lobby.IsValid());   // back in the menu with a lobby open: show it

            mainLabel = Copy(src, panel, Name, src.anchoredPosition - down, 1f, "Online Versus", () =>
            {
                // Connected: go (back) to the character select. Otherwise open or close the column.
                if (Net.Peer.IsValid() && Net.PeerProto == Msg.Proto && !Match.Linked) { Picker.Begin(Net); return; }
                if (sub) { sub.SetActive(!sub.activeSelf); Show(0); }
            }, out g);
            g.transform.SetSiblingIndex(src.GetSiblingIndex() + 1);
            int moved = 0;
            foreach (var n in Below)
            {
                var b = panel.Find(n) as RectTransform;
                if (b) { b.anchoredPosition -= down; moved++; }
            }
            sub = subGo; made = g;
            Update();
            Boot.Log("[menu] online menu added to the main menu (step " + step.ToString("0.0") + ", " + moved + " buttons moved down)");
        }
    }
}
