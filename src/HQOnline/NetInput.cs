// The guest's controller drives P2 on the host.
//
// Guest: every frame, reads the fight actions from its own Rewired players 0 and 1 (keyboard or
// pad, whichever the friend uses) and sends them unreliably on channel 0, at most 60 times a
// second plus at once on a new press. The guest plays P2, who faces left: player 0's layout is the
// P1 layout (made for facing right), so its directions are mirrored first; player 1's layout is
// already the P2 layout.
// Host: keeps the latest state in Feed; Match plugs Feed into P2 through InputSwap whenever a fight
// is loaded, and forwards the same state to the guest's mirror in every snapshot.
using System;
using Rewired;
using UnityEngine;

namespace HQOnline
{
    // One controller's fight actions. "Pressed this frame" answers are kept as running counters
    // (wrapping bytes), so a lost unreliable packet only delays a press instead of dropping it.
    public sealed class InputSample
    {
        // Fight actions read by the fighters' InputFSM/GuardsFSM (M1). Same order on both sides;
        // Msg.Proto covers changes.
        public static readonly string[] Actions = { "Forward", "Right", "Attack1", "Attack2", "Attack3", "Attack4", "Bind", "1and2", "1and3", "2and4", "3and4",
            // The character select cursors (Select.cs). Screen directions: never mirrored.
            "UIHorizontal", "UIVertical", "UICancel" };
        public static int N { get { return Actions.Length; } }
        const int Count = 14;
        public const int Bytes = Count * 5;

        public readonly sbyte[] Axis = new sbyte[Count];
        public readonly bool[] Held = new bool[Count];
        public readonly byte[] Down = new byte[Count], Dbl = new byte[Count], Neg = new byte[Count];
        // This player's camera shows the fight from the other side (F8, InputSwap.SyncViews). On the
        // wire: bit 1 of the first action's held byte, which versions up to 0.13.3 ignore.
        public bool Reversed;
        bool have;   // counters hold a real previous value (for Read)

        // Reads local Rewired players 0 and 1 together. If feed is given, it is updated like the
        // game would see it (axes, held, and a pulse per new press). Returns true on a new press.
        // mirror (guest, playing P2): player 0's Forward, and Right if NetInput.FlipSideways, are
        // turned around: its negative direction becomes positive and the other way round.
        public bool Sample(InputFeed feed, bool mirror = false)
        {
            if (!ReInput.isReady) return false;
            var p0 = ReInput.players.GetPlayer(0);
            var p1 = ReInput.players.GetPlayer(1);
            bool edge = false, used0 = false, used1 = false;
            Reversed = InputSwap.LocalReversed;
            if (feed != null) feed.Reversed = Reversed;
            for (int i = 0; i < N; i++)
            {
                var a = Actions[i];
                bool flip = mirror && (i == 0 || (i == 1 && NetInput.FlipSideways));
                float v0 = p0.GetAxis(a), v1 = p1 != null ? p1.GetAxis(a) : 0f;
                if (flip) v0 = -v0;
                float v = Mathf.Abs(v1) > Mathf.Abs(v0) ? v1 : v0;
                bool h0 = flip ? p0.GetNegativeButton(a) : p0.GetButton(a), h1 = p1 != null && p1.GetButton(a);
                float kv = 0f; bool kh = false, kd = false, kdb = false, kng = false;
                if (Keys.Enabled) { Keys.Read(i, mirror, out kv, out kh, out kd, out kdb, out kng); if (Mathf.Abs(kv) > Mathf.Abs(v)) v = kv; }
                Axis[i] = (sbyte)Mathf.RoundToInt(Mathf.Clamp(v, -1f, 1f) * 127f);
                Held[i] = h0 || h1 || kh;
                used0 |= h0 || Mathf.Abs(v0) > 0.2f; used1 |= h1 || Mathf.Abs(v1) > 0.2f;
                bool d = (flip ? p0.GetNegativeButtonDown(a) : p0.GetButtonDown(a)) || (p1 != null && p1.GetButtonDown(a));
                bool db = (flip ? p0.GetNegativeButtonDoublePressDown(a) : p0.GetButtonDoublePressDown(a)) || (p1 != null && p1.GetButtonDoublePressDown(a));
                bool ng = (flip ? p0.GetButtonDoublePressDown(a) : p0.GetNegativeButtonDoublePressDown(a)) || (p1 != null && p1.GetNegativeButtonDoublePressDown(a));
                d |= kd; db |= kdb; ng |= kng;
                if (d) Down[i]++;
                if (db) Dbl[i]++;
                if (ng) Neg[i]++;
                edge |= d | db | ng;
                if (feed != null)
                {
                    feed.SetAxis(a, Axis[i] / 127f);
                    feed.SetHeld(a, Held[i]);
                    if (d) feed.PulseDown(a);
                    if (db) feed.PulseDouble(a);
                    if (ng) feed.PulseNegDouble(a);
                }
            }
            if (used0) UsedP0++;
            if (used1) UsedP1++;
            return edge;
        }

        // Frames in which each local Rewired player gave input (for the stats log).
        public int UsedP0, UsedP1;

        public void Write(Wire w)
        {
            for (int i = 0; i < N; i++)
            {
                w.U8((byte)Axis[i]); w.U8((byte)((Held[i] ? 1 : 0) | (i == 0 && Reversed ? 2 : 0)));
                w.U8(Down[i]); w.U8(Dbl[i]); w.U8(Neg[i]);
            }
        }

        // Reads a sample written by Write. If feed is given, applies it: axes and held as they are,
        // and a pulse wherever a counter moved since the previous Read. Returns whether a button
        // was newly pressed since the previous Read.
        public bool Read(Wire r, InputFeed feed)
        {
            bool pressed = false;
            for (int i = 0; i < N; i++)
            {
                var a = Actions[i];
                sbyte ax = (sbyte)r.RU8();
                byte flags = r.RU8();
                bool held = (flags & 1) != 0;
                if (i == 0) { Reversed = (flags & 2) != 0; if (feed != null) feed.Reversed = Reversed; }
                byte dn = r.RU8(), db = r.RU8(), ng = r.RU8();
                if (have && (dn != Down[i] || db != Dbl[i] || ng != Neg[i])) pressed = true;
                if (feed != null)
                {
                    feed.SetAxis(a, ax / 127f);
                    feed.SetHeld(a, held);
                    if (have)
                    {
                        if (dn != Down[i]) feed.PulseDown(a);
                        if (db != Dbl[i]) feed.PulseDouble(a);
                        if (ng != Neg[i]) feed.PulseNegDouble(a);
                    }
                }
                Axis[i] = ax; Held[i] = held; Down[i] = dn; Dbl[i] = db; Neg[i] = ng;
            }
            have = true;
            return pressed;
        }

        public void CopyTo(InputSample o)
        {
            o.Reversed = Reversed;
            Array.Copy(Axis, o.Axis, N); Array.Copy(Held, o.Held, N);
            Array.Copy(Down, o.Down, N); Array.Copy(Dbl, o.Dbl, N); Array.Copy(Neg, o.Neg, N);
        }

        // Applies this sample to a feed, pulsing where counters differ from prev; then prev = this.
        public void ApplyTo(InputFeed feed, InputSample prev, bool prevValid)
        {
            feed.Reversed = Reversed;
            for (int i = 0; i < N; i++)
            {
                var a = Actions[i];
                feed.SetAxis(a, Axis[i] / 127f);
                feed.SetHeld(a, Held[i]);
                if (prevValid)
                {
                    if (Down[i] != prev.Down[i]) feed.PulseDown(a);
                    if (Dbl[i] != prev.Dbl[i]) feed.PulseDouble(a);
                    if (Neg[i] != prev.Neg[i]) feed.PulseNegDouble(a);
                }
            }
            CopyTo(prev);
        }

        public void Forget() { have = false; }
    }

    public static class NetInput
    {
        static float Now { get { return Time.realtimeSinceStartup; } }

        // Guest: mirror player 0's sideways axis too (F6 toggles). Forward is always mirrored.
        public static bool FlipSideways = true;

        public static void ToggleSideways()
        {
            FlipSideways = !FlipSideways;
            Boot.Log("[net] up/down for P2 " + (FlipSideways ? "mirrored" : "as pressed") + " (F6)");
        }

        public static bool Online(SteamLink net) { return net.Ready && net.Peer.IsValid() && net.PeerProto == Msg.Proto; }

        public static void Update(SteamLink net)
        {
            Rates();
            bool online = Online(net);
            if (online) EnsurePads();
            if (online && net.Role == NetRole.Guest) GuestUpdate(net);
            if (online && net.Role == NetRole.Host) HostUpdate();
            else if (hostActive) HostStop("friend left");
        }

        public static void OnMessage(SteamLink net, byte type, Wire r)
        {
            if (type == Msg.Input && net.Role == NetRole.Host) HostReceive(net, r);
            else if (type == Msg.Lat && net.Role == NetRole.Host)
            {
                int seat = Rotation.SeatOf(net.From);
                if (seat < 0) return;
                int avg = r.RU16(), max = r.RU16();
                recv[seat].LatAvg = avg; recv[seat].LatAt = Now;
                fSum5 += avg; fN5++; if (avg < fMin5) fMin5 = avg; if (max > fMax5) fMax5 = max;
            }
        }

        // ---------- this PC's gamepads ----------
        // The game hands a gamepad to a Rewired player only when its "press a button" prompt on
        // the character select is answered with that gamepad (AssignControllers::FSM: its first
        // state takes all gamepads away from players 0 and 1 and turns Rewired's auto-assign off;
        // dump of 12-06). Online the mod answers that prompt itself ("cancel", the keyboard way):
        // always for a friend (0.13.0), and for the host when the other player pressed first. The
        // gamepad then belonged to nobody and only the keyboard played, so in a lobby only the
        // player whose own press had answered the prompt could use a gamepad.
        // Online one PC is one player and Sample reads players 0 and 1 together, so every gamepad
        // nobody has goes to player 0 (where the game's prompt puts the first one too). Not in the
        // main menu, where the game's own assignment stands.
        static float padsAt;

        static void EnsurePads()
        {
            if (Now < padsAt || !ReInput.isReady) return;
            padsAt = Now + 0.5f;
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "TempMenu") return;
            var p0 = ReInput.players.GetPlayer(0);
            var p1 = ReInput.players.GetPlayer(1);
            if (p0 == null) return;
            foreach (var j in ReInput.controllers.Joysticks)
            {
                if (j == null || p0.controllers.ContainsController(j) || (p1 != null && p1.controllers.ContainsController(j))) continue;
                p0.controllers.AddController(j, false);
                Boot.Log("[input] gamepad '" + j.name + "' (#" + j.id + ") belonged to no player: given to this PC's player");
            }
        }

        // ---------- what the keys and sticks are mapped to (to check the P2 mirroring) ----------
        static bool mapsLogged;

        public static void LogMapsOnce()
        {
            if (mapsLogged || !ReInput.isReady) return;
            mapsLogged = true;
            var sb = new System.Text.StringBuilder("[input] maps for Forward / Right (sideways):");
            for (int pid = 0; pid <= 1; pid++)
            {
                var p = ReInput.players.GetPlayer(pid);
                if (p == null) continue;
                foreach (var m in p.controllers.maps.GetAllMaps())
                {
                    if (m == null) continue;
                    var line = new System.Text.StringBuilder();
                    foreach (var e in m.AllMaps)
                    {
                        if (e == null || (e.actionId != 0 && e.actionId != 6)) continue;
                        line.Append(e.actionId == 0 ? "  F" : "  R").Append(e.axisContribution == Pole.Negative ? "-" : "+").Append('=').Append(e.elementIdentifierName)
                            .Append(e.invert ? "(inv)" : "").Append(e.axisRange == AxisRange.Full ? "" : "(" + e.axisRange + ")");
                    }
                    if (line.Length == 0) continue;
                    sb.Append(Environment.NewLine).Append("      player ").Append(pid).Append(' ').Append(m.controllerType).Append('#').Append(m.controllerId)
                        .Append(" cat ").Append(m.categoryId).Append(m.enabled ? "" : " (off)").Append(':').Append(line);
                }
            }
            Boot.Log(sb.ToString());
        }

        // ---------- rates for the HUD ----------
        public static int SentPerSec, RecvPerSec;
        static int sentCount, recvCount;
        static float rateAt;

        static void Rates()
        {
            if (Now < rateAt) return;
            rateAt = Now + 1f;
            SentPerSec = sentCount; RecvPerSec = recvCount;
            sentCount = 0; recvCount = 0;
        }

        // ---------- guest ----------
        public static readonly InputSample guestSample = new InputSample();
        static uint gSeq;
        static float gNextSend;
        static readonly Wire tx = new Wire(128);
        const float SendInterval = 1f / 90f;   // every frame at 60 fps; a 1/60 timer skipped about one frame in four
        // Up to 0.9.2 only a new press went out at once; a release or a stick movement waited for
        // the 1/90 s timer (up to 11 ms; the friend plays at ~230 fps). Now any change goes out at
        // once, at most every 4 ms.
        const float MinChangeInterval = 0.004f;
        static readonly sbyte[] sentAxis = new sbyte[16];
        static readonly bool[] sentHeld = new bool[16];
        static float gLastSend = -1f;

        static bool Changed()
        {
            for (int i = 0; i < InputSample.N; i++)
                if (guestSample.Held[i] != sentHeld[i] || Math.Abs(guestSample.Axis[i] - sentAxis[i]) > 6) return true;
            return false;
        }

        static void GuestUpdate(SteamLink net)
        {
            // P2 faces left: mirrored. A member playing P1 (Rotation) plays as the host's P1 would.
            bool edge = guestSample.Sample(null, Rotation.MySeat != 0);
            bool change = !edge && Now - gLastSend >= MinChangeInterval && Changed();
            if (!edge && !change && Now < gNextSend) return;
            gNextSend = Now + SendInterval; gLastSend = Now;
            for (int i = 0; i < InputSample.N; i++) { sentHeld[i] = guestSample.Held[i]; sentAxis[i] = guestSample.Axis[i]; }
            tx.Reset();
            tx.U8(Msg.Input);
            tx.U32(++gSeq);
            tx.U8((byte)InputSample.N);
            guestSample.Write(tx);
            if (net.Send(tx, 0, false)) sentCount++;
            sentAt[gSeq & 511] = Now; sentSeq[gSeq & 511] = gSeq;
            LatReport(net);
        }

        // ---------- input delay ----------
        // Guest: the time from sending an input packet to the moment its effect is on the guest's
        // screen: the host plays it in a physics step, the snapshot of that step carries the
        // packet's number (HostAck), and the guest puts that snapshot on screen (GuestShown).
        // This is what online play adds on top of the game itself: network both ways, the host's
        // wait for its next step, and the guest's playback buffer.
        static readonly float[] sentAt = new float[512];
        static readonly uint[] sentSeq = new uint[512];
        static uint lastShownAck;
        static float latSum, latMax, latMin = 1e9f, latSum5, latMax5, latMin5 = 1e9f, nextLatReport;
        static int latN, latN5;
        public static int LatAvg = -1, LatMaxShown = -1;            // guest, last second
        // Host: the input delay the member in this seat reported in the last 3 s, else -1.
        public static int SeatLat(int seat) { var x = recv[seat]; return Now - x.LatAt < 3f ? x.LatAvg : -1; }

        public static void GuestShown(uint ack)
        {
            if (ack == 0 || ack == lastShownAck || (int)(ack - lastShownAck) < 0 && lastShownAck != 0) return;
            lastShownAck = ack;
            if (sentSeq[ack & 511] != ack) return;
            float ms = (Now - sentAt[ack & 511]) * 1000f;
            if (ms < 0f || ms > 3000f) return;
            latSum += ms; latN++; if (ms > latMax) latMax = ms; if (ms < latMin) latMin = ms;
            latSum5 += ms; latN5++; if (ms > latMax5) latMax5 = ms; if (ms < latMin5) latMin5 = ms;
        }

        static void LatReport(SteamLink net)
        {
            if (Now < nextLatReport) return;
            nextLatReport = Now + 1f;
            if (latN == 0) return;
            LatAvg = Mathf.RoundToInt(latSum / latN); LatMaxShown = Mathf.RoundToInt(latMax);
            latSum = 0f; latN = 0; latMax = 0f; latMin = 1e9f;
            var w = latTx.Reset();
            w.U8(Msg.Lat); w.U16((ushort)Mathf.Min(LatAvg, 65535)); w.U16((ushort)Mathf.Min(LatMaxShown, 65535));
            net.Send(w, 0, false);
        }
        static readonly Wire latTx = new Wire(8);

        // For the 5 s stats line; starts the next window.
        public static string LatLine()
        {
            string s = latN5 == 0 ? "input delay -" : "input delay avg " + Mathf.RoundToInt(latSum5 / latN5) + " ms (min " + Mathf.RoundToInt(latMin5) + ", max " + Mathf.RoundToInt(latMax5) + ", " + latN5 + " samples)";
            latSum5 = 0f; latN5 = 0; latMax5 = 0f; latMin5 = 1e9f;
            return s;
        }

        // Host: the guest's 1 s reports over the 5 s stats window.
        static int fSum5, fN5, fMax5, fMin5 = 1 << 30;
        public static string FriendLatLine()
        {
            string s = fN5 == 0 ? "friend's input delay -" : "friend's input delay avg " + (fSum5 / fN5) + " ms (lowest 1 s avg " + fMin5 + ", max " + fMax5 + ")";
            fSum5 = 0; fN5 = 0; fMax5 = 0; fMin5 = 1 << 30;
            return s;
        }

        // ---------- host ----------
        // One receiver per seat (Rotation): the member in that seat drives it. P2's is the one the
        // two-player code always had (Feed, Latest).
        sealed class Recv
        {
            public readonly InputFeed Feed = new InputFeed();
            public readonly InputSample Latest = new InputSample();
            public Steamworks.CSteamID Who = Steamworks.CSteamID.Nil;
            public bool HaveFirst, Stale;
            public uint Seq;
            public float LastAt = -1f;
            public float PressAt = -1f;   // last new button press (AFK skip, Rotation.SkipAfk)
            public int Presses;           // new presses so far (who presses first, Select.cs)
            public float SeatAt = -1f;    // when this seat last changed hands (a new player is not AFK yet)
            public int LatAvg = -1;       // input delay this seat's player reported (Msg.Lat)
            public float LatAt = -100f;
            public void Clear() { HaveFirst = false; Stale = false; LastAt = -1f; LatAt = -100f; Feed.Clear(); Latest.Forget(); }
        }
        static readonly Recv[] recv = { new Recv(), new Recv() };
        public static InputFeed Feed { get { return recv[1].Feed; } }        // what P2 reads on the host
        public static InputSample Latest { get { return recv[1].Latest; } }  // forwarded to the mirror
        public static InputFeed SeatFeed(int seat) { return recv[seat].Feed; }
        public static InputSample SeatLatest(int seat) { return recv[seat].Latest; }
        public static float LastPressAt(int seat) { var x = recv[seat]; return Math.Max(x.PressAt, x.SeatAt); }
        public static int Presses(int seat) { return recv[seat].Presses; }
        public static float LastInputAt { get { return Math.Max(recv[0].LastAt, recv[1].LastAt); } }
        static bool hostActive;

        // Gaps in a player's input stream longer than 0.25 s (a player sends ~60 a second).
        public static int Gaps, Stops;
        public static float LongestGap;

        // Rotation: someone else has this seat now.
        public static void SeatChanged(int seat)
        {
            if (seat < 0 || seat > 1) return;
            recv[seat].Clear(); recv[seat].Who = Steamworks.CSteamID.Nil; recv[seat].SeatAt = Now;
        }

        static void HostUpdate()
        {
            hostActive = true;
            // No input for a while: stop the fighter instead of letting it walk on with the last state.
            foreach (var x in recv)
                if (x.HaveFirst && !x.Stale && Now - x.LastAt > 0.5f) { x.Feed.Clear(); x.Stale = true; Stops++; }
        }

        static void HostStop(string why)
        {
            hostActive = false;
            foreach (var x in recv) { x.Clear(); x.Who = Steamworks.CSteamID.Nil; }
            Boot.Log("[net] friend input stopped (" + why + ")");
        }

        public static uint HostAck { get { return AckFor(1); } }
        public static uint AckFor(int seat) { var x = recv[seat]; return x.HaveFirst ? x.Seq : 0; }

        static void HostReceive(SteamLink net, Wire r)
        {
            int seat = Rotation.SeatOf(net.From);
            if (seat < 0 || seat == Rotation.HostSeat(net)) return;
            var x = recv[seat];
            if (x.Who != net.From) { x.Clear(); x.Who = net.From; }
            uint s = r.RU32();
            // Drop late/duplicate packets; accept a big jump back as the player's game restarting.
            if (x.HaveFirst) { int d = (int)(s - x.Seq); if (d <= 0 && d > -1000) return; }
            int n = r.RU8();
            if (n != InputSample.N || r.Left < InputSample.Bytes) return;
            if (x.Latest.Read(r, x.Feed)) { x.PressAt = Now; x.Presses++; }
            if (!x.HaveFirst) Boot.Log("[net] first input from " + Rotation.Name(net, net.From) + " (P" + (seat + 1) + ")");
            else { float gap = Now - x.LastAt; if (gap > 0.25f) { Gaps++; if (gap > LongestGap) LongestGap = gap; } }
            x.HaveFirst = true; x.Stale = false; x.Seq = s; x.LastAt = Now; recvCount++;
        }
    }
}
