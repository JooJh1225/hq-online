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
// Lobbies in a match are listed too ("in match": joining one watches the fight and queues up).
// Friends' lobbies: Steam's public list cannot show friends-only lobbies, and most lobbies are
// friends-only (the default). So Find Lobby also lists the lobby each Steam friend playing the game
// is in (SteamFriends.GetFriendGamePlayed), marked "friend"; Steam lets a friend join those.
// Public lobbies stay on the Steam relay, so nobody sees anyone's address there.
//
// Testing with few people: with HQOnline\testlobby.txt present the lobby data key is
// "hqonline_test", so test lobbies only show to other games with that file and never in the
// real list. With devkeys.txt present Find Lobby also works while hosting, listing this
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
        public bool Friend;   // a Steam friend's lobby (may be friends-only)
    }

    public static class LobbyBrowser
    {
        public static readonly string Key = TestMode() ? "hqonline_test" : "hqonline";
        public static readonly List<LobbyInfo> Found = new List<LobbyInfo>();
        public static bool Busy;
        public static float LastAt = -1f;
        public static string Error = "";

        static CallResult<LobbyMatchList_t> crList;
        static Callback<LobbyDataUpdate_t> cbData;
        static readonly List<CSteamID> friendLobbies = new List<CSteamID>();
        static readonly List<LobbyInfo> publicFound = new List<LobbyInfo>();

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
                FindFriendLobbies();
            }
            catch (Exception e) { Busy = false; Error = "lobby list failed"; Log("request failed: " + e.Message); }
        }

        static void OnList(LobbyMatchList_t r, bool ioFailure)
        {
            Busy = false;
            publicFound.Clear();
            if (ioFailure) { Error = "lobby list failed (network)"; Log(Error); Merge(); return; }
            var own = Plugin.Net != null ? Plugin.Net.Lobby : CSteamID.Nil;
            int inMatch = 0;
            for (int i = 0; i < (int)r.m_nLobbiesMatching; i++)
            {
                var id = SteamMatchmaking.GetLobbyByIndex(i);
                // With devkeys.txt this game's own lobby stays in the list (marked), so one PC can
                // check that a public lobby is listed.
                if (!id.IsValid() || (id == own && !Plugin.DevKeys)) continue;
                var l = Make(id);
                if (l.State == "match") inMatch++;
                if (id == own) l.Name += " (yours)";
                publicFound.Add(l);
            }
            Log(r.m_nLobbiesMatching + " public lobbies (" + inMatch + " in a match)");
            Merge();
        }

        static LobbyInfo Make(CSteamID id)
        {
            var l = new LobbyInfo { Id = id };
            l.Name = Clean(SteamMatchmaking.GetLobbyData(id, "name"));
            l.State = SteamMatchmaking.GetLobbyData(id, "state");
            l.Ver = Clean(SteamMatchmaking.GetLobbyData(id, "ver"));
            ulong h; if (ulong.TryParse(SteamMatchmaking.GetLobbyData(id, "host"), out h)) l.Host = new CSteamID(h);
            l.Members = SteamMatchmaking.GetNumLobbyMembers(id);
            l.Limit = SteamMatchmaking.GetLobbyMemberLimit(id);
            l.PingMs = EstimatePing(SteamMatchmaking.GetLobbyData(id, "ping"));
            if (string.IsNullOrEmpty(l.Name)) l.Name = "Lobby " + (id.m_SteamID % 10000);
            return l;
        }

        // Lobby data is written by whoever hosts it: shown as plain text, short.
        static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new System.Text.StringBuilder(Math.Min(s.Length, 32));
            foreach (char c in s) { if (sb.Length >= 32) break; if (c >= 0x20 && c != '<' && c != '>') sb.Append(c); }
            return sb.ToString();
        }

        // ---------- friends' lobbies ----------
        static void FindFriendLobbies()
        {
            friendLobbies.Clear();
            try
            {
                if (cbData == null) cbData = Callback<LobbyDataUpdate_t>.Create(OnData);
                var app = SteamUtils.GetAppID();
                var own = Plugin.Net != null ? Plugin.Net.Lobby : CSteamID.Nil;
                int n = SteamFriends.GetFriendCount(EFriendFlags.k_EFriendFlagImmediate);
                for (int i = 0; i < n; i++)
                {
                    var f = SteamFriends.GetFriendByIndex(i, EFriendFlags.k_EFriendFlagImmediate);
                    FriendGameInfo_t g;
                    if (!SteamFriends.GetFriendGamePlayed(f, out g) || g.m_gameID.AppID() != app) continue;
                    var lobby = g.m_steamIDLobby;
                    if (!lobby.IsValid() || friendLobbies.Contains(lobby) || (lobby == own && !Plugin.DevKeys)) continue;
                    friendLobbies.Add(lobby);
                    SteamMatchmaking.RequestLobbyData(lobby);   // its data arrives in OnData
                }
                Log(friendLobbies.Count + " friends in a lobby of the game");
            }
            catch (Exception e) { Log("friends' lobbies not read: " + e.Message); }
            Merge();
        }

        static void OnData(LobbyDataUpdate_t d)
        {
            if (d.m_ulSteamIDLobby != d.m_ulSteamIDMember) return;   // a member's data, not the lobby's
            foreach (var id in friendLobbies) if (id.m_SteamID == d.m_ulSteamIDLobby) { Merge(); return; }
        }

        // Public lobbies and friends' lobbies of this version in one list: friends first, then the
        // lowest estimated ping; unknown ping at the end.
        static void Merge()
        {
            Found.Clear();
            var seen = new HashSet<ulong>();
            foreach (var id in friendLobbies)
            {
                if (SteamMatchmaking.GetLobbyData(id, Key) != Msg.Proto.ToString()) continue;   // no data yet, or another version
                var l = Make(id);
                l.Friend = true;
                Found.Add(l); seen.Add(id.m_SteamID);
            }
            foreach (var l in publicFound) if (seen.Add(l.Id.m_SteamID)) Found.Add(l);
            Found.Sort((a, b) => a.Friend != b.Friend ? (a.Friend ? -1 : 1) : (a.PingMs < 0 ? 999999 : a.PingMs).CompareTo(b.PingMs < 0 ? 999999 : b.PingMs));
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

        // One line for the list.
        public static string Line(LobbyInfo l)
        {
            string s = l.Name + "   " + l.Members + "/" + (l.Limit > 0 ? l.Limit : SteamLink.MaxMembers);
            if (l.Friend) s += "   friend";
            if (l.State == "match") s += "   in match (join to watch)";
            s += l.PingMs >= 0 ? "   ~" + l.PingMs + " ms" : "   ? ms";
            return s;
        }

        public static void Join(SteamLink net, LobbyInfo l)
        {
            if (l == null) return;
            if (l.Id == net.Lobby) { if (Plugin.Inst != null) Plugin.Inst.Say("That is your own lobby.", 3f); return; }
            Log("joining " + l.Name + " " + l.Id);
            net.JoinListed(l.Id, l.Host);
        }
    }
}
