// Steam lobby + peer-to-peer messages between the players (relay only, or direct between friends:
// SteamLink.Direct.cs).
//
// The host creates a friends-only or public lobby (up to MaxMembers) and invites through the Steam
// overlay; a public one can also be found and joined from the lobby screen (LobbyBrowser).
// The host's game always runs the fight. Who plays P1 and P2 is decided by Lobby.cs (seats, a
// waiting line, winner stays); everyone else watches: the same mirror as a player's game, but
// nothing it sends changes the fight. On the host, Peer is just the first member (the one the
// connection numbers are about); when it leaves and others are still there, the next one takes
// its place instead of the lobby closing. The friend
// accepts in the overlay: if the game is running Steam raises GameLobbyJoinRequested_t, otherwise it
// launches the game with "+connect_lobby <id>". Once both are in the lobby, each side talks to the
// other member with SteamNetworkingMessages (no ports to open; Steam relays when needed).
//   channel 0  unreliable  input, poses, ping
//   channel 1  reliable    hello, FSM mirror, scene changes, match setup
using System;
using Steamworks;
using UnityEngine;

namespace HQOnline
{
    public enum NetRole { None, Host, Guest }

    public static class Msg
    {
        public const byte Ping = 1, Pong = 2, Hello = 3, Bye = 4;
        public const byte Input = 5;      // guest -> host, channel 0: NetInput
        public const byte Setup = 6;      // host -> guest, channel 1: match globals, load the fight
        public const byte FightLoad = 7;  // host -> guest, channel 1: (re)load the fight scene (rounds)
        public const byte MatchOver = 8;  // host -> guest, channel 1: back to the menu
        public const byte Snap = 9;       // host -> guest, channel 0: inputs + bodies, every physics step
        public const byte FsmEnter = 10;  // host -> guest, channel 1: a hit detector FSM entered a state (FsmRemote)
        public const byte FsmFull = 11;   // guest -> host, channel 1: send complete FSM variables again
        public const byte Pick = 12;      // guest -> host, channel 1: the character the guest wants to play
        public const byte SelOpen = 13;   // host -> guest, channel 1: the host is on the character select, open it too
        public const byte SelEnter = 14;  // host -> guest, channel 1: a cursor FSM of the character select entered a state
        public const byte SelClose = 15;  // host -> guest, channel 1: the host went back to the main menu
        public const byte Pause = 16;     // both ways, channel 1: this game's pause menu opened (1) or closed (0)
        public const byte Quit = 17;      // guest -> host, channel 1: the guest left the match from its pause menu
        public const byte Note = 18;      // both ways, channel 1: a line to show on the friend's screen
        public const byte Lat = 19;       // guest -> host, channel 0: the guest's measured input delay (ms avg, ms max)
        public const byte Score = 20;     // host -> guest, channel 1: the round/battle/score counters, on every change
        public const byte Ready = 21;     // guest -> host, channel 1: U32 round seq; past its load stall, frozen, waiting
        public const byte Go = 22;        // host -> guest, channel 1: U32 round seq; both start the round now
        public const byte Seats = 23;     // host -> all, channel 1: P1, P2, the waiting line, the spectators (Steam ids, U32 low/high each)
        public const byte Want = 24;      // member -> host, channel 1: U8 1 = move me to the spectators, 0 = to the players
        public const byte Kick = 25;      // host -> member, channel 1: the host removed you from the lobby: leave it
        public const byte Banner = 26;    // host -> all, channel 1: Str text, U8 seconds: a big line at the top of the screen (who fights next)
        public const byte ReadyUp = 27;   // seated member -> host, channel 1: U8 1 = ready to fight, 0 = not ready
        public const byte ReadyState = 28; // host -> all, channel 1: U8 bit 0 P1 ready, bit 1 P2 ready, bit 2 Ready is on; U8 seconds left (255 = no timer)
        public const byte Stats = 29;     // host -> all, channel 0: ping, loss and input delay of P1 and P2, once a second (NetStats)
        // 30-34: the stage select for everyone (Stage.cs).
        public const byte StageOpen = 30;  // host -> all, channel 1: U32 low, U32 high: who picks the stage (0 = the host); the host is on LevelSelect
        public const byte StageHover = 31; // picker -> host -> all, channel 1: Str stage button the picker highlights
        public const byte StagePick = 32;  // picker -> host: Str stage button; host -> all: U8 1 = picked, 0 = cannot be picked here, Str button
        // bump when the wire format changes (11: Ready/Go start barrier; 12: lobby with watchers, seat in Hello;
        // 13: kick, banner, checked messages, select snapshot on FsmFull)
        public const int Proto = 13;
    }

    public sealed partial class SteamLink
    {
        // k_nSteamNetworkingSend_UnreliableNoNagle / _ReliableNoNagle: input, snapshots and hit
        // events go out at once instead of waiting a few ms to be batched (reliable used Nagle up to 0.6). AutoRestartBrokenSession (32): after a failed
        // session the next send opens a new one; without it every send fails with NoConnection
        // until CloseSessionWithUser, which left both sides silent in the 0.3.0 test.
        const int SendUnreliable = 1 | 32, SendReliable = 9 | 32;

        public const int MaxMembers = 8;   // host + opponent + up to 6 watchers
        public const int MaxMessage = 64 * 1024;   // the largest message read (a round's setup is about 3 KB)

        public bool Ready;
        public string Status = "starting";
        // This game is in someone else's lobby as a watcher (the host's Hello says so). Until that
        // Hello arrives a joining game counts as a watcher, so it sends nothing that drives the fight.
        public bool Watching;
        public Action<CSteamID> OnWatcherReady;    // host: a watcher's Hello arrived (same version): bring it into what is on screen
        public Func<CSteamID, bool> Seated;        // host: does this member play now (Lobby.cs)? Unseated members cannot drive the fight
        public CSteamID From;                      // sender of the message being handled (OnMessage)
        public CSteamID Self { get { return self; } }

        // Host: the members whose game is up with the same version, in the order they joined.
        public void ReadyMembers(System.Collections.Generic.List<CSteamID> into)
        {
            into.Clear();
            if (Role != NetRole.Host) return;
            if (Peer.IsValid() && PeerProto == Msg.Proto) into.Add(Peer);
            foreach (var w in watchers) if (w.Proto == Msg.Proto) into.Add(w.Id);
            into.AddRange(fakes);
        }

        // ---------- test players (developer keys, host only) ----------
        // Made-up members so the host can try the lobby screen alone: they are in the lobby lists,
        // the waiting line and the seats like anyone else, but nothing is ever sent to them (all
        // sends go to Peer and the watchers) and they never press anything. Steam does not know
        // them; their ids are far outside real account numbers. Leave Lobby or Remove drops them.
        readonly System.Collections.Generic.List<CSteamID> fakes = new System.Collections.Generic.List<CSteamID>();
        uint nextFake = 1;
        public int FakeCount { get { return fakes.Count; } }
        public bool IsFake(CSteamID id) { return fakes.Contains(id); }
        public string FakeName(CSteamID id)
        {
            if (!fakes.Contains(id)) return null;
            return "Test Player " + (id.GetAccountID().m_AccountID - 0xFFFF0000u);
        }
        public bool AddFake()
        {
            if (Role != NetRole.Host || !Lobby.IsValid()) return false;
            if (SteamMatchmaking.GetNumLobbyMembers(Lobby) + fakes.Count >= MaxMembers) return false;
            var id = new CSteamID(new AccountID_t(0xFFFF0000u + nextFake++), EUniverse.k_EUniversePublic, EAccountType.k_EAccountTypeIndividual);
            fakes.Add(id);
            Log("test player added: " + FakeName(id));
            return true;
        }
        public int MemberCount { get { return (Peer.IsValid() ? 1 : 0) + watchers.Count; } }

        // The mod version a member said hello with: 0 while connecting, -1 when this game has no
        // session with them (a guest only talks to the host).
        public int ProtoOf(CSteamID id)
        {
            if (fakes.Contains(id)) return Msg.Proto;
            if (id == Peer) return PeerProto;
            var w = FindWatcher(id);
            return w != null ? w.Proto : -1;
        }

        // Steam's ping (ms) and packet loss (%, the worse direction) to a member we have a session
        // with, -1 if unknown. Asked at most once a second each.
        struct Link { public float At; public int Ping, Loss; }
        readonly System.Collections.Generic.Dictionary<ulong, Link> links = new System.Collections.Generic.Dictionary<ulong, Link>();
        public int PingTo(CSteamID id) { int ping, loss; LinkTo(id, out ping, out loss); return ping; }
        public void LinkTo(CSteamID id, out int ping, out int loss)
        {
            ping = loss = -1;
            if (fakes.Contains(id)) { ping = loss = 0; return; }
            if (!Ready || !statsOk || ProtoOf(id) < 0) return;
            float now = Time.realtimeSinceStartup;
            Link c;
            if (links.TryGetValue(id.m_SteamID, out c) && now - c.At < 0.9f) { ping = c.Ping; loss = c.Loss; return; }
            try
            {
                var ident = Identity(id);
                SteamNetConnectionInfo_t info;
                SteamNetConnectionRealTimeStatus_t st;
                if (SteamNetworkingMessages.GetSessionConnectionInfo(ref ident, out info, out st) == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected)
                {
                    ping = st.m_nPing;
                    loss = LossPercent(st.m_flConnectionQualityLocal, st.m_flConnectionQualityRemote);
                }
            }
            catch (Exception) { ping = loss = -1; }
            links[id.m_SteamID] = new Link { At = now, Ping = ping, Loss = loss };
        }

        // Loss is 1 - quality (Steam's packet delivery estimate, negative while unknown).
        public static int LossPercent(float local, float remote)
        {
            float q = local < 0f ? remote : remote < 0f ? local : Mathf.Min(local, remote);
            return q < 0f ? -1 : Mathf.RoundToInt((1f - Mathf.Clamp01(q)) * 100f);
        }
        public string Me = "";
        public NetRole Role = NetRole.None;
        public CSteamID Lobby = CSteamID.Nil;
        public CSteamID Peer = CSteamID.Nil;
        public string PeerName = "";
        public int PeerProto;
        public float RttMs = -1f;
        public float LastHeard = -1f;
        public Action<byte, Wire, int> OnMessage;   // (type, reader positioned after type, channel)

        CSteamID self;
        Callback<GameLobbyJoinRequested_t> cbJoinReq;
        Callback<LobbyEnter_t> cbEnter;
        Callback<LobbyChatUpdate_t> cbChat;
        Callback<SteamNetworkingMessagesSessionRequest_t> cbSessReq;
        Callback<SteamNetworkingMessagesSessionFailed_t> cbSessFail;
        CallResult<LobbyCreated_t> crCreate;
        readonly IntPtr[] inbox = new IntPtr[64];
        readonly Wire tx = new Wire(1024);
        byte[] rxBuf = new byte[4096];
        readonly Wire rx = new Wire(0);
        uint pingSeq;
        bool broken;
        float nextPing, nextHello;
        bool joining;   // JoinLobby sent, LobbyEnter not arrived yet
        int badMessages;

        // Host: the lobby members other than the opponent.
        sealed class Watcher { public CSteamID Id; public string Name = ""; public int Proto; public float NextHello; }
        readonly System.Collections.Generic.List<Watcher> watchers = new System.Collections.Generic.List<Watcher>();
        CSteamID only = CSteamID.Nil;   // host: while valid, Send goes to this member only (SendOnly)

        public int WatcherCount { get { int n = 0; foreach (var w in watchers) if (w.Proto == Msg.Proto) n++; return n; } }
        public string WatcherNames
        {
            get { var sb = new System.Text.StringBuilder(); foreach (var w in watchers) { if (sb.Length > 0) sb.Append(", "); sb.Append(w.Name); if (w.Proto != Msg.Proto) sb.Append(w.Proto == 0 ? " (connecting)" : " (other version)"); } return sb.ToString(); }
        }
        Watcher FindWatcher(CSteamID id) { foreach (var w in watchers) if (w.Id == id) return w; return null; }

        // ---------- removing a member (host) ----------
        // Steam lobbies cannot throw anyone out, so the host tells the member's game to leave
        // (Msg.Kick) and, for the rest of this lobby, ignores it: no session, no messages, no seat,
        // and Kick again every few seconds while it is still in the Steam lobby (a modified game
        // could stay; it then just sits there unheard).
        readonly System.Collections.Generic.HashSet<ulong> banned = new System.Collections.Generic.HashSet<ulong>();
        readonly System.Collections.Generic.List<CSteamID> closeLater = new System.Collections.Generic.List<CSteamID>();
        float closeAt = -1f, nextKick;
        public bool IsBanned(CSteamID id) { return banned.Contains(id.m_SteamID); }

        public void Kick(CSteamID id)
        {
            if (fakes.Remove(id)) { Log("test player removed"); return; }
            if (Role != NetRole.Host || !Lobby.IsValid() || !id.IsValid() || id == self || IsBanned(id)) return;
            banned.Add(id.m_SteamID);
            string name = SteamFriends.GetFriendPersonaName(id);
            SendKick(id);
            Log("removed " + name + " " + id + " from the lobby");
            if (id == Peer)
            {
                if (watchers.Count > 0) { PeerGone("was removed by the host"); }
                else { Peer = CSteamID.Nil; PeerName = ""; PeerProto = 0; RttMs = -1f; LastHeard = -1f; SteamPing = -1; route = ""; UpdateStatus(); }
            }
            else { var w = FindWatcher(id); if (w != null) { watchers.Remove(w); UpdateStatus(); } }
            // Close the session a moment later, so the Kick gets out first.
            closeLater.Add(id); closeAt = Time.realtimeSinceStartup + 1f;
            if (Plugin.Inst != null) Plugin.Inst.Say(name + " was removed from the lobby.", 4f);
        }

        void SendKick(CSteamID id) { tx.Reset(); tx.U8(Msg.Kick); SendTo(id, tx, 1, true); }

        void KickPump()
        {
            float now = Time.realtimeSinceStartup;
            if (closeAt >= 0f && now >= closeAt)
            {
                closeAt = -1f;
                foreach (var id in closeLater) if (id != Peer && FindWatcher(id) == null) CloseSession(id);
                closeLater.Clear();
            }
            if (banned.Count == 0 || Role != NetRole.Host || now < nextKick) return;
            nextKick = now + 3f;
            int n = SteamMatchmaking.GetNumLobbyMembers(Lobby);
            for (int i = 0; i < n; i++)
            {
                var m = SteamMatchmaking.GetLobbyMemberByIndex(Lobby, i);
                if (IsBanned(m)) { SendKick(m); closeLater.Add(m); closeAt = now + 1f; }
            }
        }
        int sendFailures;
        public string LastSendError = "";

        static void Log(string s) { Boot.Log("[net] " + s); }

        // The plugin starts in the game's first scene, possibly before the game has initialized
        // Steam; Pump retries this every 2 s until it works.
        float nextInit;
        int initFailures;

        // Steam starts every session through its relays and may move it to a direct route a minute
        // or two later. In the 0.4.3 test that move came in the middle of a round and the friend's
        // input stuttered for about 15 s around it. The relay route was 5 ms, so stay on it.
        void StayOnRelay()
        {
            try
            {
                var mem = System.Runtime.InteropServices.Marshal.AllocHGlobal(4);
                System.Runtime.InteropServices.Marshal.WriteInt32(mem, 0);   // k_nSteamNetworkingConfig_P2P_Transport_ICE_Enable_Disable
                bool ok = SteamNetworkingUtils.SetConfigValue(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_P2P_Transport_ICE_Enable,
                    ESteamNetworkingConfigScope.k_ESteamNetworkingConfig_Global, IntPtr.Zero, ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int32, mem);
                System.Runtime.InteropServices.Marshal.FreeHGlobal(mem);
                Log("direct routes " + (ok ? "off: sessions stay on the Steam relay" : "could not be switched off"));
            }
            catch (Exception e) { Log("direct routes could not be switched off: " + e.Message); }
        }

        // The first call into Steam's networking starts its library (relay network, certificate).
        // On one tester's PC that froze the game 8-10 s in the main menu (0.9.2 and 0.10.2 logs: one
        // frame with 7.9 s / 9.7 s of mod time, right after Steam was found). Do it on a thread;
        // Ready (and with it hosting, joining and every send) waits until it is done.
        bool initDone;
        volatile bool warmDone;
        volatile string warmError;
        float warmStart;
        double warmMs;
        CSteamID pendingJoin = CSteamID.Nil;

        void WarmUp()
        {
            long t0 = DateTime.UtcNow.Ticks;
            try
            {
                StayOnRelay();
                SteamNetworkingUtils.InitRelayNetworkAccess();
                var probe = new IntPtr[1];
                SteamNetworkingMessages.ReceiveMessagesOnChannel(7, probe, 1);   // unused channel: starts the messages interface
            }
            catch (Exception e) { warmError = e.Message; }
            warmMs = (DateTime.UtcNow.Ticks - t0) / 10000.0;
            warmDone = true;
        }

        void FinishWarm()
        {
            Ready = true;
            Status = "ready";
            Log("networking ready after " + (warmMs / 1000.0).ToString("0.00") + " s in the background"
                + (warmError != null ? " (warning: " + warmError + ")" : ""));
            if (pendingJoin.IsValid()) { var l = pendingJoin; pendingJoin = CSteamID.Nil; Join(l); }
        }

        public void Init()
        {
            nextInit = Time.realtimeSinceStartup + 2f;
            try
            {
                if (!SteamAPI.IsSteamRunning()) { Status = "Steam is not running"; return; }
                self = SteamUser.GetSteamID();
                Me = SteamFriends.GetPersonaName();
                cbJoinReq = Callback<GameLobbyJoinRequested_t>.Create(OnJoinRequested);
                cbEnter = Callback<LobbyEnter_t>.Create(OnLobbyEnter);
                cbChat = Callback<LobbyChatUpdate_t>.Create(OnLobbyChat);
                cbSessReq = Callback<SteamNetworkingMessagesSessionRequest_t>.Create(OnSessionRequest);
                cbSessFail = Callback<SteamNetworkingMessagesSessionFailed_t>.Create(OnSessionFailed);
                crCreate = CallResult<LobbyCreated_t>.Create(OnLobbyCreated);
                initDone = true;
                Status = "connecting to the Steam network...";
                Log("steam ready: " + Me + " " + self + "; starting its networking in the background");
                warmStart = Time.realtimeSinceStartup;
                new System.Threading.Thread(WarmUp) { IsBackground = true, Name = "HQOnline steam net" }.Start();
                var args = Environment.GetCommandLineArgs();
                for (int i = 0; i + 1 < args.Length; i++)
                    if (args[i] == "+connect_lobby") { ulong id; if (ulong.TryParse(args[i + 1], out id)) pendingJoin = new CSteamID(id); }
            }
            catch (Exception e)
            {
                Status = "waiting for Steam (" + e.Message + ")";
                if (initFailures++ == 0) Log("init not ready yet: " + e.Message);
            }
        }

        // ---------- lobby ----------
        // Public (anyone with the same version can find it in Find Lobby) or friends only. Chosen
        // on the lobby screen before or after creating the lobby; the host can switch it any time.
        public bool PublicPref;
        public bool IsPublic;   // the lobby this game hosts is public now

        public void Host()
        {
            if (!Ready) return;
            Leave();
            crCreate.Set(SteamMatchmaking.CreateLobby(PublicPref ? ELobbyType.k_ELobbyTypePublic : ELobbyType.k_ELobbyTypeFriendsOnly, MaxMembers));
            Status = "creating lobby...";
            Log("create " + (PublicPref ? "public" : "friends-only") + " lobby");
        }

        public void SetPublic(bool on)
        {
            PublicPref = on;
            if (Role != NetRole.Host || !Lobby.IsValid() || IsPublic == on) return;
            if (SteamMatchmaking.SetLobbyType(Lobby, on ? ELobbyType.k_ELobbyTypePublic : ELobbyType.k_ELobbyTypeFriendsOnly))
            {
                IsPublic = on;
                Log("lobby is now " + (on ? "public" : "friends only"));
                PublishLobbyData();
                Enforce("lobby type changed");
            }
            else Log("could not change the lobby type");
        }

        // Host: what Find Lobby shows about this lobby (LobbyBrowser). Only changed values are sent.
        readonly System.Collections.Generic.Dictionary<string, string> published = new System.Collections.Generic.Dictionary<string, string>();
        float nextPublish;
        void PublishLobbyData()
        {
            nextPublish = Time.realtimeSinceStartup + 2f;
            if (Role != NetRole.Host || !Lobby.IsValid()) return;
            SetData(LobbyBrowser.Key, Msg.Proto.ToString());
            SetData("host", self.m_SteamID.ToString());
            SetData("name", Me);
            SetData("ver", Boot.Version);
            SetData("type", IsPublic ? "public" : "friends");   // a guest allows direct routes only in a friends-only lobby
            SetData("state", Match.Linked || Match.HostInMatch ? "match" : "lobby");
            if (!published.ContainsKey("ping")) { var loc = LobbyBrowser.LocalPingLocation(); if (loc.Length > 0) SetData("ping", loc); }
        }
        void SetData(string key, string value)
        {
            string old;
            if (published.TryGetValue(key, out old) && old == value) return;
            if (SteamMatchmaking.SetLobbyData(Lobby, key, value)) published[key] = value;
        }

        // Everyone in the lobby (this game included), in Steam's order.
        public void LobbyMembers(System.Collections.Generic.List<CSteamID> into)
        {
            into.Clear();
            if (!Lobby.IsValid()) return;
            int n = SteamMatchmaking.GetNumLobbyMembers(Lobby);
            for (int i = 0; i < n; i++) { var m = SteamMatchmaking.GetLobbyMemberByIndex(Lobby, i); if (m.IsValid()) into.Add(m); }
            into.AddRange(fakes);
        }
        public CSteamID LobbyOwner { get { return Lobby.IsValid() ? SteamMatchmaking.GetLobbyOwner(Lobby) : CSteamID.Nil; } }

        public void Invite()
        {
            if (!Ready) return;
            if (!Lobby.IsValid()) { Host(); return; }
            SteamFriends.ActivateGameOverlayInviteDialog(Lobby);
        }

        public void Join(CSteamID lobby)
        {
            if (!Ready) return;
            Leave();
            joining = true;
            SteamMatchmaking.JoinLobby(lobby);
            Status = "joining lobby...";
            Log("join lobby " + lobby);
        }

        // Find Lobby: join a public lobby. Its host is usually not a Steam friend, so its first
        // message is accepted by the id the lobby data gave (OnSessionRequest).
        CSteamID joinHost = CSteamID.Nil;
        public void JoinListed(CSteamID lobby, CSteamID host)
        {
            Join(lobby);
            joinHost = host;
        }

        public void Leave()
        {
            if (Peer.IsValid() || watchers.Count > 0)
            {
                try { SendControl(Msg.Bye); } catch { }   // the host's goes to everyone
                if (Peer.IsValid()) CloseSession(Peer);
                foreach (var w in watchers) CloseSession(w.Id);
            }
            watchers.Clear(); Watching = false;
            sessions.Clear(); routes.Clear(); SetIce(IceOff);
            if (Lobby.IsValid()) { SteamMatchmaking.LeaveLobby(Lobby); Log("left lobby " + Lobby); }
            Lobby = CSteamID.Nil; Peer = CSteamID.Nil; PeerName = ""; PeerProto = 0; joinHost = CSteamID.Nil;
            IsPublic = false; published.Clear(); banned.Clear(); closeLater.Clear(); closeAt = -1f; fakes.Clear();
            Role = NetRole.None; RttMs = -1f; LastHeard = -1f; SteamPing = -1; route = "";
            if (Ready) Status = "ready";
        }

        // This game left the online match or character select (back to the main menu): close the
        // lobby for both. Waits 0.3 s so the last reliable message (Quit, MatchOver, SelClose) and
        // the Bye get out before the session is closed.
        float endAt = -1f; string endWhy = "";
        public void EndSession(string why)
        {
            if (!Lobby.IsValid() && !Peer.IsValid()) return;
            if (endAt < 0f) { endAt = Time.realtimeSinceStartup + 0.3f; endWhy = why; Log("ending the session: " + why); }
        }
        void EndPending()
        {
            if (endAt < 0f || Time.realtimeSinceStartup < endAt) return;
            endAt = -1f;
            if (!Lobby.IsValid() && !Peer.IsValid()) return;
            Leave();
            Status = "lobby closed (" + endWhy + ")";
            if (Plugin.Inst != null) Plugin.Inst.Say("Online session ended: lobby closed.", 5f);
        }

        // The friend left (lobby or Bye): this game leaves too, so the lobby is gone for both and
        // nothing pulls either player back in.
        void PeerGone(string why)
        {
            if (!Peer.IsValid()) return;
            string name = PeerName;
            CloseSession(Peer);
            if (Role == NetRole.Host && watchers.Count > 0)
            {
                // Others are still here: the lobby stays; the next member becomes Peer.
                Watcher nx = watchers[0];
                foreach (var x in watchers) if (x.Proto == Msg.Proto) { nx = x; break; }
                watchers.Remove(nx);
                Peer = nx.Id; PeerName = nx.Name; PeerProto = nx.Proto;
                RttMs = -1f; LastHeard = Time.realtimeSinceStartup; SteamPing = -1; route = ""; nextHello = 0f;
                Log(name + " " + why + "; " + PeerName + " is now the first member (" + watchers.Count + " others)");
                if (Plugin.Inst != null) Plugin.Inst.Say(name + " left the lobby.", 4f);
                UpdateStatus();
                return;
            }
            Peer = CSteamID.Nil;   // no Bye back
            Log(name + " " + why + ": leaving the lobby too");
            Leave();
            Status = name + " left; lobby closed";
            if (Plugin.Inst != null) Plugin.Inst.Say(name + " left the lobby. Lobby closed.", 6f);
        }

        void OnLobbyCreated(LobbyCreated_t r, bool ioFailure)
        {
            if (ioFailure || r.m_eResult != EResult.k_EResultOK) { Status = "lobby failed: " + r.m_eResult; Log(Status); return; }
            Lobby = new CSteamID(r.m_ulSteamIDLobby);
            published.Clear();
            IsPublic = PublicPref;
            Role = NetRole.Host;   // LobbyEnter_t confirms it; the data can go out now
            PublishLobbyData();
            Log("lobby created " + Lobby + (IsPublic ? " (public)" : " (friends only)"));   // friends are invited from the lobby screen (MenuButton)
        }

        void OnJoinRequested(GameLobbyJoinRequested_t r)
        {
            Log("invite accepted from " + SteamFriends.GetFriendPersonaName(r.m_steamIDFriend));
            if (!Ready) { pendingJoin = r.m_steamIDLobby; Log("joining once Steam networking is up"); return; }
            Join(r.m_steamIDLobby);
        }

        void OnLobbyEnter(LobbyEnter_t r)
        {
            joining = false;
            if (r.m_EChatRoomEnterResponse != 1) { Status = "could not enter lobby (" + r.m_EChatRoomEnterResponse + ")"; Log(Status); return; }
            Lobby = new CSteamID(r.m_ulSteamIDLobby);
            Role = SteamMatchmaking.GetLobbyOwner(Lobby) == self ? NetRole.Host : NetRole.Guest;
            Watching = Role == NetRole.Guest;   // until the host's Hello gives this game its seat
            Log("entered lobby " + Lobby + " as " + Role);
            if (Role == NetRole.Guest) LogHostEstimate();
            RefreshPeer();
            Enforce("entered the lobby");
        }

        void OnLobbyChat(LobbyChatUpdate_t r)
        {
            if (!Lobby.IsValid() || r.m_ulSteamIDLobby != Lobby.m_SteamID) return;
            RefreshPeer();
            Enforce("lobby members changed");
        }

        // Host: the first member is the opponent (Peer), the others watch. Member: Peer is the
        // lobby owner. The opponent or the host leaving closes the lobby for everyone (Leave sends
        // Bye to all); a watcher leaving only takes it off the list.
        void RefreshPeer()
        {
            var members = new System.Collections.Generic.List<CSteamID>();
            int n = SteamMatchmaking.GetNumLobbyMembers(Lobby);
            for (int i = 0; i < n; i++)
            {
                var m = SteamMatchmaking.GetLobbyMemberByIndex(Lobby, i);
                if (m != self && m.IsValid() && !IsBanned(m)) members.Add(m);
            }
            if (Role == NetRole.Host)
            {
                if (Peer.IsValid() && !members.Contains(Peer)) { PeerGone("left the lobby"); if (!Lobby.IsValid() || Role != NetRole.Host) return; }
                for (int i = watchers.Count - 1; i >= 0; i--)
                    if (!members.Contains(watchers[i].Id)) RemoveWatcher(watchers[i], "left the lobby");
                if (!Peer.IsValid() && members.Count > 0) SetPeer(members[0]);
                foreach (var m in members) if (m != Peer && FindWatcher(m) == null) AddWatcher(m);
            }
            else
            {
                var owner = SteamMatchmaking.GetLobbyOwner(Lobby);
                if (Peer.IsValid() && (!members.Contains(Peer) || owner != Peer)) { PeerGone("left the lobby"); return; }
                if (!Peer.IsValid() && owner.IsValid() && owner != self) SetPeer(owner);
            }
            UpdateStatus();
        }

        void SetPeer(CSteamID id)
        {
            Peer = id;
            RequestName(id);
            PeerName = SteamFriends.GetFriendPersonaName(Peer);
            PeerProto = 0; RttMs = -1f; LastHeard = -1f; SteamPing = -1; route = "";
            Log("peer " + PeerName + " " + Peer + (Role == NetRole.Host ? " (opponent)" : " (host)"));
            SendHello();
        }

        void AddWatcher(CSteamID id)
        {
            RequestName(id);
            var w = new Watcher { Id = id, Name = SteamFriends.GetFriendPersonaName(id) };
            watchers.Add(w);
            Log(w.Name + " " + id + " joined the lobby to watch (" + watchers.Count + " watching)");
            if (Plugin.Inst != null) Plugin.Inst.Say(w.Name + " joined to watch.", 4f);
            SendHelloTo(w);
        }

        void RemoveWatcher(Watcher w, string why)
        {
            watchers.Remove(w);
            CloseSession(w.Id);
            Log("watcher " + w.Name + " " + why + " (" + watchers.Count + " watching)");
            if (Plugin.Inst != null) Plugin.Inst.Say(w.Name + " stopped watching.", 4f);
            UpdateStatus();
        }

        // Hello is resent every second until the other side's Hello arrives (the first one can be
        // lost while the session is still being set up). It carries "got yours" so the side that
        // has not heard back yet gets an answer, and from the host the member's seat (1 = watch).
        void SendHello()
        {
            nextHello = Time.realtimeSinceStartup + 1f;
            tx.Reset(); tx.U8(Msg.Hello); tx.U32(Msg.Proto); tx.U8((byte)Role); tx.U8((byte)(PeerProto != 0 ? 1 : 0)); tx.U8(SeatByte(Peer));
            SendTo(Peer, tx, 1, true);
        }

        byte SeatByte(CSteamID id)
        {
            if (Role != NetRole.Host) return 0;
            if (Seated != null) return (byte)(Seated(id) ? 0 : 1);
            return (byte)(id == Peer ? 0 : 1);
        }

        void SendHelloTo(Watcher w)
        {
            w.NextHello = Time.realtimeSinceStartup + 1f;
            tx.Reset(); tx.U8(Msg.Hello); tx.U32(Msg.Proto); tx.U8((byte)Role); tx.U8((byte)(w.Proto != 0 ? 1 : 0)); tx.U8(SeatByte(w.Id));
            SendTo(w.Id, tx, 1, true);
        }

        void UpdateStatus()
        {
            if (!Lobby.IsValid()) { Status = "ready"; return; }
            int w = WatcherCount;
            Status = !Peer.IsValid() ? "lobby open, waiting for a friend"
                : PeerProto == 0 ? "connecting to " + PeerName + "..."
                : Role == NetRole.Host ? "hosting " + PeerName + (w > 0 ? ", " + w + " watching" : "")
                : Watching ? "watching " + PeerName + "'s lobby" : "joined " + PeerName;
        }

        // ---------- messages ----------
        void OnSessionRequest(SteamNetworkingMessagesSessionRequest_t r)
        {
            var who = r.m_identityRemote.GetSteamID();
            // The peer can message us a moment before our own LobbyEnter_t arrives (or before the
            // host sees the new member), so a friend is accepted while joining or while our lobby
            // waits for a friend. Not otherwise: after leaving, the other game's leftover messages
            // re-opened the session and pulled the player back in (0.6.1 test).
            bool friend = SteamFriends.HasFriend(who, EFriendFlags.k_EFriendFlagImmediate);
            bool listedHost = joining && joinHost.IsValid() && who == joinHost;
            if (IsBanned(who)) { Log("session from " + who + " ignored (removed from the lobby)"); return; }
            if (who == Peer || IsLobbyMember(who) || listedHost || (friend && (joining || (Lobby.IsValid() && !Peer.IsValid()))))
            {
                bool fresh = BeforeSession(who);
                SteamNetworkingMessages.AcceptSessionWithUser(ref r.m_identityRemote);
                if (fresh) SessionOpened(who);
                Log("session accepted " + who);
            }
            else Log("session from " + who + " ignored (" + (friend ? "not in our lobby" : "not a friend") + ")");
        }

        void OnSessionFailed(SteamNetworkingMessagesSessionFailed_t r)
        {
            Log("session failed: state=" + r.m_info.m_eState + " reason=" + r.m_info.m_eEndReason + "; reconnecting");
            var id = r.m_info.m_identityRemote;
            CloseSession(id.GetSteamID());
            // Closed by the other game: it is reopening the session itself (ReopenSession, e.g. Direct
            // with Friends switched on). Opening one from here at the same moment crossed the two
            // requests and the new session failed (P2P rendezvous 5008, then timeouts every 10 s;
            // 0.12.2 test). So wait for its Hello and only say Hello ourselves if none came.
            float hello = r.m_info.m_eState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer
                ? Time.realtimeSinceStartup + ReopenWait : 0f;
            if (id.GetSteamID() == Peer) { PeerProto = 0; RttMs = -1f; SteamPing = -1; route = ""; nextHello = hello; UpdateStatus(); }
            else { var w = FindWatcher(id.GetSteamID()); if (w != null) { w.Proto = 0; w.NextHello = hello; } }
        }

        // Someone from a public lobby is usually not a friend: Steam knows their name only after
        // asking for it (true = still loading). The names are read again every 2 s (RefreshNames).
        static void RequestName(CSteamID id)
        {
            try { SteamFriends.RequestUserInformation(id, true); } catch (Exception) { }
        }

        void RefreshNames()
        {
            if (Peer.IsValid()) PeerName = SteamFriends.GetFriendPersonaName(Peer);
            foreach (var w in watchers) w.Name = SteamFriends.GetFriendPersonaName(w.Id);
        }

        bool IsLobbyMember(CSteamID who)
        {
            if (!Lobby.IsValid()) return false;
            int n = SteamMatchmaking.GetNumLobbyMembers(Lobby);
            for (int i = 0; i < n; i++) if (SteamMatchmaking.GetLobbyMemberByIndex(Lobby, i) == who) return true;
            return false;
        }

        static SteamNetworkingIdentity Identity(CSteamID id)
        {
            var i = new SteamNetworkingIdentity();
            i.SetSteamID(id);
            return i;
        }

        // What a watcher's game must never send: it would drive or stop the fight. Blocked here and
        // dropped again by the host (Handle).
        static bool DrivesTheFight(byte type)
        {
            return type == Msg.Input || type == Msg.Lat || type == Msg.Ready || type == Msg.Pick
                || type == Msg.Quit || type == Msg.Pause || type == Msg.Note;
        }

        // Host: to the opponent and every watcher with the same version (or only to one member,
        // inside SendOnly). Member: to the host. The result is whether the opponent/host got it.
        public bool Send(Wire w, int channel, bool reliable)
        {
            if (w.Pos == 0) return false;
            if (Role == NetRole.Host)
            {
                if (only.IsValid()) return SendTo(only, w, channel, reliable);
                bool ok = Peer.IsValid() && SendTo(Peer, w, channel, reliable);
                foreach (var x in watchers) if (x.Proto == Msg.Proto) SendTo(x.Id, w, channel, reliable);
                return ok;
            }
            if (!Peer.IsValid()) return false;
            if (Watching && DrivesTheFight(w.Buf[0])) return false;
            return SendTo(Peer, w, channel, reliable);
        }

        // Host: run send() with every Send going to `to` only (a watcher who joined late).
        public void SendOnly(CSteamID to, Action send)
        {
            only = to;
            try { send(); }
            finally { only = CSteamID.Nil; }
        }

        bool SendTo(CSteamID to, Wire w, int channel, bool reliable)
        {
            if (!to.IsValid() || w.Pos == 0) return false;
            var id = Identity(to);
            EResult r;
            bool fresh = BeforeSession(to);   // direct routes only with friends (SteamLink.Direct.cs)
            // Steam copies the bytes before it returns; the buffer is pinned only for the call.
            var pin = System.Runtime.InteropServices.GCHandle.Alloc(w.Buf, System.Runtime.InteropServices.GCHandleType.Pinned);
            try { r = SteamNetworkingMessages.SendMessageToUser(ref id, pin.AddrOfPinnedObject(), (uint)w.Pos, reliable ? SendReliable : SendUnreliable, channel); }
            finally { pin.Free(); }
            if (fresh) SessionOpened(to);
            if (r == EResult.k_EResultOK) { sendFailures = 0; LastSendError = ""; return true; }
            LastSendError = r.ToString();
            if (sendFailures++ % 200 == 0) Log("send failed: " + r + " (" + sendFailures + " in a row)");
            return false;
        }

        void SendControl(byte type) { tx.Reset(); tx.U8(type); Send(tx, 1, true); }

        // Start of every physics step: take what arrived on the unreliable channel (input on the
        // host, snapshots on the guest) right away instead of at the next Update, so the step uses
        // the freshest packet.
        public void ReceiveFast()
        {
            if (!Ready || broken || !Peer.IsValid()) return;
            try
            {
                int n;
                while ((n = SteamNetworkingMessages.ReceiveMessagesOnChannel(0, inbox, inbox.Length)) > 0)
                    for (int i = 0; i < n; i++) Handle(inbox[i], 0);
            }
            catch (Exception e) { Log("fast receive failed: " + e.Message); }
        }

        // ---------- relay diagnostics ----------
        // Which Steam relay data centers this PC reaches and how fast, to see whether a session goes
        // through a far relay when a nearer one exists. Logged once ~15 s after networking is up
        // (Steam measures in the background), when entering a lobby as a guest and on every route change.
        // GetPOPList's binding returns one entry only, so known data center codes are asked one by one.
        static readonly string[] Pops = { "ams", "atl", "bom", "can", "dfw", "dxb", "eat", "fra", "fsn", "gru", "hel", "hkg", "iad",
            "ist", "jnb", "lax", "lhr", "lim", "lux", "maa", "mad", "man", "mow", "mwh", "okc", "ord", "par", "scl", "sea", "sgp", "sha",
            "sto", "sto2", "syd", "tsn", "tyo", "tyo2", "vie", "waw" };
        float relayLogAt = -1f;

        static SteamNetworkingPOPID PopId(string code)
        {
            uint id = 0;
            for (int i = 0; i < 3 && i < code.Length; i++) id |= (uint)code[i] << (16 - 8 * i);
            if (code.Length > 3) id |= (uint)code[3] << 24;
            return new SteamNetworkingPOPID { m_SteamNetworkingPOPID = id };
        }

        public void LogRelayPings(string why)
        {
            try
            {
                var list = new System.Collections.Generic.List<string>();
                var ms = new System.Collections.Generic.List<int>();
                foreach (var code in Pops)
                {
                    SteamNetworkingPOPID via;
                    int p = SteamNetworkingUtils.GetPingToDataCenter(PopId(code), out via);
                    if (p < 0) continue;
                    int direct = SteamNetworkingUtils.GetDirectPingToPOP(PopId(code));
                    string viaCode = Pop(via.m_SteamNetworkingPOPID);
                    list.Add(code + " " + p + " ms" + (viaCode != code && viaCode != "?" ? " (via " + viaCode + ")" : "") + (direct >= 0 && direct != p ? " direct " + direct : ""));
                    ms.Add(p);
                }
                // nearest first
                var idx = new System.Collections.Generic.List<int>();
                for (int i = 0; i < list.Count; i++) idx.Add(i);
                idx.Sort((a, b) => ms[a].CompareTo(ms[b]));
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < idx.Count && i < 10; i++) { if (sb.Length > 0) sb.Append(", "); sb.Append(list[idx[i]]); }
                string loc = LobbyBrowser.LocalPingLocation();
                Log("relay data centers (" + why + "): " + (sb.Length > 0 ? sb.ToString() : "none measured yet") + "; ping location " + (loc.Length > 0 ? loc : "unknown"));
            }
            catch (Exception e) { Log("relay data centers unavailable: " + e.Message); }
        }

        // Guest: Steam's estimate of the ping to the host from both ping locations (what a relayed
        // session should get at best), to compare with the session's real ping in the route line.
        void LogHostEstimate()
        {
            try
            {
                string loc = SteamMatchmaking.GetLobbyData(Lobby, "ping");
                if (string.IsNullOrEmpty(loc)) { Log("host ping location not in the lobby data"); return; }
                SteamNetworkPingLocation_t p;
                if (!SteamNetworkingUtils.ParsePingLocationString(loc, out p)) { Log("host ping location unreadable"); return; }
                Log("estimated ping to the host through Steam's relays: " + SteamNetworkingUtils.EstimatePingTimeFromLocalHost(ref p) + " ms; host location " + loc);
                LogRelayPings("joined");
            }
            catch (Exception e) { Log("ping estimate failed: " + e.Message); }
        }

        // Call once per frame from the main thread.
        public void Pump()
        {
            if (!Ready)
            {
                if (initDone) { if (warmDone && !broken) FinishWarm(); return; }
                if (!broken && initFailures < 60 && Time.realtimeSinceStartup >= nextInit) Init();
                return;
            }
            EndPending();
            if (relayLogAt < 0f) relayLogAt = Time.realtimeSinceStartup + 15f;
            else if (relayLogAt > 0f && Time.realtimeSinceStartup >= relayLogAt) { relayLogAt = 0f; LogRelayPings("startup"); }
            try
            {
                SteamAPI.RunCallbacks();   // harmless if the game already ran them this frame
                for (int ch = 0; ch <= 1; ch++)
                {
                    int n;
                    while ((n = SteamNetworkingMessages.ReceiveMessagesOnChannel(ch, inbox, inbox.Length)) > 0)
                        for (int i = 0; i < n; i++) Handle(inbox[i], ch);
                }
            }
            catch (Exception e)
            {
                // Stop rather than fail every frame.
                Ready = false; broken = true; Status = "online stopped after an error (see log)";
                Log("pump failed, networking stopped: " + e);
                return;
            }
            if (Lobby.IsValid() && Time.realtimeSinceStartup >= nextPublish)
            {
                try { PublishLobbyData(); RefreshNames(); if (Role == NetRole.Guest) Enforce("lobby data"); }
                catch (Exception e) { Log("lobby data update failed: " + e.Message); }
            }
            if (Lobby.IsValid()) KickPump();
            if (Peer.IsValid() && PeerProto == 0 && Time.realtimeSinceStartup >= nextHello) SendHello();
            foreach (var x in watchers) if (x.Proto == 0 && Time.realtimeSinceStartup >= x.NextHello) SendHelloTo(x);
            if (statsOk && Peer.IsValid() && Time.realtimeSinceStartup >= nextStats) PollStats();
            if (Lobby.IsValid()) PollRoutes();
            if (Peer.IsValid() && Time.realtimeSinceStartup >= nextPing)
            {
                nextPing = Time.realtimeSinceStartup + 0.5f;
                tx.Reset(); tx.U8(Msg.Ping); tx.U32(++pingSeq); tx.F64(Time.realtimeSinceStartup); Send(tx, 0, false);
            }
        }

        // ---------- Steam's own view of the session (ping, loss, bandwidth, queue) ----------
        public int SteamPing = -1;
        public float QualLocal = -1f, QualRemote = -1f, OutKBps, InKBps, RateKBps, QueueMs;
        public int PendingUnreliable, PendingReliable;
        public bool Relayed;
        string route = "";
        bool statsOk = true;
        float nextStats;

        void PollStats()
        {
            nextStats = Time.realtimeSinceStartup + 1f;
            try
            {
                var id = Identity(Peer);
                SteamNetConnectionInfo_t info;
                SteamNetConnectionRealTimeStatus_t st;
                var state = SteamNetworkingMessages.GetSessionConnectionInfo(ref id, out info, out st);
                if (state != ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected) { SteamPing = -1; return; }
                SteamPing = st.m_nPing;
                QualLocal = st.m_flConnectionQualityLocal; QualRemote = st.m_flConnectionQualityRemote;
                OutKBps = st.m_flOutBytesPerSec / 1024f; InKBps = st.m_flInBytesPerSec / 1024f;
                RateKBps = st.m_nSendRateBytesPerSecond / 1024f;
                PendingUnreliable = st.m_cbPendingUnreliable; PendingReliable = st.m_cbPendingReliable;
                QueueMs = st.m_usecQueueTime.m_SteamNetworkingMicroseconds / 1000f;
                Relayed = (info.m_nFlags & Constants.k_nSteamNetworkConnectionInfoFlags_Relayed) != 0;
                var r = Relayed ? "relayed via " + Pop(info.m_idPOPRelay.m_SteamNetworkingPOPID) + ", their data center " + Pop(info.m_idPOPRemote.m_SteamNetworkingPOPID) : "direct";
                if (r != route) { route = r; Log("route to " + PeerName + ": " + r + ", steam ping " + SteamPing + " ms"); LogRelayPings("route changed"); }
            }
            catch (Exception e) { statsOk = false; SteamPing = -1; Log("connection stats unavailable: " + e.Message); }
        }

        static string Pop(uint id)
        {
            if (id == 0) return "?";
            var c = new char[4]; int n = 0;
            for (int sh = 16; sh >= 0; sh -= 8) { var b = (id >> sh) & 0xff; if (b != 0) c[n++] = (char)b; }
            var t = (id >> 24) & 0xff; if (t != 0) c[n++] = (char)t;
            return new string(c, 0, n);
        }

        // One line for the log; loss is 1 - quality (Steam's packet delivery estimate).
        public string StatsLine()
        {
            if (SteamPing < 0) return "steam: no session stats";
            return "steam: ping " + SteamPing + " ms, loss " + Pct(QualLocal) + " in / " + Pct(QualRemote) + " out, out " + OutKBps.ToString("0") + " KB/s (rate "
                + RateKBps.ToString("0") + "), in " + InKBps.ToString("0") + " KB/s, pending " + PendingUnreliable + "+" + PendingReliable + " B, queue "
                + QueueMs.ToString("0") + " ms, " + (route.Length > 0 ? route : "?");
        }

        static string Pct(float quality) { return quality < 0f ? "?" : Mathf.RoundToInt((1f - quality) * 100f) + "%"; }

        void Handle(IntPtr ptr, int ch)
        {
            try
            {
                var m = SteamNetworkingMessage_t.FromIntPtr(ptr);
                var from = m.m_identityPeer.GetSteamID();
                if (m.m_cbSize <= 0) return;
                Watcher wf = null;
                if (from != Peer)
                {
                    if (Role != NetRole.Host || (wf = FindWatcher(from)) == null) return;
                }
                // Nothing the mod sends comes near MaxMessage; a bigger one is not read at all.
                int size = m.m_cbSize;
                if (size > MaxMessage || m.m_pData == IntPtr.Zero) { Bad("too large (" + size + " bytes)"); return; }
                // One reused buffer: handlers read the message at once (those that keep it copy it).
                if (rxBuf.Length < size) rxBuf = new byte[Math.Max(size, Math.Min(rxBuf.Length * 2, MaxMessage))];
                System.Runtime.InteropServices.Marshal.Copy(m.m_pData, rxBuf, 0, size);
                var r = rx; r.Buf = rxBuf; r.Pos = 0; r.Len = size;
                var type = r.RU8();
                From = from;
                if (Role == NetRole.Host && DrivesTheFight(type) && !(Seated != null ? Seated(from) : wf == null)) return;
                if (wf != null) { FromWatcher(wf, type, r, ch); return; }
                LastHeard = Time.realtimeSinceStartup;
                switch (type)
                {
                    case Msg.Ping:
                        { var seq = r.RU32(); var t = r.RF64(); tx.Reset(); tx.U8(Msg.Pong); tx.U32(seq); tx.F64(t); SendTo(from, tx, 0, false); break; }
                    case Msg.Pong:
                        { r.RU32(); var rtt = (float)((Time.realtimeSinceStartup - r.RF64()) * 1000.0); RttMs = RttMs < 0 ? rtt : RttMs * 0.8f + rtt * 0.2f; break; }
                    case Msg.Hello:
                        {
                            bool first = PeerProto == 0;
                            PeerProto = (int)r.RU32();
                            bool gotMine = false;
                            if (r.Left >= 2) { r.RU8(); gotMine = r.RU8() != 0; }   // 0.2.0/0.3.0 send no flag
                            bool seatWatch = r.Left >= 1 && r.RU8() == 1;            // up to 0.11 no seat: the opponent
                            if (Role == NetRole.Guest && !Rotation.Told) Watching = seatWatch;   // Msg.Seats decides after that
                            if (first) Log("hello from " + PeerName + " proto " + PeerProto + (PeerProto != Msg.Proto ? " (MISMATCH, mine " + Msg.Proto + ")" : "")
                                + (Role == NetRole.Guest ? (Watching ? "; seat: watching" : "; seat: playing") : ""));
                            if (!gotMine) SendHello();
                            UpdateStatus();
                            break;
                        }
                    case Msg.Bye:
                        PeerGone("left");
                        break;
                    case Msg.Kick:
                        if (Role != NetRole.Guest) break;
                        {
                            string host = PeerName;
                            Log("the host " + host + " removed this game from the lobby: leaving");
                            Leave();
                            Status = "removed from " + host + "'s lobby";
                            if (Plugin.Inst != null) Plugin.Inst.Say("The host removed you from the lobby.", 6f);
                        }
                        break;
                    default:
                        if (OnMessage != null) OnMessage(type, r, ch);
                        break;
                }
            }
            catch (Exception e) { Bad(e is WireException ? e.Message : e.GetType().Name + ": " + e.Message); }
            finally { SteamNetworkingMessage_t.Release(ptr); }
        }

        void Bad(string why) { if (badMessages++ < 5 || badMessages % 100 == 0) Log("bad message dropped (" + badMessages + "): " + why); }

        // Host: a member other than Peer. What drives the fight was already dropped above unless
        // the member has a seat (Lobby.cs).
        void FromWatcher(Watcher w, byte type, Wire r, int ch)
        {
            switch (type)
            {
                case Msg.Ping:
                    { var seq = r.RU32(); var t = r.RF64(); tx.Reset(); tx.U8(Msg.Pong); tx.U32(seq); tx.F64(t); SendTo(w.Id, tx, 0, false); break; }
                case Msg.Hello:
                    {
                        bool first = w.Proto == 0;
                        w.Proto = (int)r.RU32();
                        bool gotMine = false;
                        if (r.Left >= 2) { r.RU8(); gotMine = r.RU8() != 0; }
                        if (first) Log("hello from watcher " + w.Name + " proto " + w.Proto + (w.Proto != Msg.Proto ? " (MISMATCH, mine " + Msg.Proto + ")" : ""));
                        if (!gotMine) SendHelloTo(w);
                        if (first && w.Proto == Msg.Proto && OnWatcherReady != null) OnWatcherReady(w.Id);
                        UpdateStatus();
                        break;
                    }
                case Msg.Bye:
                    RemoveWatcher(w, "left");
                    break;
                case Msg.Pong:
                    break;
                default:
                    if (OnMessage != null) OnMessage(type, r, ch);
                    break;
            }
        }
    }
}
