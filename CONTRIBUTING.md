# Contributing

**Forks, fixes and new features are very welcome.** The goal is for HQ Online to get better, no
matter who does it. If you build something better on top of it, go ahead: fork it, rename it,
take it further. A link back is appreciated but not required.

Start with [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), then the comment at the top of each source file.

## Ground rules

- **No game files.** No assets, game DLLs, decompiled game code, or dumps/recordings made with
  the developer keys. Pull requests that contain any of these cannot be accepted.
- Keep [NOTICE.md](NOTICE.md) and keep the project free and non-commercial (see the requests at
  the end of that file).
- Your contribution is published under the [MIT license](LICENSE).

## Building

See "Building from source" in the [README](README.md). `build.sh` compiles against the DLLs of
your own game install and copies the result into the game folder when the game is closed.

## Testing

Online changes need two PCs and two Steam accounts that are friends and both own the game.

- Put an empty `devkeys.txt` in `<game>/HQOnline/` for the F8/F9/F10 developer keys.
- Both sides write `<game>/HQOnline/hq-online.log`. In a fight, `[stats]` lines every 5 s give
  snapshot rate, input delay and Steam's connection stats; `[perf]` lines show frame timing.
  Compare the host's and the guest's logs by timestamp.
- F7 shows the same information on screen.

## Changing the protocol

Raise `Msg.Proto` in `SteamLink.cs` whenever a message changes layout or meaning, or a new one is
added that the other side must understand. Mismatched versions refuse to play together.

## Versions

`Boot.Version` in `Loader.cs`. Bug fixes raise the third number (0.11.1), features the second
(0.12.0). Add an entry to [CHANGELOG.md](CHANGELOG.md).

## Style

- Comments explain why something is done and what in the game it depends on (which FSM, which
  state, which test showed it). The game is undocumented; these notes are the documentation.
- Log what happened in plain words; logs from testers are the main debugging tool.
- Fail safe: an exception in the mod should stop the online feature, not the game (`SafeRun`).
