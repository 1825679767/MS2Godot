# Native UI (pilot)

UI screens drawn by Godot controls, with no Flash movie running at run time. The art is taken from the player's own
client files when a scene starts (the Gfx movies' atlases and shapes, read through `UiAssets` and baked by `NativeArt`).
Nothing from the client is stored in this folder. The layout lives in the scenes. Positions are the movies' numbers, in
stage units, and art is named by its symbol or export name. The behaviour is ported from the client's dialog code and
the movies' ActionScript.

Widgets:

- `NSkin`: static art; nine-patch when resized.
- `NButton` and `NCheckBox`: CLIK button states and toggle.
- `NTextInput`: a text field, with its default, focused and disabled frames.
- `NScrollBar` and `NScrollingList`.
- `NWindow`: alignment, OpenCloseTween and drag.
- `NTooltip`: TooltipLabel.
- `NMenuButton`: the game menu's SystemDropdown.

Screens:

| Scene | Shows | Args after `--` |
|---|---|---|
| `native_hud.tscn` | the field with the quick slots and orb, EXP bar and game menu | `--native-hudshot DIR` |
| `native_widgets.tscn` | a test bench for the widgets | `--native-shots DIR` |

These scenes do not touch the Flash UI path (`LoginScene`, `HudScene`).

## Parts of the live HUD

The own buffs, the target bar, the minimap, the exp bars, the main bar, the quest tracker and the party frames are drawn natively in
the game itself. They follow the option "Original windows" while the game runs, and the original's part is shown when the player's
files lack a piece.

- State: `src/Ms2.Ui/Hud/Native*.cs`, without Godot. A `Reel` holds the frame a clip of the movie would show; the places, sizes and
  alphas of that frame are read from the player's movie file (`PartTrack`). The controller is the same for both forms.
- Drawing: the canvases in this folder. `MainInfoCanvas` (HP, SP, EP, mount, message line), `SlotRow` (any set of slots, also without
  the bar), `MainBarCanvas` (buttons and page), `PadCanvas` (the gamepad's pictures), `DragIcon`.
- Check: `res://tests/main_bar_look.tscn` puts both forms into the same state and compares the pictures
  (`--only a,b`, `--out DIR`, `--allow N`).
