// Taking turns in the lobby: two seats (P1, P2) and a waiting line, winner stays.
//
// The host's game runs every fight (it is the only one that simulates), but the host is a lobby
// member like the others: it can sit in a seat or wait in line. Whoever has a seat drives that
// fighter (and its cursor on the character select) through the host's InputSwap feeds; everyone
// else watches the mirror.
//
// Host:
//   - members join the end of the line; an empty seat takes the head of the line (the host
//     itself first, so with two people it is the host as P1 against the friend as P2, as before)
//   - a battle won (LeftBattlesWon/RightBattlesWon going up) with someone waiting: the loser goes
//     to the end of the line, the head of the line takes the loser's seat, and a few seconds
//     later the host's game goes back to the two-player character select for the new pair
//   - a seated player leaving: the head of the line takes the seat, back to the select
//   - spectators (anyone can move between Players and Spectators on the lobby screen, the host
//     can move anyone) never take a seat; a seated player moves only outside a match and the
//     character select
//   - every change goes to everyone as Msg.Seats
//   - Turns (lobby screen, host): Winner Stays as above, or Host Picks: after a battle won with
//     someone waiting, everyone goes back to the lobby screen and the host chooses the next pair
//   - the host's own controls on the lobby screen (select a name): move between Players and
//     Spectators, make P1 / make P2 (outside a match), skip a turn, remove from the lobby (Kick)
//   - skip a turn: someone waiting goes to the end of the line; a seated player gives the seat to
//     the head of the line (on the character select the new player takes over the cursor at once,
//     in a fight the new pair starts from the character select). In a fight or on the character
//     select the host's Skip key (F5, keys.txt SkipTurn=) skips the seated player who has not
//     pressed anything for the longest time (AFK).
//   - sides: on the character select the first seated player to press a button takes the left
//     side (P1), as in the game's own versus mode (Select.cs calls SwapSides)
// Member: Msg.Seats tells it its seat (P1 / P2) or that it watches, and who the spectators are.
// Its own move goes to the host as Msg.Want.
using System;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using Steamworks;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HQOnline
{
    public static class Rotation
    {
        static float Now { get { return Time.realtimeSinceStartup; } }
        static void Log(string s) { Boot.Log("[lobby] " + s); }

        public static readonly CSteamID[] Seat = { CSteamID.Nil, CSteamID.Nil };
        public static readonly List<CSteamID> Line = new List<CSteamID>();
        public static readonly List<CSteamID> Spectators = new List<CSteamID>();   // watch only, never seated
        public static int MySeat = -1;            // member: from the host's Seats (-1: watching, or not told yet)
        public static bool Told;                  // member: a Seats message arrived
        public const float NextMatchDelay = 6f;   // after a battle: time to see who won

        static readonly List<CSteamID> members = new List<CSteamID>();
        static readonly Wire tx = new Wire(256);
        static float nextSync, switchAt = -1f;
        static string switchWhy = "";
        static bool wasHost, dirty;
        static readonly List<CSteamID> inLobby = new List<CSteamID>();

        public static int SeatOf(CSteamID id)
        {
            if (!id.IsValid()) return -1;
            if (Seat[0] == id) return 0;
            if (Seat[1] == id) return 1;
            return -1;
        }
        public static bool IsSeated(CSteamID id) { return SeatOf(id) >= 0; }
        public static int HostSeat(SteamLink net) { return net.Role == NetRole.Host ? SeatOf(net.Self) : -1; }
        public static bool Taking { get { return Line.Count > 0; } }   // more people than seats
        public static bool IsSpectator(CSteamID id) { return Spectators.Contains(id); }

        // ---------- turns: winner stays or the host picks ----------
        const string PicksPref = "HQOnline.HostPicks";
        static bool picksLoaded, hostPicks;
        public static bool HostPicks
        {
            get { if (!picksLoaded) { picksLoaded = true; try { hostPicks = PlayerPrefs.GetInt(PicksPref, 0) == 1; } catch (Exception) { } } return hostPicks; }
            set
            {
                if (HostPicks == value) return;
                hostPicks = value;
                try { PlayerPrefs.SetInt(PicksPref, value ? 1 : 0); PlayerPrefs.Save(); } catch (Exception) { }
                Log("turns: " + (value ? "the host picks the next pair" : "winner stays"));
            }
        }

        // Host, outside a match: put a member in seat 0 (P1) or 1 (P2). Whoever had that seat goes
        // to the head of the line; a member already in the other seat swaps sides.
        public static void SetSeat(SteamLink net, CSteamID id, int seat)
        {
            if (net.Role != NetRole.Host || !id.IsValid() || seat < 0 || seat > 1 || net.IsBanned(id)) return;
            if (Busy) { Say(net, "Seats can be set between matches.", 3f, false); return; }
            if (Seat[seat] == id) return;
            if (Seat[1 - seat] == id) { SwapSides(net, "set by the host"); return; }
            if (id != net.Self && net.ProtoOf(id) != Msg.Proto) { Say(net, Name(net, id) + " is not connected yet.", 3f, false); return; }
            var before = Seat[seat];
            Seat[seat] = id; Line.Remove(id); Spectators.Remove(id);
            if (before.IsValid()) Line.Insert(0, before);
            NetInput.SeatChanged(seat);
            Log(Name(net, id) + " set as P" + (seat + 1) + " by the host" + (before.IsValid() ? "; " + Name(net, before) + " to the head of the line" : ""));
            Changed(net);
        }

        // Left and right change places (Select.cs: the first to press takes the left side).
        public static void SwapSides(SteamLink net, string why)
        {
            if (net.Role != NetRole.Host) return;
            var t = Seat[0]; Seat[0] = Seat[1]; Seat[1] = t;
            NetInput.SeatChanged(0); NetInput.SeatChanged(1);
            Log("sides swapped (" + why + "): P1 " + Name(net, Seat[0]) + ", P2 " + Name(net, Seat[1]));
            Changed(net);
        }

        // Host: skip a member's turn (AFK). See the top of the file.
        public static void Skip(SteamLink net, CSteamID id)
        {
            if (net.Role != NetRole.Host || !id.IsValid()) return;
            int seat = SeatOf(id);
            if (seat < 0)
            {
                if (!Line.Contains(id)) return;
                if (Line.Count < 2) { Say(net, "No one else is waiting.", 3f, false); return; }
                Line.Remove(id); Line.Add(id);
                Log(Name(net, id) + "'s turn skipped by the host: to the end of the line");
                Changed(net);
                Say(net, Name(net, id) + "'s turn was skipped.", 4f, true);
                return;
            }
            if (Line.Count == 0) { Say(net, "No one is waiting to take " + Name(net, id) + "'s place.", 4f, false); return; }
            Seat[seat] = Line[0]; Line.RemoveAt(0); Line.Add(id);
            NetInput.SeatChanged(seat);
            Log(Name(net, id) + " (P" + (seat + 1) + ") skipped by the host; P" + (seat + 1) + " now " + Name(net, Seat[seat]));
            Changed(net);
            string next = Name(net, Seat[0]) + " vs " + Name(net, Seat[1]);
            if (Match.HostInMatch)
            {
                Say(net, Name(net, id) + " was skipped. Next: " + next, 3f, true);
                Schedule("a player was skipped", 2f);
            }
            else Say(net, Name(net, id) + " was skipped. " + (SceneManager.GetActiveScene().name == Select.Scene ? "Now choosing: " : "Next: ") + next, 4f, true);
        }

        // The host's Skip key in a fight or on the character select: skip the seated player (not
        // the host) who has pressed nothing for the longest time.
        public static void SkipAfk(SteamLink net)
        {
            if (net.Role != NetRole.Host || !NetInput.Online(net)) return;
            int pick = -1; float oldest = 1e30f;
            for (int s = 0; s < 2; s++)
            {
                if (!Seat[s].IsValid() || Seat[s] == net.Self) continue;
                float at = NetInput.LastPressAt(s);
                if (at < oldest) { oldest = at; pick = s; }
            }
            if (pick < 0) { Say(net, "No other player is seated.", 3f, false); return; }
            Skip(net, Seat[pick]);
        }

        // Host Picks: after a battle, back to the lobby screen for everyone.
        static void BackToLobby(SteamLink net)
        {
            if (!Match.HostInMatch) return;
            if (PauseSync.Paused) { lobbyAt = Now + 1f; return; }
            Time.timeScale = 1f;
            Log("host picks the next pair: back to the lobby screen");
            SceneManager.LoadScene("TempMenu", LoadSceneMode.Single);   // Match sends MatchOver; the lobby stays
        }
        static float lobbyAt = -1f;

        // Players <-> Spectators. The host moves anyone at once; a member asks the host (Msg.Want).
        public static void Request(SteamLink net, CSteamID id, bool watch)
        {
            if (net.Role == NetRole.Host) { Move(net, id, watch, net.Self); return; }
            if (net.Role != NetRole.Guest || id != net.Self || !net.Peer.IsValid()) return;
            tx.Reset(); tx.U8(Msg.Want); tx.U8((byte)(watch ? 1 : 0));
            net.Send(tx, 1, true);
            Log("asked the host to move me to " + (watch ? "spectators" : "players"));
        }

        // A seated player cannot leave the seat while a fight or the character select is running.
        static bool Busy { get { return Match.HostInMatch || SceneManager.GetActiveScene().name == Select.Scene; } }

        static void Move(SteamLink net, CSteamID id, bool watch, CSteamID by)
        {
            if (net.Role != NetRole.Host || !id.IsValid()) return;
            if (by != net.Self && by != id) return;   // a member moves only itself
            if (watch == IsSpectator(id)) return;
            int seat = SeatOf(id);
            if (watch && seat >= 0 && Busy)
            {
                string no = "P" + (seat + 1) + " can move to spectators after this match.";
                if (by == net.Self) Say(net, no, 4f, false);
                else net.SendOnly(by, () => PauseSync.Note(net, no));
                return;
            }
            if (watch)
            {
                Spectators.Add(id); Line.Remove(id);
                if (seat >= 0) { Seat[seat] = CSteamID.Nil; NetInput.SeatChanged(seat); }
            }
            else Spectators.Remove(id);   // Sync puts them at the end of the line
            Log(Name(net, id) + " moved to " + (watch ? "spectators" : "players") + (by != id ? " by the host" : ""));
            dirty = true;
            if (NetInput.Online(net)) Sync(net);
        }

        public static string Name(SteamLink net, CSteamID id)
        {
            if (!id.IsValid()) return "-";
            if (id == net.Self) return SteamFriends.GetPersonaName();
            return net.FakeName(id) ?? SteamFriends.GetFriendPersonaName(id);
        }

        // "A vs B   next: C, D" for the menu, the HUD and the debug overlay.
        public static string Text(SteamLink net)
        {
            if (!Seat[0].IsValid() && !Seat[1].IsValid()) return "";
            var sb = new System.Text.StringBuilder();
            sb.Append(Name(net, Seat[0])).Append(" vs ").Append(Name(net, Seat[1]));
            if (Line.Count > 0)
            {
                sb.Append("   next: ");
                for (int i = 0; i < Line.Count; i++) { if (i > 0) sb.Append(", "); sb.Append(Name(net, Line[i])); }
            }
            return sb.ToString();
        }

        public static void Reset()
        {
            if (Seat[0].IsValid() || Seat[1].IsValid() || Line.Count > 0) Log("seats cleared");
            Seat[0] = Seat[1] = CSteamID.Nil; Line.Clear();
            if (wasHost || Told) Spectators.Clear();   // a host alone keeps its own choice until someone joins
            MySeat = -1; Told = false; switchAt = -1f; lobbyAt = -1f;
        }

        // ---------- host ----------
        public static void Update(SteamLink net)
        {
            // Test players (SteamLink.AddFake) count as company: the host can try the seats alone.
            bool host = net.Role == NetRole.Host && (NetInput.Online(net) || (net.FakeCount > 0 && net.Lobby.IsValid()));
            if (!host)
            {
                if (wasHost) { wasHost = false; Reset(); }
                if (net.Role != NetRole.Guest || !net.Peer.IsValid()) { if (Told) Reset(); }
                return;
            }
            wasHost = true;
            if (Now >= nextSync) { nextSync = Now + 0.25f; Sync(net); }
            if (switchAt >= 0f && Now >= switchAt) { switchAt = -1f; BackToSelect(net, switchWhy); }
            if (lobbyAt >= 0f && Now >= lobbyAt) { lobbyAt = -1f; BackToLobby(net); }
        }

        static void Sync(SteamLink net)
        {
            net.ReadyMembers(members);
            members.Insert(0, net.Self);
            bool changed = dirty, seatLeft = false;
            dirty = false;
            net.LobbyMembers(inLobby);
            for (int i = Spectators.Count - 1; i >= 0; i--)
                if (Spectators[i] != net.Self && (!inLobby.Contains(Spectators[i]) || net.IsBanned(Spectators[i]))) { Spectators.RemoveAt(i); changed = true; }
            for (int s = 0; s < 2; s++)
                if (Seat[s].IsValid() && !members.Contains(Seat[s]))
                {
                    Log("P" + (s + 1) + " " + Name(net, Seat[s]) + " left");
                    Seat[s] = CSteamID.Nil; changed = true; seatLeft = true;
                }
            for (int i = Line.Count - 1; i >= 0; i--)
                if (!members.Contains(Line[i])) { Line.RemoveAt(i); changed = true; }
            foreach (var m in members)
                if (SeatOf(m) < 0 && !Line.Contains(m) && !IsSpectator(m)) { Line.Add(m); changed = true; Log(Name(net, m) + " is waiting (" + Line.Count + " in line)"); }
            for (int s = 0; s < 2; s++)
                if (!Seat[s].IsValid() && Line.Count > 0)
                {
                    Seat[s] = Line[0]; Line.RemoveAt(0); changed = true;
                    NetInput.SeatChanged(s);
                    Log("P" + (s + 1) + ": " + Name(net, Seat[s]));
                }
            if (!changed) return;
            Changed(net);
            // A player left during a fight: the new pair starts from the character select.
            if (seatLeft && Match.HostInMatch && Seat[0].IsValid() && Seat[1].IsValid())
            {
                Say(net, "A player left. Next: " + Name(net, Seat[0]) + " vs " + Name(net, Seat[1]), 3f, true);
                Schedule("a player left", 2f);
            }
        }

        // From Match.HostScore: a battle was won on the host.
        public static void BattleWon(SteamLink net, int winnerSeat)
        {
            if (net.Role != NetRole.Host) return;
            string winner = Name(net, Seat[winnerSeat]);
            Stage.BattleWon(Seat[winnerSeat]);
            if (Line.Count == 0) { Log(winner + " won the battle (no one waiting: the same pair goes on)"); return; }
            if (HostPicks)
            {
                Log(winner + " won the battle; the host picks the next pair on the lobby screen");
                Say(net, winner + " wins. The host picks the next fight.", NextMatchDelay, true);
                lobbyAt = Now + NextMatchDelay;
                return;
            }
            int loser = 1 - winnerSeat;
            var lost = Seat[loser];
            Seat[loser] = Line[0]; Line.RemoveAt(0);
            Line.Add(lost);
            NetInput.SeatChanged(loser);
            Log(winner + " won the battle and stays; " + Name(net, lost) + " to the end of the line; P" + (loser + 1) + " now " + Name(net, Seat[loser]));
            Changed(net);
            Say(net, winner + " wins and stays. Next: " + Name(net, Seat[0]) + " vs " + Name(net, Seat[1]), NextMatchDelay, true);
            Schedule("winner stays", NextMatchDelay);
        }

        static void Schedule(string why, float delay)
        {
            if (switchAt >= 0f && switchAt <= Now + delay) return;
            switchAt = Now + delay; switchWhy = why;
            Log("character select in " + delay.ToString("0") + " s (" + why + ")");
        }

        static void BackToSelect(SteamLink net, string why)
        {
            if (SceneManager.GetActiveScene().name == Select.Scene) { Log("already on the character select (" + why + ")"); return; }
            if (!Match.HostInMatch) { Log("no fight running: the next pair starts when the host opens the character select"); return; }
            if (PauseSync.Paused) { switchAt = Now + 1f; return; }   // not under an open pause menu
            var g = FsmVariables.GlobalVariables;
            foreach (var n in new[] { "RoundsLeftPlayer", "RoundsRightPlayer", "LeftBattlesWon", "RightBattlesWon" })
            { var v = g.FindFsmInt(n); if (v != null) v.Value = 0; }
            Time.timeScale = 1f;
            Log("next pair (" + why + "): " + Text(net) + "; going to the character select");
            Picker.DirectHost(net);
        }

        static void Changed(SteamLink net)
        {
            tx.Reset(); tx.U8(Msg.Seats);
            Id(Seat[0]); Id(Seat[1]);
            int n = Math.Min(Line.Count, 32);
            tx.U8((byte)n);
            for (int i = 0; i < n; i++) Id(Line[i]);
            int k = Math.Min(Spectators.Count, 32);
            tx.U8((byte)k);
            for (int i = 0; i < k; i++) Id(Spectators[i]);
            net.Send(tx, 1, true);
            Log("seats: " + Text(net));
            Select.SeatsChanged(net);
        }

        static void Id(CSteamID id) { ulong v = id.m_SteamID; tx.U32((uint)v); tx.U32((uint)(v >> 32)); }
        static readonly ulong[] seatsIn = new ulong[2];
        static readonly List<ulong> lineIn = new List<ulong>(), specIn = new List<ulong>();

        // big: the line goes to every member's screen too, large at the top (Hud.Banner, Msg.Banner).
        // Otherwise only the host sees it.
        static void Say(SteamLink net, string s, float seconds, bool big)
        {
            if (!big) { if (Plugin.Inst != null) Plugin.Inst.Say(s, seconds); return; }
            Hud.Banner(s, seconds);
            if (net.Role == NetRole.Host && NetInput.Online(net)) Hud.SendBanner(net, s, seconds);
        }

        // ---------- member ----------
        public static void OnMessage(SteamLink net, byte type, Wire r)
        {
            if (type == Msg.ReadyUp || type == Msg.ReadyState) { ReadyCheck.OnMessage(net, type, r); return; }
            if (type == Msg.Want) { if (net.Role == NetRole.Host) Move(net, net.From, r.RU8() != 0, net.From); return; }
            if (net.Role != NetRole.Guest) return;
            Rules.ReadSeats(r, seatsIn, lineIn, specIn);   // the whole message first: a damaged one changes nothing
            Seat[0] = new CSteamID(seatsIn[0]); Seat[1] = new CSteamID(seatsIn[1]);
            Line.Clear();
            foreach (var id in lineIn) Line.Add(new CSteamID(id));
            Spectators.Clear();
            foreach (var id in specIn) Spectators.Add(new CSteamID(id));
            int before = Told ? MySeat : -2;
            MySeat = SeatOf(net.Self);
            Told = true;
            net.Watching = MySeat < 0;
            Log("seats from host: " + Text(net) + (MySeat >= 0 ? " (you play P" + (MySeat + 1) + ")" : " (you watch)"));
            if (before != MySeat)
            {
                NetInput.SeatChanged(MySeat);
                if (MySeat == 1) Match.SendPick(net);   // sent before the seat was known: Watching held it back
                if (Plugin.Inst != null) Plugin.Inst.Say(MySeat >= 0 ? "You play P" + (MySeat + 1) + "." : IsSpectator(net.Self) ? "You are a spectator." : "You are watching" + (Line.Contains(net.Self) ? " (" + (Line.IndexOf(net.Self) + 1) + ". in line)." : "."), 5f);
            }
        }
    }
}
