// The debugging overlay (F11 by default, see Keys.OverlayKey): everything needed to see where an online session is stuck, on screen,
// without opening the log. Rebuilt five times a second.
using System.Text;
using HutongGames.PlayMaker;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HQOnline
{
    public static class Overlay
    {
        static string text = "";
        static float next;
        public static int Lines = 1;

        static string G(string n) { var v = FsmVariables.GlobalVariables.FindFsmString(n); return v != null ? (v.Value ?? "") : "?"; }
        static string B(string n) { var v = FsmVariables.GlobalVariables.FindFsmBool(n); return v != null ? (v.Value ? "1" : "0") : "?"; }

        static void Sample(StringBuilder sb, InputSample s)
        {
            for (int i = 0; i < InputSample.N; i++)
            {
                bool axis = i < 2 || InputSample.Actions[i].StartsWith("UI") && InputSample.Actions[i] != "UICancel";
                if (axis) sb.Append(InputSample.Actions[i]).Append(' ').Append((s.Axis[i] / 127f).ToString("+0.0;-0.0;0.0")).Append("  ");
                else if (s.Held[i]) sb.Append('[').Append(InputSample.Actions[i]).Append("] ");
            }
        }

        public static string Text(SteamLink net)
        {
            if (Time.realtimeSinceStartup < next) return text;
            next = Time.realtimeSinceStartup + 0.2f;
            var sb = new StringBuilder(1024);
            string scene = SceneManager.GetActiveScene().name;
            sb.Append("Scene ").Append(scene).Append("   fps ").Append(Mathf.RoundToInt(1f / Mathf.Max(0.0001f, Time.unscaledDeltaTime)))
              .Append("   timeScale ").Append(Time.timeScale.ToString("0.##"));
            sb.Append("\nNet ").Append(net.Role).Append("  peer ").Append(net.Peer.IsValid() ? net.PeerName : "-")
              .Append("  proto ").Append(Msg.Proto).Append('/').Append(net.PeerProto)
              .Append("  ping ").Append(net.SteamPing >= 0 ? net.SteamPing + " ms" : "-")
              .Append("  heard ").Append(net.LastHeard >= 0 ? (Time.realtimeSinceStartup - net.LastHeard).ToString("0.0") + " s ago" : "-")
              .Append(net.Watching ? "  (watching)" : net.Role == NetRole.Host && net.WatcherNames.Length > 0 ? "  also here: " + net.WatcherNames : "")
              .Append(Rotation.Text(net).Length > 0 ? "\nseats: " + Rotation.Text(net) : "");
            sb.Append("\n").Append(net.StatsLine());
            sb.Append("\nInput ");
            sb.Append("delay ").Append(net.Role == NetRole.Guest ? NetInput.LatAvg + " ms (max " + NetInput.LatMaxShown + ")" : NetInput.FriendLatAvg + " ms (max " + NetInput.FriendLatMax + ", friend's)").Append("  ");
            if (net.Role == NetRole.Guest) { sb.Append("sent ").Append(NetInput.SentPerSec).Append("/s: "); Sample(sb, NetInput.guestSample); }
            else if (net.Role == NetRole.Host)
            {
                sb.Append("from friend ").Append(NetInput.RecvPerSec).Append("/s, last ")
                  .Append(NetInput.LastInputAt >= 0 ? ((Time.realtimeSinceStartup - NetInput.LastInputAt) * 1000f).ToString("0") + " ms ago" : "never").Append(": ");
                Sample(sb, NetInput.Latest);
            }
            else sb.Append('-');
            sb.Append("\nP2 reads ").Append(InputSwap.Feeds[1] == null ? "local controller" : InputSwap.Feeds[1] == NetInput.Feed ? "friend's input" : "a feed")
              .Append("   P1 reads ").Append(InputSwap.Feeds[0] == null ? "local controller" : "a feed");
            sb.Append("\nGlobals L '").Append(G("FighterLeftResource")).Append("' AI ").Append(B("FighterLeftIsAI"))
              .Append("   R '").Append(G("FighterRightResource")).Append("' AI ").Append(B("FighteRightIsAI"))
              .Append("   skin R '").Append(G("FighterRightCustomString")).Append("'   level '").Append(G("NewLevelName")).Append('\'');
            sb.Append("\nPick: friend '").Append(Match.FriendPick).Append("'  shared select ").Append(Select.Shared ? "yes" : "no");
            if (scene == Select.Scene) sb.Append("\n").Append(Select.DebugLine());
            sb.Append("\n").Append(PauseSync.Line());
            if (FramePerf.LastLine.Length > 0) sb.Append("\nPerf (5 s) ").Append(FramePerf.LastLine);
            sb.Append("\nMatch").Append(Match.Line(net));
            sb.Append("\nFSM ").Append(FsmRemote.Line());
            sb.Append("\n--- log ---");
            lock (Boot.Recent) foreach (var l in Boot.Recent) sb.Append('\n').Append(l.Length > 170 ? l.Substring(0, 170) + "..." : l);
            text = sb.ToString();
            Lines = 1;
            foreach (char c in text) if (c == '\n') Lines++;
            return text;
        }
    }
}
