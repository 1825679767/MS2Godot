# Touch controls

The original client has no touch input. This is an MS2Godot addition: a stick, skill buttons and a few action buttons
on the screen. They show by themselves on a touch device. At a desktop they are off, and nothing changes there.

A button does what its key does. A skill button holds down the key of its quick slot, the stick feeds the same movement
as a game pad's left stick, and the server gets the same packets. There is no automatic target choice beyond the
original's own, no automatic cast, and no added reach or speed.

## The screen

| where | what it does |
|---|---|
| left third | the stick appears where the thumb lands, nothing marks it before; a small lean walks, a full lean runs |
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
| chat | beside the stick; a finger scrolls its lines, and a drag that starts on it does not turn the camera |
| quest tracker | at the top beside the party, or beside the chat where the boss bar or the mission panel leaves no room; it shows as many quests as fit, the others are on its next page |
| buffs, debuffs | beside the health globe, the buffs on the stick's side; with "Original windows" the strip on the buttons' side goes above the other one |
| menu icons | two rows of six in the corner below the stick, each icon at least 7 mm for a finger; with the option "Below the skills" the bottom row stays there and the upper icons take its place below the stick |
| portrait | beside the icons in the stick's corner, beside the large button, or at the top beside the minimap |
| cast bar | down to the health globe; with "Original windows" up, or beside the buttons, if a button would lie on it |
| kill combo | to the middle, under the boss bar, or beside the quest tracker |
| party list, minimap | where the client puts them, or just inside the safe area if a camera hole or a rounded corner would cut them |
| group chat, notices | out of the stick's way |
| the button an NPC's side talk folds into | at the left edge, on the menu icons where they have that corner |

A part that is in nobody's way stays where the client puts it, and so does one with no free place. On a tablet most stay.
Parts keep a gap to each other, and the ones in a column share an edge. A part that has its place keeps it while other parts
come and go; places are chosen again when the window, the safe area, the interface size, the hand or the field changes. Nothing
moves while a finger is on the interface.
When a key or a game pad hides the controls, or the option goes off, every part is back at its own place at once. Typing, a
message box or a loading screen hides the controls too, but the parts wait where they are.

With the left-handed layout the buttons and the parts beside them are mirrored.

"Menu icons" says which hand has the game menu's bottom row. In the stick's corner the row is mirrored where it changes sides, so
the same icon is always the outermost one, and the lists the icons open stand inside the safe area. The shadows on the ground under
the row go with it, as large and as far from their icons as they are to them in the original; the quest button goes with the portrait.

The stick and the icons share that corner. The stick starts where the thumb lands, so nothing of it lies on the icons until the
thumb does: a tap on an icon opens it, a drag that starts on one is the stick's, and beside the icons a thumb is the stick at once.
A tap anywhere in an icon's 7 mm cell counts as one on its middle. A mouse opens an icon's list by resting on it, and its click opens
the last window of that list; a finger's tap is the mouse coming to rest, so it opens the list, and a second tap or a finger on the
controls closes it. With the icons beside the stick the large button and its ring
go down and out into the free corner, and the next target button joins the outer arc.

A key hides the controls, but not one typed into a text field: a phone's own keyboard sends its delete and enter as real keys.

Three places are kept for short forms of the quest tracker and the chat: a quest strip at the top left, one line of chat under the
minimap (over the stick where the skill buttons reach up to it), and a few fading lines over the menu's icons beside the stick
(`TouchHudPart.QuestStrip`, `ChatLine`, `ChatText`; `TouchHudPlaces.OpenChat` is the room of the opened chat window).

These stay, because they are short or lie elsewhere: the boss bar, the notes at the top and the tutorial's bubbles. The
notice while the connection comes back is wide and lies over a few buttons on a narrow screen.

The menu's bottom row of icons is at the edge of the window, as in the original, not at the edge of the safe area. With the
option "HUD aspect limit" that is the edge of the HUD's narrower part, and the buttons and the stick move in with it. The row grows
with the interface size, so with the icons below the skill buttons those go up as far as the large one needs to stay above it.

The buffs and debuffs end on the line of the menu's icons and grow outward, a second row above the first. Their icons are at
least 4.6 mm large and the time in them is 1.7 mm high; when not all find a place, the last one says how many more there are.
A finger held on an icon shows its tooltip until it is lifted.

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

## Windows

On a phone a window is drawn as large as the screen allows between the camera hole and the rounded corners, in the middle
and dimmed all round, and it does not move. A small box stops growing at a comfortable size. Two windows that belong
together, like the bag and a shop, stand side by side at the size that fits both. A panel about what is beside it, like the
beauty shop, dyeing or the house palettes, grows at its own edge of the screen, with nothing dimmed, and can be moved by its
bar; so does an event's notice, which comes by itself during a fight. The bars and marks that are always there, such as the
menu icons, are no windows and keep their size. On a tablet a window keeps its place and grows until an item slot is at least 7 mm wide, as far as it fits.
The talk with an NPC has a layout of its own on a phone, with nothing dimmed. On a tablet it is the desktop's, over the whole
screen with its text and buttons clear of the rounded corners.

| finger | what it does |
|---|---|
| tap | presses the nearest button, slot or row within 3 mm |
| tap on something that buys, sells, deletes or confirms | only when the finger is on it |
| drag on a list | scrolls it, a flick runs on, a tap stops it |
| two fingers | scroll, also where one finger would drag something |
| hold | shows the tooltip; let go for the menu with what the double click and the right button do |
| hold, then drag | carries an item |
| back key or back gesture | closes the menu, then the keyboard, then the top window; with no window open it opens the game menu |

Two quick taps are two taps, never a double click, so nothing is worn or used by accident. A tap on the dark beside a
window does nothing to it. A text field opens the phone's keyboard, and its window moves up until the field is above it.

"Phone windows" on Auto is on where the on-screen controls can show: a phone (short side under 100 mm) gets the large windows,
a tablet the grown ones, and a PC gets neither. The option counts from the next window on.

## Options (Controls > Touch)

| option | settings key in `[touch]` | default |
|---|---|---|
| On-screen controls | `touch_mode` (`auto`, `on`, `off`) | `auto` |
| Phone windows | `touch_windows` (`auto`, `on`, `off`) | `auto` |
| Button size | `touch_size` (90 to 150) | 100 |
| Button opacity | `touch_opacity` (30 to 100) | 80 |
| Left-handed layout | `touch_left_handed` | off |
| Menu icons | `touch_menu_side` (0 beside the stick, 1 below the skills) | 0 |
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

Beside a shop, a trade, a storage or another window that takes items from the bag, the desktop's bag stands next to that
window instead. When the window closes, a bag that was open before it covers the screen again, at the same category.

- **Tap an item:** chooses it and shows its lines. Nothing else happens, however often it is tapped. A button acts when the
  finger leaves it, once for two quick taps, and not at all when it changed under the finger.
- **The panel's buttons:** the yellow one equips, takes off, uses or opens, as the item allows. The lock and "More" are beside it; the buttons that change an item stand above, only where the item allows them.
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
button or on another part, that the menu icons take a tap and leave a drag to the stick, and that everything goes back. It brings its
own quests and party. `--part hud`, `right` or `left` runs a third of it, so that three can run side by side. `--window-ui=classic` runs it
with the movie's own buffs. `res://tests/touch_align.tscn` measures the drawn buttons: icons and text in the middle,
equal gaps, equal margins.
`MS2_TOUCH_SAFE` (`left,top,right,bottom` in pixels) gives the insets of a safe area, such as a camera hole at one end.
The wider side inset counts on both sides, so the buttons keep their place when the phone is turned round.

`res://tests/dialog_close_all.tscn` with `MS2_DIALOG_TOUCH` (`off`, `phone` or `tablet`) opens every window once and writes its place,
its size in mm and its smallest button to `MS2_DIALOG_TOUCH_OUT`; one that needs the server's data is measured by its movie alone.

`res://tests/phone_bag.tscn` opens the phone's bag in every state and measures each picture: contents in the middle, rows
and edges in line, margins kept, nothing cut or too small for a finger.

## Not covered yet

- Layouts made for a phone, but for the bag and the character window. The other windows are the original's, only larger, so in the tallest ones some buttons stay smaller than a fingertip.
- The damage meters open where the chat now is. They stay there because the player can drag them, and their place is saved.
- An NPC's side talk at the bottom of the screen can lie over the jump and attack buttons for its few seconds. The buttons
  still take the finger. Where such a notice covers the stick's part of the screen, a drag there is still the stick and a tap is
  the notice's button.
- A chat window split off from the first one stays where it is; a finger scrolls its lines too.
- The on-screen keyboard for chat.
- The keyboard over a text field that is in no window, such as the chat's or the login's: it can cover the field.
- Moving single buttons.

## Where it is in the code

- `src/Ms2.Ui/Touch`: layout, gesture reader, key holding and touch ownership. No Godot, so the unit tests run it alone.
- `src/Ms2.Ui/Touch/TouchMenu.cs`: the cells and rows of the game menu's icons.
- `src/Ms2.Ui/Touch/TouchHudPlaces.cs`: the table of the HUD's places (part, screen, hand, anchor and offset; the first free
  row counts). A new place is a new row, not code in a controller.
- `game/ui/HudScene.TouchPlaces.cs`: measures the parts, moves them there and back, and scrolls the chat.
- `game/ui/HudScene.Touch.cs`: joins them to the HUD, the quick slots and the cast.
- `game/ui/PhoneWindows*.cs`: the large windows: their place, the dark behind them, the fingers on them, the back key and the keyboard.
  `game/ui/MovieDialog.Fit.cs` puts one window in its place, `game/ui/FingerMenu.cs` is the menu after a hold,
  `game/ui/TouchDisplay.cs` the screen in mm.
- `src/Ms2.Ui/Touch/Window*.cs`: the sizes (`WindowFit`), what one finger means (`WindowFinger`), what is under it (`WindowTargets`)
  and which movies are windows (`WindowMovies`). No Godot here either.
- `game/ui/TouchView.cs`: draws the controls.
- `game/scripts/movement/TouchInput.cs`: what the stick gives the movement.
- `game/scripts/Field.cs` (`TouchLook`): the camera drag.
