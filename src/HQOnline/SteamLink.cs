// Steam lobby + peer-to-peer messages between the two players.
//
// The host creates a friends-only lobby for 2 and invites through the Steam overlay. The friend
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
        public const int Proto = 11;      // bump when the wire format changes (11: Ready/Go start barrier)
    }

    // Little-endian writer/reader over a byte[]. The game's stripped mscorlib lacks
    // BitConverter.ToDouble and Encoding.GetString(byte[],int,int), so this uses pointers.
    public sealed unsafe class Wire
    {
        public byte[] Buf;
        public int Pos;
        public Wire(int cap) { Buf = new byte[cap]; }
        public Wire(byte[] data) { Buf = data; }
        public int Len = -1;   // bytes in Buf that are data (a reused receive buffer); -1 = all
        public Wire Reset() { Pos = 0; return this; }

        void Need(int n) { if (Pos + n > Buf.Length) Array.Resize(ref Buf, Math.Max(Buf.Length * 2, Pos + n)); }
        public void U8(byte v) { Need(1); Buf[Pos++] = v; }
        public void U16(ushort v) { Need(2); Buf[Pos++] = (byte)v; Buf[Pos++] = (byte)(v >> 8); }
        public ushort RU16() { ushort v = (ushort)(Buf[Pos] | (Buf[Pos + 1] << 8)); Pos += 2; return v; }
        public void U32(uint v) { Need(4); fixed (byte* p = &Buf[Pos]) *(uint*)p = v; Pos += 4; }
        public void F32(float v) { Need(4); fixed (byte* p = &Buf[Pos]) *(float*)p = v; Pos += 4; }
        public void F64(double v) { Need(8); fixed (byte* p = &Buf[Pos]) *(double*)p = v; Pos += 8; }
        public void I16(short v) { Need(2); fixed (byte* p = &Buf[Pos]) *(short*)p = v; Pos += 2; }
        public void Str(string s)
        {
            s = s ?? "";
            int n = Math.Min(s.Length, 4000);
            I16((short)n);
            for (int i = 0; i < n; i++) I16((short)s[i]);
        }
        public void V3(Vector3 v) { F32(v.x); F32(v.y); F32(v.z); }
        public void Q16(Quaternion q)
        {
            if (q.w < 0f) { q.x = -q.x; q.y = -q.y; q.z = -q.z; q.w = -q.w; }
            I16(Pack(q.x, 32767f)); I16(Pack(q.y, 32767f)); I16(Pack(q.z, 32767f)); I16(Pack(q.w, 32767f));
        }
        public void V16(Vector3 v, float scale) { I16(Pack(v.x, scale)); I16(Pack(v.y, scale)); I16(Pack(v.z, scale)); }
        static short Pack(float f, float scale) { return (short)Mathf.Clamp(Mathf.RoundToInt(f * scale), -32767, 32767); }

        public byte RU8() { return Buf[Pos++]; }
        public uint RU32() { uint v; fixed (byte* p = &Buf[Pos]) v = *(uint*)p; Pos += 4; return v; }
        public float RF32() { float v; fixed (byte* p = &Buf[Pos]) v = *(float*)p; Pos += 4; return v; }
        public double RF64() { double v; fixed (byte* p = &Buf[Pos]) v = *(double*)p; Pos += 8; return v; }
        public short RI16() { short v; fixed (byte* p = &Buf[Pos]) v = *(short*)p; Pos += 2; return v; }
        public string RStr()
        {
            int n = RI16();
            var c = new char[Math.Max(0, n)];
            for (int i = 0; i < c.Length; i++) c[i] = (char)(ushort)RI16();
            return new string(c);
        }
        public Vector3 RV3() { float x = RF32(), y = RF32(), z = RF32(); return new Vector3(x, y, z); }
        public Quaternion RQ16()
        {
            float x = RI16() / 32767f, y = RI16() / 32767f, z = RI16() / 32767f, w = RI16() / 32767f;
            float m = Mathf.Sqrt(x * x + y * y + z * z + w * w);
            return m > 1e-6f ? new Quaternion(x / m, y / m, z / m, w / m) : Quaternion.identity;
        }
        public Vector3 RV16(float scale) { float x = RI16() / scale, y = RI16() / scale, z = RI16() / scale; return new Vector3(x, y, z); }
        public int Left { get { return (Len >= 0 ? Len : Buf.Length) - Pos; } }
    }

    public sealed unsafe class SteamLink
    {
        // k_nSteamNetworkingSend_UnreliableNoNagle / _ReliableNoNagle: input, snapshots and hit
        // events go out at once instead of waiting a few ms to be batched (reliable used Nagle up to 0.6). AutoRestartBrokenSession (32): after a failed
        // session the next send opens a new one; without it every send fails with NoConnection
        // until CloseSessionWithUser, which left both sides silent in the 0.3.0 test.
        const int SendUnreliable = 1 | 32, SendReliable = 9 | 32;

        public bool Ready;
        public string Status = "starting";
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
        public void Host()
        {
            if (!Ready) return;
            Leave();
            crCreate.Set(SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypeFriendsOnly, 2));
            Status = "creating lobby...";
            Log("create lobby");
        }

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

        public void Leave()
        {
            if (Peer.IsValid())
            {
                try { SendControl(Msg.Bye); } catch { }
                var id = Identity(Peer);
                SteamNetworkingMessages.CloseSessionWithUser(ref id);
            }
            if (Lobby.IsValid()) { SteamMatchmaking.LeaveLobby(Lobby); Log("left lobby " + Lobby); }
            Lobby = CSteamID.Nil; Peer = CSteamID.Nil; PeerName = ""; PeerProto = 0;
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
            var id = Identity(Peer);
            SteamNetworkingMessages.CloseSessionWithUser(ref id);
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
            SteamMatchmaking.SetLobbyData(Lobby, "hqonline", Msg.Proto.ToString());
            Log("lobby created " + Lobby);
            SteamFriends.ActivateGameOverlayInviteDialog(Lobby);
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
            Log("entered lobby " + Lobby + " as " + Role);
            RefreshPeer();
        }

        void OnLobbyChat(LobbyChatUpdate_t r)
        {
            if (!Lobby.IsValid() || r.m_ulSteamIDLobby != Lobby.m_SteamID) return;
            RefreshPeer();
        }

        void RefreshPeer()
        {
            var found = CSteamID.Nil;
            int n = SteamMatchmaking.GetNumLobbyMembers(Lobby);
            for (int i = 0; i < n; i++)
            {
                var m = SteamMatchmaking.GetLobbyMemberByIndex(Lobby, i);
                if (m != self) { found = m; break; }
            }
            if (found == Peer) { UpdateStatus(); return; }
            if (!found.IsValid() && Peer.IsValid()) { PeerGone("left the lobby"); return; }
            Peer = found;
            PeerName = Peer.IsValid() ? SteamFriends.GetFriendPersonaName(Peer) : "";
            PeerProto = 0; RttMs = -1f; LastHeard = -1f; SteamPing = -1; route = "";
            Log(Peer.IsValid() ? "peer " + PeerName + " " + Peer : "peer left");
            if (Peer.IsValid()) SendHello();
            UpdateStatus();
        }

        // Hello is resent every second until the peer's Hello arrives (the first one can be lost
        // while the session is still being set up). It carries "got yours" so the side that has
        // not heard back yet gets an answer.
        void SendHello()
        {
            nextHello = Time.realtimeSinceStartup + 1f;
            tx.Reset(); tx.U8(Msg.Hello); tx.U32(Msg.Proto); tx.U8((byte)Role); tx.U8((byte)(PeerProto != 0 ? 1 : 0));
            Send(tx, 1, true);
        }

        void UpdateStatus()
        {
            if (!Lobby.IsValid()) { Status = "ready"; return; }
            Status = !Peer.IsValid() ? "lobby open, waiting for a friend"
                : PeerProto == 0 ? "connecting to " + PeerName + "..."
                : (Role == NetRole.Host ? "hosting " : "joined ") + PeerName;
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
            if (who == Peer || IsLobbyMember(who) || (friend && (joining || (Lobby.IsValid() && !Peer.IsValid()))))
            { SteamNetworkingMessages.AcceptSessionWithUser(ref r.m_identityRemote); Log("session accepted " + who); }
            else Log("session from " + who + " ignored (" + (friend ? "not in our lobby" : "not a friend") + ")");
        }

        void OnSessionFailed(SteamNetworkingMessagesSessionFailed_t r)
        {
            Log("session failed: state=" + r.m_info.m_eState + " reason=" + r.m_info.m_eEndReason + "; reconnecting");
            var id = r.m_info.m_identityRemote;
            SteamNetworkingMessages.CloseSessionWithUser(ref id);
            if (id.GetSteamID() == Peer) { PeerProto = 0; RttMs = -1f; SteamPing = -1; route = ""; nextHello = 0f; UpdateStatus(); }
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

        public bool Send(Wire w, int channel, bool reliable)
        {
            if (!Peer.IsValid() || w.Pos == 0) return false;
            var id = Identity(Peer);
            EResult r;
            fixed (byte* p = w.Buf) r = SteamNetworkingMessages.SendMessageToUser(ref id, (IntPtr)p, (uint)w.Pos, reliable ? SendReliable : SendUnreliable, channel);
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
            if (Peer.IsValid() && PeerProto == 0 && Time.realtimeSinceStartup >= nextHello) SendHello();
            if (statsOk && Peer.IsValid() && Time.realtimeSinceStartup >= nextStats) PollStats();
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
                var r = Relayed ? "relayed via " + Pop(info.m_idPOPRelay.m_SteamNetworkingPOPID) : "direct";
                if (r != route) { route = r; Log("route to " + PeerName + ": " + r + ", steam ping " + SteamPing + " ms"); }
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
                if (from != Peer || m.m_cbSize <= 0) return;
                // One reused buffer: handlers read the message at once (those that keep it copy it).
                int size = m.m_cbSize;
                if (rxBuf.Length < size) rxBuf = new byte[Math.Max(size, rxBuf.Length * 2)];
                fixed (byte* d = rxBuf) Buffer.MemoryCopy((void*)m.m_pData, d, rxBuf.Length, size);
                LastHeard = Time.realtimeSinceStartup;
                var r = rx; r.Buf = rxBuf; r.Pos = 0; r.Len = size;
                var type = r.RU8();
                switch (type)
                {
                    case Msg.Ping:
                        { var seq = r.RU32(); var t = r.RF64(); tx.Reset(); tx.U8(Msg.Pong); tx.U32(seq); tx.F64(t); Send(tx, 0, false); break; }
                    case Msg.Pong:
                        { r.RU32(); var rtt = (float)((Time.realtimeSinceStartup - r.RF64()) * 1000.0); RttMs = RttMs < 0 ? rtt : RttMs * 0.8f + rtt * 0.2f; break; }
                    case Msg.Hello:
                        {
                            bool first = PeerProto == 0;
                            PeerProto = (int)r.RU32();
                            bool gotMine = false;
                            if (r.Left >= 2) { r.RU8(); gotMine = r.RU8() != 0; }   // 0.2.0/0.3.0 send no flag
                            if (first) Log("hello from " + PeerName + " proto " + PeerProto + (PeerProto != Msg.Proto ? " (MISMATCH, mine " + Msg.Proto + ")" : ""));
                            if (!gotMine) SendHello();
                            UpdateStatus();
                            break;
                        }
                    case Msg.Bye:
                        PeerGone("left");
                        break;
                    default:
                        if (OnMessage != null) OnMessage(type, r, ch);
                        break;
                }
            }
            catch (Exception e) { Log("bad message: " + e.Message); }
            finally { SteamNetworkingMessage_t.Release(ptr); }
        }
    }
}
