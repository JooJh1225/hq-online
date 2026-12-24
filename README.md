# HQ Online

Online versus for **Hellish Quart** with Steam friends or anyone in a public lobby. Both games run the fight with the game's
own rules screen, two-player character select, characters and stages.

> **Unofficial, free fan mod.** Hellish Quart and everything in it belong to **Kubold**. This
> project is not affiliated with, endorsed or supported by Kubold, contains no game files, and
> needs your own copy of the game. Please don't contact Kubold about this mod. Full notice:
> [NOTICE.md](NOTICE.md). Beta: expect rough edges.

[한국어 설명은 아래에 있습니다.](#한국어)

![The lobby screen (Online Versus)](docs/img/lobby-screen.jpg)

| | |
|---|---|
| Mod version | 0.14.0 (beta) — see [CHANGELOG](CHANGELOG.md) |
| Tested game version | Hellish Quart Early Access v.2026.11.23.1 |
| Platform | Windows, Steam version of the game |
| Players | 2 fighting, up to 6 more waiting and watching (winner stays, or the host picks) |

## Requirements

- Everyone owns Hellish Quart on Steam. Invites need **Steam friends**; public lobbies (Find
  Lobby) do not.
- Everyone installs the mod, in a version that plays together: everyone on **0.13.x**
  (network version 13; 0.12.x players need to update). Anyone else shows as *other version* in the lobby and can't play.
- The Steam overlay is enabled (invites are sent and accepted through it).

## Compared with Steam Remote Play / Parsec

Remote Play Together and Parsec stream a video of the host's screen to the friend. HQ Online
instead runs the game on both PCs and sends only inputs and the fight's state.

| | HQ Online | Remote Play Together / Parsec |
|---|---|---|
| What the friend sees | Their own game draws the fight at their resolution, frame rate and graphics settings | A compressed video of the host's screen |
| Picture quality | Sharp: nothing is compressed | Depends on bandwidth; fast motion can blur or break into blocks |
| Bandwidth (measured) | About 0.35 Mbps host → friend, under 0.1 Mbps back | Usually several to tens of Mbps |
| Host PC | No video to encode | Encodes video every frame while playing |
| Short packet loss | The friend's game fills short gaps, so the picture keeps moving | Stutter, frozen frames or artifacts |
| Controls | Each player uses their own key bindings from their own game | The friend plays the host's P2 controls |
| Friend's input delay | Ping + about 40 ms | Ping + video encode, decode and display time (similar, depends on setup) |
| Friend must own the game | **Yes**, and install the mod | **No** |
| Setup | Install the mod on both PCs | Built into Steam / install Parsec |
| After a game update | The mod may stop working until it is updated | Always works |

In short: HQ Online looks better and needs far less bandwidth. Input delay is about the same as a
good stream, not dramatically lower. Remote Play is still the easier choice when the friend does
not own the game.

## How it works

- **The host's game decides the fight.** The friend's game sends its input to the host and shows
  the host's fight (poses, hits, rounds, score) as it arrives, about ping + 40 ms later.
- **Everything goes through Steam:** a friends-only or public Steam lobby and Steam's relay network. No ports to
  open. With strangers (public lobbies, or anyone who is not your Steam friend) the connection
  always stays on the relay and no IP address is shared.
- **Direct with Friends** (lobby screen, on by default): in a friends-only lobby, games of Steam
  friends may connect directly (P2P) for a lower ping. A direct route exchanges the two friends'
  IP addresses. Turn it off to stay on the relay; making the lobby public switches everyone back
  to the relay. The match start waits a few seconds until the route has settled, so it does not
  switch mid-round. It can be switched at any time, also with friends already in the lobby:
  the connection is reopened in a few seconds (needs 0.12.3 or later on both sides).

## Install

1. Download `HQOnline-<version>.zip` from [Releases](../../releases).
2. In Steam: right-click Hellish Quart > Manage > Browse local files.
3. Close the game and unzip into that folder, next to `Hellish Quart.exe`.
4. Start the game. An **Online Versus** button appears under Remote Play in the main menu.

Some antivirus programs warn about `winhttp.dll`. It is the open-source
[UnityDoorstop](https://github.com/NeighTools/UnityDoorstop) loader that lets the game load the mod.

## Play

1. **Host:** **Online Versus** opens the lobby screen; press **Create Lobby** there.
2. **Host:** **Invite Friend** opens the Steam invite window; invite as many friends as you like
   (up to 8 in the lobby). Friends in the lobby can invite too.
3. **Friend:** accept the invite from the Steam notification or overlay (Shift+Tab), or
   right-click the host in the friends list > Join Game. The lobby screen opens and lists everyone:
   who plays (P1, P2), who waits, ping and version. **Back** (or Esc, or B on a pad) returns to
   the main menu without leaving the lobby; Online Lobby opens it again.
4. **P1 and P2:** both press **Ready**. When one is ready, the other has 30 seconds; after that
   they go to the spectators and the next in line takes the seat (with nobody waiting they keep
   it). Then the host's game opens the versus rules;
   after the host picks the weapon type, all games go to the two-player character select, where
   each player moves their own cursor.
5. Both pick, the host picks the stage, and all games load the fight.

Pausing in a player's game pauses everyone. When the host goes back to the main menu, everyone
goes back with it and the lobby stays open: P1 and P2 press Ready for the next one.
Leave Lobby (or closing the game) takes you out; the host leaving closes the lobby for everyone.

**Public lobbies.** Before or after creating the lobby, the host can switch **Lobby: Friends Only**
to **Lobby: Public** (the button then reads **Create Public Lobby**). Anyone with the same version then sees it under **Find Lobby** on their
lobby screen (host name, players, in match or not, estimated ping) and joins it by selecting it;
no invite or Steam friendship needed. The list refreshes every 15 s. Find Lobby also lists the
lobbies your Steam friends are in (marked "friend"), friends-only ones included. A lobby that is
in a match can be joined too: you watch the fight and get in line.

### Lobby: taking turns

The host can invite more friends (up to 8 in the lobby). Two play, everyone else waits in line
and **watches**: their game follows the character select and the fight, but their controller does
nothing. People can join at any time, even in the middle of a round.

When a battle is won and someone is waiting, the **winner stays**: the loser goes to the end of
the line, the next in line takes the loser's side, and after a few seconds all games go back to
the character select for the new pair. The host waits in line like everyone else; the host's
game still runs every fight, so the host has to stay in the lobby (if the host leaves, the lobby
closes for everyone). If a player leaves, the next in line takes the seat.

**Sides.** On the character select, the first of the two players to press any button plays on
the left (P1), as in the game's own versus mode. A big line at the top of every screen says who
fights next, who won and whose turn was skipped.

**Host controls** (lobby screen):

- **Turns: Winner Stays / Host Picks.** With Host Picks, after each battle everyone goes back to
  the lobby screen and the host chooses the next pair.
- **Select a name** to open that player's menu in the left column: **Make P1**, **Make P2**
  (between matches), **Move to Spectators / Players**, **Skip Turn** (someone waiting goes to the
  end of the line; a seated player gives the seat to the next in line), **Remove from Lobby**
  (select twice to confirm; that player cannot come back into this lobby) and **Back**.
- With developer keys (an empty `HQOnline/devkeys.txt`) the host also has **Add Test Player**:
  made-up members to try the lobby screen alone. They never press anything and cannot fight
  (they are never ready); Remove from Lobby or Leave Lobby drops them.
- **F5** in a fight or on the character select skips the turn of the seated player who has not
  pressed anything for the longest time, for players who went AFK (change it with `SkipTurn=` in
  `HQOnline/keys.txt`).

The lobby screen has two lists: **Players** (P1, P2 and the waiting line) and **Spectators**, who
only watch and never get a turn. Everyone joins Players; **Watch Instead** moves you to
Spectators and **Join Players** puts you back at the end of the line. The host can also select
any name to move that person to the other list (or use the other host controls above). Someone in P1 or P2 can move only between
matches, not during the character select or a fight. Ready shows once two players are seated.

The pair and the line are also shown in the debug overlay (F11).

### Keys

| Key | What it does |
|---|---|
| F5 | Host: skip the turn of the AFK player (fight or character select). `SkipTurn=` in `HQOnline/keys.txt` |
| F6 | Friend: flip the sidestep (up/down) direction if it feels reversed |
| F8 | The game's own key: see the fight from the other side. Your directions follow your own camera; the other player's stay as they are |
| F11 | Debug overlay (connection, input, recent log). Change it with `Overlay=` in `HQOnline/keys.txt`; it was F7 before 0.12.5, which clashed with the game's camera mode |
| Home | Friend: turn render-time pose smoothing off/on (on by default) |

The fight uses each player's own controls from Options > Rebind Controls.

### On-screen numbers

During an online fight the lower left corner shows P1's numbers and the lower right P2's, on every
screen in the lobby. They follow the seats when players take turns.

- **PING** — round trip between that player and the host through Steam, in ms.
- **LOSS** — packets lost between them, in %.
- **INPUT** — how much later that player's input shows on their own screen than it would offline.
- **HOST** — this player hosts: no connection in between.

The top right shows **FPS** (this game's frame rate) and how many are waiting; someone watching also
sees their own **PING** and **LOSS** there.

The text turns orange below 50 FPS, above 120 ms ping or at 3% loss.

## Troubleshooting

| Problem | What to do |
|---|---|
| No Online Versus button | The files are not next to `Hellish Quart.exe`, or another mod loader replaced `winhttp.dll`. Unzip again with the game closed. |
| *Version mismatch* or *other version* | Everyone installs a 0.13.x release (best: the latest). |
| The invite never arrives | Check that the Steam overlay is on for Hellish Quart and that you are Steam friends. The friend can also right-click the host > Join Game. |
| Antivirus removed `winhttp.dll` | Restore it or add an exception; without it the mod does not load. |
| Stutter or long delay | Press F11 and check ping and loss. A wired connection helps most. |
| The friend's game freezes after switching Direct with Friends | Fixed in 0.12.3: both players update. With an older version, switch it before creating the lobby. |

## Other mods

HQ Online loads through `winhttp.dll` (UnityDoorstop). It cannot be installed alongside another
mod or loader that uses its own `winhttp.dll` (for example BepInEx); one overwrites the other.

## Privacy

The two games exchange only what the fight needs: inputs, poses, hits, scene changes, pause
state and pings. Nothing is sent anywhere else and nothing is collected. A **public** lobby
shows anyone searching the host's Steam name, the mod version, whether a match is on, and a rough
network location (ping data to nearby Steam relay servers, not an IP address) used to estimate
ping. Friends-only lobbies are not listed. With Direct with Friends on, Steam friends in a
friends-only lobby can see each other's IP address (see How it works). The log file
(`HQOnline\hq-online.log`) contains both players' Steam names; keep that in mind before posting
it publicly.

## Security

Fair questions get asked about a mod that talks to other players' games, so here is how it works:

- **Loading.** No scripts and no injection into other programs. UnityDoorstop's open-source
  `winhttp.dll` sits next to the game exe; when the game loads it, it loads `HQOnline.dll` into
  the game's own Mono runtime (the same way BepInEx works).
- **Network.** Only through Steam (SteamNetworkingMessages). Sessions are accepted only from
  people in your lobby (or the friend or listed host you are joining); everything else is dropped.
  With people who are not your Steam friends, traffic stays on Valve's relay and no IP address is
  shared.
- **Reading messages.** A small hand-written binary reader (`Wire.cs`) with no unsafe code and no
  pointers. Every read is checked against the message length, messages over 64 KB are not read,
  strings and counts are limited, and a damaged message is dropped whole. There is no
  BinaryFormatter, JSON or object deserialization, reflection, `Assembly.Load`, process start or
  file write driven by network data.
- **What a host can change.** The host runs the fight, so other games follow it, but only within
  an allow-list (`Rules.cs`): a fixed list of match settings, character names of the form
  `Characters\Character<name>`, and stages from the game's own stage list. Anything else is
  refused and logged. A modified host could still spoil a match (for example by sending wrong
  poses), but cannot make your game load other scenes or change other settings.
- **Tests.** `tests/fuzz` fuzzes the message readers and the allow-list (GitHub Actions runs a
  million cases on every push).
- **Builds.** GitHub cannot build the DLL (it needs the game's own files), so releases are built
  on the maintainer's PC with a deterministic build. GitHub Actions adds the SHA-256 of every
  release file to the release notes; anyone with the game can rebuild and compare.
- **Honestly:** much of the code was written with AI help and it has had no independent security
  audit. The source is public; reports are welcome.

**Recommended settings:** use friends-only lobbies with people you don't know well (the default),
keep **Direct with Friends** for real friends only (it shares IP addresses between friends), and
only install releases from this repository.

## Known limitations

- The friend sees the fight about ping + 40 ms later than the host.
- Skins chosen on the select screen may show as default skins on the friend's screen.
- Pressing cancel on the select screen as the friend can send the host back to the main menu
  (the game's own two-player select behaves this way).
- Characters or swords may occasionally snap for a moment.
- In a lobby with more than two people, both players are about ping + 40 ms behind the host's
  game when the host is not playing (the host's game runs the fight).

## Uninstall

Delete `winhttp.dll`, `doorstop_config.ini`, `.doorstop_version` and the `HQOnline` folder from
the game folder.

## Reporting a problem

Open an issue with `HQOnline\hq-online.log` from the game folder attached (close the game first).
A screenshot with the F11 overlay on helps too.

## Building from source

Requirements: Windows, Hellish Quart installed, the .NET SDK (for its Roslyn compiler), Git Bash
and Python.

```
bash build.sh                        # compiles against the game's own DLLs; installs into the game folder if it is closed
python tools/pack-release.py 0.14.0  # needs loader/winhttp.dll, see loader/README.md; also writes SHA256SUMS
dotnet run -c Release --project tests/fuzz   # tests and fuzzing of the network message readers
```

Set `HQ_GAME` if the game is not in the default Steam folder. No game files are in this
repository; the build references the ones in your install. The build is deterministic: the same
source and game version give a byte-identical `HQOnline.dll`, so you can compare its SHA-256 with
the one in the release notes.

Developer keys (F8 scene dump, F9 recording, F10 P2 test input) are off by default. An empty
file named `devkeys.txt` in the game's `HQOnline` folder turns them on.

## Take it further

Forks, fixes and new features are very welcome; the hope is that someone makes this better.
[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) explains how it works and lists ideas,
[CONTRIBUTING.md](CONTRIBUTING.md) how to build and test.

## License and notices

- The mod's own code and documents: MIT, see [LICENSE](LICENSE).
- Hellish Quart is the property of Kubold. The MIT license gives no rights to the game. See
  [NOTICE.md](NOTICE.md), including the requests to anyone who forks or redistributes the mod.
- The release zip also contains UnityDoorstop (LGPL-2.1), see
  [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

---

## 한국어

Steam 친구나 공개 로비의 다른 사람과 **Hellish Quart** 온라인 대전을 하는 비공식 모드입니다. 게임 원래의 규칙 화면,
2인 캐릭터 선택, 캐릭터, 스테이지를 그대로 씁니다.

> **비공식 무료 팬 모드입니다.** Hellish Quart와 그 안의 모든 것은 **Kubold**의 것입니다. 이
> 프로젝트는 Kubold와 제휴하거나 승인받은 것이 아니며, 게임 파일을 포함하지 않고, 본인 소유의 게임이
> 있어야 합니다. 이 모드에 대해 Kubold에 문의하지 마세요. 전체 고지: [NOTICE.md](NOTICE.md).
> 베타 버전입니다.

| | |
|---|---|
| 모드 버전 | 0.14.0 (베타) — [변경 기록](CHANGELOG.md) |
| 시험한 게임 버전 | Hellish Quart Early Access v.2026.11.23.1 |
| 환경 | Windows, Steam판 |
| 인원 | 대전 2명 + 대기·관전 최대 6명 (이긴 사람이 남거나 방장이 지정) |

### 필요 조건

- 모두 Steam에서 게임을 갖고 있어야 합니다. 초대는 **Steam 친구**끼리만 되고, 공개 로비(Find Lobby)는
  친구가 아니어도 됩니다.
- 모두 서로 같이 할 수 있는 버전의 모드를 설치합니다. **0.13.x**끼리 됩니다(네트워크 버전 13, 0.12.x는 업데이트 필요).
  맞지 않는 사람은 로비에 *other version*으로 표시되고 대전할 수 없습니다.
- Steam 오버레이가 켜져 있어야 초대를 보내고 받을 수 있습니다.

### Steam Remote Play / Parsec과 비교

Remote Play Together와 Parsec은 방장 화면을 영상으로 친구에게 보냅니다. HQ Online은 두 PC에서
각자 게임을 돌리고 입력과 경기 상태만 주고받습니다.

| | HQ Online | Remote Play Together / Parsec |
|---|---|---|
| 친구가 보는 화면 | 친구 PC의 게임이 직접 그림 (자기 해상도, 프레임, 그래픽 설정) | 방장 화면을 압축한 영상 |
| 화질 | 압축이 없어 선명함 | 대역폭에 따라 빠른 움직임에서 뭉개지거나 깨짐 |
| 대역폭 (실측) | 방장 → 친구 약 0.35Mbps, 반대 0.1Mbps 미만 | 보통 수 Mbps ~ 수십 Mbps |
| 방장 PC 부담 | 영상 인코딩 없음 | 플레이 내내 영상 인코딩 |
| 짧은 패킷 손실 | 친구 게임이 빈 구간을 메워 화면이 계속 움직임 | 끊김, 멈춤, 깨짐 |
| 조작 설정 | 각자 자기 게임의 키 설정 사용 | 친구는 방장 PC의 P2 조작 설정 사용 |
| 친구 입력 지연 | 핑 + 약 40ms | 핑 + 영상 인코딩·디코딩·표시 시간 (설정에 따라 비슷) |
| 친구도 게임 필요 | **필요**, 모드도 설치 | **불필요** |
| 준비 | 두 PC에 모드 설치 | Steam 기본 기능 / Parsec 설치 |
| 게임 업데이트 후 | 모드 업데이트 전까지 안 될 수 있음 | 항상 됨 |

요약하면 HQ Online은 화질이 훨씬 좋고 대역폭이 아주 적게 듭니다. 입력 지연은 좋은 스트리밍과
비슷한 수준이며 크게 줄어드는 것은 아닙니다. 친구가 게임이 없다면 Remote Play가 더 간편합니다.

### 동작 방식

- **승패는 방장 게임이 정합니다.** 친구 게임은 입력을 방장에게 보내고 방장의 경기(자세, 타격,
  라운드, 점수)를 받아 그립니다. 친구 쪽은 핑 + 약 40ms 늦게 보입니다.
- **모든 통신은 Steam을 거칩니다**(친구 전용 또는 공개 Steam 로비, Steam 릴레이). 포트 열기가 필요 없습니다.
  모르는 사람(공개 로비나 Steam 친구가 아닌 사람)과는 항상 릴레이로만 연결되고 IP 주소가 공유되지 않습니다.
- **Direct with Friends**(로비 화면, 기본 켜짐): 친구 전용 로비에서 Steam 친구끼리는 핑을 줄이려고 직접
  연결(P2P)할 수 있습니다. 직접 연결은 두 친구의 IP 주소를 서로 주고받습니다. 끄면 릴레이만 씁니다.
  로비를 공개로 바꾸면 모두 릴레이로 돌아갑니다. 경기 시작은 연결 경로가 안정될 때까지 몇 초 기다려서
  라운드 도중에 경로가 바뀌지 않게 합니다. 친구가 이미 로비에 있을 때도 언제든 바꿀 수 있고, 몇 초 안에
  다시 연결됩니다(두 사람 모두 0.12.3 이상 필요).

### 설치

1. [Releases](../../releases)에서 `HQOnline-<버전>.zip`을 받습니다.
2. Steam 라이브러리에서 Hellish Quart 우클릭 > 관리 > 로컬 파일 보기
3. 게임을 끈 상태에서 그 폴더(`Hellish Quart.exe`가 있는 곳)에 압축을 풉니다.
4. 게임을 켜면 메인 메뉴 Remote Play 아래에 **Online Versus** 버튼이 생깁니다.

백신이 `winhttp.dll`을 경고할 수 있습니다. 모드를 불러오는 오픈소스 로더
[UnityDoorstop](https://github.com/NeighTools/UnityDoorstop)입니다.

### 대전

1. **방장:** **Online Versus**를 누르면 로비 화면이 열립니다. 거기서 **Create Lobby**를 누릅니다.
2. **방장:** **Invite Friend**를 누르면 Steam 초대 창이 열립니다. 원하는 만큼 초대합니다(로비 최대
   8명). 로비에 들어온 친구도 초대할 수 있습니다.
3. **친구:** Steam 알림이나 오버레이(Shift+Tab)에서 초대를 수락합니다. 친구 목록에서 방장을
   우클릭해 게임 참가를 눌러도 됩니다. 로비 화면이 열리고 들어온 사람, 대전(P1, P2)·대기 순서, 핑과
   버전이 보입니다. **Back**(또는 Esc, 패드 B)을 누르면 로비에 남은 채 메인 메뉴로 돌아가고, Online
   Lobby를 누르면 다시 열립니다.
4. **P1과 P2:** 둘 다 **Ready**를 누릅니다. 한 명이 Ready를 누르면 다른 한 명은 30초 안에 눌러야 하고,
   못 누르면 관전자로 내려가고 다음 사람이 올라옵니다(기다리는 사람이 없으면 자리 유지). 그러면 방장 게임에 대전 규칙 화면이 뜨고, 무기
   종류를 고르면 모든 게임이 2인 캐릭터 선택으로 넘어갑니다. 대전하는 두 사람이 각자 커서를
   움직입니다.
5. 둘 다 고르고 방장이 스테이지를 고르면 모든 게임이 같은 경기를 불러옵니다.

대전 중인 사람이 일시정지하면 모두 멈춥니다. 방장이 메인 메뉴로 돌아가면 모두 따라 돌아가고 로비는
그대로 남습니다. 다음 경기는 P1과 P2가 Ready를 눌러 시작합니다. Leave Lobby를 누르거나 게임을 끄면
로비에서 나가고, 방장이 나가면 모두의 로비가 닫힙니다.

**공개 로비.** 방장은 로비를 만들기 전이나 후에 **Lobby: Friends Only**를 **Lobby: Public**으로 바꿀 수
있습니다(이때 버튼은 **Create Public Lobby**로 바뀝니다). 그러면 같은 버전을 쓰는 사람 누구나 로비 화면의 **Find Lobby**에서 그 로비(방장 이름, 인원,
경기 중 여부, 예상 핑)를 보고 눌러서 들어올 수 있습니다. 초대나 Steam 친구 관계가 필요 없습니다.
목록은 15초마다 새로 고칩니다. Find Lobby에는 Steam 친구가 들어가 있는 로비도 나옵니다("friend" 표시,
친구 전용 로비 포함). 경기 중인 로비에도 들어갈 수 있고, 들어가면 경기를 관전하면서 줄을 섭니다.

### 로비: 돌아가며 하기

방장은 친구를 더 초대할 수 있습니다(로비 최대 8명). 두 명이 대전하고 나머지는 줄을 서서
**관전**합니다. 관전자 게임은 캐릭터 선택과 경기를 따라 보여 주지만 조작은 경기에 영향을 주지
않습니다. 라운드 도중에도 들어올 수 있습니다.

배틀이 끝났을 때 기다리는 사람이 있으면 **이긴 사람이 남습니다.** 진 사람은 줄 맨 뒤로 가고, 줄
맨 앞 사람이 진 사람 자리에 앉으며, 몇 초 뒤 모든 게임이 새 대전 상대로 캐릭터 선택에 돌아갑니다.
방장도 다른 사람처럼 줄을 섭니다. 다만 모든 경기는 방장 게임에서 계산되므로 방장은 로비에 남아
있어야 합니다(방장이 나가면 모두의 로비가 닫힙니다). 대전 중인 사람이 나가면 줄 맨 앞 사람이 그
자리에 앉습니다.

로비 화면에는 **Players**(대전: P1, P2와 대기 줄)와 **Spectators**(관전: 구경만 하고 차례가 오지
않음) 두 목록이 있습니다. 들어오면 모두 Players에 섭니다. **Watch Instead**를 누르면 관전으로,
**Join Players**를 누르면 다시 대기 줄 맨 뒤로 갑니다. 방장은 이름을 눌러 그 사람을 다른 목록으로
옮길 수도 있습니다. P1이나 P2에 앉은 사람은 경기와 경기 사이에만 옮길 수 있습니다(캐릭터 선택이나
경기 중에는 안 됨). Ready는 두 명이 자리에 앉으면 나타납니다.

**좌우 진영.** 캐릭터 선택 화면에서 두 선수 중 먼저 아무 버튼이나 누른 사람이 왼쪽(P1)이 됩니다.
게임 자체 대전 모드와 같습니다. 다음 대전, 승자, 건너뛴 차례는 모든 화면 위 가운데에 크게 표시됩니다.

**방장 기능**(로비 화면):

- **Turns: Winner Stays / Host Picks.** Host Picks로 두면 배틀이 끝날 때마다 모두 로비 화면으로 돌아가고
  방장이 다음 대전을 고릅니다.
- **이름을 누르면** 왼쪽 줄이 그 사람 메뉴로 바뀝니다. **Make P1**, **Make P2**(경기와 경기 사이),
  **Move to Spectators / Players**, **Skip Turn**(기다리는 사람은 줄 맨 뒤로, 앉아 있는 사람은 다음
  사람에게 자리를 넘김), **Remove from Lobby**(두 번 눌러 확인, 그 로비에는 다시 못 들어옴), **Back**.
- 개발자 키(빈 `HQOnline/devkeys.txt` 파일)가 있으면 방장에게 **Add Test Player**가 보입니다. 혼자서
  로비 화면을 시험해 볼 수 있는 가짜 참가자예요. 아무것도 누르지 않고 대전은 못 합니다(Ready를
  누르지 않음). Remove from Lobby나 Leave Lobby로 없앱니다.
- 경기나 캐릭터 선택 중 **F5**를 누르면 가장 오래 아무것도 누르지 않은 선수(AFK)의 차례를 건너뜁니다
  (`HQOnline/keys.txt`의 `SkipTurn=`으로 변경).

대전 상대와 줄은 디버그 화면(F11)에서도 볼 수 있습니다.

### 키

| 키 | 기능 |
|---|---|
| F5 | 방장: AFK 선수 차례 건너뛰기(경기·캐릭터 선택 중). `HQOnline/keys.txt`의 `SkipTurn=` |
| F6 | 친구: 옆걸음(위/아래) 방향이 반대로 느껴질 때 뒤집기 |
| F8 | 게임 자체 키: 반대편에서 보기. 내 입력 방향은 내 카메라에 맞춰지고 상대 입력은 그대로입니다 |
| F11 | 디버그 화면(연결 상태, 입력, 최근 기록). `HQOnline/keys.txt`의 `Overlay=`로 바꿀 수 있습니다. 0.12.5 전에는 F7이었는데 게임의 카메라 모드 키와 겹쳤습니다 |
| Home | 친구: 렌더 직전 자세 반영 끄기/켜기 (기본 켜짐) |

조작은 각자 게임의 Options > Rebind Controls 설정을 그대로 씁니다.

### 화면 표시

온라인 대전 중 왼쪽 아래에 P1, 오른쪽 아래에 P2의 수치가 로비의 모든 화면에 표시됩니다. 선수가 교대되면 함께 바뀝니다.

- **PING**: 그 선수와 방장 사이의 Steam 왕복 시간(ms)
- **LOSS**: 둘 사이에서 잃어버린 패킷 비율(%)
- **INPUT**: 그 선수의 입력이 오프라인보다 얼마나 늦게 본인 화면에 반영되는지
- **HOST**: 방장인 선수(중간 연결 없음)

오른쪽 위에는 **FPS**(내 게임의 프레임)와 대기 인원이 표시되고, 관전 중이면 내 **PING**과 **LOSS**도 표시됩니다.

FPS 50 미만, 핑 120ms 초과, 손실 3% 이상이면 주황색으로 바뀝니다.

### 문제 해결

| 증상 | 해결 |
|---|---|
| Online Versus 버튼이 없음 | 파일이 `Hellish Quart.exe` 옆에 없거나 다른 모드 로더가 `winhttp.dll`을 덮어썼습니다. 게임을 끄고 다시 압축을 풉니다. |
| *Version mismatch* 또는 *other version* | 모두 0.13.x 릴리스를 설치합니다(가능하면 최신). |
| 초대가 안 옴 | 게임의 Steam 오버레이가 켜져 있는지, Steam 친구인지 확인합니다. 친구 목록에서 방장 우클릭 > 게임 참가도 됩니다. |
| 백신이 `winhttp.dll`을 지움 | 복원하거나 예외로 등록합니다. 없으면 모드가 불러와지지 않습니다. |
| 끊김, 큰 지연 | F11로 핑과 손실을 확인합니다. 유선 연결이 가장 효과적입니다. |
| Direct with Friends를 바꾼 뒤 친구 게임이 멈춤 | 0.12.3에서 고쳤습니다. 두 사람 모두 업데이트합니다. 이전 버전이면 로비를 만들기 전에 바꿔 두세요. |

### 다른 모드와 같이 쓰기

HQ Online은 `winhttp.dll`(UnityDoorstop)로 불러옵니다. 자체 `winhttp.dll`을 쓰는 다른 모드나
로더(예: BepInEx)와는 같이 설치할 수 없습니다. 한쪽이 다른 쪽을 덮어씁니다.

### 개인정보

두 게임은 경기에 필요한 것(입력, 자세, 타격, 씬 전환, 일시정지, 핑)만 주고받습니다. 다른 곳으로
보내거나 수집하는 정보는 없습니다. **공개** 로비는 검색하는 누구에게나 방장의 Steam 이름, 모드 버전,
경기 중 여부, 예상 핑 계산용 대략적인 위치(가까운 Steam 중계 서버까지의 핑 정보, IP 주소 아님)를
보여 줍니다. 친구 전용 로비는 목록에 나오지 않습니다. Direct with Friends가 켜져
있으면 친구 전용 로비의 Steam 친구끼리는 서로의 IP 주소를 알 수 있습니다(동작 방식 참고). 로그 파일(`HQOnline\hq-online.log`)에는 두 사람의 Steam 이름이
들어가니 공개된 곳에 올릴 때 참고하세요.

### 보안

- **불러오기:** 스크립트나 다른 프로그램 주입은 없습니다. 오픈소스 UnityDoorstop의 `winhttp.dll`이
  게임 exe 옆에 있고, 게임이 그것을 불러올 때 `HQOnline.dll`을 게임의 Mono 런타임에 함께 불러옵니다
  (BepInEx와 같은 방식).
- **네트워크:** Steam(SteamNetworkingMessages)만 씁니다. 로비 멤버(또는 참가하려는 친구·목록의 방장)의
  세션만 받고 나머지는 버립니다. Steam 친구가 아닌 사람과는 Valve 릴레이만 써서 IP가 공유되지 않습니다.
- **메시지 읽기:** 직접 만든 작은 바이너리 리더(`Wire.cs`)이고 unsafe 코드나 포인터가 없습니다. 모든 읽기가
  메시지 길이 안인지 검사하고, 64KB가 넘는 메시지는 읽지 않으며, 문자열과 개수에 상한이 있고, 손상된
  메시지는 통째로 버립니다. BinaryFormatter, JSON·객체 역직렬화, 리플렉션, `Assembly.Load`, 프로세스
  실행, 네트워크 데이터에 따른 파일 쓰기는 없습니다.
- **방장이 바꿀 수 있는 것:** 경기는 방장 게임이 돌리므로 다른 게임은 방장을 따르지만, 허용 목록
  (`Rules.cs`) 안에서만입니다. 정해진 경기 설정, `Characters\Character<이름>` 형태의 캐릭터, 게임 자체
  스테이지 목록의 스테이지만 받고 나머지는 거부하고 로그에 남깁니다. 변조된 방장이 경기를 망칠 수는
  있지만(잘못된 자세를 보내는 등) 다른 씬을 불러오게 하거나 다른 설정을 바꿀 수는 없습니다.
- **테스트:** `tests/fuzz`가 메시지 리더와 허용 목록을 퍼징합니다(GitHub Actions가 푸시마다 100만 건).
- **빌드:** DLL은 게임 파일이 있어야 빌드되므로 GitHub에서는 빌드할 수 없고, 관리자 PC에서 결정적
  빌드로 만듭니다. GitHub Actions가 릴리스 파일마다 SHA-256을 릴리스 노트에 추가하고, 게임이 있는
  사람은 직접 빌드해서 비교할 수 있습니다.
- **솔직히:** 코드의 상당 부분은 AI 도움으로 작성됐고 독립적인 보안 감사는 받지 않았습니다. 소스는
  공개돼 있으니 문제를 찾으면 알려 주세요.

**권장 설정:** 잘 모르는 사람과는 친구 전용 로비(기본값)를 쓰고, **Direct with Friends**는 진짜 친구와만
쓰세요(친구끼리 IP가 공유됩니다). 릴리스는 이 저장소에서만 받으세요.

### 알려진 한계

- 친구 쪽은 방장보다 핑 + 약 40ms 늦게 보입니다.
- 선택 화면에서 고른 스킨이 친구 화면에는 기본 스킨으로 보일 수 있습니다.
- 선택 화면에서 친구가 취소 키를 누르면 방장 게임이 메인 메뉴로 나갈 수 있습니다(게임의 2인 선택 화면 동작 그대로).
- 캐릭터나 칼이 가끔 순간적으로 튈 수 있습니다.
- 세 명 이상 로비에서 방장이 대전하지 않을 때는 두 선수 모두 방장 게임보다 핑 + 약 40 ms 늦게
  봅니다(경기는 방장 게임에서 계산됩니다).

### 지우기 / 문제 신고

`winhttp.dll`, `doorstop_config.ini`, `.doorstop_version`, `HQOnline` 폴더를 지우면 원래 게임으로
돌아갑니다. 문제가 생기면 게임을 끈 뒤 `HQOnline\hq-online.log`를 첨부해 이슈를 올려 주세요.

### 가져가서 발전시켜 주세요

포크, 수정, 새 기능 모두 환영합니다. 누구든 이 모드를 더 좋게 만들어 주길 바랍니다.
동작 원리와 아이디어 목록은 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), 빌드와 테스트 방법은
[CONTRIBUTING.md](CONTRIBUTING.md)에 있습니다.

### 라이선스와 고지

- 모드 자체의 코드와 문서: MIT ([LICENSE](LICENSE))
- Hellish Quart는 Kubold의 것이며, MIT 라이선스는 게임에 대해 어떤 권리도 주지 않습니다.
  포크하거나 다시 배포하는 분께 드리는 부탁을 포함한 전체 내용은 [NOTICE.md](NOTICE.md)에 있습니다.
- 릴리스 zip에 들어 있는 UnityDoorstop(LGPL-2.1): [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)
