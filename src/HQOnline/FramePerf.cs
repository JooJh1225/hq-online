// Frame timing, to tell where a frame drop comes from.
//
// Every frame: its length, how many physics steps ran in it (2 or more = physics catching up, the
// usual way a slow frame turns into several), how long this mod's own code took in it, and whether
// the garbage collector ran. Every frame over 50 ms is logged on its own ("[perf] long frame"),
// with the seconds since the last scene load. Every 5 s in a fight (or when a slow frame
// happened) one "[perf]" summary line.
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HQOnline
{
    public static class FramePerf
    {
        static double Now { get { return Time.realtimeSinceStartupAsDouble; } }

        // ---------- this mod's own time ----------
        static double modStart, modFrame;
        public static void Enter() { modStart = Now; }
        public static void Exit() { modFrame += Now - modStart; }

        public static int StepsThisFrame;
        public static void Step() { StepsThisFrame++; }

        static double sceneAt;
        static string scene = "";
        public static void SceneLoaded(string name) { sceneAt = Now; scene = name; }

        // ---------- per window ----------
        static int frames, over20, over33, over100, gcs0, gcs1, longLogged;
        static readonly int[] steps = new int[4];
        static double maxFrame, modSum, modMax, nextSummary;
        static int lastGc0 = -1, lastGc1 = -1;
        public static string LastLine = "";

        // Called first thing in Plugin.Update: the previous frame is complete.
        public static void FrameStart()
        {
            double dt = Time.unscaledDeltaTime;
            int g0 = System.GC.CollectionCount(0), g1 = System.GC.CollectionCount(1);
            int dg0 = lastGc0 < 0 ? 0 : g0 - lastGc0, dg1 = lastGc1 < 0 ? 0 : g1 - lastGc1;
            lastGc0 = g0; lastGc1 = g1;
            double mod = modFrame; modFrame = 0;
            int st = StepsThisFrame; StepsThisFrame = 0;

            frames++;
            if (dt > 0.020) over20++;
            if (dt > 0.034) over33++;
            if (dt > 0.100) over100++;
            if (dt > maxFrame) maxFrame = dt;
            steps[st > 3 ? 3 : st]++;
            modSum += mod; if (mod > modMax) modMax = mod;
            gcs0 += dg0; gcs1 += dg1;

            if (dt > 0.050 && longLogged < 15)
            {
                longLogged++;
                Boot.Log("[perf] long frame " + Ms(dt) + " ms in " + scene + " (" + (Now - sceneAt).ToString("0.0") + " s after its load): physics steps " + st
                    + ", mod " + (mod * 1000.0).ToString("0.0") + " ms, GC " + (dg0 + dg1 > 0 ? "ran (gen0 +" + dg0 + ", gen1 +" + dg1 + ")" : "no")
                    + ", time scale " + Time.timeScale.ToString("0.##") + (Match.Linked ? ", online fight" : ""));
            }

            if (Now < nextSummary) return;
            nextSummary = Now + 5.0;
            LastLine = "frames " + frames + " (" + (frames / 5.0).ToString("0") + "/s), over 20 ms " + over20 + ", over 33 ms " + over33 + ", over 100 ms " + over100
                + ", max " + Ms(maxFrame) + " ms; physics steps per frame 0:" + steps[0] + " 1:" + steps[1] + " 2:" + steps[2] + " 3+:" + steps[3]
                + "; mod avg " + (frames > 0 ? (modSum * 1000.0 / frames).ToString("0.00") : "0") + " ms, max " + (modMax * 1000.0).ToString("0.0")
                + " ms; GC " + gcs0 + "/" + gcs1 + "; fixed dt " + (Time.fixedDeltaTime * 1000f).ToString("0.0") + " ms, max dt " + (Time.maximumDeltaTime * 1000f).ToString("0") + " ms";
            if (Match.Linked || over33 > 0) Boot.Log("[perf] " + scene + ": " + LastLine);
            frames = over20 = over33 = over100 = gcs0 = gcs1 = longLogged = 0;
            steps[0] = steps[1] = steps[2] = steps[3] = 0;
            maxFrame = modSum = modMax = 0;
        }

        static int Ms(double s) { return (int)(s * 1000.0 + 0.5); }
    }
}
