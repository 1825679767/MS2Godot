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

## The pictures of a window

The windows and HUD parts that replace a movie in the game (`*Canvas`) draw flattened pictures (`NativePictures`): rectangles of
the client's atlases and texts, made from the movie's layout. `NativeWindowArt` makes them on a worker, once a session:

- A window starts its art in `HudScene.PrepareWindowArts` with `NativeWindowArt.Start`. That runs from the second frame of the first
  field on, never during the field load. The perf gate's `field.*.window_arts` counts what started earlier; its limit is 0.
- The phone windows' own pictures (`PhoneUi.Prepare`) start 60 frames later, so they do not run beside the windows' ones. A phone
  window opened before they are done waits for them.
- The quest journal and the cube storage make theirs when they are opened: few sessions need them.
- A part of the HUD is on the screen with the first frame, or can be: main bar, experience bars, own buffs, target bar, minimap, quest tracker, chat, the group
  chats' bar, and the phone's chat with its button in place of these two. The group chats' windows and the party frames are one only
  when the player is in a group chat or a party as the HUD is built. It starts its art with `NativeWindowArt.StartPart` when the HUD is built.
- A new one is a part of the HUD only if the player can see it in the first frame of a field without doing anything. All else is
  a window: what opens by a key, a click or a message (a message box, a cast bar, a counter that comes with a kill) starts from
  `PrepareWindowArts`. `window_arts` cannot see a `StartPart`, so each one stands with its reason in `NativeArtSiteTests`; the test
  fails for a part that is not there, for pictures flattened outside `NativeWindowArt`, and for an `Ask` without the two rows below.
- Work that nobody has begun when it is needed is done on the spot (`AheadTask`): a wait would sit behind the whole queue.
- The canvas's `Ask` names every picture the window can need, so no open makes one on the main thread.
- The atlases themselves are loaded at the first open.

Pictures are flattened from the typed layout (`LayoutSymbol`), not from its JSON form, which cost five times the managed bytes.
`res://tests/native_art_cost.tscn` holds a cap in managed bytes for each art; a new one gets a row there and in
`res://tests/native_picture_census.tscn`.
