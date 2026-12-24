# Touch controls

The original client has no touch input. This is an MS2Godot addition: a stick, skill buttons and a few action buttons
on the screen. They show by themselves on a touch device. At a desktop they are off, and nothing changes there.

A button does what its key does. A skill button holds down the key of its quick slot, the stick feeds the same movement
as a game pad's left stick, and the server gets the same packets. There is no automatic target choice beyond the
original's own, no automatic cast, and no added reach or speed.

## The screen

| where | what it does |
|---|---|
| left third | the stick appears where the thumb lands; a small lean walks, a full lean runs |
| free place on the right | a drag turns the camera, two fingers zoom |
| bottom right, large button | quick slot 1 |
| the seven round it | quick slots 2 to 8 |
| page button, or a flick along the arc | page 2 (slots 9 to 16) and page 3 (slots 17 to 22) in the same places |
| outside the arc | attack, jump, dash, interact or pick up (only when there is something), next target |
| outermost | two small buttons for items from the quick slots |

The original's quick bar, with its page arrows and minimise buttons, is hidden while the buttons show.

The page goes back to the first one after a cast or 3 seconds. An option keeps it.

## Where the HUD goes

Some parts of the original's HUD lie where the thumbs are. While the touch controls are in use they stand elsewhere:

| part | place |
|---|---|
| chat | just above the stick; a finger scrolls its lines, and a drag that starts on it does not turn the camera |
| quest tracker | at the top beside the party, or beside the chat where the boss bar or the mission panel leaves no room; it shows as many quests as fit, the others are on its next page |
| buffs, debuffs | the strip on the buttons' side goes above the other one |
| portrait and menu icons | the icons go under the minimap; the portrait goes beside the large button, or to the top beside the minimap |
| cast bar | up, or beside the buttons, if a button would lie on it |
| kill combo | to the middle, under the boss bar, or beside the quest tracker |
| party list, minimap | where the client puts them, or just inside the safe area if a camera hole or a rounded corner would cut them |
| group chat, notices | out of the stick's way |

A part that is in nobody's way stays where the client puts it, and so does one with no free place. On a tablet most stay.
Parts keep a gap to each other, and the ones in a column share an edge. A part that has its place keeps it while other parts
come and go; places are chosen again when the window, the safe area, the interface size, the hand or the field changes. Nothing
moves while a finger is on the interface.
When a key or a game pad hides the controls, or the option goes off, every part is back at its own place at once. Typing, a
message box or a loading screen hides the controls too, but the parts wait where they are.

With the left-handed layout the buttons and the parts beside them are mirrored; the menu keeps its corner, and there the
stick has it only for a drag.

These stay, because they are short or lie elsewhere: the boss bar, the notes at the top and the tutorial's bubbles. The
notice while the connection comes back is wide and lies over a few buttons on a narrow screen.

The menu's bottom row of icons is at the edge of the window, as in the original, not at the edge of the safe area. It grows
with the interface size, so the buttons go up as far as the large one needs to stay above it.

## Using a skill

- **Tap:** uses the skill at once, with the target the original picks.
- **Hold:** the key stays down. Skills that repeat go on, channelled skills run and charged skills charge until you let go.
- **Drag:** aims (start within a quarter of a second, else the press counts as a hold). An arrow shows the direction, and a circle shows where a ground skill lands. Let go to cast.
  Drag onto the cancel mark to cast nothing.
- **Short flick outward:** uses the slot in the same place on page 2, without turning the page. Inward uses page 3.

A press only becomes a hold or an aim after it has also lasted a few frames, so a slow picture cannot turn a flick into
the first page's skill.

Ground skills in this game land at a fixed distance in front of the character, so the circle turns with the direction
but cannot be moved nearer or further.

A tap on a monster marks it with a ring, and the next-target button goes to the next one near you. A tap anywhere else
takes the mark away and is a left click of the mouse. With mouse control that talks to an NPC, uses an object or walks
there; with keyboard control use the interact button.

In the fishing float game the whole screen is the action key: hold a finger anywhere, and let go.

## Options (Controls > Touch)

| option | settings key in `[touch]` | default |
|---|---|---|
| On-screen controls | `touch_mode` (`auto`, `on`, `off`) | `auto` |
| Phone windows | `touch_windows` (`auto`, `on`, `off`) | `auto` |
| Button size | `touch_size` (90 to 150) | 100 |
| Button opacity | `touch_opacity` (30 to 100) | 80 |
| Left-handed layout | `touch_left_handed` | off |
| Stay on the skill page | `touch_keep_page` | off |
| Drag turns the camera | `touch_camera_drag` | on |
| Item button 1 and 2 | `touch_item1`, `touch_item2` (-1 off, 0 next item, or a slot) | 0 |
| Chain button | `touch_chain_place` (0 off, 1 to 8), `touch_chain1` to `touch_chain4` | off |

The original keeps one camera direction per map. With "Drag turns the camera" off, that is what you get; switching it off
turns the camera back.

The chain button holds up to four quick slots. Each press uses the first one that is ready: one press, one use.

## The bag on a phone

With phone windows the bag and the character window are one window over the whole screen: the chosen item on the left,
the worn equipment round the figure, the bag's slots, and its categories at the right edge. The bag key and the
character key both open it. With "Original windows" on, the original's own bag, character window and dialog open instead.

- **Tap an item:** chooses it and shows its lines. Nothing else happens, however often it is tapped. A button acts when the
  finger leaves it, once for two quick taps, and not at all when it changed under the finger.
- **The panel's buttons:** the yellow one equips, takes off, uses, opens, sells or stores, as the open windows and the item
  allow. The lock and "More" are beside it; the buttons that change an item stand above, only where the item allows them.
- **Hold an item, then tap a place:** moves it. "Quick slot" works the same way: choose it, then tap a slot.
- **A grey button** says why it cannot be used when it is tapped.
- **Under the slots:** expand, sort, dismantle, and "More" for the rest. On a screen with room for three columns only, dismantle is in "More".
- **"Character"** shows attribute points, stats, title and motto in the place of the item.

Every action goes through the same controllers as the desktop's windows, so the server gets the same packets.

## Trying it at a desktop

Set "On-screen controls" to On. The mouse then is one finger. A key press or a game pad hides the controls, and the
next touch or click brings them back.

`res://tests/touch_controls.tscn` plays scripted touches with several fingers through every page, each kind of aim and an
opened window. `MS2_TOUCH_DPI` sets the screen density the layout is computed for;
without it a window on a monitor is laid out as on a 10 inch tablet (`TouchLayout.ShortSideMm`).
`res://tests/touch_hud.tscn` fills the HUD (quests, party, boss bar, buffs, cast bar, chat) and checks that nothing lies under a
button or on another part, and that everything goes back. `res://tests/touch_align.tscn` measures the drawn buttons: icons and text in the middle,
equal gaps, equal margins.
`MS2_TOUCH_SAFE` (`left,top,right,bottom` in pixels) gives the insets of a safe area, such as a camera hole at one end.
The wider side inset counts on both sides, so the buttons keep their place when the phone is turned round.

`res://tests/phone_bag.tscn` opens the phone's bag in every state and measures each picture: contents in the middle, rows
and edges in line, margins kept, nothing cut or too small for a finger.

## Not covered yet

- Touch inside the windows other than the bag and the character window. There a finger works as a mouse.
- The damage meters open where the chat now is. They stay there because the player can drag them, and their place is saved.
- An NPC's side talk at the bottom of the screen can lie over the jump and attack buttons for its few seconds. The buttons
  still take the finger. Where such a notice covers the stick's part of the screen, a drag there is still the stick and a tap is
  the notice's button.
- A chat window split off from the first one stays where it is; a finger scrolls its lines too.
- The on-screen keyboard for chat.
- Moving single buttons.

## Where it is in the code

- `src/Ms2.Ui/Touch`: layout, gesture reader, key holding and touch ownership. No Godot, so the unit tests run it alone.
- `src/Ms2.Ui/Touch/TouchHudPlaces.cs`: the table of the HUD's places (part, screen, hand, anchor and offset; the first free
  row counts). A new place is a new row, not code in a controller.
- `game/ui/HudScene.TouchPlaces.cs`: measures the parts, moves them there and back, and scrolls the chat.
- `game/ui/HudScene.Touch.cs`: joins them to the HUD, the quick slots and the cast.
- `game/ui/TouchView.cs`: draws the controls.
- `game/scripts/movement/TouchInput.cs`: what the stick gives the movement.
- `game/scripts/Field.cs` (`TouchLook`): the camera drag.

## Text entry with the phone's keyboard

A native window's text line is a `NativeTextField` (`src/Ms2.Ui/Hud/NativeTextField.cs`) drawn by a `NativeFieldView`. The
same line takes a desktop keyboard, a desktop input method and the phone's keyboard. A phone needs these beyond a desktop:

- **Asking for the keyboard.** It opens when a field gets the focus and touch is played with, and closes when the focus goes.
- **The keyboard's own copy.** Android's keyboard edits a copy of the text and sends the difference as key events: deletes,
  then characters. A corrected word or a changed Korean syllable comes as that too, so the line always holds finished text
  and has nothing to underline there. When the text changes in any other way (sent, history, a link put in, the caret moved
  with a finger) the copy is old, so the keyboard is shown again with the new text (`PadVirtualKeyboard.Follow`).
- **No false selection.** Any selection end given to Android counts as a selection, also an empty one; it then sends one
  delete for a whole replaced word. Without a selection the end is -1.
- **The room it takes.** The window ends above the keyboard, whose height only the phone knows. An open message box is laid
  out again in the room that is left, so its line of text stays in sight; a box for a quantity opens the keyboard only when
  its number is tapped, not when it opens.

On a desktop the syllable being composed is in the line, underlined; a button that uses the text finishes it first, and the
characters the system then sends for it are not typed twice.

Only a phone can show: how suggestions and corrections arrive from each keyboard, Korean and Japanese keyboards, the
keyboard's real height and when it reports it, the back key, and showing the keyboard again in the middle of a syllable.
