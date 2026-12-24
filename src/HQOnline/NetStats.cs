// Ping, packet loss and input delay of the two players in the fight, for every screen in the lobby.
//
// Only the host has a connection to every member, so it collects the numbers of whoever has the
// seats now (Rotation) and sends them to everyone once a second (Msg.Stats). Up to 0.13.3 the host's
// HUD showed its connection to Peer, the first member who joined, whoever was fighting.
//   ping, loss    between that player and the host, as Steam measures them
//   input delay   measured by that player's own game (NetInput, Msg.Lat); the host's own is 0
// Each entry carries the player's Steam id: Msg.Seats and Msg.Stats go over different channels, so
// numbers that belong to the player who just left the seat are not shown for the new one.
using Steamworks;
using UnityEngine;

namespace HQOnline
{
    public static class NetStats
    {
        const float Every = 1f, Lifetime = 5f;

        static float Now { get { return Time.realtimeSinceStartup; } }
        static readonly SeatStat[] stats = new SeatStat[2], read = new SeatStat[2];
        static readonly Wire tx = new Wire(32);
        static float next, at = -100f;

        // The numbers are current. False on a member whose host is older than this message.
        public static bool Fresh { get { return Now - at < Lifetime; } }

        // The seat's numbers; everything unknown (-1) if they are not this player's.
        public static SeatStat Of(int seat)
        {
            var id = Rotation.Seat[seat].m_SteamID;
            return Fresh && stats[seat].Id == id ? stats[seat] : new SeatStat { Id = id, Ping = -1, Loss = -1, Input = -1 };
        }

        public static bool IsHost(SteamLink net, CSteamID id) { return id == (net.Role == NetRole.Host ? net.Self : net.Peer); }

        // Host, during a match.
        public static void Update(SteamLink net)
        {
            if (net.Role == NetRole.None) { at = -100f; return; }
            if (net.Role != NetRole.Host || !Match.HostInMatch || !NetInput.Online(net) || Now < next) return;
            next = Now + Every;
            for (int s = 0; s < 2; s++) stats[s] = Collect(net, s);
            at = Now;
            tx.Reset(); tx.U8(Msg.Stats);
            Rules.WriteStats(tx, stats);
            net.Send(tx, 0, false);
        }

        static SeatStat Collect(SteamLink net, int seat)
        {
            var id = Rotation.Seat[seat];
            var st = new SeatStat { Id = id.m_SteamID, Ping = -1, Loss = -1, Input = -1 };
            if (!id.IsValid()) return st;
            if (id == net.Self) { st.Ping = 0; st.Loss = 0; st.Input = 0; return st; }
            net.LinkTo(id, out st.Ping, out st.Loss);
            st.Input = NetInput.SeatLat(seat);
            return st;
        }

        // Member: from the host.
        public static void OnMessage(SteamLink net, Wire r)
        {
            if (net.Role != NetRole.Guest) return;
            Rules.ReadStats(r, read);   // the whole message first: a damaged one changes nothing
            stats[0] = read[0]; stats[1] = read[1];
            at = Now;
        }

        // For the debug overlay and the log.
        public static string Line(SteamLink net)
        {
            if (!Fresh) return "players: no numbers from the host";
            return Part(net, 0) + "; " + Part(net, 1);
        }

        static string Part(SteamLink net, int seat)
        {
            var id = Rotation.Seat[seat];
            string s = "P" + (seat + 1) + " " + Rotation.Name(net, id);
            if (!id.IsValid()) return s;
            if (IsHost(net, id)) return s + " (host)";
            var st = Of(seat);
            return s + " ping " + Text(st.Ping, " ms") + ", loss " + Text(st.Loss, "%") + ", input delay " + Text(st.Input, " ms");
        }

        public static string Text(int v, string unit) { return v >= 0 ? v + unit : "-"; }
    }
}
