# Translating MS2Godot's own text

Almost all text the client shows comes from the game data's string tables, so it already follows the language picked
under Options > Language. A few features are ours and not the original client's: their text has no row in any data set.
This page describes the file that translates that text and how a patch package carries it.

## The file

One file per string folder: `Xml/string/<folder>/ms2godot.xml` in the data. The folder is the language's string folder:

| Language   | Folder |
|------------|--------|
| Korean     | `kr`   |
| Japanese   | `jp`   |
| English    | `en`   |
| Chinese    | `cn`   |
| French     | `fr`   |
| German     | `de`   |
| Portuguese | `pt`   |
| Spanish    | `es`   |

The rows use the same format as the data's `korflash.xml`:

```xml
<?xml version="1.0" encoding="utf-8"?>
<ms2>
  <key id="$s_ms2godot_language_next_scene" value="Die neue Sprache gilt ab dem nächsten Wechsel zur Charakterauswahl."/>
  <key id="$s_unlimited_enchant_dialog_retry" value="Erneut versuchen"/>
</ms2>
```

- `id` is the key, `value` the text. The file is UTF-8.
- `\n` in a value is a line break. Values may hold the same `<FONT ...>` markup the data's rows use (escaped as `&lt;`
  and `&gt;` inside the attribute, like `korflash.xml`).
- A row may carry `locale="..."`: it is then read only for that locale. A row without one is read for every locale.
- A row with no value, an empty value, or the key itself as its value is skipped, so the next text in the order below
  shows instead of the key.
- Later rows with the same key replace earlier ones.

## Which text wins

For each key the client takes the first of:

1. the folder's own string tables (`korflash.xml`, `usmsubtitletext.xml`, `stringmovie.xml`) from the data;
2. this folder's `ms2godot.xml`;
3. the `kr` folder's tables (rows in Korean are skipped outside the `kr` folder), or for `kr` the `en` folder's;
4. the built-in English text below.

So the data's own text always wins: the file only fills keys the data lacks. A data set that carries a row for one of
these keys (the KMS data has the Limit Break rows, for example) keeps its own text.

## The keys

| Key | English |
|-----|---------|
| `$s_inventory_unlimited_enchant` | Limit Break (bag button) |
| `$s_inventory_unlimited_enchant_tooltip` | Limit Break bag button tooltip |
| `$s_inventory_unlimited_enchant_disable_tooltip` | Limit Break bag button tooltip, button off |
| `$s_unlimited_enchant_dialog_title` | Limit Break dialog title |
| `$s_unlimited_enchant_dialog_notice` | Limit Break dialog notice line |
| `$s_unlimited_enchant_dialog_desc` | Limit Break dialog description |
| `$s_unlimited_enchant_dialog_enchant` | Limit Break dialog button |
| `$s_unlimited_enchant_dialog_retry` | Limit Break dialog retry button |
| `$s_ms2godot_language_next_scene` | Notice after a language change in the field: the new language applies from the next visit to character select |
| `$s_ms2godot_language_preparing` | Line at the top of the window while the texts of a language chosen at login or character select are prepared |
| `$s_ms2godot_options_next_map` | Notice on OK / Apply in the options when a changed setting takes effect on the next map |
| `$s_ms2godot_quest_track` | The button beside a quest in the quest journal for touch: track the quest |
| `$s_ms2godot_quest_tracked` | The same button of a quest that is tracked |
| `$s_ms2godot_quest_always_tracked` | Why that button cannot be pressed for a quest of a kind the tracker always shows |
| `$s_ms2godot_quest_tracked_quests` | Before the number of tracked quests in the title bar of the quest journal for touch |
| `$s_ms2godot_quest_of` | A number of how many: tracked quests (`3 of 40`), a goal's count |
| `$s_ms2godot_quest_chapter` | How many of a chapter's quests are done |
| `$s_ms2godot_quest_ready` | Under a quest whose goals are all met |
| `$s_ms2godot_settings_not_ours` | Import settings: the picked file or folder was not made with Export settings |
| `$s_ms2godot_bag_trade` | Bag on a phone: "Trade", the main button of a chosen item |
| `$s_ms2godot_bag_sell` | Bag on a phone: "Sell", the main button of a chosen item |
| `$s_ms2godot_bag_equip` | Bag on a phone: "Equip", the main button of a chosen item |
| `$s_ms2godot_bag_use` | Bag on a phone: "Use", the main button of a chosen item |
| `$s_ms2godot_bag_store` | Bag on a phone: "Store", the main button of a chosen item |
| `$s_ms2godot_bag_dress` | Bag on a phone: "Put on", the main button of a chosen item |
| `$s_ms2godot_bag_add` | Bag on a phone: "Add", the main button of a chosen item |
| `$s_ms2godot_bag_register` | Bag on a phone: "Register", the main button of a chosen item |
| `$s_ms2godot_bag_name` | Bag on a phone: "Name it", the main button of a chosen pet |
| `$s_ms2godot_bag_open` | Bag on a phone: "Open", the main button of a chosen item |
| `$s_ms2godot_bag_read` | Bag on a phone: "Read", the main button of a chosen item |
| `$s_ms2godot_bag_learn` | Bag on a phone: "Learn", the main button of a chosen item |
| `$s_ms2godot_bag_no_trade` | Bag on a phone: "This item cannot be traded.", said on the main button when it cannot be used |
| `$s_ms2godot_bag_no_sell` | Bag on a phone: "This item cannot be sold.", said on the main button when it cannot be used |
| `$s_ms2godot_bag_no_store` | Bag on a phone: "This item cannot be stored.", said on the main button when it cannot be used |
| `$s_ms2godot_bag_no_dress` | Bag on a phone: "The mannequin cannot wear this item.", said on the main button when it cannot be used |
| `$s_ms2godot_bag_no_donate` | Bag on a phone: "This item cannot be donated.", said on the main button when it cannot be used |
| `$s_ms2godot_bag_no_dismantle` | Bag on a phone: "This item cannot be dismantled.", said on the main button when it cannot be used |
| `$s_ms2godot_bag_no_lock` | Bag on a phone: "This item cannot be locked.", said on the main button when it cannot be used |
| `$s_ms2godot_bag_no_register` | Bag on a phone: "This item cannot be registered.", said on the main button when it cannot be used |
| `$s_ms2godot_bag_no_play` | Bag on a phone: "This item cannot be played here.", said on the main button when it cannot be used |
| `$s_ms2godot_bag_search` | Bag on a phone: "Enter search terms", the empty search field |
| `$s_ms2godot_bag_merets` | Bag on a phone: "Merets", the list behind the meret amount |
| `$s_ms2godot_bag_more` | Bag on a phone: "More", button or menu row of a chosen item |
| `$s_ms2godot_bag_character` | Bag on a phone: "Character", button under the character |
| `$s_ms2godot_bag_wardrobe` | Bag on a phone: "Wardrobe", button under the character |
| `$s_ms2godot_bag_choose` | Bag on a phone: "Choose an item", shown while no item is chosen |
| `$s_ms2godot_bag_this_one` | Bag on a phone: "This one", the two sides of the comparison with the worn item |
| `$s_ms2godot_bag_equipped` | Bag on a phone: "Equipped", the two sides of the comparison with the worn item |
| `$s_ms2godot_bag_take_off` | Bag on a phone: "Take off", button or menu row of a chosen item |
| `$s_ms2godot_bag_only_equipped` | Bag on a phone: "Only on the equipped one", heading in the comparison with the worn item |
| `$s_ms2godot_bag_quick_slot` | Bag on a phone: "Quick slot", button or menu row of a chosen item |
| `$s_ms2godot_bag_preview` | Bag on a phone: "Preview", button or menu row of a chosen item |
| `$s_ms2godot_bag_link` | Bag on a phone: "Link in chat", button or menu row of a chosen item |
| `$s_ms2godot_bag_move` | Bag on a phone: "Move", button or menu row of a chosen item |
| `$s_ms2godot_bag_drop` | Bag on a phone: "Drop", button or menu row of a chosen item |
| `$s_ms2godot_bag_keep` | Bag on a phone: "Keep", the answer that does not drop the item, where the game has no word for "No" |
| `$s_ms2godot_bag_place` | Bag on a phone: "Tap a place", said while an item waits for the place it goes to |
| `$s_ms2godot_bag_not_now` | Bag on a phone: "Not possible now", said on a button that cannot be used now |
| `$s_ms2godot_bag_points` | Bag on a phone: "Attribute points", the character's attribute points |
| `$s_ms2godot_bag_no_points` | Bag on a phone: "No attribute points left", the character's attribute points |
| `$s_ms2godot_bag_reset` | Bag on a phone: "Reset", the character's attribute points |
| `$s_ms2godot_bag_no_reset` | Bag on a phone: "No attribute points to reset", the character's attribute points |
| `$s_ms2godot_bag_picture` | Bag on a phone: "Take picture", the menu behind Character |
| `$s_ms2godot_bag_title` | Bag on a phone: "Title", the menu behind Character |
| `$s_ms2godot_bag_motto` | Bag on a phone: "Motto", the menu behind Character |
| `$s_ms2godot_bag_portrait` | Bag on a phone: "Portrait", the menu behind Character |
| `$s_ms2godot_bag_insignia` | Bag on a phone: "Insignia", the menu behind Character |
| `$s_ms2godot_bag_news` | Bag on a phone: "News", the menu behind Character |
| `$s_ms2godot_bag_wedding` | Bag on a phone: "Wedding", the menu behind Character |
| `$s_ms2godot_bag_guide` | Bag on a phone: "Guide", the menu behind Character |

The full English text of each key is in `src/Ms2.Formats/World/GameStrings.cs` (`OwnFlashText`). A test checks that every
key there is listed in this table.

## Shipping a translation in a patch package

The bring-your-own-data patch tool (`m2d patch`) builds the file from a patch file. A German example:

```
patch ms2godot-de
made-for KMS2 KR Live client Data/Xml.m2d
file Xml/string/de/ms2godot.xml new
row key[id=$s_ms2godot_language_next_scene] <key id="$s_ms2godot_language_next_scene" value="Die neue Sprache gilt ab dem nächsten Wechsel zur Charakterauswahl."/>
row key[id=$s_unlimited_enchant_dialog_retry] <key id="$s_unlimited_enchant_dialog_retry" value="Erneut versuchen"/>
```

The lines are the patch tool's own ops:

- `file <path> new` starts the file with an empty `<ms2>` root. The tool stops if the player's data already has a file
  at that path.
- `row <selector> <element>` puts the element in the file: it replaces the one row the selector matches, or adds it when
  none does. `key[id=...]` matches the `key` row with that `id`.

Run the tool with `--repack` so the file goes into the patched `Xml.m2d`: MS2Godot reads string files from the packs
only, not from loose files.

## Rules for contributed text

- Only text you wrote yourself goes into a patch file.
- Text from an official client (another region's data) is never pasted into a patch. Take it with the tool's copy ops
  (`copy-row`, `copy-attr`, `copy-text`), which read it from the player's own data at build time, so the package holds
  no official text.
- Keep the meaning of the English row; keep markup and `\n` breaks where the English has them.

## When a language change shows

Options > Language switches the client's text without a restart on the login screen and at character select: the
screen rebuilds in the new language, and so does everything the next field shows (quests, npc talks and names, items and
item sets, trophies, mail, the maps, field missions, loading tips, key names). In the field the new language applies from
the next visit to character select or the login screen, and the client says so; until then the field stays in the old
language as a whole.

The tables that were in use are read again in the background right after the switch. A screen that needs one before it is
ready waits for that read; it never shows the old language.

A voice language change still needs a restart.
