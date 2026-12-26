# <img src="game/icon.svg" alt="" width="32" height="32" align="absmiddle"> MS2Godot

A MapleStory 2 client written in Godot 4 (C#). The parity target is the restored original client. It plays online
against a Maple2-based server: you log in, pick or create a character, and play in the field.

The project ships no game data. You bring your own MapleStory 2 client; MS2Godot reads its `.m2d` packs at
run time.

## Progress

![MS2Godot progress by feature](assets/features.png)

The picture is MS2Godot's progress by feature: the client's player-facing features (character creation, combat, the
inventory, quests, party, housing and so on), grouped by area. Each tile is one feature, and its area is the feature's
share of the client's code. Every UI movie the client loads and every opcode it sends and receives belongs to exactly
one feature.

- *Playable* (green): checked by playing it against a server, or by a scripted live run, with the MS2Godot commit,
  test or screenshot that shows it.
- *Working, partial* (orange): the same kind of evidence, with parts still open or missing.
- *Started* (blue): no such run yet, but MS2Godot has a UI movie, an opcode or a cited client source file of the
  feature.
- *Not started* (dark): none of those.

Under each name: the feature's UI movies done of all, the received and sent opcodes MS2Godot handles of all, and the
client source files MS2Godot follows. A movie is done when MS2Godot's code answers every callback it raises; a
received opcode is done when MS2Godot dispatches on it, a sent one when MS2Godot sends it; a source file is followed
when MS2Godot's code cites one of its functions. The headline counts playable features and their share of the
client's code. The session and the UI framework are infrastructure, not features, and are left out of the counts.
The picture is redrawn from time to time; its footer names the commit it was drawn from.

## What works today

All 60 features in the picture are playable: each was checked against a server, and the feature list the picture is
drawn from names the evidence.

- **Start:** login and the server list, the character list, character creation.
- **Field:** entering fields by portal or server move; walking, jumping, ladders, ropes and swimming in step with the server;
  other players and NPCs; the minimap and world map; taxis, boats and teleport scrolls; mounts; objects, breakables and
  interactions; field scripts and timers.
- **Combat:** skills, hits and damage, death and revival, loot, the skill book and job change.
- **Character:** stats, level, exp and prestige; inventory, equipment and storage; item enhancement; boxes, gacha and
  treasure maps; the beauty shop and fitting; pets; emotes and stickers; titles and insignia.
- **NPCs and quests:** NPC talk, quests, achievements and fame, guides and tutorials, cutscenes and story movies.
- **Social:** chat and group chat, party, friends, guild, clubs, mentoring, mail, profile pictures and reports, wedding
  and birthday cards.
- **Economy:** trade, NPC shops, the Black Market, the Meso and Meret markets, the cash shop.
- **HUD and system:** the HUD, quick slots and currencies, the system menu and options, notices and banners.
- **Dungeons and PvP:** dungeons and matchmaking, PvP and arenas, Dark Stream.
- **Housing and design:** housing and furnishing, item design, music and instruments, the Design Lab.
- **Life skills and events:** fishing, mastery and crafting, events and attendance, minigames.

Playable does not mean every detail matches the original client. Bugs and gaps that are still open are on
[Issues](https://github.com/riyukuro/MS2Godot/issues).

## Supported data and servers

MS2Godot reads a client you own. It does not ship game data.

| client data | server |
|---|---|
| KMS2 (Korean) | the [riyukuro/Maple2](https://github.com/riyukuro/Maple2) `kms2525` fork |
| GMS2 (global) | upstream Maple2 |
| CMS2 (Chinese) | the same servers as KMS2: the texts are Chinese, the server speaks the Korean protocol |

No server with the Chinese version's own protocol is supported. More: [Chinese client files](https://github.com/riyukuro/MS2Godot/wiki/Chinese-Client-Files).

The client picks the protocol from the version in the server's hello: 2525 is KMS2, 12 is GMS2. Any other version is
refused. The client data and the server must match. Other Maple2-based servers that speak one of these protocols work
the same way.

The client and the KMS2 fork can agree on features the original client never had. Two are in use: the channel load
(quiet, normal, busy) in the channel lists, and the HTTPS ticket login below. A server that does not offer them gets
exactly the original client's packets. See [docs/server-extensions.md](docs/server-extensions.md).

## Download

Test builds for Linux and Windows are on [Releases](https://github.com/riyukuro/MS2Godot/releases) as pre-releases
named `client-<commit>`; the newest 5 are kept. They need your own KMS2, GMS2 or CMS2 game install. The builds run on the
patched engine and on the Satori garbage collector ([docs/satori-gc.md](docs/satori-gc.md)). See
[docs/client-builds.md](docs/client-builds.md).

Two optional parts are set up on your own machine, never shipped: NVIDIA DLSS Ray Reconstruction for the path tracer
([docs/dlss-ray-reconstruction.md](docs/dlss-ray-reconstruction.md)), and on Linux the in-game web pages
(`engine/webhost/setup-webview.sh`). Without them, the Ray Reconstruction choices do not show and web pages open in
your browser.

## Build and run

You need:

- [Godot 4.8 .NET edition](https://godotengine.org/download/archive/4.8-stable/) (the ".NET" download, not the standard
  one; the game builds against its C# packages, `Godot.NET.Sdk` 4.8.0).
- The .NET SDK 10 (the game project) and .NET SDK 8 (the libraries and tests target net8.0).
- Your own MapleStory 2 client: the `Data` folder that holds `Xml.m2d` and `Resource/Model/*.m2d`.
- niftools `nif.xml` ([nifxml](https://github.com/niftools/nifxml), GPL-3.0). It is a git submodule at `external/nifxml`.
  Without it, the first-run screen can download the same pinned commit.

```
git clone --recurse-submodules https://github.com/riyukuro/MS2Godot
cd MS2Godot/game
dotnet build
godot-mono --path . --import --headless     # first run only: creates .godot/
godot-mono --path .
```

`godot-mono` is the name of the Godot .NET binary on some distributions; use whatever your install calls it, or open
`game/project.godot` in the editor and press Play.

Stock Godot 4.8 runs the game, with rendering on the main thread. Our patched 4.8 build (Releases, the newest tag
`engine-4.8-stable-msN`, made from `engine/patches`) fixes the engine bugs in the separate render thread and runs the
game on it: the main thread is then busy for about 1 to 2.5 ms a frame instead of the whole frame
([docs/render-thread.md](docs/render-thread.md)). It also adds the NVIDIA path tracer and headphone spatial audio
([docs/headphone-spatial-audio.md](docs/headphone-spatial-audio.md)). On stock Godot these options are locked.

On the first run the game shows a setup screen. Choose the client's `Data` folder (release builds bundle `nif.xml`, and
a recursive clone has it in `external/nifxml`; only a source checkout without the submodule asks for `nif.xml`). Paths
are kept in `user://settings.cfg`. More on this, on the window and on the options file:
[Settings and options](https://github.com/riyukuro/MS2Godot/wiki/Settings-and-Options).

The generated UI code is built on your machine at first use and is never committed; see [UI runtime](https://github.com/riyukuro/MS2Godot/wiki/UI-Runtime).

## Connecting to a server

The game opens on a launcher.

- **Servers:** *Add* a server as `host:port`, choose it, then *Connect*. The list shows whether each server answers, how
  fast, and which version it runs. The login dialog follows; the id and password typed there are the live login. The list
  is kept in `user://servers.json`. A server of another game version can have its own game files (*Edit*, *Game Files*).
- **HTTPS ticket login:** when the server offers it, the password goes to the server's https address, and only a one-use
  ticket goes into the game connection. A server that does not offer it gets the original password login. The KMS2 fork
  offers it only when its operator sets a ticket address.
- **Single player:** an offline sandbox with a stub character list. No server is contacted.
- **Command line:** `--ip=<host> --port=<n>` together with `--ticket=<token>`, or with the environment variable
  `MS2_LIVE_ACCOUNT=user:password`, skips the launcher and connects. An address alone does nothing.
  - `-env:<type>` (or `env` under `[game]` in `settings.cfg`) picks the server type whose feature levels apply for
    the whole session, as in the original client; the server list's type does not change them. Live by default; Dev or Qa
    turn on the developer features too.

Details: [Launcher](https://github.com/riyukuro/MS2Godot/wiki/Launcher).

## Options

The options dialog has the original client's pages: camera, interface, battle, community,
graphics, sound, key bindings, the game pad and language. MS2Godot adds its own rows to them and an Accessibility page.
Among them: frame limits, FSR 1 upscaling, view distance, HDR output, UI scale and sharp UI at screen resolution,
ray traced shadows and ambient occlusion, path tracing (NVIDIA RTX), the audio output device and volume mix, camera
and pad tuning, chat timestamps and chat log, tab-out alerts, a trade summary, streamer mode, Discord Rich Presence,
text-to-speech, a screen reader, colour-blind modes and settings export and import.
See [Settings and options](https://github.com/riyukuro/MS2Godot/wiki/Settings-and-Options).

## Controls

| action | key (keyboard mode) | key (mouse mode) |
|---|---|---|
| move | arrow keys | `W` `A` `S` `D` |
| jump | `C` or `Alt` | `Space` or `Alt` |
| walk (hold) | `,` | `,` |
| interact / talk | `Space` | `F` |
| climb | up at a ladder or rope | up at a ladder or rope |

The input-mode button at the top of the HUD switches between the two key sets (the client's `DefaultKey.xml` and
`DefaultMouseControlKey.xml`). Skills, quick slots and dialogs use the keys the client's own key table gives them. Keys
are rebound on the key binding pages, which also take the mouse's middle and side buttons and, as our addition,
Ctrl, Shift or Alt with the wheel. The key table is saved on the server.

The game pad is off by default, as in the original client; turn it on on the game pad page of the options. It has a
radial menu and button prompts for several pad styles, and the D-pad moves a mark through the windows
([docs/gamepad.md](docs/gamepad.md)). Through Steam Input any controller Steam knows works:
[Steam Input](https://github.com/riyukuro/MS2Godot/wiki/Steam-Input). See also [Movement](https://github.com/riyukuro/MS2Godot/wiki/Movement).

On a touch device a stick and skill buttons show on the screen; they can be tried at a desktop too:
[docs/touch-controls.md](docs/touch-controls.md).

## Tests

```
dotnet test MS2Godot.sln -c Release
```

Tests that need game data skip without it. Point `MS2_DATA` at a `Data` folder (and `MS2_GMS2_DATA` at a GMS2 one, `MS2_CMS2_DATA` at a CMS2 one) to run
them. CI (`.github/workflows/ci.yml`) builds on .NET 8 and 10 and runs the suites. More: [Testing](https://github.com/riyukuro/MS2Godot/wiki/Testing).

## Repo layout

| path | what |
|---|---|
| `src/Ms2.Formats` | m2d packs, NIF models and animation, tables, field entity sets |
| `src/Ms2.Swf`, `src/Ms2.Avm2`, `src/Ms2.UiGen` | the UI movie reader, the ActionScript runtime and the C# generator |
| `src/Ms2.Ui` | dialog controllers and the launch flow |
| `src/Ms2.Net` | packets and the KMS2 and GMS2 protocol profiles |
| `src/Ms2.Quest` | quest conditions, quest marks and field missions |
| `src/Ms2.Audio` | sound banks, music and sound decoding |
| `src/Ms2.Video` | USM movie and MPEG-1 decoding |
| `src/Ms2.Navigation`, `src/DotRecast.Recast` | the field navigation mesh of the debug view (F9) |
| `src/Ms2.Devtools` | the in-game debug endpoint |
| `game/` | the Godot project: flow, field, player, UI drawing |
| `engine/` | the patched engine build, the denoiser plugin, the web page host, the Satori GC pins |
| `tests/` | NUnit suites |
| `tools/` | command line tools and checks |
| `docs/` | notes such as the debug endpoint and the server extensions |

## Wiki

Deeper subjects are on the [wiki](https://github.com/riyukuro/MS2Godot/wiki): [Launcher](https://github.com/riyukuro/MS2Godot/wiki/Launcher), [Settings and options](https://github.com/riyukuro/MS2Godot/wiki/Settings-and-Options),
[Steam Input](https://github.com/riyukuro/MS2Godot/wiki/Steam-Input), [House layout files](https://github.com/riyukuro/MS2Godot/wiki/House-Layout-Files), [Testing](https://github.com/riyukuro/MS2Godot/wiki/Testing),
[UI runtime](https://github.com/riyukuro/MS2Godot/wiki/UI-Runtime), [GfxLayout](https://github.com/riyukuro/MS2Godot/wiki/GfxLayout), [Field rendering](https://github.com/riyukuro/MS2Godot/wiki/Field-Rendering),
[Character look](https://github.com/riyukuro/MS2Godot/wiki/Character-Look), [Movement](https://github.com/riyukuro/MS2Godot/wiki/Movement), [Video](https://github.com/riyukuro/MS2Godot/wiki/Video), [Offline sandbox](https://github.com/riyukuro/MS2Godot/wiki/Offline-Sandbox).

## Reporting bugs

In the game press F12, type `/debuginfo` in the chat, or use *Copy info for a bug report* in the options: the build,
your data set, the map and your position, and the last log lines are copied to the clipboard, with passwords, tokens and
the server address left out. Paste the text into the issue next to your screenshot and a sentence on what went wrong.

## Licence

AGPL-3.0, see [LICENSE](LICENSE). The m2d archive reader is the NuGet package `Maple2.File.Parser.Tadeucci`
(GPL-3.0-or-later).

Third-party code in the source tree:
- `src/Ms2.Video/Mpeg1`: a C# port of the MPEG-1 video decoder of [pl_mpeg](https://github.com/phoboslab/pl_mpeg)
  by Dominic Szablewski (MIT). The files keep its licence header.
- `src/DotRecast.Recast`: Recast from [DotRecast](https://github.com/ikpil/DotRecast) 2024.2.3 (zlib). Its
  `LICENSE.txt` sits beside it.

Third-party art in the game project:
- `game/ui/pad_prompts`: the Xbox Series, PlayStation Series, Nintendo Switch, Nintendo Switch 2 (ZL and ZR only), Steam Deck and Steam Controller
  button glyphs of Kenney Input Prompts 1.5A by Kenney ([www.kenney.nl](https://www.kenney.nl), CC0), for the game pad prompt
  styles. Only the glyphs the prompts draw are included. Its `License.txt` sits beside them.
