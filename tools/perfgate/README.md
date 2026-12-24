# Perf regression gate

One command measures the game's CPU-side cost, headless, and its render counts in a window (the gpu session). A second compares the result with the stored baseline and exits 1 on a regression.

```sh
export MS2_DATA="<the KMS2_DEV client>/Data" MS2_NIFXML="$PWD/external/nifxml/nif.xml"
tools/perfgate/run.sh SCRATCH            # the merge gate's run: setup + 2 sessions
tools/perfgate/run.sh --full SCRATCH     # setup + 3 sessions, as the baseline runs use
dotnet run --project tools/PerfGate -- compare tools/perfgate/baseline.json SCRATCH/run.json
```

The inputs are the merge gate's, the same as every suite's: `MS2_DATA` is the KMS2_DEV client's `Data` folder (not a restored one, not the raw KR Live client), and `MS2_NIFXML` is the `external/nifxml` submodule's `nif.xml`. Other inputs give other counts: a restored Data folder and another nif.xml moved 13 metrics, for example worldmap's kept objects from 1,978 to 966. So each session records the inputs' fingerprint, and so does the baseline. The fingerprint covers the `nif.xml` and `Xml.m2d` hashes, plus one hash over the pack indexes (every `.m2h` under `Data`, by path and content, in C-locale order; links are followed, so a restored Data folder of links has one too). `run.sh` checks it against the baseline's before it builds anything and exits 2 within a second when they differ ("inputs differ, rebuild the baseline"); `compare` checks it again and exits 2 the same way. `PERFGATE_BASELINE` names the baseline `run.sh` checks against (default `tools/perfgate/baseline.json`); the runs a new baseline is built from set it empty, which skips the check.

The run measures the committed code alone. `run.sh` exits 2 when an `override.cfg` sits beside `game/project.godot` or the Godot binary (Godot loads it over the project settings: one with `rendering/pathtracing/enabled=true` made the first options open compile 10 more methods, 58 against a limit of 57, on code that measures 48), and it drops every `MS2_*` variable of the caller's environment except `MS2_DATA`, `MS2_NIFXML` and `MS2_PERF_GATE*`, printing the names it dropped.

`PERFGATE_ARGS` holds launch arguments for the setup and every session, for a comparison of two modes of one build (`PERFGATE_ARGS=--window-ui=classic` measures with the original windows) or for data with several languages (GMS2: `--language en`, else the setup waits at its language pick); a run for the baseline or the gate has none.

`SCRATCH` must be empty or must not exist. The run's temporary files go there too (`SCRATCH/tmp`, as `TMPDIR`). Run the gate in a heavy slot: it builds the game, then runs Godot four times (five with `--full`): setup, the headless sessions, and the gpu session on its own X display (`PERFGATE_GPU=0` skips that one). It only records times (`PERFGATE_TIMES=1` lists them against the baseline).

Exit codes, for `run.sh` and every `PerfGate` command:

| Code | Meaning |
|---|---|
| 0 | pass |
| 1 | a regression (`compare` only): a count metric past its limit, or missing from the run |
| 2 | a gate error: a bad or missing file, a session that failed or wrote no result, inputs that differ from the baseline's, or a baseline entry without a limit |

## What a run measures

`run.sh` does a fresh install (`setup.tscn` into `SCRATCH/xdg`). Then it runs three sessions of the offline field with the HUD (`hud.tscn` with `MS2_PERF_GATE`; `game/ui/HudScene.PerfGate.cs`). The first session is `install` (the first launch after setup). The next is `session` (a later launch); `--full` runs two of those. Each session runs with `--fixed-fps 60`, so it follows the same frame schedule whatever the frames' wall time:

- `field.<case>.*`: the field load, from process start to the first HUD frame. It covers wall time, bytes allocated on all threads, collections, engine objects and nodes, and JIT-compiled methods. `window_arts` is the number of native windows whose pictures were started by then (`NativeWindowArt.Start`): 0, they start after that frame. The session's log names what each art took on its worker.
- `idle.<case>.*`: 300 frames with no dialog open. `idle_3_open.<case>.*`: 300 frames with inventory, myinfo and skill open, and every frame the lookup a guide arrow at the open inventory makes (`FindGuideDialogOf(0x4e2d)` and its `Root`, one kept wrapper each). Each records:
  - bytes per frame on the main thread and on all threads, and collections;
  - the field effects' bytes per effect frame (`EffectInstance.Count`) and their µs per effect frame;
  - the median, 99th percentile (the 4th worst of 300) and worst frame time. A window's first frame is timed from the end of its start, so the harness's own census and full collections there are not in it (before, they were that frame's time and every window's worst: 13-20 ms in `idle`, 300-1000 ms in the live, move and remotes windows; the baseline's `frame_worst_ms` rows date from then).
- `idle_live.<case>.*` and `move.<case>.*`: the same 300 frames with the live HUD parts running: the nearest 4 field NPCs shown with HP bars and name tags, a damage number on an NPC every 20 frames and on the player every 45, a chat line every 30 frames from 4 fixed lines, and every frame the two lookups a guide arrow at the inventory makes (`FindGuideDialogOf(0x4e2d)`, `FindGuideDialog("InventoryDialog")`) with the inventory closed, as an arrow left up after the close asks them until the field changes (`GateChurn`). `move` also walks the player (`ScriptDriven`) round a fixed square, one side per 60 frames. Same records as the idle windows. The driver's own events (the walk, jump and cast records it enqueues) are allocated inside the window, so its bytes include them.
- `remotes_spawn.<case>.*` and `remotes.<case>.*`: other players on the offline field (`game/ui/HudScene.PerfGateRemotes.cs`), fed through a `RemoteLayer` the events a live field's connection gives it. `MS2_PERF_GATE_REMOTES` players (default 20) are added at points of the own player's walk in the move window, wearing its offline look; `remotes_spawn` records the spawn (its bytes, objects, nodes and the Godot wrappers it left registered from the add until every player is shown, at least 10 frames and at most 600, as the field load's; entering players are held while workers read their gear, so the window covers the dress too; `frames` says how long it took). The `remotes` window is then 300 frames in which each player sends a walk record every 6 frames along that walk, each at its own place on it, a jump every 300 frames and a normal attack cast every 120, each on its own frame offset. Same records as the idle windows. The walk replays points the own controller reached, so no record puts a player inside a wall. Sessions recorded before this window have neither entry, and `compare` notes them as not in the baseline until a baseline is built with them. The `remotes` entry's `cast_prefetch` block counts the first-cast prefetch of the players' casts (sequences and effect files queued, read, taken, late, bytes held and read on the workers, sets refused by the 32 MB cap, tab skills left out by the per-player count or the field's budget). `MS2_PERF_GATE_REMOTE_JOBS=1` (off by default, not for baselines) makes the players a crowded field's: every job in turn, both genders, each with its job's first-rank skill tab at the table's max levels. `MS2_PERF_GATE_REMOTE_WEAPON=<item id>` (off by default, not for baselines) gives the players that right-hand weapon instead of the offline look's (an idle-effect one, as the staff 15200152 with its particles), and in the `remotes` window each puts it off and on again every 150 frames on its own offset, through the put-off and put-on a live field's packets give: the equip churn of a crowded field (models, idle effects and kfm models made and freed). `MS2_PERF_GATE_TOUCH=1` (off by default, not for baselines) turns the on-screen touch controls on for every window; the result's `touch` says whether they were drawn when the idle window began. `MS2_PERF_GATE_TURN=1` (off by default, not for baselines) turns the camera once round the player in the `move` window, so the objects in front of it fade out and back. The windows after it then draw from another angle: their `gpu.*` counts do not compare with the baseline.
- `hover_first.<case>.*` and `hover.<case>.*`: item tooltips (`game/ui/HudScene.PerfGateHover.cs`). `hover_first` is the session's first one, measured as an open is. `hover` is 300 frames in which every third frame fills and shows the tooltip of the next of 24 pieces of gear, compared with a worn one, and takes the last away, as the wheel turned over a full bag does; each piece was shown once before it. The rows are absent from sessions recorded before them.
- `skill_raise.<case>.*` and `skill_rank.<case>.*`: the skill window in use (`game/ui/HudScene.PerfGateSkill.cs`), 300 frames each. In `skill_raise` a skill goes a level up or down again every 5 frames (6 skills in turn, two levels each way); in `skill_rank` the other job rank's tree is shown every 10 frames. Both make the calls the window's buttons make, after a round of the same calls that is not recorded. The rows are absent from sessions recorded before them.
- `char_tab.<case>.*` and `char_stats.<case>.*`: the character window in use (`game/ui/HudScene.PerfGateCharacter.cs`), 300 frames each. In `char_tab` the next of the first three tabs is picked every 10 frames; in `char_stats` a stat of the player changes every 10 frames and the window shows the new record. Both follow a round of the same calls that is not recorded. The rows are absent from sessions recorded before them.
- `buffs.<case>.*`: the own buffs of a fight (`game/ui/HudScene.PerfGateBuffs.cs`), 300 frames. 12 buffs run beside the quick bar with their numbers, and every 20 frames the oldest ends and another of 20 kinds comes, as the server's packets bring them, after a round of all 20 that is not recorded. The rows are absent from sessions recorded before them.
- `target.<case>.*`: the target bar of a fight (`game/ui/HudScene.PerfGateTarget.cs`), 300 frames. A boss with 6 effects is hit every 20 frames, so its fill moves in every frame, after 40 hits from full to nearly empty that are not recorded. The own buffs of the window before are gone. The rows are absent from sessions recorded before them.
- `killcast.<case>.*`: the kill counter and the cast bar of a fight (`game/ui/HudScene.PerfGateKillCast.cs`), 300 frames, the session's last window. A kill every 20 frames takes the combo from 12 to 27, past the step to the next grade, while a cast of each of the bar's three ways runs, one of them broken off half way, after 60 kills through every grade and eight casts that are not recorded. The target bar of the window before stays, and is not hit. The rows are absent from sessions recorded before them.
- GC wrappers, in every idle, live, move and open window: `wrappers` (Godot wrappers the DisposablesTracker holds at the window's end minus at its start: created, not disposed, not yet finalized), `finalized_godot` and `finalized_other` (what the window's closing full collection removes from the tracker: GodotObjects, and Variant disposers, StringNames, NodePaths, Arrays, Dictionaries), and per frame for the 300-frame windows. In the open windows these three are recorded in the JSON and not checked: they split the same garbage by when a collection happened to run (a worldmap first open showed `finalized_other` 10 in three runs and 207 in the fourth), so the gate checks `wrappers_kept` instead, `wrappers` minus both finalized counts: what the open left registered after a full collection (worldmap first open 2217 in every run, its repeats 1943/1949). A leak of Variant disposers or Dictionaries per call (a string key into a Godot Dictionary, a `Variant` made per read) shows here and not in bytes. `wrapper_types` in a window's JSON (not checked) names the types that grew. `MS2_PERF_GATE_ATTRIB=1` adds `attrib`, wrappers per C# node's process/physics call (a diagnostic; it adds nodes, so not for a baseline run). `gen0`/`gen1`/`gen2` are checked in every window, the live and move windows' included.
- `open.<dialog>.<install|session|repeat>.*`: covers inventory, myinfo, skill, quest, worldmap, shop and options. Each dialog gets its first open of the session (`install` or `session`), then 3 repeat opens. Each open records:
  - bytes, collections, JIT-compiled methods and time, from its toggle to the end of the third frame after it;
  - the engine objects and nodes it added;
  - `kept_objects`, the objects still alive 35 frames after its close.
- `opens.<install|session|repeat>.sum_ms`: every dialog's open time, summed per session.

Every window starts 15 frames after a full collection, and its object counts are read after one. So a window's collections come from its own allocation, its object counts are live objects, and finalizer frees from earlier garbage don't land in it. Two once-per-session costs are moved out of every window, and one clock is fixed to frames, in the gate session only:

- The HUD clock is fixed, so its once-a-minute redraw never lands in one.
- AS3 `getTimer` reads each movie's frame clock (1000/60 ms a frame), not real time. A dialog's close tween times itself by `getTimer`; on real time it ended after ~100-390 ms of wall time, which was anywhere from 1 to 34 frames depending on how fast frames ran, and when the 35 frames before `kept_objects` ran faster than the tween, the whole dialog was still alive and counted as kept (a quest repeat read 408 for 0, a shop open 1475 for 33). On the frame clock every close ends on the same frame each run. Each open's JSON has `close` (not checked): `frames`, the frame after the close at which the dialog's nodes were gone (-1 if not before the read), `wall_ms` for the same, `window_wall_ms` for the 35 frames, and `kept_nodes`.
- GodotSharp's wrapper tracker (`DisposablesTracker`, a `ConcurrentDictionary`) is grown past twice its size after the field load. Its one growth in a session rebuilds every entry, about 3.3 MB at the field's ~60,000 wrappers. Before this, that rebuild landed in one of the first 8 opens, whichever crossed the growth point. If the pre-grow fails (GodotSharp no longer has the tracker), the session quits without a result and `run.sh` exits 2.

`run.sh` also pins the gen0 budget (`DOTNET_GCgen0size=0x3000000`, 48 MB). The runtime otherwise derives it from the CPU's cache size, so the collection counts would depend on the machine. 48 MB is the runtime's default cap (`GCGen0MaxBudget`), the value a large-cache CPU gets anyway.

## What is checked

`compare` checks the **counts**: main-thread bytes, objects, nodes, kept objects, collections, and the methods the main thread JIT-compiled. It holds each at its worst value.

It records the following without checking them (`PERFGATE_TIMES=1` prints them against the baseline):

- **Times**: the machine's load moves them several times over.
- **JIT methods on every thread**: the tiering thread's recompiles land in a window or not. myinfo repeats saw 30 to 157.
- **Bytes on every thread** in an open or idle window: the install session's background cache build lands in whichever window it overlaps. Inventory's install-session first open saw 36 to 371 MB.
- **Collections in the install session's windows**, for the same reason: they are process-wide.

The field load keeps its all-thread bytes and collections checked. They are the only counts it has, and their spread is in the baseline.

## The gpu session (`gpu.*`)

After the headless sessions, `run.sh` runs one more session, `gpu`, in a 1280x720 window on an X display of its own: `Xvnc` on the first free display from `:600` to `:640`, never the desktop's, with no VNC network port (only an owner-only socket in the scratch folder). It renders with Vulkan (Forward+) at `--fixed-fps 60` with vsync off. So each frame's GPU work is measured, not the display's rate, and it follows the headless sessions' frame schedule. The session's result must name the GPU (`device`, for example `NVIDIA GeForce RTX 3060 (NVIDIA, DiscreteGpu) vulkan 1.4.357 forward_plus`) and load the same precompiled libraries, or `run.sh` exits 2. `PERFGATE_GPU=0` skips the session. `compare` then notes the `gpu.*` rows and does not check them. It does the same for a run whose device is not the baseline's (`gpu_device`): another GPU or driver draws and allocates differently. A run that differs from it only in the API version (`1.4.357` above, which moves with every driver update) is still checked, with a note, so a driver update does not turn the rows off.

Only the session's render rows are kept. Its CPU-side counts are not, because a windowed session's differ from the headless ones the other rows hold. The rows come from `game/scripts/RenderProbe.cs`, the same probe `MS2_FRAMEPROBE=1` prints in a normal run:

- `gpu.<idle|idle_3_open|idle_live|move|remotes|hover>.*`: the window's 300 frames.
- `gpu.open.<dialog>.*`: frames 10 to 49 of each dialog's first open (the open itself, and the measured time's 2-frame lag, are past by frame 10).

Each window records:

- `draw_calls`, `primitives`, `objects_drawn`: per frame, the window's worst. They are checked.
- `video_mem_mb`, `texture_mem_mb`, `buffer_mem_mb`: at the window's end. They are checked.
- `gpu_avg_ms`, `gpu_max_ms`: the GPU time of the viewport's frame. They are recorded only.
- `render_cpu_avg_ms`, `render_cpu_max_ms`: the render thread's CPU time for culling and draw submission. They are recorded only.

The baseline's 10 runs (one gpu session each, on an RTX 3060 shared with other jobs) gave the same count rows in every run: every draw call, primitive, object drawn and memory row is exact. The times move a lot. The GPU's own work is about 2.5 ms a frame when the GPU is free, and other jobs on the GPU add the rest. The rows below are from the 10 runs made after the opaque field meshes were split in compact groups (one MultiMesh per mesh before: 805 draw calls and 1,442,178 primitives in `idle`, 3.3-5.5 ms GPU); those runs shared the GPU with more jobs, so their worst times are higher. The times are recorded only. The `open.options` row (and the baseline's `open.options.*` and `gpu.open.options.*`) is from 3 `--full` runs made after the options dialog's own rows moved onto its side list; its draw calls, primitives and objects drawn were the same in all three (video memory was 307.6 MB in one).

| Window | Draw calls | Primitives | Objects drawn | Video / texture / buffer MB | GPU ms avg (worst frame) | Render CPU ms avg |
|---|---|---|---|---|---|---|
| `idle` | 828 | 1,111,870 | 2,443 | 318.9 / 195.7 / 52.8 | 2.7-12.2 (7.2-22.8) | 1.6-2.7 |
| `idle_3_open` | 1,446 | 1,126,245 | 4,953 | 419.3 / 286.9 / 58.6 | 3.1-14.0 (8.0-43.9) | 2.1-7.2 |
| `idle_live` | 906 | 1,112,918 | 3,052 | 409.3 / 279.3 / 56.2 | 2.6-11.6 (6.7-42.0) | 1.3-4.3 |
| `move` | 941 | 1,152,732 | 3,064 | 409.5 / 279.5 / 56.2 | 2.8-11.9 (7.5-26.0) | 1.3-2.7 |
| `remotes` | 1,434 | 1,269,120 | 3,817 | 415.9 / 280.3 / 61.7 | 2.8-13.3 (6.2-26.8) | 2.1-3.4 |
| `open.inventory` | 1,069 | 1,114,192 | 3,298 | 321.1 / 197.8 / 52.8 | 2.4-16.8 (2.6-22.0) | 1.8-4.0 |
| `open.myinfo` | 995 | 1,121,441 | 3,358 | 343.5 / 211.0 / 58.5 | 2.4-15.3 (2.6-23.1) | 1.5-2.7 |
| `open.skill` | 1,028 | 1,113,710 | 3,077 | 351.8 / 221.7 / 56.2 | 2.4-10.8 (2.5-20.5) | 1.9-2.8 |
| `open.quest` | 905 | 1,113,375 | 2,929 | 359.2 / 229.1 / 56.2 | 2.4-11.8 (2.6-20.9) | 1.6-2.3 |
| `open.worldmap` | 1,527 | 1,126,453 | 7,868 | 397.2 / 267.0 / 56.4 | 2.5-14.3 (2.7-25.7) | 2.6-4.3 |
| `open.shop` | 1,029 | 1,115,539 | 3,903 | 409.2 / 279.1 / 56.2 | 2.4-12.7 (2.9-22.5) | 1.2-2.9 |
| `open.options` | 995 | 1,115,958 | 3,378 | 311.6 / 197.2 / 56.3 | 3.3-3.5 (5.7-6.8) | 1.4-1.7 |

The gpu rows were added to the baseline from their own 10 runs (`PerfGate baseline-add tools/perfgate/baseline.json gpu. RUN...`). That command makes only the rows that start with the prefix, and keeps every other row and its limit as it is. The runs' inputs must be the baseline's. It records the prefix and the run count under `added`, and the runs' device as `gpu_device`.

## Limits (`PerfGate baseline`)

The baseline is built from several runs (`PerfGate baseline OUT RUN...`). A count's limit is the baseline max plus the spread the baseline runs showed plus a floor, so no limit is closer to the max than its floor. The floors are:

| Kind | Floor |
|---|---|
| bytes | 2% or 16 KB |
| bytes per frame (idle windows) | 5% or 8 KB |
| bytes per effect frame | 5% or 8 B |
| objects, nodes, the remotes spawn's wrappers | 3% or 16 |
| kept objects: first opens, and each dialog's first repeat (`open.<dialog>.repeat1.kept_objects`) | 3% or 64 |
| kept objects: the later repeats (`open.<dialog>.repeat.kept_objects`) | 3% or 16 |
| JIT methods (main thread) | 2% or 8 |
| collections | 2 |
| native windows whose pictures were started in the field load (`field.*.window_arts`) | 0 |
| wrappers and finalized per frame (300-frame windows) | 5% or 0.1 a frame |
| wrappers kept after a full collection per window (opens) | 5% or 16 |
| draw calls, objects drawn (`gpu.*`) | 1% or 8 |
| primitives (`gpu.*`) | 1% or 4,096 |
| video, texture and buffer memory (`gpu.*`) | 2% or 4 MB |

The idle windows' wrapper counts have one more rule. In an install session the idle window counts only a fraction of what a later session's does (0.2 to 4.4 wrappers a frame in the 10 baseline runs, all types in the same proportion, so the activity covers part of the window), and `PerfGate baseline` sets an install idle window's wrapper limits from the session case's worst plus the floor, not from the spread of that fraction. A leak of one wrapper a frame is over the limit in either case: the floor is 0.1 a frame, not a frame.

The noise behind the floors comes from the baseline's 10 runs (26 sessions) of the same tree on a loaded machine:

- **Main-thread bytes:** every dialog's first open stays within 0.4% of its median, and its repeats within 1.4%. No open was more than 300 KB above its dialog's median. The 3.3 MB tracker rebuild is the size of a regression the limits catch: the earlier runs, made before the pre-grow, fail on exactly that open. The idle windows' bytes per frame move the most, by up to 7% (idle with three dialogs open: 153 to 167 KB a frame).
- **Atlases the main thread read itself** (`open.<dialog>.<kind>.atlas_main_reads`, and `atlas_main_unnamed`: the ones no dialog had named to read ahead): counts, checked like the rest. A first open reads every atlas it names on a reader, so a read-ahead that stopped working shows as more main-thread reads and fails here. The main thread's own reads use one buffer set it holds itself (`AtlasCache` `MainSet`), so their bytes in `main_bytes` do not depend on whether a full collection had cleared the shared spares.
- **Tables parsed on first use** (`cache_parses`, in every window; the session's log names them): the limit is 0, whatever the baseline holds. The setup step, which `run.sh` runs first, writes every table of `CacheStore`; a window that parses one and writes its file means a table the setup does not build. `SetupBuildsEveryTableCensusTests` checks the same thing in the source. A session of `hud.tscn` with no setup before it (a new build on an old data folder) reads high in its first opens for that reason alone.
- **JIT methods (main thread):** repeats compile 4 to 16 methods per open. First opens move by up to 14 (inventory 169 to 183), and the field load by up to 44 of 10,070.
- **Objects and nodes:** first opens are the same in every run. Repeats stay within ±6.
- **Kept objects:** first opens and first repeats are exact in every run. The later repeats move by up to 8, except shop's (−14 to 45). Skill's first repeat keeps 830 objects: that is a field NPC's emoticon balloon, which a gate session times from a fixed seed (`NpcEmoticons`), so it falls in that window every run. With the tick-count seed it fell in a random window (options' repeats moved by up to 129). Leaks the size of worldmap's first open (1,978 kept) fail either way.
- **Collections:** most are exact. The checked ones move by up to 3, and the field load by up to 8.

Leave-one-out over those 10 runs (a baseline from 9, compare the 10th) passes 10 of 10. The tightest is one install session's three-dialog idle window: 167 KB a frame, 5.4 KB (3.2%) under the other nine's limit, two thirds of its 8 KB floor. With the floor inside the spread instead of on top of it, and the idle windows' floor at 2% or 1 KB, it passed 9 of 10. Build a baseline from 10 runs, not fewer.

**Runtime:** about 120 s for `run.sh` and about 170 to 190 s for `--full` (setup about 30 s, then about 45 s per session). The gpu session added 150 to 200 s in the baseline runs: it renders every frame in the window, and on the gate machine copying each frame to the `Xvnc` display is most of a frame's cost. So a plain run took 292 to 355 s. With the windows added since and other work on the machine the gpu session takes 230 to 570 s; it is stopped at 600 s. That excludes the build and any wait for a heavy slot.

## Changing the baseline

`tools/perfgate/baseline.json` changes only in a commit that carries a `Perf-baseline: <reason>` trailer, and the reviewer has to accept the reason. `tools/perfgate/check-trailer.sh RANGE` lists every commit in RANGE that touches the baseline, with its reason, and exits 1 if one has no reason. A merge whose baseline equals one of its parents' (it takes a baseline that already has its reason) is listed as such and needs no trailer; a merge that makes a new baseline does. It also checks the identity of every commit in RANGE: author and committer must both be `riyukuro <68317883+riyukuro@users.noreply.github.com>` (the merge gate and the push step refuse any other), and each offender is printed with both identities. Every commit of that identity must also carry a `Co-Authored-By` trailer that `git interpret-trailers --parse` finds: a trailer line glued under the prose, with no blank line before it, is prose to git and fails. Exit codes: 0 good, 1 a baseline commit lacks the reason, 2 missing or bad RANGE, 3 a commit has another identity, 4 a commit has no parsed `Co-Authored-By` trailer (3 wins over 4, 4 over 1). To make a new baseline, run the gate with `PERFGATE_BASELINE=` (empty) on the new tip several times (the current one has 10 runs; with fewer, the idle windows' spread is short) and build the baseline from those runs:

```sh
dotnet run --project tools/PerfGate -- baseline tools/perfgate/baseline.json R1/run.json R2/run.json R3/run.json
```

Use `--full` runs, or mix them with plain runs: either way every metric gets values from both cases.

## Census on a desktop (`census.sh`)

The gate measures on an `Xvnc` display, where copying each frame into the X server is most of the main thread's time. `tools/perfgate/census.sh` measures the same frame on a real display with a real present. It is not part of the gate. Run it by hand on a desktop, with nothing else running:

```sh
tools/perfgate/census.sh                 # make a release export in build/census/export, then run all six cases
tools/perfgate/census.sh -e EXPORT_DIR   # use an export of this commit or later
tools/perfgate/census.sh boss3 slime5    # only these cases
```

**It opens a 1280x720 game window on the desktop for about 7 to 8 minutes** (one run per case, about 70 s each). Keep the window visible. Other work on the GPU or CPU shows up in the numbers. It needs no server, network or database. Each case starts the export with `MS2_CENSUS=<case>`. The setup screen then goes to the offline field (`--field`) instead of the launcher, and `game/tests/GpuCensus.cs` spawns the case's NPCs, waits 900 frames, measures 1200 and quits. Sound is off and vsync is off. The game options come from a file the script writes. The player's own options are not touched.

- Export: `GODOT` names the editor (default `godot-mono`). If Godot's export templates are not installed, `GODOT_TEMPLATE=<template_release binary>` sets it as the Linux preset's custom template for the export, then puts the preset back.
- Data: `MS2_DATA` / `MS2_NIFXML`, else `game/local.cfg`, else the game's `settings.cfg` (`[paths]`).
- Display: the session's own. `CENSUS_DISPLAY_DRIVER=x11` or `wayland` picks Godot's display driver.

Cases:

| Case | Field | What |
|---|---|---|
| `tria_walk` | Tria | the player walks a fixed square |
| `tria_spot` | Tria | standing at a busy spot |
| `mobs42` | `02000290_bf` | 42 monsters in front of the player cycling their attacks, 4 skill effects on a loop |
| `boss3` | `02200001_dg` | three bosses (Black Bean, Blue Rook, Celine) cycling their attacks |
| `slime5` | `02000290_bf` | five slimes |
| `bf_empty` | `02000290_bf` | the field alone |
| `tria_crowd` | Tria | 20 other players walking circles round the player on the ground, each with a normal attack every 2 s (not in the default list) |

It writes `OUT_DIR/census.md` (default `build/census/<UTC time>/`), plus each case's log and a screenshot. It exits 1 when a case fails (no summary line in its log; the table leaves it out) and 2 when it cannot start. Ctrl-C stops the running case and the rest. The table has one row per case, as ms per frame:

- `frame`: the whole frame.
- `gpu`: the GPU's time on the frame (avg / worst 2 s window / worst frame).
- `render cpu`: the render thread's culling and submission.
- `span`: every node's process step (animation, scripts, UI).
- `main on-cpu`: the main thread's time on a core (`/proc/thread-self/schedstat`).
- `main user / kernel`, `all threads user / kernel`: the split from `/proc` (10 ms ticks, so short cases round). Kernel time is mostly the driver's present.

When `frame` is well above both `gpu` and `main on-cpu`, the main thread is waiting: on the present, or on the GPU.

Each window also prints a `census-glue` line: the main thread's managed bytes and the whole process's per frame, the GC's
pause time and collections. With a diagnostic GodotSharp (`tools/perfgate/glue-counters.patch`, applied to the engine's
`modules/mono` and built as GodotSharp.dll in place of the export's), the line also counts per frame the wrappers the SDK
tracks (GodotObjects and the others by type), their disposes and finalizer runs, and the end of the run prints the engine's
calls into C# by type and method (`census-glue-calls`). `MS2_CENSUS_SITES=1` adds the stacks that register the wrappers
(`census-glue-sites`); taking a stack per wrapper allocates, so measure bytes on a run without it.
