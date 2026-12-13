// Public lobbies: the host can open its lobby to everyone with the same mod version, and the
// lobby screen can list the open ones (Find Lobby) and join one directly.
//
// A public lobby is a k_ELobbyTypePublic Steam lobby under the game's AppID. Its data says what
// the list needs (SteamLink.PublishLobbyData):
//   hqonline  network version (Msg.Proto); the list asks Steam only for this exact value
//   host      the host's Steam id (a joining game accepts the host's first message by it)
//   name      the host's Steam name
//   state     "lobby" or "match"
//   ver       the mod version shown to people (Boot.Version)
//   ping      the host's ping location (SteamNetworkingUtils), for an estimated ping
// The sessions stay on the Steam relay (SteamLink.StayOnRelay), so nobody sees anyone's address.
//
// Testing with few people: with HQOnline\testlobby.txt present the lobby data key is
// "hqonline_test", so test lobbies only show to other games with that file and never in the
// real list. With devkeys.txt present the list also gets a few fake rows (they cannot be joined)
// to see how a long or mixed list looks, and Find Lobby also works while hosting, listing this
// game's own public lobby (marked "yours") so a single PC can check that it is listed.
using System;
using System.Collections.Generic;
using Steamworks;
using UnityEngine;

namespace HQOnline
{
    public sealed class LobbyInfo
    {
        public CSteamID Id, Host;
        public string Name = "", State = "", Ver = "";
        public int Members, Limit, PingMs = -1;
        public bool Fake;
    }

    public static class LobbyBrowser
    {
        public static readonly string Key = TestMode() ? "hqonline_test" : "hqonline";
        public static readonly List<LobbyInfo> Found = new List<LobbyInfo>();
        public static bool Busy;
        public static float LastAt = -1f;
        public static string Error = "";

        static CallResult<LobbyMatchList_t> crList;

        static bool TestMode()
        {
            try { return System.IO.File.Exists(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(LobbyBrowser).Assembly.Location), "testlobby.txt")); }
            catch { return false; }
        }

        static void Log(string s) { Boot.Log("[browse] " + s); }

        // Asks Steam for the open lobbies of this version, worldwide (few people play online, so the
        // default "nearby" filter would hide most of them). The answer arrives in OnList.
        public static void Refresh(SteamLink net)
        {
            if (!net.Ready) { Error = "Steam is not ready"; return; }
            if (Busy && Time.realtimeSinceStartup - LastAt < 10f) return;
            try
            {
                if (crList == null) crList = CallResult<LobbyMatchList_t>.Create(OnList);
                SteamMatchmaking.AddRequestLobbyListStringFilter(Key, Msg.Proto.ToString(), ELobbyComparison.k_ELobbyComparisonEqual);
                SteamMatchmaking.AddRequestLobbyListFilterSlotsAvailable(1);
                SteamMatchmaking.AddRequestLobbyListDistanceFilter(ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide);
                SteamMatchmaking.AddRequestLobbyListResultCountFilter(50);
                crList.Set(SteamMatchmaking.RequestLobbyList());
                Busy = true; Error = ""; LastAt = Time.realtimeSinceStartup;
                Log("asking Steam for open lobbies (" + Key + "=" + Msg.Proto + ")");
            }
            catch (Exception e) { Busy = false; Error = "lobby list failed"; Log("request failed: " + e.Message); }
        }

        static void OnList(LobbyMatchList_t r, bool ioFailure)
        {
            Busy = false;
            Found.Clear();
            if (ioFailure) { Error = "lobby list failed (network)"; Log(Error); return; }
            var own = Plugin.Net != null ? Plugin.Net.Lobby : CSteamID.Nil;
            for (int i = 0; i < (int)r.m_nLobbiesMatching; i++)
            {
                var id = SteamMatchmaking.GetLobbyByIndex(i);
                // With devkeys.txt this game's own lobby stays in the list (marked), so one PC can
                // check that a public lobby is listed.
                if (!id.IsValid() || (id == own && !Plugin.DevKeys)) continue;
                var l = new LobbyInfo { Id = id };
                l.Name = SteamMatchmaking.GetLobbyData(id, "name");
                l.State = SteamMatchmaking.GetLobbyData(id, "state");
                l.Ver = SteamMatchmaking.GetLobbyData(id, "ver");
                ulong h; if (ulong.TryParse(SteamMatchmaking.GetLobbyData(id, "host"), out h)) l.Host = new CSteamID(h);
                l.Members = SteamMatchmaking.GetNumLobbyMembers(id);
                l.Limit = SteamMatchmaking.GetLobbyMemberLimit(id);
                l.PingMs = EstimatePing(SteamMatchmaking.GetLobbyData(id, "ping"));
                if (string.IsNullOrEmpty(l.Name)) l.Name = "Lobby " + (id.m_SteamID % 10000);
                if (id == own) l.Name += " (yours)";
                Found.Add(l);
            }
            if (Plugin.DevKeys) AddFakes();
            // Lowest estimated ping first; unknown at the end.
            Found.Sort((a, b) => (a.PingMs < 0 ? 999999 : a.PingMs).CompareTo(b.PingMs < 0 ? 999999 : b.PingMs));
            Log(r.m_nLobbiesMatching + " open lobbies");
        }

        static int EstimatePing(string loc)
        {
            if (string.IsNullOrEmpty(loc)) return -1;
            try
            {
                SteamNetworkPingLocation_t p;
                if (!SteamNetworkingUtils.ParsePingLocationString(loc, out p)) return -1;
                int ms = SteamNetworkingUtils.EstimatePingTimeFromLocalHost(ref p);
                return ms >= 0 ? ms : -1;
            }
            catch (Exception) { return -1; }
        }

        // This game's ping location as text for the lobby data, "" while Steam has not measured it yet.
        public static string LocalPingLocation()
        {
            try
            {
                SteamNetworkPingLocation_t p;
                float age = SteamNetworkingUtils.GetLocalPingLocation(out p);
                if (age < 0f) return "";
                string s;
                SteamNetworkingUtils.ConvertPingLocationToString(ref p, out s, 1024);
                return s ?? "";
            }
            catch (Exception) { return ""; }
        }

        static void AddFakes()
        {
            string[] names = { "Fake Szlachcic", "Fake Hussar", "Fake Duelist (match)", "Fake Far Away", "Fake Full Room" };
            int[] pings = { 35, 80, 120, 240, -1 };
            int[] members = { 1, 3, 6, 2, 7 };
            for (int i = 0; i < names.Length; i++)
                Found.Add(new LobbyInfo { Name = names[i], PingMs = pings[i], Members = members[i], Limit = SteamLink.MaxMembers, State = i == 2 ? "match" : "lobby", Ver = Boot.Version, Fake = true });
        }

        // One line for the list.
        public static string Line(LobbyInfo l)
        {
            string s = l.Name + "   " + l.Members + "/" + (l.Limit > 0 ? l.Limit : SteamLink.MaxMembers);
            if (l.State == "match") s += "   in match";
            s += l.PingMs >= 0 ? "   ~" + l.PingMs + " ms" : "   ? ms";
            if (l.Fake) s += "   (fake)";
            return s;
        }

        public static void Join(SteamLink net, LobbyInfo l)
        {
            if (l == null) return;
            if (l.Fake) { if (Plugin.Inst != null) Plugin.Inst.Say("That is a test row (devkeys.txt): it cannot be joined.", 3f); return; }
            if (l.Id == net.Lobby) { if (Plugin.Inst != null) Plugin.Inst.Say("That is your own lobby.", 3f); return; }
            Log("joining " + l.Name + " " + l.Id);
            net.JoinListed(l.Id, l.Host);
        }
    }
}
