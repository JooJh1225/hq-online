# How HQ Online works

A map of the code for anyone who wants to fix or extend it. Each source file also starts with a
comment that explains its part in more detail; read those next.

## The game, as far as the mod is concerned

- Unity (Mono), fixed physics step of 60 Hz. The build strips `mscorlib`/`System`, so BepInEx,
  Harmony and MonoMod do not work. The mod uses no method patching at all.
- Game logic lives mostly in **PlayMaker FSMs**: menus, character select, fighters' input, hit
  detection, round flow, pause. The mod works by reading and changing those FSMs at runtime
  (replacing `FsmState.Actions`, removing transitions, `Fsm.SetState`, `SendEvent`).
- Input comes from **Rewired** through Rewired's PlayMaker actions.
- Fighters are **PuppetMaster** ragdolls; their pose is the transforms plus 15 muscle bodies.
- Match settings (characters, skins, stage, rules) are PlayMaker **global variables**.

## Loading

`winhttp.dll` (UnityDoorstop) runs `Doorstop.Entrypoint.Start()` in `HQOnline.dll` when Mono
starts (`Loader.cs`). It waits for the game's assemblies and the first scene, then creates the
`Plugin` GameObject. Logging (`Boot.Log`) goes to `<game>/HQOnline/hq-online.log` from a background
thread.

## Netcode model

**Host-authoritative mirror**, not lockstep or rollback:

- The **host** runs the real fight. P1 reads the host's own controller; P2 reads the friend's
  input as it arrives (`NetInput` → `InputSwap`).
- After every physics step the host sends a **snapshot** (`Msg.Snap`, unreliable): both fighters'
  inputs, root/puppet/target transforms and muscle bodies, about 680 bytes.
- The **guest** does not simulate the fight. It plays the snapshots back a little behind the
  newest one (an adaptive buffer of a fraction of a step to a few steps), interpolates between
  them, briefly extrapolates when one is late, and in `LateUpdate` places the pose for the exact
  render time ("render-time pose").
- Everything a hit causes (sounds, blood, deaths, flags, camera) comes from the hit detector FSMs.
  The host taps every state those FSMs enter and sends it (`Msg.FsmEnter`, reliable); the guest's
  copies have their transitions removed and are put into the same states (`FsmRemote`).
- Score counters are only ever changed by the host; the guest's FSM actions that add to them are
  removed and the host sends the values (`Msg.Score`).
- Round start: both games stall 1–2 s when a round loads. Each side freezes once its load has
  settled; the guest sends `Ready`, the host answers `Go`, and both start together.

The guest sees the fight about ping + 40 ms after the host.

**Lobby, seats and watchers.** The lobby holds up to `SteamLink.MaxMembers`. The host's game
always runs the fight; `Rotation.cs` decides who plays: two seats (P1, P2) and a waiting line,
the host being a member like the others. On the host the input of each seat's member goes to its
own feed (`NetInput.SeatFeed`), which InputSwap plugs into that fighter and cursor; the host's own
controller drives whichever seat the host has (mirrored as P2), or none. Snapshots carry both
seats' inputs and acks. A battle won with someone waiting: winner stays, the loser goes to the
end of the line, the head of the line takes that side, and the host's game goes back to the
character select (`Picker.DirectHost`); `Msg.Seats` tells everyone. `Peer` on the host is just
the first member; when it leaves the next member takes that place. Every member's game runs the
guest's mirror code (`Role` is `Guest`); `Watching` (no seat) makes its `Send` drop everything
that drives the fight (input, ready, pause, quit, pick, notes), and the host drops those from any
unseated member too. A member that joins late gets the current select screen or round sent to it
alone (`SendOnly`).

## Messages

Steam `SteamNetworkingMessages`, channel 0 unreliable, channel 1 reliable. All ids are in
`Msg` in `SteamLink.cs`. **Any change to a message's layout or meaning needs `Msg.Proto` raised**;
both sides compare it in the hello and refuse to play on a mismatch.

| Id | Name | Direction | Use |
|---|---|---|---|
| 1–4 | Ping, Pong, Hello, Bye | both | Round trip, version check and seat (play/watch), leaving |
| 5 | Input | guest → host | The guest's controller state |
| 6 | Setup | host → guest | Match globals; load the fight |
| 7 | FightLoad | host → guest | (Re)load the fight scene for a new round |
| 8 | MatchOver | host → guest | Back to the menu |
| 9 | Snap | host → guest | Inputs + poses, every physics step |
| 10–11 | FsmEnter, FsmFull | both | Hit detector FSM mirror; FsmFull on the character select: where both cursors are now (to the asker only) |
| 12 | Pick | guest → host | Character choice (separate-pick mode) |
| 13–15 | SelOpen, SelEnter, SelClose | host → guest | Shared character select |
| 16–18 | Pause, Quit, Note | both | Shared pause, leaving, on-screen notes |
| 19 | Lat | guest → host | The guest's measured input delay |
| 20 | Score | host → guest | Round, battle and score counters |
| 21–22 | Ready, Go | both | Start barrier |
| 23 | Seats | host → all | P1, P2, the waiting line and the spectators |
| 24 | Want | member → host | Move me to the spectators (1) or the players (0) |
| 25 | Kick | host → member | The host removed you: leave the lobby |
| 26 | Banner | host → all | A big line at the top of the screen (next fight, winner, skipped turn) |
| 27 | ReadyUp | member → host | A seated player is (not) ready to fight |
| 28 | ReadyState | host → all | Who of P1 / P2 is ready, whether Ready is on (bit 2), seconds left on the clock |
| 29 | Stats | host → all | Ping, loss and input delay of P1 and P2, once a second (unreliable) |

Every message is read with `Wire` (no unsafe code; every read is bounds-checked; over
`SteamLink.MaxMessage` is not read). What a host may change on the others (globals, stages,
characters) is on the allow-list in `Rules.cs`; `tests/fuzz` fuzzes both.

## Source files

| File | What it does |
|---|---|
| `Loader.cs` | Doorstop entry point, start-up, the log |
| `Plugin.cs` | The MonoBehaviour: update order, debug overlay (F11, keys.txt Overlay=), developer inspector (F8/F9/F10) |
| `SteamLink.cs` | Lobby, invites, sessions, sending and receiving, connection stats, removing a member (Kick) |
| `Wire.cs` | The byte reader/writer every message goes through |
| `Rules.cs` | Allow-list of what a host may change; parsers for globals, seats and player numbers |
| `NetInput.cs` | Guest: reads and sends its controller. Host: holds it as P2's feed. Input delay measurement |
| `InputSwap.cs` | Replaces the fighters' Rewired PlayMaker actions so a player can be fed from the network |
| `Match.cs` | Match setup, scene loads, snapshots, the guest's playback, start barrier, score sync |
| `FsmRemote.cs` | Mirrors FSM states from host to guest (hit detectors, select cursors) |
| `Select.cs` | One character select screen for both players |
| `SelectSound.cs` | Guest: plays a select cursor sound itself when the game's own source stays silent |
| `Rotation.cs` | Seats, waiting line, spectators, winner stays or host picks, skip turn, sides |
| `ReadyCheck.cs` | Lobby screen: P1 and P2 press Ready to start; 30 s, then the slow one makes way |
| `Picker.cs` | Older mode: each player picks on their own select screen |
| `PauseSync.cs` | One pause for both games |
| `MenuButton.cs` | The Online Versus button and the lobby screen (a panel laid over the game's main menu) |
| `NetStats.cs` | Ping, loss and input delay of the two seated players: the host collects and sends them |
| `Hud.cs` | FPS and both players' ping / loss / input delay in the fight, and the banner, in the game's font |
| `Overlay.cs` | Text of the debug overlay (F11) |
| `FramePerf.cs` | Frame timing and long-frame logging |
| `Keys.cs` | Optional own key bindings for online fights |

## Finding your way in the game

With `devkeys.txt` present in `<game>/HQOnline/`:

- **F8** writes a dump of the running scene (objects, PuppetMaster rigs, Rewired actions, every
  PlayMaker FSM with its states, actions and variables) to `<game>/HQOnline/out/`.
- **F9** starts/stops recording every PlayMaker state change and input change.
- **F10** drives P2 with a scripted input on one PC.

Most features started with a dump of the scene involved and a recording of doing the thing
offline. These outputs come from the game; keep them to yourself and out of the repository.

## Ideas

Things that would make online play better, roughly from small to large:

- Rematch / back to character select from the end of a match, for both players.
- Session score (wins per player) and player names on screen.
- Stage choice for the friend too: alternate, random, or loser picks.
- Character bans before the select (the select is one FSM state per character, so a pick can
  be blocked by removing its `toPick` transitions).
- Optional matching input delay for the host, so both players have the same delay.
- Saving snapshots to a file to watch matches back (the guest's playback code can replay them).
