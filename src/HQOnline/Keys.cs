// Own keys for online fights, and the key for the debug overlay. Saved in <game>/HQOnline/keys.txt.
// Overlay=F11 there picks the overlay key (any Unity KeyCode name; None turns it off). It was F7
// before 0.12.5, which is also the game's own camera/replay key. SkipTurn=F5 is the host's key to
// skip an AFK player's turn in a fight or on the character select (Rotation.SkipAfk).
//
// When switched on, these keys are added to what the player's Rewired controllers give
// (InputSample.Sample), and while a fight is linked the game's own keyboard bindings for the
// fight actions are switched off, so a key means only what is set here. Pads keep working.
// Directions are as seen on screen from the player's own fighter: Forward = towards the opponent.
using System;
using System.Collections.Generic;
using System.IO;
using Rewired;
using UnityEngine;

namespace HQOnline
{
    public static class Keys
    {
        public const int Forward = 0, Back = 1, Up = 2, Down = 3, A1 = 4, A2 = 5, A3 = 6, A4 = 7, BindKey = 8, Count = 9;
        public static readonly string[] Names = { "Forward", "Back", "Up", "Down", "Attack1", "Attack2", "Attack3", "Attack4", "Bind" };
        public static readonly string[] Labels = { "Forward (to opponent)", "Back", "Sidestep up", "Sidestep down", "Attack 1", "Attack 2", "Attack 3", "Attack 4", "Bind" };
        public static readonly KeyCode[] Key = new KeyCode[Count];
        public static bool Enabled;
        public static KeyCode OverlayKey = KeyCode.F11;   // shows/hides the debug overlay (Plugin)
        public static string OverlayName { get { return OverlayKey == KeyCode.None ? "no key" : OverlayKey.ToString(); } }
        public static KeyCode SkipKey = KeyCode.F5;   // host: skip the AFK player's turn (Rotation.SkipAfk)
        public static string SkipName { get { return SkipKey == KeyCode.None ? "no key" : SkipKey.ToString(); } }
        public static string Pick = "";   // the character to play as a guest ("" = the host chooses), see Match

        const float DoubleTime = 0.3f;
        static readonly float[] lastDown = { -9f, -9f, -9f, -9f };
        static string FilePath { get { return Path.Combine(Boot.Dir, "keys.txt"); } }

        public static void Load()
        {
            try
            {
                bool hasOverlay = false, hasSkip = false;
                if (File.Exists(FilePath))
                {
                    foreach (var raw in File.ReadAllLines(FilePath))
                    {
                        int eq = raw.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = raw.Substring(0, eq).Trim(), v = raw.Substring(eq + 1).Trim();
                        if (k == "Enabled") continue;   // own keys are not offered any more: the game's bindings are used
                        if (k == "Pick") { Pick = Match.ValidPick(v) ? v : ""; continue; }
                        if (k == "Overlay")
                        {
                            hasOverlay = true;
                            try { OverlayKey = (KeyCode)Enum.Parse(typeof(KeyCode), v, true); }
                            catch { Boot.Log("[keys] Overlay=" + v + " is not a key name, using " + OverlayKey); }
                            continue;
                        }
                        if (k == "SkipTurn")
                        {
                            hasSkip = true;
                            try { SkipKey = (KeyCode)Enum.Parse(typeof(KeyCode), v, true); }
                            catch { Boot.Log("[keys] SkipTurn=" + v + " is not a key name, using " + SkipKey); }
                            continue;
                        }
                        int i = Array.IndexOf(Names, k);
                        if (i < 0) continue;
                        try { Key[i] = (KeyCode)Enum.Parse(typeof(KeyCode), v); } catch { Key[i] = KeyCode.None; }
                    }
                }
                // Write the Overlay and SkipTurn lines once so players can find and change them.
                if (!hasOverlay || !hasSkip) Save();
                Boot.Log("[keys] loaded, overlay key " + OverlayName + ", skip turn key " + SkipName + ", own keys " + (Enabled ? "on" : "off") + ": " + Summary());
            }
            catch (Exception e) { Boot.Log("[keys] load failed: " + e.Message); }
        }

        public static void Save()
        {
            try
            {
                var lines = new List<string> { "Enabled=" + (Enabled ? "1" : "0"), "Pick=" + Pick, "Overlay=" + OverlayKey, "SkipTurn=" + SkipKey };
                for (int i = 0; i < Count; i++) lines.Add(Names[i] + "=" + Key[i]);
                File.WriteAllLines(FilePath, lines.ToArray());
                Boot.Log("[keys] saved, own keys " + (Enabled ? "on" : "off") + ": " + Summary());
            }
            catch (Exception e) { Boot.Log("[keys] save failed: " + e.Message); }
        }

        static string Summary()
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < Count; i++) sb.Append(i > 0 ? ", " : "").Append(Names[i]).Append('=').Append(Key[i]);
            return sb.ToString();
        }

        // ---------- setting a key from the menu ----------
        public static int Capture = -1;   // index waiting for a key press, or -1
        static int captureFrame;
        static KeyCode[] all;

        public static void StartCapture(int i) { Capture = Capture == i ? -1 : i; captureFrame = Time.frameCount; }

        // Call every frame. Keyboard keys and extra mouse buttons only; Esc cancels, Backspace clears.
        public static void CaptureUpdate()
        {
            if (Capture < 0 || Time.frameCount == captureFrame || !Input.anyKeyDown) return;
            if (all == null) all = (KeyCode[])Enum.GetValues(typeof(KeyCode));
            foreach (var k in all)
            {
                if (k == KeyCode.None || k == KeyCode.Mouse0 || k >= KeyCode.JoystickButton0 || !Input.GetKeyDown(k)) continue;
                if (k != KeyCode.Escape)
                {
                    Key[Capture] = k == KeyCode.Backspace || k == KeyCode.Delete ? KeyCode.None : k;
                    Save();
                }
                Capture = -1;
                return;
            }
        }

        static bool Held(int k) { return Key[k] != KeyCode.None && Input.GetKey(Key[k]); }
        static bool Pressed(int k) { return Key[k] != KeyCode.None && Input.GetKeyDown(Key[k]); }

        // A second press of the same direction key within DoubleTime. Call once a frame per key.
        static bool Double(int k, bool pressed)
        {
            if (!pressed) return false;
            float now = Time.unscaledTime;
            bool dbl = now - lastDown[k] <= DoubleTime;
            lastDown[k] = dbl ? -9f : now;
            return dbl;
        }

        // What the own keys give for fight action 'action' (index in InputSample.Actions) this
        // frame. guest: the values are for P2, whose sideways axis points the other way.
        public static void Read(int action, bool guest, out float axis, out bool held, out bool down, out bool dbl, out bool negDbl)
        {
            axis = 0f; held = false; down = false; dbl = false; negDbl = false;
            if (action == 0 || action == 1)
            {
                int pos, neg;
                if (action == 0) { pos = Forward; neg = Back; }
                else if (guest ? NetInput.FlipSideways : false) { pos = Up; neg = Down; }
                else { pos = Down; neg = Up; }
                bool hp = Held(pos), hn = Held(neg), pp = Pressed(pos), pn = Pressed(neg);
                axis = (hp ? 1f : 0f) - (hn ? 1f : 0f);
                held = hp; down = pp;
                dbl = Double(pos, pp); negDbl = Double(neg, pn);
            }
            else if (action >= 2 && action <= 6)
            {
                int k = A1 + (action - 2);
                held = Held(k); down = Pressed(k);
                axis = held ? 1f : 0f;
            }
        }

        // ---------- the game's own keyboard bindings for the fight actions ----------
        static readonly List<ActionElementMap> off = new List<ActionElementMap>();
        static bool applied;

        // Call every frame. inFight: an online fight is linked.
        public static void Apply(bool inFight)
        {
            bool want = Enabled && inFight;
            if (want == applied) return;
            applied = want;
            if (!ReInput.isReady) return;
            if (!want)
            {
                foreach (var e in off) if (e != null) e.enabled = true;
                if (off.Count > 0) Boot.Log("[keys] game keyboard bindings back on (" + off.Count + ")");
                off.Clear();
                return;
            }
            var ids = new List<int>();
            foreach (var name in InputSample.Actions) { var a = ReInput.mapping.GetAction(name); if (a != null) ids.Add(a.id); }
            for (int pid = 0; pid <= 1; pid++)
            {
                var p = ReInput.players.GetPlayer(pid);
                if (p == null) continue;
                foreach (var m in p.controllers.maps.GetAllMaps(ControllerType.Keyboard))
                {
                    if (m == null) continue;
                    foreach (var e in m.AllMaps)
                        if (e != null && e.enabled && ids.Contains(e.actionId)) { e.enabled = false; off.Add(e); }
                }
            }
            Boot.Log("[keys] own keys in use: " + off.Count + " game keyboard bindings off for this fight");
        }
    }
}
