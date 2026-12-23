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
character key both open it.

- **Tap an item:** chooses it and shows its lines. Nothing else happens, however often it is tapped. A button acts when the
  finger leaves it, once for two quick taps, and not at all when it changed under the finger.
- **The panel's buttons:** the yellow one equips, takes off, uses, opens, sells or stores, as the open windows and the item
  allow. The lock and "More" are beside it; the buttons that change an item stand above, only where the item allows them.
- **Hold an item, then tap a place:** moves it. "Quick slot" works the same way: choose it, then tap a slot.
- **A grey button** says why it cannot be used when it is tapped.
- **Under the slots:** expand, sort, dismantle, and "More" for the rest.
- **"Character"** shows attribute points, stats, title and motto in the place of the item.

Every action goes through the same controllers as the desktop's windows, so the server gets the same packets.

## Trying it at a desktop

Set "On-screen controls" to On. The mouse then is one finger. A key press or a game pad hides the controls, and the
next touch or click brings them back.

`res://tests/touch_controls.tscn` plays scripted touches with several fingers through every page, each kind of aim and an
opened window. `MS2_TOUCH_DPI` sets the screen density the layout is computed for;
without it a window on a monitor is laid out as on a 10 inch tablet (`TouchLayout.ShortSideMm`).
`MS2_TOUCH_SAFE` (`left,top,right,bottom` in pixels) gives the insets of a safe area, such as a camera hole at one end.
The wider side inset counts on both sides, so the buttons keep their place when the phone is turned round.

`res://tests/phone_bag.tscn` opens the phone's bag in every state and measures each picture: contents in the middle, rows
and edges in line, margins kept, nothing cut or too small for a finger.

## Not covered yet

- Touch inside the chat box and inside the windows other than the bag and the character window. There a finger works as a mouse.
- The on-screen keyboard for chat.
- Moving single buttons.

## Where it is in the code

- `src/Ms2.Ui/Touch`: layout, gesture reader, key holding and touch ownership. No Godot, so the unit tests run it alone.
- `game/ui/HudScene.Touch.cs`: joins them to the HUD, the quick slots and the cast.
- `game/ui/TouchView.cs`: draws the controls.
- `game/scripts/movement/TouchInput.cs`: what the stick gives the movement.
- `game/scripts/Field.cs` (`TouchLook`): the camera drag.
