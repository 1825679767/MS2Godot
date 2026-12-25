# Character animation in the engine

A page for whoever works on how characters are animated: what the routes cost today, how the engine can play the client's
keyframe files itself, and what a full version needs.

## The routes today

* **Skeleton.** The kf is sampled at 30 frames a second into a Godot `Animation`, an `AnimationPlayer` poses a `Skeleton3D`,
  the renderer skins the mesh. Every body costs its tracks and bones on the main thread and one skinning dispatch per mesh.
* **Bake.** All frames of all clips of a model are sampled once into a texture (`AnimBake`); the vertex shader reads the two
  frames around the clock (`ms2_bake_skin`). A playing body costs nothing but its instance values. The price is paid ahead:
  about 2,290 npc models take minutes at setup and 338 MB on disk, a model without its file is baked at first sight, and 29
  models are refused (22 with a billboard part on a bone, 7 with nothing to skin) and stay on the skeleton.

Players use the same bake for their common actions (`RemoteBakes`); any other clip puts them back on the skeleton.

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

Checked against the C# reader for every npc clip of two data sets (30,618 and 30,221 clips, 111 million channel samples):
none refused, none different; largest error 0.002 units in position (at 738 units), 3.6e-6 in rotation, 9.4e-7 in scale. A
clip is read in about 80 microseconds (C#: 320), a pose of all its bones takes about 5.
