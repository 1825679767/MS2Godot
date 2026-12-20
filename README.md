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
The picture is redrawn after each merge.

## What works today

Checked by playing against a server (the evidence for each feature is in the feature list the picture is drawn from):

- **Account:** login, server list, character list, select and create; entering a field with a portal or a server move.
- **Field:** the field's models, lighting, shadows, water, sound and effects; other players and NPCs; walking, jumping,
  ladders, ropes and swimming, kept in step with the server.
- **Combat:** skills, hits and damage numbers, death and revival, loot drops, the skill book and job change.
- **Quests and NPCs:** NPC talk, quests, guides and tutorials, cutscenes and story movies.
- **Dungeons:** dungeon entry and matchmaking.
- **Items:** inventory, equipment, storage, item enhancement, boxes, pets and trade.
- **Social:** chat, group chat, party, guild, mail.
- **Interface:** the HUD, quick slots, minimap and world map, the Black Market, and an options dialog (sound,
  antialiasing, vsync, screen mode and resolution).

Several of these are partial: the picture marks them orange, and the feature list says what is open.

## Not yet

Features nobody has played through yet (dark or blue in the picture): the beauty shop, titles and insignia, friends and
community, clubs, mentoring, wedding and birthday cards, the Meso and Meret markets, the cash shop, Dark Stream, housing
and furnishing, item design, music and instruments, fishing, crafting and mastery, and minigames.

## Supported data and servers

MS2Godot reads a client you own. It does not ship game data.

| client data | server |
|---|---|
| KMS2 (Korean) | the [riyukuro/Maple2](https://github.com/riyukuro/Maple2) `kms2525` fork |
| GMS2 (global) | upstream Maple2 |

The client picks the protocol from the version in the server's hello: 2525 is KMS2, 12 is GMS2. Any other version is
refused. The client data and the server must match.

## Download

Test builds for Linux and Windows are on [Releases](https://github.com/riyukuro/MS2Godot/releases) as pre-releases
named `client-<commit>`. They need your own KMS2 or GMS2 game install. See [docs/client-builds.md](docs/client-builds.md).

## Build and run

You need:

- [Godot 4.8 .NET edition](https://godotengine.org/download/archive/4.8-stable/) (the ".NET" download, not the standard
  one; the game builds against its C# packages, `Godot.NET.Sdk` 4.8.0).
- The .NET SDK 10 (the game project) and .NET SDK 8 (the libraries and tests also target net8.0).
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

Stock Godot 4.8 runs the game with its default render thread model. Our patched 4.8 build (Releases, tag
`engine-4.8-stable-msN`) fixes the engine bugs in the separate render thread and runs the game on it: main-thread time per
frame drops from about 21-23 ms to 1-2.5 ms in our measurements. See [docs/render-thread.md](docs/render-thread.md).

On the first run the game shows a setup screen. Choose the client's `Data` folder (release builds bundle `nif.xml`, and
a recursive clone has it in `external/nifxml`; only a source checkout without the submodule asks for `nif.xml`). Paths
are kept in `user://settings.cfg`. More on this, on the window and on the options file:
[Settings and options](https://github.com/riyukuro/MS2Godot/wiki/Settings-and-Options).

The generated UI code is built on your machine at first use and is never committed; see [UI runtime](https://github.com/riyukuro/MS2Godot/wiki/UI-Runtime).

## Connecting to a server

The game opens on a launcher.

- **Servers:** add a server as `host:port`, then *Connect*. The login dialog follows; the id and password typed there are
  the live login. The list is kept in `user://servers.json`.
- **Single player:** an offline sandbox with a stub character list. No server is contacted.
- **Command line:** `--ip=<host> --port=<n>` together with `--ticket=<token>`, or with the environment variable
  `MS2_LIVE_ACCOUNT=user:password`, skips the launcher and connects. An address alone does nothing.
  - `-env:<type>` (or `env` under `[game]` in `settings.cfg`) picks the server type whose feature levels apply for
    the whole session, as in the original client; the server list's type does not change them. Live by default; Dev or Qa
    turn on the developer features too.

Details: [Launcher](https://github.com/riyukuro/MS2Godot/wiki/Launcher).

## Controls

| action | key (keyboard mode) | key (mouse mode) |
|---|---|---|
| move | arrow keys | `W` `A` `S` `D` |
| jump | `C` or `Alt` | `Space` or `Alt` |
| walk (hold) | `,` | `,` |
| interact / talk | `Space` | `F` |
| climb | up at a ladder or rope | up at a ladder or rope |

The input-mode button at the top of the HUD switches between the two key sets (the client's `DefaultKey.xml` and
`DefaultMouseControlKey.xml`); movement follows whatever the key table binds.

Click to move (`--mouse-move`) and gamepad are off by default. Turn the gamepad on with the gamepad option in the game
options; `--gamepad` is a test switch of development builds only. Skills, quick slots and dialogs use the keys the
client's own key table gives them. See [Movement](https://github.com/riyukuro/MS2Godot/wiki/Movement).

## Tests

```
dotnet test MS2Godot.sln -c Release
```

Tests that need game data skip without it. Point `MS2_DATA` at a `Data` folder (and `MS2_GMS2_DATA` at a GMS2 one) to run
them. CI (`.github/workflows/ci.yml`) builds on .NET 8 and 10 and runs the suites. More: [Testing](https://github.com/riyukuro/MS2Godot/wiki/Testing).

## Repo layout

| path | what |
|---|---|
| `src/Ms2.Formats` | m2d packs, NIF models and animation, tables, field entity sets |
| `src/Ms2.Swf`, `src/Ms2.Avm2`, `src/Ms2.UiGen` | the UI movie reader, the ActionScript runtime and the C# generator |
| `src/Ms2.Ui` | dialog controllers and the launch flow |
| `src/Ms2.Net` | packets and the KMS2 and GMS2 protocol profiles |
| `src/Ms2.Video` | USM movie and MPEG-1 decoding |
| `game/` | the Godot project: flow, field, player, UI drawing |
| `tests/` | NUnit suites |
| `tools/` | command line tools and checks |
| `docs/` | notes such as the debug endpoint |

## Wiki

Deeper subjects are on the [wiki](https://github.com/riyukuro/MS2Godot/wiki): [Launcher](https://github.com/riyukuro/MS2Godot/wiki/Launcher), [Settings and options](https://github.com/riyukuro/MS2Godot/wiki/Settings-and-Options),
[Testing](https://github.com/riyukuro/MS2Godot/wiki/Testing), [UI runtime](https://github.com/riyukuro/MS2Godot/wiki/UI-Runtime), [GfxLayout](https://github.com/riyukuro/MS2Godot/wiki/GfxLayout), [Field rendering](https://github.com/riyukuro/MS2Godot/wiki/Field-Rendering),
[Character look](https://github.com/riyukuro/MS2Godot/wiki/Character-Look), [Movement](https://github.com/riyukuro/MS2Godot/wiki/Movement), [Video](https://github.com/riyukuro/MS2Godot/wiki/Video), [Offline sandbox](https://github.com/riyukuro/MS2Godot/wiki/Offline-Sandbox).

## Reporting bugs

In the game press F12 (or type `/debuginfo` in the chat): the build, your data set, the map and your position, and the last log lines are copied to the clipboard, with passwords, tokens and the server address left out.
Paste the text into the issue next to your screenshot and a sentence on what went wrong.

## Licence

AGPL-3.0, see [LICENSE](LICENSE). The m2d archive reader is the NuGet package `Maple2.File.Parser.Tadeucci`
(GPL-3.0-or-later).

Third-party code in the source tree:
- `src/Ms2.Video/Mpeg1`: a C# port of the MPEG-1 video decoder of [pl_mpeg](https://github.com/phoboslab/pl_mpeg)
  by Dominic Szablewski (MIT). The files keep its licence header.

Third-party art in the game project:
- `game/ui/pad_prompts`: the Xbox Series, PlayStation Series, Nintendo Switch, Nintendo Switch 2 (ZL and ZR only), Steam Deck, Steam Controller and
  Generic (stick) button glyphs of Kenney Input Prompts 1.5A by Kenney ([www.kenney.nl](https://www.kenney.nl), CC0), for the game pad prompt
  styles. Only the glyphs the prompts draw are included. Its `License.txt` sits beside them.
