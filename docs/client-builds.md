# Client test builds

Test builds of the client for Linux and Windows are GitHub pre-releases named `client-<short commit>`. They are made
by `.github/workflows/client.yml`. Releases are never marked Latest: the engine release (`engine/release.txt`) keeps
the Latest mark. Only the newest 5 are kept.

Each release holds one archive per platform and `SHA256SUMS.txt`:

- `MS2Godot-<commit>-linux-x86_64.tar.xz`
- `MS2Godot-<commit>-windows-x86_64.zip`

The archives hold no game files. You need your own KMS2, GMS2 or CMS2 (Chinese) client: on the first run the setup screen asks for
its `Data` folder and saves it in `settings.cfg` in the game's user folder
(`~/.local/share/godot/app_userdata/MS2Godot` on Linux, `%APPDATA%\Godot\app_userdata\MS2Godot` on Windows). niftools
`nif.xml` is bundled in the `nifxml/` folder beside the executable. The environment variables `MS2_DATA` and
`MS2_NIFXML` override them.

Windows release builds read and write `servers.json` beside `MS2Godot.exe`. Keep the client in a writable folder.
To upgrade an existing installation, copy the old `servers.json` from the game's user folder if the new folder has none.
The editor and other platforms still use the game's user folder. Before sharing a list, check for machine-specific
game folders and replace loopback addresses with a login server reachable by the recipients.

A saved server can have its own game files, for servers of another game version: choose the folder in the server's **Game Files**
row (Add or Edit in the server list). Connecting to it starts the client again with that folder, for this run only, and goes on to the
login of that server; `settings.cfg` keeps the common folder. The first run with a folder prepares it like a first start, later ones do
not. `user://uigen` keeps what was made for the folder of every saved server, also while its disk is away; what was made for a folder
no server uses any more goes 14 days after its last use. Player options, keys and window places are the same for all folders, the
language is kept for each game version. The folder is stored in `servers.json` (`files`); an older client keeps the value and uses the
common folder. A start from the command line that connects to a saved server (`--ip=` and `--port=` with a ticket) uses that server's folder too. A Flatpak cannot start itself again: it offers to close, and the next start within ten minutes goes on to the server.

After that, setup prepares the graphics once (12-17 s, about 33 s with path tracing on) behind a black screen that
shows the time so far: it draws the start field so the GPU's pipelines are in the engine's cache before play. It runs
again only for a new GPU or driver, a build with another engine or with changed shaders, or a multisampling or path
tracing setting it has not run for. A new build that changes no shader keeps the last run. What it ran for is in
`pipeline-warmup.txt` in the same folder; delete the file to run it again.

The builds run on the Satori GC ([satori-gc.md](satori-gc.md)). The GC is chosen when a build is made. There is no
switch to the stock GC at run time, and no stock-GC build is published. Build from source with `MS2_GC=stock` to
get one.

## After a crash

A run that ends without a clean quit is reported at the next start: a box says so, and its **Log Folder** button opens
the folder with `last-crash.log` (`logs/` in the user folder above). That file is the log of the run that crashed, without
what is private in it (below). At its end the next start adds what the system knows of the end:

- **End** and **Signal**: the kind of end, such as an unhandled C# exception, a stack overflow, a crash in native code,
  a lost graphics device, or memory that ran out. "Not known" means that nothing on the system recorded a crash.
- The **last words** of the .NET runtime or the C library. They go to standard error only, so an export sends its
  standard error to `logs/runtime-<process id>.log` while it runs, unless a terminal or a file already gets it. A pipe
  does not count: to see the output of an export, start it in a terminal, or send it to a file (`2> out.txt`), not
  through `| tee`. A clean quit removes the file, and past 4 MB it is emptied: the engine's warnings in it are in the log
  too. The game's browser and file manager windows do not get it.
- The **engine's record** of a crash in native code: the registers and the stack of the thread that crashed, as
  addresses (`engine/crash-names.py` turns them into names, `docs/render-thread.md`, bug 13). The engine writes it to
  `logs/crash-<process id>.txt`, and the next start moves it here. Engines before patch 0051 write none.
- On Linux, the crashed thread's stack from systemd's crash record (`coredumpctl`) and the kernel's lines on this
  crash or on the graphics driver. On Windows, the same from the event log. The record of a crash is written some
  seconds after it, so a start right after the crash looks again after 8 seconds; the file is there from the first moment.
- The commit, the engine, the system, the GPU and its driver of the start that wrote the section. The crashed
  run's own are near the top of its log, in the line `build <commit>, engine ...`.

Nothing is sent anywhere: to report a crash, attach `last-crash.log` yourself. The whole file is filtered first
(`CrashLogText`): your user name, the computer's name, your own characters' names and the server's address become a mark
such as `<user>`, a path keeps its last name only, and a line that names a password, a ticket or a token is left out. The
added part takes only lines of a known form, so it holds no command line and nothing of other programs. Chat and the names
of other players are not filtered: look through the log before you attach it. The other files in the folder are not
filtered. Of a log of over 5 MB, the first and the last part are kept.

A run that the system ends while it still draws did not crash: on Linux the end of the session, a closed terminal or
Ctrl+C removes the run's mark. A run that hung for 5 seconds before that is reported. On Windows the game is not told
about the end of the session, so a game left open at the shutdown is reported at the next start.

On Android a run in the background is not reported: Android may end it at any time. A run that Android ended while the game
was still loading (closed from the list of apps, stopped in the settings, updated, or its window made anew for a new theme)
can leave its mark, so the next start asks the system how that run ended and reports only what was not planned. The log
has the answer: `crash report: Android ended run <process id> for reason <n>, status <n>` (the reasons of Android's
`ApplicationExitInfo`). Before Android 11 the system does not tell, and such a run is reported.

## The What's new window

`docs/whats-new.txt` holds what players read after an update. It is built into the client (`Ms2.Ui.dll`), so nothing is fetched. The
first start after an update shows the versions the player has not seen; the options (Backup & Support, "What's new") show all
of them. A new install shows nothing by itself. The newest version seen is `[client] news_seen` in `settings.cfg`.

Before a build is published, list what has come in since the file was last changed, the same commits the release notes list:

```
git log --first-parent --format=%s "$(git log -1 --format=%H -- docs/whats-new.txt)..HEAD"
```

Write the ones a player notices as short notes under a new version at the top of the file, in English and Korean. The form is
described in the file; `python3 -c "print(ascii('...'))"` gives the Korean letters in the form it wants. `WhatsNewTests` fails when
a line does not fit the form. Take old versions out at the end of the file when it gets long.

## When builds are made

- By hand: Actions > Client > Run workflow. `publish` is off by default. The archives then stay workflow artifacts
  (`client-linux`, `client-windows`, 14 days) and nothing goes public. With `publish` on, a run from `main`
  publishes, but only when CI passed on a push of the same commit (`tools/release/ci-passed.sh`). If CI failed or had
  not finished, the release job fails and nothing is published; after CI passed on that commit, "Re-run failed jobs"
  publishes the archives already made.
- After CI passes on a push to `main`, only while the repository variable `CLIENT_AUTO_PUBLISH` is `true`
  (Settings > Secrets and variables > Actions > Variables): the workflow then exports both platforms, checks them and
  publishes the release. The variable is not set at first, so a CI run starts no build; set it once the hand-made
  builds have been checked, and delete it (or set any other value) to stop the automatic releases. Pull requests and
  forks never start a build.

One build runs at a time. A newer push replaces an older one that is still waiting; a running build finishes.

## How a build is made

1. `engine/fetch.sh <dir> <linux|windows>` downloads the editor and the release template from the engine release and
   checks them against the hashes in `engine/release.txt`. The engine is never rebuilt here.
2. `engine/satori/fetch.sh` gets the Satori files, with the same rules as `ci.yml`. If a file differs from its pin,
   the job fails. If the release cannot be downloaded, the job warns and builds with the stock GC; the README in
   the archive and the release notes then say so.
3. `tools/release/export.sh <platform> <engine dir> <out dir>` imports the project and exports the release build.
   If the import fails it stops there with the end of the import log: the export would go through without the files that
   were not imported.
   Each platform exports on its own system. The export ships the ReadyToRun compiler of the machine that exports
   (`crossgen2/`), and the game uses it to compile the per-install UI code. A Windows build exported on Linux would
   ship the Linux compiler and could not run that step. The machine code of `MS2Godot.dll`, `GodotSharp.dll` and
   the `Ms2.*` libraries is one composite image, `MS2Godot.r2r.dll` (`Ms2AppComposite` in `game/MS2Godot.csproj`):
   compiled apart, the game's methods that read fields of its large node classes are rejected at load and compiled
   by the JIT, and the framework generics the libraries use (such as `Dictionary<int, long>`) are compiled by the
   JIT at their first call.
4. `tools/release/package.py <platform> <export dir> <dist dir> <short commit>` makes the archive. It adds
   `LICENSE.txt`, `THIRD-PARTY-NOTICES.txt`, `README.txt`, `nifxml/` (niftools `nif.xml` and its GPL-3.0 `LICENSE`),
   `denoiser-setup/`, and on Linux `webview/` when built. `README.txt` names the web pages setup script only when
   `webview/` is in the archive.
5. `tools/release/package-check.py` checks the export folder and the archive (below). If the check fails, nothing
   is published.
6. `tools/release/publish.sh <dist dir>` creates the pre-release and writes the notes, which list the commits since
   the previous client pre-release. It puts the Latest mark back on the engine release if GitHub moved it, and
   deletes client pre-releases older than the newest 5, with their tags. It never changes `engine-*` or `satori-*`
   releases. With `DRY_RUN=1` it writes the notes and prints the `gh` commands that would change anything.

The same steps run locally on Linux:

```
engine/fetch.sh ../engine linux
engine/satori/fetch.sh ../satori linux-x64
MS2_SATORI_DIR=../satori tools/release/export.sh linux ../engine ../export
python3 tools/release/package.py linux ../export ../dist "$(git rev-parse --short=9 HEAD)"
python3 tools/release/package-check.py --platform linux --repo . ../export
python3 tools/release/package-check.py --platform linux --package --repo . ../dist/MS2Godot-*
```

## The package check

`tools/release/package-check.py` takes an export folder, a `.zip` or a tar archive. It fails on anything that is not
on its allow-list, so a new kind of file fails the check until someone has looked at it and added it. It also fails
on anything that comes from the game data:

- by extension: `.m2d`, `.m2h`, textures, models, UI movies, videos, fonts, game scripts and tables
- by name: `Xml.*`, `Resource.*`, the generated UI code (`Ms2.UiCode*`, `*.ms2gen.cs`, `generated/` folders)
- by content: files that start like an m2d pack, a NIF model, a DDS texture, a UI movie, a video, a font or an XML
  file, whatever their name

It reads the file list of `MS2Godot.pck` too. With `--repo .`, every entry outside `.godot/` must be a file tracked
in `game/`. Script entries must not be generated code. Programs and libraries must have the right format for the
platform (PE or ELF). With `--package`, the licence files must be there.

A file that is missing fails the check too (`<file>: missing`): the program, the pack, our assemblies and their
composite image, the per-install UI code compiler with the two libraries it loads, and every file that
`MS2Godot.deps.json` names. With `--repo .`, the pack must hold every entry that the predicted pack (below) has. The
commit checked out must be the one the build was made from.

`python3 tools/release/package-check.py --platform linux --predict --repo .` needs no engine and no export. It works out
from the files tracked in `game/` which entries the release export puts in `MS2Godot.pck` (the preset's include and
exclude filters; `.remap` and exported scenes and resources; each imported file's `.import` and imported texture, named
by the md5 of its `res://` path; scripts and shaders as they are; the files the project settings name) and checks that
list against the same pack allow-list and game-file rules. It takes about a second, so CI and the local gate run it on
every push. It cannot see what only a real export decides: the folder name under `.godot/exported/`, the
importers' default settings for a file with no committed `.import`, and anything the C# build adds. Its entry list was
compared with a real export's: 1186 entries each, no difference.

To ship a new kind of file, add it to the allow-list in `package-check.py`, with a test in
`tools/release/test_package_check.py`, in the same commit. CI runs those tests.
