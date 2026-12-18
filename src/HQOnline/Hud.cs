// FPS, ping and packet loss in the top right corner during an online fight, in the game's own font.
// And the banner: a big line at the top centre for a few seconds (who fights next, who won, a
// skipped turn), on every screen in the lobby: the host shows it and sends it (Msg.Banner).
//
// A screen-space canvas of the mod's own (kept across scene loads) with uGUI Texts. Its font
// is taken from the game's menu text the first time one is found, so it looks like the game.
using UnityEngine;
using UnityEngine.UI;

namespace HQOnline
{
    public static class Hud
    {
        static GameObject root;
        static Text text;
        static Font font;
        static float next, fontTry;
        static int frames;
        static float since;

        // The font most of the game's own texts on screen use. Unity's built-in fonts (Arial,
        // LegacySansSerif, LegacyRuntime) and the mod's own texts do not count: up to 0.13.0 the
        // banner, made before a game font was found, used LegacyRuntime and was then taken for the
        // game's font itself, so the banner kept a different font from the menus.
        // The main menu's own button font (MenuButton.Build hands it over): the font players see in
        // the menus. 0.13.0 test: the most-used font at start-up was BENEG__ from the splash screen,
        // so the banner did not look like the menus. This one wins over anything FindFont found.
        static bool fromMenu;
        public static void UseMenuFont(Font f, FontStyle style)
        {
            if (!f || (fromMenu && font == f)) return;
            font = f; fromMenu = true;
            Boot.Log("[hud] font from the main menu: " + f.name);
            if (text) text.font = f;
            if (banner) banner.font = f;
        }

        static bool Builtin(Font f) { return !f || f.name == "Arial" || f.name.StartsWith("Legacy"); }

        static void FindFont()
        {
            if (font || Time.realtimeSinceStartup < fontTry) return;
            fontTry = Time.realtimeSinceStartup + 2f;
            var count = new System.Collections.Generic.Dictionary<Font, int>();
            foreach (var t in Object.FindObjectsOfType<Text>())
            {
                if (!t || t == text || t == banner || Builtin(t.font) || !t.gameObject.activeInHierarchy) continue;
                int c; count.TryGetValue(t.font, out c); count[t.font] = c + 1;
            }
            int best = 0;
            foreach (var kv in count) if (kv.Value > best) { best = kv.Value; font = kv.Key; }
            if (!font) return;
            Boot.Log("[hud] font: " + font.name + " (" + best + " texts)");
            if (text) text.font = font;
            if (banner) banner.font = font;
        }

        static void Make()
        {
            root = new GameObject("HQOnline HUD", typeof(RectTransform));
            Object.DontDestroyOnLoad(root);
            var canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;
            var scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;

            var go = new GameObject("Stats", typeof(RectTransform));
            go.transform.SetParent(root.transform, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = new Vector2(-24f, -190f);   // below the score board (it overlapped at -16)
            rt.sizeDelta = new Vector2(900f, 50f);
            text = go.AddComponent<Text>();
            text.alignment = TextAnchor.UpperRight;
            text.fontSize = 30;
            text.color = new Color(1f, 1f, 1f, 0.9f);
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.font = font ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var outline = go.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.8f);
            outline.effectDistance = new Vector2(2f, -2f);
        }

        // ---------- banner ----------
        static GameObject bannerRoot;
        static Text banner;
        static float bannerUntil = -1f;
        static readonly Wire tx = new Wire(256);

        public static void Banner(string s, float seconds)
        {
            if (string.IsNullOrEmpty(s)) return;
            Boot.Log("[hud] banner: " + s);
            try
            {
                if (!bannerRoot) MakeBanner();
                banner.text = s;
                if (font && banner.font != font) banner.font = font;
                bannerUntil = Time.realtimeSinceStartup + Mathf.Clamp(seconds, 1f, 15f);
                bannerRoot.SetActive(true);
            }
            catch (System.Exception e) { Boot.Log("[hud] banner could not be shown: " + e.Message); if (Plugin.Inst != null) Plugin.Inst.Say(s, seconds); }
        }

        // Host: the same banner on every member's screen.
        public static void SendBanner(SteamLink net, string s, float seconds)
        {
            tx.Reset(); tx.U8(Msg.Banner); tx.Str(s.Length > 200 ? s.Substring(0, 200) : s); tx.U8((byte)Mathf.Clamp(Mathf.RoundToInt(seconds), 1, 15));
            net.Send(tx, 1, true);
        }

        public static void OnMessage(SteamLink net, Wire r)
        {
            if (net.Role != NetRole.Guest) return;   // only from the host
            string s = r.RStr();
            int seconds = r.Left >= 1 ? r.RU8() : 5;
            if (s.Length > 200) s = s.Substring(0, 200);
            var clean = new System.Text.StringBuilder(s.Length);
            foreach (char c in s) if (c >= 0x20 && c != '<' && c != '>') clean.Append(c);   // no rich-text tags or control characters
            Banner(clean.ToString(), seconds);
        }

        static void MakeBanner()
        {
            bannerRoot = new GameObject("HQOnline Banner", typeof(RectTransform));
            Object.DontDestroyOnLoad(bannerRoot);
            var canvas = bannerRoot.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32001;
            var scaler = bannerRoot.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;
            var go = new GameObject("Text", typeof(RectTransform));
            go.transform.SetParent(bannerRoot.transform, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -190f);   // below the top edge, above the menus and the fighters
            rt.sizeDelta = new Vector2(1700f, 140f);
            banner = go.AddComponent<Text>();
            banner.alignment = TextAnchor.UpperCenter;
            banner.fontSize = 52;
            banner.supportRichText = false;
            banner.color = new Color(1f, 0.95f, 0.82f, 1f);
            banner.raycastTarget = false;
            banner.horizontalOverflow = HorizontalWrapMode.Wrap;
            banner.verticalOverflow = VerticalWrapMode.Overflow;
            banner.font = font ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            banner.fontStyle = FontStyle.Normal;   // the menu's bold style with the outline was too heavy to read
            var outline = go.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.75f);
            outline.effectDistance = new Vector2(1.5f, -1.5f);   // thin: a thick outline filled in the letters
        }

        static void BannerUpdate()
        {
            if (!bannerRoot || !bannerRoot.activeSelf) return;
            float left = bannerUntil - Time.realtimeSinceStartup;
            if (left <= 0f) { bannerRoot.SetActive(false); return; }
            var c = banner.color; c.a = Mathf.Clamp01(left / 0.5f); banner.color = c;   // fades out in the last half second
        }

        public static void Update(SteamLink net)
        {
            FindFont();
            BannerUpdate();
            frames++;
            bool show = NetInput.Online(net) && Match.Linked;
            if (!show) { if (root && root.activeSelf) root.SetActive(false); since = Time.unscaledTime; frames = 0; return; }
            if (!root) { try { Make(); } catch (System.Exception e) { Boot.Log("[hud] could not be made: " + e.Message); return; } }
            if (!root.activeSelf) root.SetActive(true);
            if (Time.unscaledTime < next) return;
            float span = Time.unscaledTime - since;
            int fps = span > 0f ? Mathf.RoundToInt(frames / span) : 0;
            frames = 0; since = Time.unscaledTime; next = since + 0.5f;
            int ping = net.SteamPing >= 0 ? net.SteamPing : (net.RttMs >= 0 ? Mathf.RoundToInt(net.RttMs) : -1);
            float loss = net.QualLocal < 0f ? 0f : Mathf.Max(0f, Mathf.Max(1f - net.QualLocal, 1f - net.QualRemote));
            string pingText = ping >= 0 ? ping + " ms" : "-";
            // INPUT: on the guest its own measured delay; on the host the guest's, as reported.
            int inp = net.Role == NetRole.Guest ? NetInput.LatAvg : (Time.realtimeSinceStartup - NetInput.FriendLatAt < 3f ? NetInput.FriendLatAvg : -1);
            string inpText = inp >= 0 ? "    " + (net.Role == NetRole.Guest ? "INPUT " : "P2 INPUT ") + inp + " ms" : "";
            if (net.Watching || (net.Role == NetRole.Host && Rotation.HostSeat(net) < 0)) inpText = "    WATCHING";
            if (Rotation.Line.Count > 0) inpText += "    " + Rotation.Line.Count + " WAITING";
            text.text = "FPS " + fps + "    PING " + pingText + "    LOSS " + Mathf.RoundToInt(loss * 100f) + "%" + inpText;
            text.color = fps < 50 || ping > 120 || loss >= 0.03f ? new Color(1f, 0.75f, 0.4f, 0.95f) : new Color(1f, 1f, 1f, 0.9f);
        }
    }
}
