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

These are in the game itself and take the place of a whole movie: the own buffs, the target bar, the minimap, the exp bars, the main
bar, the cast bar, the kill counter, the quest tracker and the party frames. The option "Original windows" shows the movies again,
also while playing. A part whose pictures are not in the player's files falls back to its movie by itself.

- What is shown is worked out without Godot in `src/Ms2.Ui/Hud/Native*.cs`, by the client's own controller, which is the same for
  both forms. A part steps by the 60 frames a second the movie runs at. In the main bar a `Reel` holds the frame a clip of the movie
  would show; the places, sizes and alphas of that frame are read from the player's movie file (`PartTrack`).
- `NativePartHost` stands in for the movie's player: one empty clip the controller places and shows. A part takes the mouse only
  where it says so; the cast bar and the kill counter take none.
- Pictures, their places, moves and text formats are read from the player's own movie when the display is made (`NativeArt`), on a
  worker. Loops that never change are played by the renderer (`NativeSweep`) and cost no frame time here.
- The canvases are in this folder: `BuffIconCanvas`, `TargetBarCanvas`, `CastBarCanvas`, `KillCountCanvas`, `ExpBarCanvas`, and for
  the main bar `MainInfoCanvas` (HP, SP, EP, mount, message line), `SlotRow` (any set of slots, also without the bar), `MainBarCanvas`
  (buttons and page), `PadCanvas` (the gamepad's pictures) and `DragIcon`.
- `tests/kill_cast_look.tscn` and `tests/target_bar_look.tscn` step a movie and its canvas by one clock and compare the pixels.
  `tests/main_bar_look.tscn` puts both forms into the same state and compares the pictures (`--only a,b`, `--out DIR`, `--allow N`).
  `tests/main_bar_cost.tscn` counts what a change draws again, and the time and the memory of a frame.

## A window and the gamepad

A window drawn here is used with a pad alone: `PadFocus` (in `src/Ms2.Ui/Pad`) moves one mark over its places, `HudScene.PadFocus.cs`
gives it the pad's buttons, `PadFocusView` draws the mark, the lists and the button labels. A new window needs two small files:

- `XWindow.Pad.cs`: `PadPlaces` names the places as they stand now, with the parts and boxes its `HitTest` uses. `into.Begin()` begins
  an area (a grid, a list, a row of tabs); `Begin(above, below)` one that scrolls. `Light` sets the hover as the mouse would, a second
  method does what letting go of the mouse there does. No rule and no packet of its own.
- `XWindowHost.Pad.cs`: `HasPadPlaces`, `PadFirst`, `PadLight`, `PadPress`, and as needed `PadWord` (the confirm label, null for
  nothing), `PadLines` (the item's list), `PadTab`, `PadCategory`, `PadScroll`, `PadCancel` (what closes inside the window first).
- What costs or loses something and has no question of the original's goes through `menu.Ask`, which begins on no.
- `PadThing`: what lies on a place whose content can change (an item's uid, a letter's id). A press just after it changed does nothing.
  `PadPlaceOf` finds it again in a list whose rows move, and the focus goes along.
- `PlayerLines` puts the menu of a player into the pad's list; `PadLinks` finds the links of a text.
- Slots are carried by the names `SlotAt` gives the mouse's drags. A frame with a resting focus allocates nothing.
- Tests: `PadWalk.ReachesAll` and `PadWalk.CostsNothing`; `tests/pad_windows.tscn` uses all windows by pad events only.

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
- The kill counter and the cast bar are such parts too: their dialogs are made with the HUD, and the first kill or cast shows them at once.
- A new one is a part of the HUD only if the player can see it in the first frame of a field without doing anything. All else is
  a window: what opens by a key, a click or a message (a message box) starts from
  `PrepareWindowArts`. `window_arts` cannot see a `StartPart`, so each one stands with its reason in `NativeArtSiteTests`; the test
  fails for a part that is not there, for pictures flattened outside `NativeWindowArt`, and for an `Ask` without the two rows below.
- The server list before the login is no window of the field: `NativeWindowArt.StartPage` makes its art as the program starts, reads its
  atlases at once and is not counted.
- Work that nobody has begun when it is needed is done on the spot (`AheadTask`): a wait would sit behind the whole queue.
- The canvas's `Ask` names every picture the window can need, so no open makes one on the main thread.
- The atlases themselves are loaded at the first open.

Pictures are flattened from the typed layout (`LayoutSymbol`), not from its JSON form, which cost five times the managed bytes.
`res://tests/native_art_cost.tscn` holds a cap in managed bytes for each art; a new one gets a row there and in
`res://tests/native_picture_census.tscn`.

## Enchanting and changing attributes

Both windows are pages of one movie, so they share its pictures (`HudScene.EnchantArt`), its film and its phone page.

- The rules stand once, in `EnchantWindowState` and `RemakeWindowState` (`src/Ms2.Ui/Hud`). `EnchantWindow` and `RemakeWindow` place them
  for the desktop, `PhoneEnchantWindow` and `PhoneRemakeWindow` (both a `PhoneUpgradeWindow`) for the phone.
- `PanelFilm` steps the clips of the result film from the movie's own layout; the desktop canvas and `PhoneUpgradeCanvas` draw the same one.
- In `NativeArt.Find` a path part `*label` is the clip without a name that stands in the frame with that label.
