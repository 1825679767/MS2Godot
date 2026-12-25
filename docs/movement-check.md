# The own character's movement against the original

Two scenes hold our character to the original's paths, frame by frame:

- `game/tests/movement_reference.tscn`: walk, jump and fall on steps, stairs, slopes, walls, edges, corners and beside other characters
  (294 courses). No game data needed.
- `game/tests/movement_states.tscn`: ladder, rope, wall climb, dash, glide, hits that push or lift, moving blocks, the slow walk
  (109 courses, each at 30, 60, 144 and 240 frames a second, some with one long frame). Needs `MS2_DATA`.

The expected places come from the controller library the original is linked with (PhysX 2.8.4), driven by the original's state rules.
The original moves in the frame after the one whose keys it read and we move in the same one, so the right answer is its path one frame
earlier. `game/tests/recorded_walks.tscn` walks recorded ways on the fields themselves (`MS2_WALKS`).

Force zones (a skill that pushes or pulls everyone around it) have scenes of their own: `game/tests/force_states.tscn` runs every state with a
zone and without it, `force_map_push.tscn` and `force_map_pull.tscn` do the same on the walls, ropes and ladders of two fields. The original
pushes a body in its shared per-frame move, so a state is pushed as often as it makes that move: a wall climb is, a ladder and a rope are not.

## Where we count in time and the original in frames

The original's ladder, rope, wall climb, dash and hit wait for the end of a sequence, and such an end is seen a frame or two late: a ladder
rung is 0.233 s at 60 frames a second and shorter at more. Ours takes the time it has at 60 at every frame rate
(`FrameRate.Reference`), so a fast screen climbs no faster. Recorded players bear the time out: 0.234 to 0.239 s a rung, 0.343 s for the
first. A long frame is walked by its time; a wait for a sequence can end late by up to that frame, as in the original.

`movement_states` therefore compares by the time. A place of the original (6 units, 12 at 30 frames a second) must lie on our way within a
frame of the original's and one of ours; at another rate than 60 a frame of the original's more, as the frames do not meet.

## Wider courses of movement_states

`within` in the table is a wider distance for one course. It never comes from a rule that differs, but from one of these:

- 7 to 15, ladder and rope (`ladder_*`, `rope_*`): the original loses the last frame of a rung let go early, 6.25 units; ours ends the rung.
  Up and then down loses it twice, and a jump from there starts so much higher.
- 9 to 18, wall climb (`climb_diag`, `climb_jump_off*`, `climb_block_below`): we take the wall in the frame after the hit, so all that follows
  is a frame behind (5 units), and the controller steps onto the wall's edge earlier or later with the length of the frame's push.
- 7 to 23, dash (`dash_*`): up to 33 units a frame, so one frame decides where it ends. The original itself is 20 to 60 units apart
  between 60 and other rates here. The dash down a slope is not run at 30: there the original flies off the slope too.
- 8 to 25, a turn, a hold or an end in full movement (`glide_*`, `held_rising`, `push_edge_fall`, `slow_edge`, `block_side_jump_run_off`): one
  frame of a glide (10), a jump's rise (20) or a deep fall (33).

## Known differences

- A cube turned about its height by an angle that is no quarter: along its side or round its corner we end 5 to 9 units beside the
  original. Example (`turned_cube_15_-60`): a block 300 wide, turned by 15 degrees, walked into 60 beside its
  middle for 2.1 seconds: 9.3 units apart at the end. The original's sweep gives the
  normal of the face, and the walk slides along it exactly; Godot's collision query answers with the normal between the two nearest
  points of the shapes, which near the corner turns with the round body. Nobody stands on a different block for it.
- A ceiling lower than the body (104 or 106 over the floor): the original squeezes the body out sideways or up through
  it, ours stays under it. No field was found that has one.
- A wall that leans over by 2 degrees: a jump against it hangs in the original and slides down in ours.
