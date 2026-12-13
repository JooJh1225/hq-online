// Direct connections (P2P) between Steam friends.
//
// Sessions go through the Steam relay by default (StayOnRelay): nobody sees anyone's IP address.
// With "Direct with friends" on (the lobby screen's toggle, saved in PlayerPrefs), a session may
// also try a direct route (ICE, private and public addresses) when
//   - this game is in a friends-only lobby (lobby data type=friends, PublishLobbyData), and
//   - the other end is a Steam friend (a guest only talks to the host; the host checks each member).
// A direct route exchanges both IP addresses, so it never happens with people from a public lobby.
//
// SteamNetworkingMessages has no per-connection settings: a session takes the global ICE setting
// when it is created. So the global value is switched right before a session is opened
// (SendTo / OnSessionRequest) and back to off afterwards, and each session remembers how it was
// opened. Enforce() runs on every lobby change: a session opened with direct routes allowed whose
// peer no longer qualifies (the lobby went public, the toggle went off) is closed and reopened
// relay-only at once; outside a match, a relay-only session whose peer now qualifies is reopened
// so it can go direct. Hello is resent after a reopen (as after a failed session).
//
// Steam may switch a session from the relay to a direct route a few seconds after it starts. In the
// 0.4.3 test such a switch mid-round stuttered input for ~15 s, so the host's Start Match waits
// until both seated players' routes have been the same for a few seconds (RoutesSettled), at most
// MenuButton's limit. Every route change of every member is logged ("route to ...").
//
// Test hook: HQOnline\nofriend.txt makes this game treat everyone as a stranger (relay only).
using System;
using System.Collections.Generic;
using Steamworks;
using UnityEngine;

namespace HQOnline
{
    public sealed unsafe partial class SteamLink
    {
        const int IceOff = 0, IceDirect = 2 | 4;   // k_nSteamNetworkingConfig_P2P_Transport_ICE_Enable_Private | _Public
        const string PrefKey = "HQOnline.DirectWithFriends";
        const float ReopenWait = 3f;   // s the other end waits for our Hello after we reopen (OnSessionFailed)

        bool directPrefLoaded, directWithFriends = true;
        public bool DirectWithFriends
        {
            get { LoadDirectPref(); return directWithFriends; }
            set
            {
                LoadDirectPref();
                if (directWithFriends == value) return;
                directWithFriends = value;
                try { PlayerPrefs.SetInt(PrefKey, value ? 1 : 0); PlayerPrefs.Save(); } catch (Exception) { }
                Log("direct connections with friends " + (value ? "on" : "off"));
                Enforce("setting changed");
            }
        }

        void LoadDirectPref()
        {
            if (directPrefLoaded) return;
            directPrefLoaded = true;
            try { directWithFriends = PlayerPrefs.GetInt(PrefKey, 1) == 1; } catch (Exception) { }
        }

        static readonly bool noFriendTest = TestFile("nofriend.txt");
        static bool TestFile(string name)
        {
            try { return System.IO.File.Exists(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(SteamLink).Assembly.Location), name)); }
            catch { return false; }
        }

        // Sessions this game has open, and whether direct routes were allowed when each was opened.
        readonly Dictionary<ulong, bool> sessions = new Dictionary<ulong, bool>();
        int iceNow = IceOff;   // StayOnRelay set it off

        // Is this lobby friends-only? The host knows; a guest reads the host's lobby data (older
        // versions do not write it: treated as public, relay only).
        bool LobbyIsFriendsOnly
        {
            get
            {
                if (!Lobby.IsValid()) return false;
                if (Role == NetRole.Host) return !IsPublic;
                return SteamMatchmaking.GetLobbyData(Lobby, "type") == "friends";
            }
        }

        public bool AllowDirect(CSteamID id)
        {
            if (!DirectWithFriends || noFriendTest || !id.IsValid() || !LobbyIsFriendsOnly) return false;
            try { return SteamFriends.HasFriend(id, EFriendFlags.k_EFriendFlagImmediate); }
            catch (Exception) { return false; }
        }

        void SetIce(int value)
        {
            if (iceNow == value) return;
            try
            {
                var mem = System.Runtime.InteropServices.Marshal.AllocHGlobal(4);
                System.Runtime.InteropServices.Marshal.WriteInt32(mem, value);
                bool ok = SteamNetworkingUtils.SetConfigValue(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_P2P_Transport_ICE_Enable,
                    ESteamNetworkingConfigScope.k_ESteamNetworkingConfig_Global, IntPtr.Zero, ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int32, mem);
                System.Runtime.InteropServices.Marshal.FreeHGlobal(mem);
                if (ok) iceNow = value; else Log("could not switch direct routes " + (value == IceOff ? "off" : "on"));
            }
            catch (Exception e) { Log("direct route setting failed: " + e.Message); }
        }

        // Right before this game opens (or accepts) a session with `id`: the global setting for it.
        // Returns true if the session is new (call SessionOpened after the Steam call).
        bool BeforeSession(CSteamID id)
        {
            if (sessions.ContainsKey(id.m_SteamID)) return false;
            SetIce(AllowDirect(id) ? IceDirect : IceOff);
            return true;
        }

        void SessionOpened(CSteamID id)
        {
            bool direct = iceNow != IceOff;
            sessions[id.m_SteamID] = direct;
            SetIce(IceOff);   // nothing else opens with direct routes by accident
            Log("session with " + Rotation.Name(this, id) + ": " + (direct ? "direct route allowed (friend, friends-only lobby)" : "relay only"
                + (noFriendTest ? " (nofriend.txt)" : !DirectWithFriends ? " (direct with friends off)" : !LobbyIsFriendsOnly ? " (not a friends-only lobby)" : " (not a friend)")));
        }

        void CloseSession(CSteamID id)
        {
            sessions.Remove(id.m_SteamID);
            routes.Remove(id.m_SteamID);
            var ident = Identity(id);
            SteamNetworkingMessages.CloseSessionWithUser(ref ident);
        }

        // Close and let the next Hello reopen the session (with the setting that applies now).
        void ReopenSession(CSteamID id, string why)
        {
            Log("reopening the session with " + Rotation.Name(this, id) + " (" + why + ")");
            CloseSession(id);
            if (id == Peer) { PeerProto = 0; RttMs = -1f; SteamPing = -1; route = ""; nextHello = 0f; UpdateStatus(); }
            else { var w = FindWatcher(id); if (w != null) { w.Proto = 0; w.NextHello = 0f; } }
        }

        // After any change of the lobby, its type, the members or the setting.
        void Enforce(string why)
        {
            if (!Lobby.IsValid()) return;
            bool quiet = !Match.Linked && !Match.HostInMatch && !Picker.Active;
            var ids = new List<ulong>(sessions.Keys);
            foreach (var key in ids)
            {
                var id = new CSteamID(key);
                bool opened = sessions[key], allowed = AllowDirect(id);
                if (opened && !allowed) ReopenSession(id, why + ": direct route no longer allowed");
                else if (!opened && allowed && quiet) ReopenSession(id, why + ": direct route now allowed");
            }
        }

        // ---------- routes of every member ----------
        sealed class RouteInfo { public string Route = ""; public float Since; public int Ping = -1; }
        readonly Dictionary<ulong, RouteInfo> routes = new Dictionary<ulong, RouteInfo>();
        float nextRoutes;

        void PollRoutes()
        {
            if (!statsOk || Time.realtimeSinceStartup < nextRoutes) return;
            nextRoutes = Time.realtimeSinceStartup + 0.5f;
            foreach (var key in new List<ulong>(sessions.Keys))
            {
                var id = new CSteamID(key);
                string r = ""; int ping = -1;
                try
                {
                    var ident = Identity(id);
                    SteamNetConnectionInfo_t info;
                    SteamNetConnectionRealTimeStatus_t st;
                    if (SteamNetworkingMessages.GetSessionConnectionInfo(ref ident, out info, out st) == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected)
                    {
                        ping = st.m_nPing;
                        r = (info.m_nFlags & Constants.k_nSteamNetworkConnectionInfoFlags_Relayed) != 0
                            ? "relayed via " + Pop(info.m_idPOPRelay.m_SteamNetworkingPOPID) + ", their data center " + Pop(info.m_idPOPRemote.m_SteamNetworkingPOPID)
                            : "direct";
                    }
                }
                catch (Exception) { r = ""; }
                RouteInfo ri;
                if (!routes.TryGetValue(key, out ri)) { ri = new RouteInfo(); routes[key] = ri; }
                ri.Ping = ping;
                if (r != ri.Route)
                {
                    ri.Route = r; ri.Since = Time.realtimeSinceStartup;
                    if (r.Length > 0 && id != Peer) Log("route to " + Rotation.Name(this, id) + ": " + r + ", steam ping " + ping + " ms"
                        + (Match.Linked || Match.HostInMatch ? " (DURING A MATCH)" : ""));
                }
            }
        }

        public string RouteOf(CSteamID id)
        {
            RouteInfo ri;
            return routes.TryGetValue(id.m_SteamID, out ri) ? ri.Route : "";
        }

        // Host: have the links to both seated players (other than this game) kept the same route
        // for `seconds`? `why` names the first one that has not.
        public bool RoutesSettled(CSteamID[] seats, float seconds, out string why)
        {
            why = "";
            foreach (var s in seats)
            {
                if (!s.IsValid() || s == self) continue;
                RouteInfo ri;
                if (!routes.TryGetValue(s.m_SteamID, out ri) || ri.Route.Length == 0) { why = Rotation.Name(this, s) + ": connecting"; return false; }
                if (Time.realtimeSinceStartup - ri.Since < seconds) { why = Rotation.Name(this, s) + ": " + ri.Route; return false; }
            }
            return true;
        }
    }
}
