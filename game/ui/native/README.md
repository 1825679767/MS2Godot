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

## Parts of the main display

These are in the game itself and take the place of a whole movie: the own buffs (`BuffIconCanvas`), the target bar (`TargetBarCanvas`),
the cast bar (`CastBarCanvas`) and the kill counter (`KillCountCanvas`). The option "Original windows" shows the movies again, also
while playing. A part whose pictures are not in the player's files falls back to its movie by itself.

- What is shown is worked out without Godot in `src/Ms2.Ui/Hud` (`NativeTargetBar`, `NativeCastBar`, `NativeKillCount`), by the
  client's own controller, whose calls do not change. A part steps by the 60 frames a second the movie runs at.
- `NativePartHost` stands in for the movie's player: one empty clip the controller places and shows. A part takes the mouse only
  where it says so; the cast bar and the kill counter take none.
- Pictures, their places, moves and text formats are read from the player's own movie when the display is made (`NativeArt`), on a
  worker. Loops that never change are played by the renderer (`NativeSweep`) and cost no frame time here.
- `tests/kill_cast_look.tscn` and `tests/target_bar_look.tscn` step a movie and its canvas by one clock and compare the pixels.
