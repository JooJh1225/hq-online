# Changelog

## Unreleased (public lobbies, rough)

- Public lobbies: the lobby screen has Lobby: Friends Only / Public. A public lobby can be found by
  anyone with the same network version; the host can switch it at any time.
- Find Lobby lists the open public lobbies worldwide (host name, players n/8, in match, estimated
  ping from Steam's ping locations) and joins the selected one. The list refreshes every 15 s.
- Joining from the list works with people who are not Steam friends (names are requested from Steam).
- Test helpers: testlobby.txt next to HQOnline.dll uses a separate lobby key so test lobbies never
  show in the real list; with devkeys.txt Find Lobby also lists your own public lobby.
- Not yet: kicking or blocking members.

Network version: 12 (unchanged). 0.12.0 can still join by invite but has no Find Lobby.

## 0.12.0

- Lobby for up to 8 with taking turns: two play, the others wait in line and watch. Winner stays:
  after a battle the loser goes to the end of the line and the next one takes that side; all
  games go back to the character select for the new pair. The host takes turns too (its game
  still runs every fight). Watchers follow the character select and the fight and can join
  mid-round; a player leaving gives the seat to the next in line.
- Lobby first, on its own screen: Online Versus opens a full lobby screen in place of the main
  menu (Create Lobby or Invite Friend, Start Match, Leave Lobby, Back; who is in the lobby with
  seat or place in line, ping and version; who plays next). Back, Esc or B keeps the lobby.
  The match no longer starts by itself when a friend joins: the host presses Start Match. Back
  in the main menu after a match the lobby stays open.
- Players and Spectators: the lobby screen lists both. Watch Instead / Join Players moves
  yourself; the host can select any name to move that member. Spectators never get a turn;
  a seated player moves only between matches.
- Public lobbies: Lobby: Friends Only / Public on the lobby screen (the host can switch it at any
  time). Find Lobby lists the open public lobbies of this network version worldwide (host name,
  players n/8, in match, estimated ping) and joins the selected one; the list refreshes every
  15 s. Players from a public lobby do not need to be Steam friends.
- Received messages are checked for length; a damaged message is dropped on its own instead of
  being read past its end.
- HUD shows WATCHING and how many are waiting; F7 shows the pair and the line.
- Developer helpers: testlobby.txt next to HQOnline.dll keeps test lobbies out of the real list;
  with devkeys.txt Find Lobby also shows a few fake rows.

Network version: 12. Does not play with 0.11.x. Not yet: kicking or blocking members.

## 0.11.0 — first public beta

Online versus for two players over Steam.

- Online Versus menu in the game's main menu: invite a Steam friend, friends-only lobby, Steam relay.
- The host's game runs the fight; the friend's game sends input and shows the host's fight
  (poses, hits, deaths, slow motion, rounds and score).
- Shared versus rules, two-player character select and stage for both games.
- Rounds start together on both PCs; pausing in either game pauses both.
- Leaving the match, the lobby or the game ends the session for both.
- HUD with FPS, ping, packet loss and the friend's input delay; F7 debug overlay.
- Developer keys (F8, F9, F10) are off unless `devkeys.txt` is present.

Network version: 11. Use the same mod version on both PCs.
