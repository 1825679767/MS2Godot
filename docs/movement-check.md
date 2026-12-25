# The own character's movement against the original

Two scenes hold our character to the original's paths, frame by frame:

- `game/tests/movement_reference.tscn`: walk, jump and fall on steps, stairs, slopes, walls, edges, corners and beside other characters
  (294 courses). No game data needed.
- `game/tests/movement_states.tscn`: ladder, wall climb, dash, glide, hits that push or lift, moving blocks (227 courses). Needs
  `MS2_DATA`.

The expected places come from the controller library the original is linked with (PhysX 2.8.4), driven by the original's state rules.
The original moves in the frame after the one whose keys it read and we move in the same one, so the right answer is its path one frame
earlier. `game/tests/recorded_walks.tscn` walks recorded ways on the fields themselves (`MS2_WALKS`).

## Where we count in time and the original in frames

The original's ladder, wall climb and dash wait for whole frames between two sequences, and a ladder rung is 0.233 s at 60 frames a
second and shorter at more. Ours takes the time it has at 60 at every frame rate (`FrameRate.Reference`), so a fast screen climbs no
faster. A long frame is walked by its time too; the original loses it.

## Known differences

- A cube turned about its height by an angle that is no quarter: along its side or round its corner we end 5 to 9 units beside the
  original. Example (`turned_cube_15_-60`): a block 300 wide, turned by 15 degrees, walked into 60 beside its
  middle for 2.1 seconds: 9.3 units apart at the end. The original's sweep gives the
  normal of the face, and the walk slides along it exactly; Godot's collision query answers with the normal between the two nearest
  points of the shapes, which near the corner turns with the round body. Nobody stands on a different block for it.
- A ceiling lower than the body (104 or 106 over the floor): the original squeezes the body out sideways or up through
  it, ours stays under it. No field was found that has one.
- A wall that leans over by 2 degrees: a jump against it hangs in the original and slides down in ours.
