// Starting a fight from the lobby screen: both seated players press Ready.
//
// Host: once P1 and P2 are both seated and the lobby screen is up (no fight, no character
// select), each seated player has a Ready button (the host's own too, when it plays). When both
// are ready the match starts (MenuButton.StartMatch). When one is ready, the other has Timeout
// seconds: then they go down to the spectators and the next in line takes the seat (the ready
// player stays ready, and the clock starts again for the newcomer). With nobody waiting there is no
// one to bring up, so the slow player keeps the seat and the clock stops; the host can still use
// Skip Turn or Move. A seat that changes hands is not ready. Test players are never ready.
// Members: Ready goes to the host as Msg.ReadyUp; the host sends who is ready and the seconds left
// as Msg.ReadyState, on every change and once a second while the clock runs.
using Steamworks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HQOnline
{
    public static class ReadyCheck
    {
        public const float Timeout = 30f;
        static readonly bool[] ready = new bool[2];
        static readonly CSteamID[] readyFor = { CSteamID.Nil, CSteamID.Nil };
        static float deadline = -1f, nextSend;
        static bool stopped;      // the clock ran out with nobody waiting: wait without a clock
        static int sentFlags = -1, sentLeft = -1;
        // Member's copy.
        static int flagsIn;
        static bool hostSaysOn;   // this host sends bit 2 (0.13.1 and later)
        static float deadlineIn = -1f;
        static readonly Wire tx = new Wire(16);
        static float Now { get { return Time.realtimeSinceStartup; } }
        static void Log(string s) { Boot.Log("[ready] " + s); }

        // Both were ready and the match is being started (rules panel, character select): no Ready
        // until the lobby screen opens again or the scene changes. 0.13.0: the friend could still
        // press Ready while the host chose the rules, and the "is ready" banner came up again.
        static bool launched;
        public static void Rearm() { launched = false; }

        // Is the ready check running (both seats taken, lobby screen)? A member follows the host's
        // word (bit 2 of Msg.ReadyState).
        public static bool Active(SteamLink net)
        {
            if (!net.Lobby.IsValid() || !Rotation.Seat[0].IsValid() || !Rotation.Seat[1].IsValid()) return false;
            if (Match.Linked || Match.HostInMatch || MenuButton.Starting) return false;
            if (SceneManager.GetActiveScene().name != MenuButton.Scene) return false;
            // A 0.13.0 host never sets bit 2: then the member goes by the screen alone, as 0.13.0 did.
            return net.Role == NetRole.Host ? !launched : (!hostSaysOn || (flagsIn & 4) != 0);
        }

        public static bool IsReady(SteamLink net, int seat)
        {
            if (seat < 0 || seat > 1) return false;
            return net.Role == NetRole.Host ? ready[seat] : (flagsIn & (1 << seat)) != 0;
        }

        // Seconds left on the clock, -1 without one.
        public static int SecondsLeft(SteamLink net)
        {
            float d = net.Role == NetRole.Host ? (stopped ? -1f : deadline) : deadlineIn;
            if (d < 0f) return -1;
            return Mathf.Max(0, Mathf.CeilToInt(d - Now));
        }

        // The Ready button: this game's own player.
        public static void Toggle(SteamLink net)
        {
            int seat = Rotation.SeatOf(net.Self);
            if (seat < 0 || !Active(net)) return;
            bool want = !IsReady(net, seat);
            if (net.Role == NetRole.Host) { Set(net, seat, net.Self, want); return; }
            flagsIn = want ? flagsIn | (1 << seat) : flagsIn & ~(1 << seat);   // shown at once; the host confirms
            tx.Reset(); tx.U8(Msg.ReadyUp); tx.U8((byte)(want ? 1 : 0));
            net.Send(tx, 1, true);
        }

        static void Set(SteamLink net, int seat, CSteamID who, bool on)
        {
            if (Rotation.Seat[seat] != who || ready[seat] == on) return;
            ready[seat] = on; readyFor[seat] = who;
            stopped = false;
            Log(Rotation.Name(net, who) + (on ? " is ready" : " is not ready any more"));
        }

        public static void OnMessage(SteamLink net, byte type, Wire r)
        {
            if (type == Msg.ReadyUp)
            {
                bool on = r.RU8() != 0;
                if (net.Role != NetRole.Host || !Active(net)) return;
                int seat = Rotation.SeatOf(net.From);
                if (seat >= 0) Set(net, seat, net.From, on);
                return;
            }
            int flags = r.RU8(), left = r.RU8();
            if (net.Role != NetRole.Guest) return;
            flagsIn = flags & 7;
            if ((flags & 4) != 0) hostSaysOn = true;
            deadlineIn = left == 255 ? -1f : Now + left;
        }

        public static void Update(SteamLink net)
        {
            if (net.Role != NetRole.Host) { if (!net.Lobby.IsValid()) { flagsIn = 0; deadlineIn = -1f; hostSaysOn = false; } return; }
            bool active = Active(net);
            for (int s = 0; s < 2; s++)
                if (readyFor[s] != Rotation.Seat[s] || !active) { ready[s] = false; readyFor[s] = Rotation.Seat[s]; }
            if (!active) { deadline = -1f; stopped = false; Send(net); return; }
            Send(net);   // the "check is on" bit, also when nobody is ready yet

            if (ready[0] && ready[1])
            {
                ready[0] = ready[1] = false; deadline = -1f; launched = true;
                Send(net);
                Log("both ready: starting");
                MenuButton.StartMatch();
                return;
            }
            int waitingFor = ready[0] ? 1 : ready[1] ? 0 : -1;
            if (waitingFor < 0) { deadline = -1f; stopped = false; }
            else if (deadline < 0f && !stopped)
            {
                deadline = Now + Timeout;
                Say(net, Rotation.Name(net, Rotation.Seat[1 - waitingFor]) + " is ready. " + Rotation.Name(net, Rotation.Seat[waitingFor])
                    + ": press Ready within " + (int)Timeout + " s.", 5f);
            }
            if (deadline >= 0f && !stopped && Now >= deadline)
            {
                var slow = Rotation.Seat[waitingFor];
                deadline = -1f;
                if (Rotation.Line.Count > 0)
                {
                    string next = Rotation.Name(net, Rotation.Line[0]);
                    Log(Rotation.Name(net, slow) + " was not ready in time: to the spectators, " + next + " comes up");
                    Rotation.Request(net, slow, true);
                    Say(net, Rotation.Name(net, slow) + " was not ready in time and now watches. " + next + " plays.", 5f);
                }
                else
                {
                    stopped = true;
                    Log(Rotation.Name(net, slow) + " was not ready in time, nobody waiting: keeps the seat");
                    Say(net, "Nobody is waiting, so " + Rotation.Name(net, slow) + " keeps the seat. Still waiting for Ready.", 5f);
                }
            }
            Send(net);
        }

        static void Send(SteamLink net)
        {
            int flags = (ready[0] ? 1 : 0) | (ready[1] ? 2 : 0) | (Active(net) ? 4 : 0);
            int left = SecondsLeft(net);
            if (left > 254) left = 254;
            int l = left < 0 ? 255 : left;
            if (flags == sentFlags && l == sentLeft && Now < nextSend) return;
            if (flags == 0 && sentFlags == 0) return;   // nothing running: said once
            // On a change at once; otherwise again every second with a clock, every 3 s without
            // (so a member who just joined learns it too).
            sentFlags = flags; sentLeft = l; nextSend = Now + (l == 255 ? 3f : 1f);
            if (!NetInput.Online(net)) return;
            tx.Reset(); tx.U8(Msg.ReadyState); tx.U8((byte)flags); tx.U8((byte)l);
            net.Send(tx, 1, true);
        }

        static void Say(SteamLink net, string s, float seconds)
        {
            Hud.Banner(s, seconds);
            if (NetInput.Online(net)) Hud.SendBanner(net, s, seconds);
        }
    }
}
