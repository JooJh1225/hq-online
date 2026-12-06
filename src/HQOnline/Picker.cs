// Choosing your online character on the game's real character select screen.
//
// The online menu's Character button opens CharacterSelect2 the way the game does (LoadingLevel
// with NewLevelName), as a fight against the AI so one controller is enough. The game empties
// FighterLeftResource / FighterRightResource when that screen opens and fills them as characters
// are chosen (dump of 12-06). The left one is the player's own choice. It is taken when the
// opponent's slot gets filled too or the game moves on to the level select, whichever comes
// first; then the game goes back to the main menu and the choice is sent to the host.
using System;
using HutongGames.PlayMaker;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HQOnline
{
    public static class Picker
    {
        const string SelectScene = "CharacterSelect2", LoadingScene = "LoadingLevel", MenuScene = "TempMenu", Prefix = "Characters\\Character";
        public static bool Active;
        static bool savedLeftAI, savedRightAI, saved;
        static string lastL = "", lastR = "", seenL = "";
        static float started;

        static void Log(string s) { Boot.Log("[pick] " + s); }
        static FsmVariables G { get { return FsmVariables.GlobalVariables; } }
        static string S(string n) { var v = G.FindFsmString(n); return v != null ? (v.Value ?? "") : ""; }

        // The friend is connected: both sides choose on their own character select screen.
        // Guest: own character only (Start). Host: the game's normal flow as a fight against the
        // AI, so one controller is enough: own character, an opponent (replaced by the friend's
        // choice when the match loads, and made human again there), then the stage.
        public static void Begin(SteamLink net)
        {
            if (Active || Match.Linked || Match.GuestInMatch) return;
            string scene = SceneManager.GetActiveScene().name;
            if (scene != MenuScene) { Log("not in the main menu (" + scene + "): character select not opened"); return; }
            if (net.Role == NetRole.Guest) return;   // the host opens the shared character select (Select.cs)
            if (net.Role != NetRole.Host) return;
            // The game's own "vs. Player" flow: rules panel (weapons, auto distance, slow motion,
            // fencing priority, side swaps), then the two-player character select.
            if (MenuButton.OpenVersusOptions(net)) return;
            DirectHost(net);
        }

        // Straight to the two-player character select with the rules as they are.
        public static void DirectHost(SteamLink net)
        {
            var l = G.FindFsmBool("FighterLeftIsAI"); var r = G.FindFsmBool("FighteRightIsAI");
            if (l != null) l.Value = false;
            if (r != null) r.Value = false;
            var lv = G.FindFsmString("NewLevelName"); if (lv != null) lv.Value = SelectScene;
            Log("host: opening the two-player character select (the friend moves the P2 cursor)");
            SceneManager.LoadScene(LoadingScene, LoadSceneMode.Single);
        }

        public static void Start()
        {
            if (Active || Match.Linked) return;
            var l = G.FindFsmBool("FighterLeftIsAI"); var r = G.FindFsmBool("FighteRightIsAI");
            if (l != null && r != null) { savedLeftAI = l.Value; savedRightAI = r.Value; saved = true; l.Value = false; r.Value = true; }
            var lv = G.FindFsmString("NewLevelName"); if (lv != null) lv.Value = SelectScene;
            Active = true; lastL = lastR = seenL = ""; started = Time.realtimeSinceStartup;
            Log("opening the character select screen");
            SceneManager.LoadScene(LoadingScene, LoadSceneMode.Single);
        }

        static void Restore()
        {
            if (!saved) return;
            saved = false;
            var l = G.FindFsmBool("FighterLeftIsAI"); var r = G.FindFsmBool("FighteRightIsAI");
            if (l != null) l.Value = savedLeftAI;
            if (r != null) r.Value = savedRightAI;
        }

        public static void OnSceneLoaded(string name)
        {
            if (!Active) return;
            if (name == LoadingScene || name == SelectScene) return;
            if (name == "LevelSelect") { Finish("level select reached"); return; }
            Active = false; Restore();
            Log("left the character select (" + name + ") without a choice");
        }

        // The host started a match, or the connection needs the scene: stop without touching scenes.
        public static void Abort(string why)
        {
            if (!Active) return;
            Active = false; Restore();
            Log("stopped: " + why);
        }

        public static void Update(SteamLink net)
        {
            if (!Active || SceneManager.GetActiveScene().name != SelectScene) return;
            string l = S("FighterLeftResource"), r = S("FighterRightResource");
            float t = Time.realtimeSinceStartup - started;
            if (l != lastL) { Log(t.ToString("0.0") + " s: left = '" + l + "' (custom '" + S("FighterLeftCustomString") + "', bundle '" + S("BundleNameLeftGlobal") + "')"); lastL = l; if (l.Length > 0) seenL = l; }
            if (r != lastR) { Log(t.ToString("0.0") + " s: right = '" + r + "'"); lastR = r; }
            if (seenL.Length > 0 && r.Length > 0) Finish("opponent slot filled");
        }

        static void Finish(string why)
        {
            string l = S("FighterLeftResource");
            if (l.Length == 0) l = seenL;
            Active = false; Restore();
            string name = l.StartsWith(Prefix) ? l.Substring(Prefix.Length) : "";
            if (name.Length > 0)
            {
                Keys.Pick = name; Keys.Save();
                Log("chosen: " + name + " (" + why + "; skin '" + S("FighterLeftCustomString") + "', bundle '" + S("BundleNameLeftGlobal") + "' not sent yet)");
                Match.SendPick(Plugin.Net);
            }
            else Log("no usable choice (" + why + "): '" + l + "'");
            SceneManager.LoadScene(MenuScene, LoadSceneMode.Single);
        }
    }
}
