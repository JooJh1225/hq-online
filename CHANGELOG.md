# Changelog

## 0.14.0

- Everyone sees the stage select. When the host reaches the game's stage select screen, every
  player and spectator goes there too and sees the same highlight and preview video.
- The host chooses who picks the stage on the lobby screen: "Stage: Host Picks", "Loser Picks"
  (the player who lost the last battle; a new challenger counts as the loser) or "Take Turns"
  (P1 and P2 by turns). The picker uses the screen as usual; the other games' input does nothing
  there. The host's game presses the chosen button, so Random is random on the host.
- Safety: the host only takes the stage from the picker, and only a button that can be pressed
  on its own screen; the stage itself still comes with the match setup and is checked against the
  game's stages on every game. A stage that is locked on the host's game is refused and the picker
  picks again.
- No word from the picker's game in 15 seconds (an older HQ Online, or it left): the host picks.
  No pick in 45 seconds: Random.
- Ping, packet loss and input delay of the two players fighting now, each with the name: P1 in the
  lower left corner, P2 in the lower right, on every screen in the lobby (spectators too). They
  follow the seats when players take turns. Up to now the host saw the ping and loss of the first
  member who joined, whoever was fighting, and with two members fighting their input delays shared
  one number.
- The top right keeps FPS and the waiting line; someone watching also sees their own ping and loss
  there.
- Fix: the first to press takes the left side after a fight too. Going straight from a fight to the
  character select, the game skipped its "press a button" prompt, so the message came up but nobody
  could claim a side. It asks again now, and presses during the loading screen do not count. Only
  the host needs the new version for this.
- Fix: F8 (the game's camera from the other side) turns around only the directions of the player who
  pressed it. Up to now the host's F8 turned the other player's directions around too, high and low
  guards included, and a friend's F8 turned the picture but not the friend's directions. The host
  and the player who uses F8 both need the new version.

Network version: 13 (unchanged; new messages 29 and 30-32, which older versions ignore). Plays with
0.13.x. A 0.13.x member stays on the character select while the stage is picked, as before, and
cannot be the picker; it sees the lower-corner numbers only when the host has 0.14.0 and so does it.

## 0.13.3

- After a fight with the next pair coming up (Winner Stays), everyone goes straight to the
  character select like the host. Up to now the other players first loaded the main menu (the
  lobby screen showed for a moment) and only then the character select: one scene load more.
  The host says so with "match over"; a 0.13.2 or older member still takes the main menu.

Network version: 13 (unchanged). Plays with 0.13.0 to 0.13.2; the host and the member both need
0.13.3 for the shorter way.

## 0.13.2

- Fix: gamepads for both players. Since 0.13.0 only one of the two players could use a gamepad
  (the other had the keyboard only): the game gives a gamepad to a player when that gamepad
  answers the "press a button" prompt on the character select, and the mod answers that prompt
  itself for a friend, and for the host when the other player pressed first. Now, in a lobby,
  every gamepad on the PC plays for that PC's player from the character select on, whoever
  answered the prompt. The log notes it (`[input] gamepad ... given to this PC's player`).

Network version: 13 (unchanged). Plays with 0.13.0 and 0.13.1; each player needs 0.13.2 for their
own gamepad to work.

## 0.13.1

- Ready: once both were ready and the host's game opened the versus rules, the friend could still
  press Ready on the lobby screen (the same button that confirms), and the "is ready" banner came
  up again. The host now says when Ready is on; it stays off until the lobby screen opens again.
- Lobby screen: the game's hover and select sounds play on its buttons again (the copied
  buttons had lost the game's sound trigger).

Network version: 13 (unchanged). Plays with 0.13.0; a 0.13.0 friend keeps 0.13.0's Ready.

## 0.13.0

Lobby and host controls:
- Host controls on the lobby screen. **Turns:** Winner Stays or Host Picks (after each battle
  everyone goes back to the lobby screen and the host picks the next pair). Selecting a name
  opens that player's menu: Make P1, Make P2, Move to Spectators/Players, Skip Turn, Remove from
  Lobby (select twice to confirm; the player cannot come back into that lobby).
- Ready instead of Start Match: the fight starts when P1 and P2 both press Ready. When one is
  ready the other has 30 s, then goes to the spectators and the next in line comes up (with
  nobody waiting they keep the seat). Skip Turn stays.
- Developer keys: Add Test Player on the host's lobby screen, to try the host controls alone.
- Skip an AFK player without restarting the lobby: Skip Turn on the lobby screen, or the host's
  **F5** in a fight or on the character select (skips the seated player who has pressed nothing
  for the longest time; `SkipTurn=` in keys.txt changes the key).
- Sides as in the game's own versus mode: on the character select the first of the two players
  to press any button plays on the left (P1). The host no longer has to press a button there
  when someone else presses first or the host is not playing.
- "Next fight" and the other turn messages (who won, who was skipped) are a big line at the top
  centre of every screen in the lobby.
- Find Lobby also lists your Steam friends' lobbies (marked "friend"), friends-only ones too, and
  shows lobbies in a match as "in match (join to watch)": joining one watches and queues up.

Look:
- Lobby screen: slightly smaller text with a thinner outline, and the main menu's ink drawings
  are hidden behind it so the member list is easy to read (they come back when it closes).
- The top banner uses the main menu's font (normal weight, thin outline), a little lower.

Fixes:
- Character select for the friend: it no longer waits for the friend to press a button before
  following the host, and that press can no longer pick a character on the friend's own screen
  (the "doubled selection"). A game that opens the select late gets where both cursors are now.
- Character select for the friend: cursor sounds. When the game's own sound source for a cursor
  does not play, the mod plays the same clip itself; the log notes why (`[select sound]`).

Security:
- No unsafe code: the message reader (`Wire.cs`) uses no pointers; build.sh no longer passes
  `-unsafe`. Messages over 64 KB are not read; a damaged message is dropped whole before it
  changes anything (seats, select cursors, hit detectors).
- Allow-list for what a host can change on other games (`Rules.cs`): only the listed match
  settings, characters as `Characters\Character<name>`, stages from the game's stage list (plus any
  this game's own stage select offers); numbers must be real numbers in range. Everything else is
  refused and logged.
- Removing a player (Kick) and the host's banner are new messages; members cannot send them.
- tests/fuzz: tests and fuzzing for the message reader and the allow-list; GitHub Actions runs it
  on every push and adds the SHA-256 of release files to each release. build.sh is deterministic
  and prints the DLL's hash; pack-release.py writes SHA256SUMS.

Network version: 13. Everyone in a lobby needs 0.13.0; 0.12.x shows as "other version".

## 0.12.5

- The debug overlay (connection, lobby, recent log) moved from F7 to F11. F7 is also the game's
  own camera/replay mode key, so leaving camera mode popped the overlay up. The key can be
  changed with `Overlay=` in `HQOnline/keys.txt` (any Unity key name, e.g. `Overlay=F12`, or
  `Overlay=None` to turn it off); the line is added the first time 0.12.5 starts.

Network version: 12 (unchanged). Plays with 0.12.0 to 0.12.4.

## 0.12.4

- Lobby screen: the two-line hint at the bottom was cut off for the host (eight buttons since
  Direct with Friends). With more than six buttons they sit a little closer together and the
  hint follows right under the last one.

Network version: 12 (unchanged). Plays with 0.12.0 to 0.12.3.

## 0.12.3

- Fix: switching Direct with Friends on (or off) while a friend was already in the lobby froze
  that friend's game. Both games reopened the session at the same moment, the two requests
  crossed and the new session kept failing (every 10 s) until the setting was switched back.
  Now only the game that closed the session reopens it; the other waits up to 3 s for it.
  Both players need 0.12.3 for the fix.

Network version: 12 (unchanged). Plays with 0.12.0 to 0.12.2.

## 0.12.2

- Direct with Friends (lobby screen toggle, on by default, remembered): in a friends-only lobby,
  sessions between Steam friends may use a direct route (P2P) for a lower ping. With anyone who
  is not a friend, and in public lobbies, sessions stay on the Steam relay and no IP address is
  shared. Turning it off or making the lobby public reopens direct sessions relay-only.
- Start Match waits (up to 10 s) until both players' routes have stayed the same for 3 s, so a
  switch from the relay to a direct route does not happen mid-round. Every route change is logged.
- Test helper: nofriend.txt next to HQOnline.dll treats everyone as a stranger (relay only).

Network version: 12 (unchanged). Plays with 0.12.0 and 0.12.1.

## 0.12.1

- Lobby screen easier to read: its text has a light parchment outline so it stands out from the
  main menu's drawing, and the lobby list sits a little further left, clear of the sword.
- Find Lobby: the fake test rows are gone. With devkeys.txt, Find Lobby also works while hosting
  and lists your own public lobby (marked "yours"), so one PC can check that it is listed.

Network version: 12 (unchanged). Plays with 0.12.0.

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
