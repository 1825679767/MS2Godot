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

## Compact controls on a phone

A window with a short side under 100 mm shows less, so that the game is not behind the interface. Tablets and a desktop keep the full
version. The option "Compact controls" switches between the two at any time.

| what | how |
|---|---|
| menu | one icon in the menu's corner. A tap opens the other icons, the portrait, the row of buttons at the top, the map's bar and the level-up icon. A second tap, a tap into the world or a window that opens closes them. A red mark on the icon says that something in there wants a look (unread mail, points to spend, a finished mission, a new entry); new items in the bag alone do not count |
| minimap | small and without names. A tap opens the large one over the left half, a second tap closes it |
| buffs | at most five beside the health globe, the harmful ones first and then by the time left; the last place counts the rest. A tap on the globe shows all, a second tap puts them away |
| buttons | the large one is the attack. Round it are jump and two skills, then the dodge and four skills: six skills on four pages. A flick along the arc turns the page, a dot stands for each. The page stays (option "Return to page 1": 5 seconds after the last skill, not while the skill window or the bag is open) |
| next target | a flick on the attack button, or a tap on the monster |
| items | one button. A tap uses the first item, holding it the second one |
| use | shows only when there is something to use |
| fade | 3 seconds after a fight (the client's own battle stance, or a boss bar) the skills go faint within half a second. A touch on a faint one counts at once. A hit on the player and little health bring them back too, and with little health they stay. The attack and the jump stay. The option "Fade skills after a fight" turns it off |

A short flick outward uses the skill in the same place on the next page, inward the one on the page before. With "Phone windows"
off, the skill window
and the bag bring the original's quick bar back while they are open, for moving and removing, unless it would reach a skill button (a large interface). A large window has the screen to itself and
the bar stays away. In both, a skill or an item can be dropped on
a round button and goes to that button's slot on the page that shows. While one of the two windows is open, a skill or an item dragged
off its round button (or held for a moment first) and let go beside the buttons is taken out of its slot; a tap and a flick use it as always.

Three lines of help show the first time, until they are tapped. Movies that are put away run on (`MovieDialog.Folded`).

A guide's arrows point only at what a phone shows. Of the arrows to the menu one shows at a time, the next step: while the menu is
folded it stands over the menu's icon and says to open it, then come the arrow to a group and the one to an entry. An arrow to a
skill in the quick bar stands over the skill's round button, and only while its page shows. The arrow to the keyboard help and
those to parts that are put away stay hidden. While a large window or the open chat has a phone's screen, a guide's tip and
arrows, the talking guide at the screen's side and the entrance of a field event wait until it is closed.

## Where the HUD goes

Some parts of the original's HUD lie where the thumbs are. While the touch controls are in use they stand elsewhere:

| part | place |
|---|---|
| chat | beside the stick, or beside the compact quests and party where they reach down to it; a finger scrolls its lines, and a drag that starts on it does not turn the camera; the original's window is made up to a quarter smaller where a large interface would put it under the timer or a stance's gauge |
| quest tracker | at the top beside the party, or beside the chat where the boss bar or the mission panel leaves no room; it shows as many quests as fit, the others are on its next page |
| buffs, debuffs | beside the health globe, the buffs on the stick's side; with "Original windows" the strip on the buttons' side goes above the other one |
| menu icons | two rows of six in the corner below the stick, each icon at least 7 mm for a finger; with the option "Below the skills" the bottom row stays there and the upper icons take its place below the stick |
| portrait | beside the icons in the stick's corner, beside the large button, at the top beside the minimap, or (compact) over the icons |
| cast bar | down to the health globe; with "Original windows" up, or beside the buttons, if a button would lie on it |
| kill combo | to the middle, under the boss bar, or beside the quest tracker |
| a field event's entrance | at the right edge under the chat line or the minimap, or beside the buttons at the top; it is placed last and moves nothing |
| party list, minimap | where the client puts them, or just inside the safe area if a camera hole or a rounded corner would cut them |
| group chat, notices | out of the stick's way, and off a camera hole in the middle of the edge |
| the button an NPC's side talk folds into | at the left edge, on the menu icons where they have that corner |
| the open side talk at the left edge | on a phone right under the quests; with the controls for the left hand at the right edge under the chat line, clear of the buttons. Where it has no room it stays |

A part that is in nobody's way stays where the client puts it, and so does one with no free place; with the compact controls a
quest tracker, a chat window or the notices' handle without a free place is put away instead, and comes back with the room. On a tablet most stay.
Parts keep a gap to each other, and the ones in a column share an edge. A part that has its place keeps it while other parts
come and go; places are chosen again when the window, the safe area, the interface size, the hand or the field changes. Nothing
moves while a finger is on the interface.
When a key or a game pad hides the controls, or the option goes off, every part is back at its own place at once. Typing, a
message box or a loading screen hides the controls too, but the parts wait where they are, and with the compact controls the
bar of skill slots stays away as well.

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

## The chat on a phone

With "Compact chat" the chat is one line under the minimap: the newest message in its channel's colour, cut where the line
ends, and a speech bubble at the outer end. The bubble counts the unread whispers and group messages. A tap on the line or the
bubble opens the chat window; a tap outside, or on the bubble, closes it. While it is open the quest guide, the
talking guide at the screen's side and the entrance of a field event are put away; an announcement with an entry button that
comes meanwhile shows when the chat closes.
The window takes the finger also where it lies over the small map. Typing keeps it open, and it ends above the phone's keyboard.
Experience, mesos and loot do not take the line: they fade past as up to four lines of plain text over the menu's icons, and
stay in the chat window's history.

Group chats are tabs of the same window, so a phone has no Group Chat button. The plus button makes a new tab or a new group
chat. Holding a tab opens its menu: for a group its members, an invitation, its settings and leaving it.

The line's place comes from the table above, so it moves with the button size, the hand, the menu's place and "Compact
controls". It is left out while the table has no room for it. The sizes are in `PhoneChatSizes` (`src/Ms2.Ui/Hud/PhoneChat.cs`),
the places in `PhoneChatTable.cs` beside it. The window of the chat and the opened touch menu, large map or quest list close each other.
With "Original windows" on, the chat is the original's movie and this option does nothing.

These stay, because they are short or lie elsewhere: the boss bar, the notes at the top and the tutorial's bubbles. The
notice while the connection comes back is wide and lies over a few buttons on a narrow screen.

The menu's bottom row of icons is at the edge of the window, as in the original, not at the edge of the safe area. With the
option "HUD aspect limit" that is the edge of the HUD's narrower part, and the buttons and the stick move in with it. The row grows
with the interface size, so with the icons below the skill buttons those go up as far as the large one needs to stay above it.

The buffs and debuffs end on the line of the menu's icons and grow outward, a second row above the first. Their icons are at
least 4.6 mm large and the time in them is 1.7 mm high; when not all find a place, the last one says how many more there are.
A finger held on an icon shows its tooltip until it is lifted.

## Quests and party on a phone

On a phone the quest tracker and the party stand in one corner, at the top left inside the safe area, at one size in
millimetres whatever the interface size is. They are the native parts, with the original's pictures, fonts and colours.
Where a large interface has the boss bar reach into that corner, they stand under the bar.

- Folded, the quests are one strip: the title and the current goal with its count, of the traced quest, else of the newest one.
  A new or finished goal shows there for 4 seconds.
- A tap on the strip opens the list. It ends at a whole quest; an arrow says that more follow, a swipe or the arrows turn the page.
  A tap beside it, or the original's fold button, closes it. A tap on a quest opens its window as a click does, and a long
  press shows the button that takes it off the list.
  A quest that needs more height than a small screen has there reaches over the controls beside it and has the finger until the
  list closes.
- A party of up to four keeps the original's rows. A larger one, and any party beside the open list, has health bars; the names of
  members who are low on health, dead or offline stay, and a long press shows all of them.
- A tap on a member opens the menu of a right click. "Summon Party" and "Create Club" are in it, under the rules of their buttons.
- The goals of a mission or a dungeon show for 8 seconds, then only their head. Its button, with the original's sign for folded goals, shows them again. Where the place is too small for both, the quest
  strip gets lower, down to what a finger needs, then gives way to them.

Opening the list closes the compact controls' menu and buffs and the chat window, and opening one of those closes the list. While
the chat window is open the strip and the goals are away and the members are bars above it. The large map puts the panel away
until it closes.

The open list and the open goals are kept over a field change and a restart. "Compact quests and party" switches the panel;
"Auto" is on for phones only. With "Original windows" the two parts are the original's movies, and the panel is not used.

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

Hold a finger still on another player for half a second to open the menu with invite, trade, whisper and so on, also in a
fight. The same works on a pet and on your own character: it is the right click of the mouse. A thumb that waits where the
stick rests opens nothing, and neither does a finger beside another one. On a phone a short tap on another player opens the
same menu, but not in a fight; tap and hold mean the same player, the one whose figure is nearest to the finger.

In the fishing float game the whole screen is the action key: hold a finger anywhere, and let go.

## Windows

On a phone a window is drawn as large as the screen allows between the camera hole and the rounded corners, in the middle
and dimmed all round, and it does not move. A small box stops growing at a comfortable size. Two windows that belong
together, like the bag and a shop, stand side by side at the size that fits both. A panel about what is beside it, like the
beauty shop, dyeing or the house palettes, grows at its own edge of the screen, with nothing dimmed, and can be moved by its
bar; so does an event's notice, which comes by itself during a fight. The bars and marks that are always there, such as the
menu icons, are no windows and keep their size. On a tablet a window keeps its place and grows until an item slot is at least 7 mm wide, as far as it fits.
The talk with an NPC has a layout of its own on a phone, with nothing dimmed. A window the talk opens, such as enchanting,
stands before it over the whole screen; the cross of the dark talk behind it, or the back key, leaves it. On a tablet it is the desktop's, over the whole
screen with its text and buttons clear of the rounded corners.

| finger | what it does |
|---|---|
| tap | presses the nearest button, slot or row within 3 mm; on a greyed-out button it presses nothing |
| tap on something that buys, sells, deletes or confirms | only when the finger is on it |
| drag on a list | scrolls it, a flick runs on, a tap stops it |
| drag on a figure (character, shop, previews) | turns it; two fingers zoom it. In the design window a long press first moves it |
| two fingers | scroll, also where one finger would drag something |
| hold | shows the tooltip; let go for the menu: "Main action" is the double click, "Other action" the right mouse button |
| hold on a plus or minus | goes on adding or taking away until the finger leaves it |
| hold, then drag | carries an item |
| back key or back gesture | closes the menu, then the keyboard, then the top window; with no window open it opens the game menu |

Two quick taps are two taps, never a double click, so nothing is worn or used by accident. A tap on the dark beside a
window does nothing to it. A tap on a text field opens the phone's keyboard, and its window moves up until the field is above it. That is so for every field, also
before the game: the login, the server list's windows and a new character's name.

"Phone windows" on Auto is on where the on-screen controls can show: a phone (short side under 100 mm) gets the large windows,
a tablet the grown ones, and a PC gets neither. The option counts from the next window on.

## Texts

Tooltips, hints, item descriptions, guides, mails and what NPCs say name the mouse and the keys: "Double-click to open". While
the last input was a finger and the large windows are on, such a text is shown with the words for a finger: a long touch for the
double click and the right button, a tap for the left one, two fingers for the wheel. A key's name behind a button's words
("Accept (Space)") is left out, and so is the key in front of the words beside an npc or an object ("Space Talk"). After a mouse, a keyboard or a pad the next text has the client's words again; one that is on the
screen already keeps its words until it is drawn anew.

- The rules are `src/Ms2.Formats/World/TouchWords*.cs`, one list for all languages. The client's data has no text for a finger,
  so the words are ours. The data and the tables read from it are never changed: a table hands out the swapped text.
- A text keeps the client's words whole when a finger cannot do what it asks for: Shift with a click, the pad's mouse
  mode. So does a sentence that names a key ("Press the Z key"). A loading tip of either kind gives way to another tip.
- The guides' own sentences and key caps do change (`TouchWords.Guide.cs`): a key's cap becomes the touch button with the action's
  name from the key settings, the arrow keys become the stick (the arrows stay drawn), Esc becomes the window's X or the back
  key, Tab a tap on the minimap. A guide keeps its key where a finger has no fixed button: a quickslot by its number, the pad's
  mouse mode. `GuideTouchWordsTests` draws every guide text with a key and looks at its caps.
- `TouchWordsTests` goes through every text of both data sets in every language: none may be half changed, lose a colour or a
  mark, or name the mouse in a way the rules do not know. A new wording fails there; it gets a rule in `Swaps`.

## Options (Controls > Touch)

| option | settings key in `[touch]` | default |
|---|---|---|
| On-screen controls | `touch_mode` (`auto`, `on`, `off`) | `auto` |
| Phone windows | `touch_windows` (`auto`, `on`, `off`) | `auto` |
| Button size | `touch_size` (90 to 150) | 100 |
| Button opacity | `touch_opacity` (30 to 100) | 80 |
| Left-handed layout | `touch_left_handed` | off |
| Menu icons | `touch_menu_side` (0 beside the stick, 1 below the skills) | 0 |
| Compact quests and party | `touch_compact` (0 on a phone only, 1 on, 2 off) | 0 |
| Stay on the skill page | `touch_keep_page` | off |
| Compact controls | `touch_compact_controls` (0 on phones, 1 always, 2 never) | 0 |
| Fade skills after a fight | `touch_fade` | on |
| Return to page 1 | `touch_page_return` | off |
| Drag turns the camera | `touch_camera_drag` | on |
| Compact chat | `touch_compact_chat` (`auto`, `on`, `off`) | `auto`: on for a phone, off for a tablet |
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
- **"Character"** shows attribute points, stats, title and motto in the place of the item. The menu's "Character" opens
  the window with it.

Every action goes through the same controllers as the desktop's windows, so the server gets the same packets.

## The quest journal on a phone

With phone windows the quest journal has a layout of its own too: the quest on the left, the list, and the categories at the right edge.

- **Search:** the magnifier in the title bar opens a field over the list, in place of the tracked count and the options. The open
  list shows the quests whose name has the text, and every quest of a chapter whose name has it. Capitals do not matter, and a half
  typed Korean syllable finds the whole one. The keyboard's Enter puts the keyboard away and keeps the search.
- **Clearing it:** the cross at the field's end brings the list back with the chapters as they were open, and the bar as it was. The
  way back empties the field first, then shuts it, then the window. A chosen quest stays chosen while the search hides it.

The desktop's journal has the same search over its list: Esc empties the field, then leaves it. With "Original windows" on, the
original's journal opens, which has no search.

## The menu of a player on a phone

A tap on a member of the party, a friend, a guild or club member, a name in the chat or a player in the world opens the menu of a
right click. On a phone it is drawn for fingers, with the pictures of the other phone windows; tablets and computers keep the
original's.

- The player's name is on top. Each line is a button at least 7 mm high, and all lines have letters of one size. The lines are the
  original's, in its order, by its conditions, and a tap sends what the original's line sends, once.
- It opens beside the finger, inside the safe area, and gets a second and a third column when the lines do not fit in one. Where a
  long menu has no room beside the finger, it lies so that no line that removes, blocks, leaves or hands over is near the finger.
- A tap beside it or the back key closes it and does nothing else. The second tap of a double tap does not reach it.
- It is closed before a line acts, so a question ("remove this member?") never opens under it.
- A line that is switched off is drawn flat and dark and takes no tap. The original has no such line today: it leaves a line out.

`game/tests/phone_menu.tscn` opens it from places all over the screen and measures it, with the words of every language of the data.

## Trying it at a desktop

Set "On-screen controls" to On. The mouse then is one finger. A key press or a game pad hides the controls, and the
next touch or click brings them back.

`res://tests/touch_controls.tscn` plays scripted touches with several fingers through every page, each kind of aim and an
opened window (`--compact 1`: with the compact controls). `MS2_TOUCH_DPI` sets the screen density the layout is computed for;
without it a window on a monitor is laid out as on a 10 inch tablet (`TouchLayout.ShortSideMm`).
`res://tests/touch_hud.tscn` fills the HUD (quests, party, boss bar, buffs, cast bar, chat) and checks that nothing lies under a
button or on another part, that the menu icons take a tap and leave a drag to the stick, and that everything goes back. It brings its
own quests and party. `--part compact` plays the compact controls (`--boss NPC` puts a boss into its fight), `--part compact-places` measures them for both hands and both menu corners. `--part compact-guests` shows the timers and gauges a field brings, `--chat off` with the original's chat window. `--part hud`, `right` or `left` runs a third of it, so that three can run side by side. `--window-ui=classic` runs it
with the movie's own buffs. `res://tests/touch_align.tscn` measures the drawn buttons: icons and text in the middle,
equal gaps, equal margins.
`--part quests` runs the panel of the quests and the party alone, `--part field-event` an event's entrance and an NPC's side talk while
the phone's chat is closed.
`MS2_TOUCH_SAFE` (`left,top,right,bottom` in pixels) gives the insets of a safe area, such as a camera hole at one end.
`MS2_TOUCH_DEVICE=1` lets a Debug build at a desktop count as a phone or a tablet from the start, by its density.
`MS2_TOUCH_KEYBOARD` (pixels) stands for the phone's keyboard: it is that high while a text field has the keyboard, and the calls that show and
hide it are noted (never the text). `res://tests/text_entry_touch.tscn` taps each kind of field with a finger and checks the kind of keyboard, the length
limit, that the field is above the keyboard, that enter does what the original's does, and that the keyboard goes: by a tap beside the field,
by closing the window, by the back key, and comes again with the next tap. `--part login` and `--part field` run half of it,
`--part off` the fields of the game with the touch controls and the large windows both turned off.
`res://tests/phone_chat.tscn` plays the phone's chat with a finger for both hands: the line, each list, the tabs, typing, the
announcements that wait behind it, the group's invite dialog, and the sizes a finger needs. It needs `--groupchat-fixture`, the group chat to play with. `--fault 5` moves one part 5 pixels and has to fail.
The wider side inset counts on both sides, so the buttons keep their place when the phone is turned round.

`res://tests/dialog_close_all.tscn` with `MS2_DIALOG_TOUCH` (`off`, `phone` or `tablet`) opens every window once and writes its place,
its size in mm and its smallest button to `MS2_DIALOG_TOUCH_OUT`; one that needs the server's data is measured by its movie alone.

`res://tests/phone_bag.tscn` opens the phone's bag in every state and measures each picture: contents in the middle, rows
and edges in line, margins kept, nothing cut or too small for a finger.

## Not covered yet

- Layouts made for a phone, but for the bag, the character window, the quest journal and the menu of a player. The other windows are the original's, only larger, so in the tallest ones some buttons stay smaller than a fingertip.
- The damage meters open where the chat now is. They stay there because the player can drag them, and their place is saved.
- An NPC's side talk at the bottom of the screen can lie over the jump and attack buttons for its few seconds. The buttons
  still take the finger. Where such a notice covers the stick's part of the screen, a drag there is still the stick and a tap is
  the notice's button.
- With the controls for the left hand and a 16:9 screen, or the interface at 150 %, the talk of an NPC at the left edge still opens
  over the quests and some of the skill buttons: no side has free room of its size.
- A chat window split off from the first one stays where it is; a finger scrolls its lines too.
- Moving single buttons.

## Where it is in the code

- `src/Ms2.Ui/Touch`: layout, gesture reader, key holding and touch ownership. No Godot, so the unit tests run it alone.
- `src/Ms2.Ui/Touch/TouchMenu.cs`: the cells and rows of the game menu's icons.
- `src/Ms2.Ui/Touch/TouchHudPlaces.cs`: the table of the HUD's places (part, screen, hand, anchor and offset; the first free
  row counts). A new place is a new row, not code in a controller.
- `game/ui/HudScene.TouchPlaces.cs`: measures the parts, moves them there and back, and scrolls the chat.
- `src/Ms2.Ui/Hud/CompactPanel.cs`: what the quests and the party show in a phone's corner, and who gives way when the room is short.
- `game/ui/HudScene.CompactPanel.cs`: puts the panel there and takes it away.
- `game/ui/HudScene.Touch.cs`: joins them to the HUD, the quick slots and the cast.
- `game/ui/HudScene.TouchCompact.cs`: what the compact controls fold away and open; `game/ui/TouchCorner.cs` draws their menu icon and help.
- `game/ui/PhoneWindows*.cs`: the large windows: their place, the dark behind them, the fingers on them, the back key and the keyboard.
  `game/ui/MovieDialog.Fit.cs` puts one window in its place, `game/ui/FingerMenu.cs` is the menu after a hold,
  `game/ui/TouchDisplay.cs` the screen in mm.
- `src/Ms2.Ui/Touch/Window*.cs`: the sizes (`WindowFit`), what one finger means (`WindowFinger`), what is under it (`WindowTargets`)
  and which movies are windows (`WindowMovies`). No Godot here either.
- `game/ui/TouchView.cs`: draws the controls.
- `game/scripts/movement/TouchInput.cs`: what the stick gives the movement.
- `game/scripts/Field.cs` (`TouchLook`): the camera drag.

## Text entry with the phone's keyboard

A native window's text line is a `NativeTextField` (`src/Ms2.Ui/Hud/NativeTextField.cs`) drawn by a `NativeFieldView`. The
same line takes a desktop keyboard, a desktop input method and the phone's keyboard. A phone needs these beyond a desktop:

- **Asking for the keyboard.** It opens when the player taps a field, and closes when the focus goes. A field that a window gave
  the focus stays quiet until then (`src/Ms2.Ui/KeyboardAsk.cs`), or the keyboard would cover half of what was just opened, the
  login page for one. It opens without a tap where the window is there to type one text (`UiController.OpensKeyboard`: a message
  box, the chats, the name of a player to call home), with a pad in use, and for the next field when Tab or Enter leaves
  one that has it. Enter in a line that stays puts it away.
  A tap on a field that has the focus already counts 80 ms later: a movie reads the mouse every 50 ms, and the keyboard moves the picture
  away from under the press.
- **One place asks for all of them**, `FrontEndPadLayer`, through `SystemKeyboard`: a movie's field, a native window's line and a
  Godot text control, with the text, the length limit and the kind (password, number, several lines, a server's address). A new window needs nothing of
  its own. Godot's `LineEdit` and `TextEdit` would open the keyboard themselves at each focus and give it their text again after each key;
  the layer turns that off as they get the focus.
- **A real keyboard at the phone.** Nothing is opened and nothing moves; the keys go to the field.
- **Secret fields.** The login's password has the password keyboard. A house's password and a room's number are digits and get the
  number keyboard (`KeyboardDigits` where the movie's field would take letters too). Neither learns words, and no log has a field's text.
- **The keyboard's own copy.** Android's keyboard edits a copy of the text and sends the difference as key events: deletes,
  then characters. A corrected word or a changed Korean syllable comes as that too, so the line always holds finished text
  and has nothing to underline there. When the text changes in any other way (sent, history, a link put in, the caret moved
  with a finger) the copy is old, so the keyboard is shown again with the new text (`PadVirtualKeyboard.Follow`).
- **A keyboard the player closed.** The field keeps the focus, so a tap on it is told as a new version of the field
  (`KeyboardVersion`) and shows the keyboard again.
- **No false selection.** Any selection end given to Android counts as a selection, also an empty one; it then sends one
  delete for a whole replaced word. Without a selection the end is -1.
- **The room it takes.** The chat ends above the keyboard, whose height only the phone knows, and a large window moves up by itself
  (`PhoneWindows.Lifts`). For any other field the whole picture goes up as far as needed (`src/Ms2.Ui/KeyboardLift.cs`); the
  3D picture stays. A box for a quantity opens the keyboard only when its number is tapped, not when it opens: its buttons
  are enough.

On a desktop the syllable being composed is in the line, underlined; a button that uses the text finishes it first, and the
characters the system then sends for it are not typed twice.

Only a phone can show: how suggestions and corrections arrive from each keyboard, Korean and Japanese keyboards, the
keyboard's real height and when it reports it, the back key, and showing the keyboard again in the middle of a syllable.
