# Character animation in the engine

A page for whoever works on how characters are animated: which route a body takes, how the engine plays the client's keyframe
files itself, what each costs, and what is left to do.

## The routes

* **Engine.** Npcs, bosses and pets: the engine reads the kf files and poses the bodies ([below](#the-engines-own-route)).
  Nothing is baked or stored. `[render] native_npc_poses=false` (`MS2_NATIVE_POSES=0`) turns it off.

* **Skeleton.** The kf is sampled at 30 frames a second into a Godot `Animation`, an `AnimationPlayer` poses a `Skeleton3D`,
  the renderer skins the mesh. Every body costs its tracks and bones on the main thread and one skinning dispatch per mesh.
  Taken by a model with nothing to skin, by a billboard part of any model, by players, mounts and props, and by everyone in an engine build without
  the module or on OpenGL (the log says so at the first field).
* **Bake.** All frames of all clips of a model are sampled once into a texture (`AnimBake`); the vertex shader reads the two
  frames around the clock (`ms2_bake_skin`). A playing body costs nothing but its instance values. Other players use
  it for their common actions (`RemoteBakes`, two bodies at setup); any other clip puts them back on the skeleton. Npcs had it
  too: about 2,290 models took minutes at setup and 338 MB on disk, a model without its file was baked at first sight, and 29
  models were refused (22 with a billboard part on a bone, 7 with nothing to skin). A start removes those files.

## What they cost

One desktop PC, 1920x1080, the bodies in view and in the sun's shadow map, idle with an attack every 90 frames
(`tests/pose_cost.tscn`, players `tests/pose_cost_players.tscn`). Milliseconds of CPU a frame and thread; the PC was busy with
other work, so read them against each other, not as absolute numbers.

| crowd | main, skeleton | main, bake | render, skeleton | render, bake | GPU, skeleton | GPU, bake | draws |
|---|---|---|---|---|---|---|---|
| 30 npcs | 1.39 | 0.66 | 1.71 | 1.39 | 0.53 | 0.53 | 31 / 31 |
| 100 npcs | 2.63 | 1.62 | 2.19 | 1.98 | 0.68 | 0.68 | 105 / 102 |
| 300 npcs | 6.99 | 2.63 | 4.48 | 2.49 | 0.96 | 0.97 | 315 / 303 |
| 10 Black Beans | 1.09 | 0.52 | 1.93 | 1.40 | - | - | 80 / 24 |
| 10 players | 2.79 | 1.55 | 4.60 | 2.10 | 1.70 | 0.66 | 147 / 155 |
| 30 players | 5.41 | 3.68 | 9.08 | 4.92 | 2.99 | 1.36 | 446 / 446 |
| 60 players | 11.15 | 8.67 | 19.79 | 13.88 | 5.56 | 4.46 | 1093 / 1103 |

In the players' rows 25 of 30 and 45 of 60 were on the bake, the rest on their skeletons.

First sight of a model (20 models, each alone): with the bake its body starts on the skeleton and is on the bake after about
half a second, with or without a bake file; without one a worker also bakes for 70 to 310 ms.

## The engine's own route

The engine module `ms2_pose` reads a kf's bytes and keeps its keys as the file has them (linear, quadratic, tension/bias,
Euler and the compressed B-splines), so nothing is sampled ahead and nothing is stored between starts. Each frame it takes a
copy of the visible bodies' states, evaluates their poses on the engine's worker threads while the main thread goes on, and
the render thread uploads them as one texture. That texture has the bake's layout with one row a body, so the bake's shader,
meshes and materials draw it unchanged.

* **States are shared memory.** A body's state (clip, phase, rate, loop, fade) is 144 bytes the game writes when something
  changes; a body that goes on playing costs no call into the engine.
* **Bones on demand.** An effect, a name tag or a hit test asks for a bone at the clock and gets the pose that is drawn, on
  the calling thread, with no wait for the renderer.
* **No limit from the bake.** Fades blend the bones' own poses as the client does, not the finished skinning; a model with a
  billboard part draws that part on the skeleton and the rest here.

* **A damaged file is no model, never a crash.** Both modules check every length, count and offset a file gives before it is used: a
  clip or mesh that does not hold together is refused with one line in the log, a key beyond what a float holds makes its bone a
  point, and a body with no clip that can be read stands in its rest pose (`tests/native_fault_check.tscn`).

Checked against the C# reader for every npc clip of two data sets (30,618 and 30,221 clips, 111 million channel samples):
none refused, none different; largest error 0.002 units in position (at 738 units), 3.6e-6 in rotation, 9.4e-7 in scale. A
clip is read in about 80 microseconds (C#: 320), a pose of all its bones takes about 5.

### Its cost

The three routes in turn, five rounds, medians; milliseconds of CPU a frame and thread, 1920x1080, drawn without being shown. The PC
was full (a load of 100 to 145 on 16 threads), so again: against each other.

| crowd | main: skeleton / bake / engine | render: skeleton / bake / engine | pose tasks | draws |
|---|---|---|---|---|
| 30 npcs | 0.69 / 0.29 / 0.43 | 0.50 / 0.37 / 0.52 | 0.10 | 31 / 31 / 31 |
| 100 npcs | 1.89 / 0.77 / 0.80 | 1.04 / 0.58 / 0.65 | 0.23 | 105 / 102 / 102 |
| 300 npcs | 6.72 / 2.15 / 1.99 | 3.31 / 1.03 / 1.18 | 0.65 | 315 / 303 / 303 |
| 10 Black Beans | 0.56 / 0.14 / 0.24 | 0.80 / 0.32 / 0.51 | 0.05 | 80 / 24 / 24 |

First sight of a model (20 models, each alone, six rounds, the bake with its files; one of its rounds could not be used): main thread 4.6 / 6.2 / 3.5 ms, workers
4.8 / 14.8 / 6.1 ms, longest frame 14.6 / 31.7 / 15.8 ms, and the body is on its route after 15 / 515 / 15 ms. Memory added by
100 npcs: textures 0 / 8.1 / 0 MB, buffers 2.9 / 1.9 / 1.1, engine heap 10.8 / 4.9 / 6.5; the bake keeps its pose arrays on
the .NET heap besides (8 MB; 41 for the Black Bean).

### Verdict

**The engine's route replaces the npc bake.** It costs the main thread what the bake costs (+0.03 ms at 100 npcs, the mark was
+0.2), draws with the same number of calls, uses less memory, and a model is on it 15 ms after it is first seen instead of half a
second. The setup's bake of 2,290 models and its 338 MB are gone, and 22 models the bake refused play on it. It needs no compute
shader and no skinning pass, so phones can take the same route: their share is the pose tasks, 2 microseconds a body here. Both cores build for 64-bit and 32-bit Android; the time on a phone's processor is not measured yet.

What is left:

* **Players.** The table of palette entries is made per model; a player needs one per body, as the gear decides what hangs where. The
  clips stay with the skeleton. That takes away `RemoteBakes` with its swaps between two routes, its converted meshes and its 26 MB,
  and the making of a Godot `Animation` of every action (120 to 190 ms at the first player of a gender).
* **Mounts** like npcs: their models are read the same way; the rider hangs on a bone, which is asked for (`Bone`). **Pets** are npcs.
* **Outline and shadow passes** draw the same instances, as with the bake: nothing to add.
* **Picking** asks for the bones when the ray is near the body. Now such a body counts as near everywhere; its box is known and
  should be used.
* **Hair and capes** that swing are moved by the game on the skeleton. They need the pose before the swing and their own bones after:
  a body keeps such parts on a small skeleton until the engine does the swing too.
* Then what is left of `AnimBake`'s sampling, `RemoteBakes` and its setup step can go.

The patches are 3,400 lines in new files of two folders; an engine update has nothing to merge in them.

## The engine's own reader of model files

The module `ms2_nif` takes a nif's bytes, reads its block table and, for a mesh, the vertex, skin and index streams through the
regions and semantics the file names, and makes the engine's mesh of them on the worker that read the file. No array of a mesh
exists in C# any more, unless code asks for one (`ModelMesh.Positions` and the others copy it out then, once).

* **What stays in C#**: the pack read (the engine gets plain bytes), the block tree, materials, controllers, tags and every rule
  of the game about them. These read a few numbers of a file, not its bulk.
* **What a check compares**: every array of every mesh of every nif of two data sets (57,604 files, 185,698 meshes): none
  refused, none different, but for 6,579 meshes with a morph modifier, which stay on the C# path; and the finished surfaces of the
  npc and item models against those `ModelBuilder` makes (`tests/native_mesh_check.tscn`).
* **What it saves**: 97 npc models read and built take 0.5 to 0.6 ms of the main thread each (median) instead of 0.95 and make 85 KB
  of garbage instead of 1,070. The meshes and textures of gear and mounts are made by the workers too: 30 players coming into view
  take 369 ms of the main thread's processor time instead of 467, three rounds in turn.
* **Not reached yet**: no frame over 25 ms while 30 players appear (now up to about 100). What is left is the game's own work: idle effects of
  the gear, dressing, materials, name tags, and once a gender the action clips.
* **Off** (`[render] native_meshes=false`, `MS2_NATIVE_MESHES=0`, or an engine build without the module): the C# reader does it all.

## Why a module and not an extension

* An extension would leave the engine build alone, but this project ships its own engine build anyway, and an extension is one more
  binary per platform, loaded at the start, that has to match the engine's version.
* The pose module needs a place in the frame (after the game's step, before the draw) and a texture the render thread fills
  without a copy; the nif module packs a surface with the engine's own function. An extension reaches the first only through
  Godot's public callbacks and the second not at all.
* Both are new folders under `modules/`: they change no line of the engine, so an engine update has nothing to merge. What can break
  are the few engine functions they call, and the compiler says so.
* Both parts that hold the formats (`ms2_pose_core`, `ms2_nif_core`) do not include any engine header; they build alone, and the checks
  against the C# readers run on them without the engine.

C# reaches both through one call that returns a table of function pointers, so the .NET side of the engine stays as it ships.
