// FPS, ping and packet loss in the top right corner during an online fight, in the game's own font.
//
// A screen-space canvas of the mod's own (kept across scene loads) with one uGUI Text. Its font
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

        static void FindFont()
        {
            if (font || Time.realtimeSinceStartup < fontTry) return;
            fontTry = Time.realtimeSinceStartup + 2f;
            foreach (var t in Object.FindObjectsOfType<Text>())
                if (t && t.font && t != text && t.font.name != "Arial" && t.font.name != "LegacySansSerif") { font = t.font; break; }
            if (font) { Boot.Log("[hud] font: " + font.name); if (text) text.font = font; }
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

        public static void Update(SteamLink net)
        {
            FindFont();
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
