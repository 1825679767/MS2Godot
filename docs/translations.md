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
2. this folder's `ms2godot.xml`; for `kr`, when its tables are in Korean, then our own Korean texts of the phone windows and the gamepad
   (`src/Ms2.Formats/World/OwnKoreanText.cs`); for the other languages our own texts of the phone pages
   of the npc shop, the black market, the mail and the world map, of the menu after a held finger, of the gamepad and of the first start
   (`src/Ms2.Formats/World/OwnPhoneText.cs`), and for `cn` all our own texts (`src/Ms2.Formats/World/OwnChineseText.cs` has the rest).
   These are machine written: corrections are welcome;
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
| `$s_ms2godot_setup_checking` | Start screen, status line: the UI code of this install is checked |
| `$s_ms2godot_setup_ui` | Start screen, status line: first launch with these files, before the first step is known |
| `$s_ms2godot_setup_movies` | Start screen, status line: the UI movies are read |
| `$s_ms2godot_setup_translating` | Start screen, status line: their code is translated |
| `$s_ms2godot_setup_compiling` | Start screen, status line: that code is compiled |
| `$s_ms2godot_setup_machine` | Start screen, status line: it is compiled for this processor |
| `$s_ms2godot_setup_layouts` | Start screen, status line: the UI layouts are read |
| `$s_ms2godot_setup_images` | Start screen, status line: the UI images are read |
| `$s_ms2godot_setup_players` | Start screen, status line: the character animations are prepared |
| `$s_ms2godot_setup_lamps` | Start screen, status line: the street lamps' lights are read |
| `$s_ms2godot_setup_done` | Start screen, status line: the UI code is ready |
| `$s_ms2godot_setup_graphics` | Cover over the first field after an install, first line: the graphics are prepared (the seconds so far follow it) |
| `$s_ms2godot_setup_opening` | The same cover, second line at first: the game's windows are opened |
| `$s_ms2godot_setup_field` | The same cover, second line after that: the field loads |
| `$s_ms2godot_setup_frames` | The same cover, second line after that: `{0}` = the frames drawn while the graphics compile |
| `$s_ms2godot_language_preparing` | Line at the top of the window while the texts of a language chosen at login or character select are prepared |
| `$s_ms2godot_option_in_game` | The options on a phone, at login: why a page that is off cannot be opened |
| `$s_ms2godot_option_go_there` | The options on a phone: the button of the text size row on the page of the touch controls; it opens the page the setting is on |
| `$s_ms2godot_option_keep` | The options on a phone: the answer that leaves a row as it is |
| `$s_ms2godot_option_reset_row` | The options on a phone, after a finger was held on a row: the question before it goes back to its default |
| `$s_ms2godot_options_next_map` | Notice on OK / Apply in the options when a changed setting takes effect on the next map |
| `$s_ms2godot_options_not_saved` | Notice on OK / Apply in the options when the file with the settings could not be written (read-only, or the disk is full) |
| `$s_ms2godot_option_results` | The search of the options: the head of the list of matches before anything is typed |
| `$s_ms2godot_option_no_match` | The search of the options: nothing matches |
| `$s_ms2godot_option_one_match` | The search of the options: one row matches |
| `$s_ms2godot_option_matches` | The search of the options: how many rows match; `{0}` is the number |
| `$s_ms2godot_option_first_match` | The search of the options: the hover text of the button that goes to the first match |
| `$s_ms2godot_option_filter_keys` | The key list of the options: what stands in the empty filter field |
| `$s_ms2godot_option_filter_clear` | The key list of the options: the hover text of the button that empties the filter field |
| `$s_ms2godot_option_unbind` | The key list of the options: takes the keys off an action |
| `$s_ms2godot_pad_ok` | Windows used with a gamepad: "OK", confirm on a button or tab |
| `$s_ms2godot_pad_restock` | Windows used with a gamepad: "Get new products now?", the question of the shop's restock button |
| `$s_ms2godot_pad_no` | Windows used with a gamepad: "No", the answer of a question that changes nothing |
| `$s_ms2godot_pad_close` | Windows used with a gamepad: "Close", closes the window |
| `$s_ms2godot_pad_back` | Windows used with a gamepad: "Back", puts an item back, closes a list or a question |
| `$s_ms2godot_pad_take` | Windows used with a gamepad: "Take out", confirm on an item of the bank or a storage |
| `$s_ms2godot_pad_track` | Windows used with a gamepad: "Track", shows a quest in the tracker |
| `$s_ms2godot_pad_untrack` | Windows used with a gamepad: "Stop tracking", takes a quest out of the tracker |
| `$s_ms2godot_pad_boss` | Windows used with a gamepad: "Boss rewards", what the boss of a field on the world map leaves |
| `$s_ms2godot_pad_portal` | Windows used with a gamepad: "Go through the portal", the way through the portal of a field on the world map |
| `$s_ms2godot_pad_change` | Windows used with a gamepad: "Change", left and right on a number |
| `$s_ms2godot_pad_type` | Windows used with a gamepad: "Type", confirm on a text field |
| `$s_ms2godot_pad_choose` | Windows used with a gamepad: "Choose", confirm on a line of a list |
| `$s_ms2godot_pad_more` | Windows used with a gamepad: "More", opens the list of what can be done with an item |
| `$s_ms2godot_pad_move` | Windows used with a gamepad: "Pick up", picks an item up to put it on another slot |
| `$s_ms2godot_pad_put` | Windows used with a gamepad: "Put here", puts the picked up item on the slot |
| `$s_ms2godot_pad_tabs` | Windows used with a gamepad: "Tabs", the shoulder buttons go through the tabs |
| `$s_ms2godot_pad_categories` | Windows used with a gamepad: "Categories", the triggers go through the categories |
| `$s_ms2godot_pad_window` | Windows used with a gamepad: "Next window", the right stick's press goes to the next open window |
| `$s_ms2godot_pad_mark` | Windows used with a gamepad: "Mark", marks a letter of the mailbox, or all of its page |
| `$s_ms2godot_pad_unmark` | Windows used with a gamepad: "Remove the mark", takes that mark off |
| `$s_ms2godot_guide_tap_menu` | The arrow of a guide at the folded menu's icon, on a phone: tap the menu (the client's own says click) |
| `$s_ms2godot_touch_main` | The menu after a finger was held on an item in a window: does what a double click does |
| `$s_ms2godot_touch_other` | The same menu: does what the right mouse button does |
| `$s_ms2godot_touch_help_page` | The help shown once with the controls of a phone: a flick along the skills turns their page |
| `$s_ms2godot_touch_help_potion` | The same help: the potion button held down gives the second item |
| `$s_ms2godot_touch_help_menu` | The same help: everything else is behind the menu icon |
| `$s_ms2godot_scale_set` | The line at the top on the first start on a large screen: {0} is the size in percent, {1} and {2} are the game's own names of the options and of their interface page |
| `$s_ms2godot_scale_keep` | Button of that line: keep the size |
| `$s_ms2godot_scale_classic` | Button of that line: go back to the size of 100 percent |
| `$s_ms2godot_community_more` | Friends page for touch: the button that opens the chosen player's menu |
| `$s_ms2godot_community_choose` | Friends page for touch: in the place of the player's buttons while nobody is chosen |
| `$s_ms2godot_quest_track` | The button beside a quest in the quest journal for touch: track the quest |
| `$s_ms2godot_quest_tracked` | The same button of a quest that is tracked |
| `$s_ms2godot_quest_always_tracked` | Why that button cannot be pressed for a quest of a kind the tracker always shows |
| `$s_ms2godot_quest_tracked_quests` | Before the number of tracked quests in the title bar of the quest journal for touch |
| `$s_ms2godot_quest_of` | A number of how many: tracked quests (`3 of 40`), a goal's count |
| `$s_ms2godot_quest_chapter` | How many of a chapter's quests are done |
| `$s_ms2godot_quest_ready` | Under a quest whose goals are all met |
| `$s_ms2godot_map_show` | World map for touch: the button that chooses what the map shows, before the name of the choice |
| `$s_ms2godot_map_locate` | World map for touch: the button that brings the own place into view |
| `$s_ms2godot_map_finds` | World map for touch: over what a search found |
| `$s_ms2godot_map_taxi` | World map for touch: the button that asks for the taxi to a field; its price stands under it |
| `$s_ms2godot_map_air_taxi` | World map for touch: the button that asks for the air taxi, with the number of tickets left |
| `$s_ms2godot_map_boss` | World map for touch: the button that shows a boss's rewards |
| `$s_ms2godot_map_portal` | World map for touch: the button that asks for the way through a field's portal |
| `$s_ms2godot_settings_not_ours` | Import settings: the picked file or folder was not made with Export settings |
| `$s_wedding_affinity_title` | Affection |
| `$s_wedding_affinity_info_tab` | Raising affection |
| `$s_wedding_affinity_info_title` | Ways to raise affection |
| `$s_wedding_affinity_info_history` | Affection record |
| `$s_wedding_affinity_info_desc1` | Affection grows a little each day. These things add to it: |
| `$s_wedding_affinity_info_desc2` | Days together Each day of your marriage adds some.  Both online Adds some when the two of you log in.  Couple message Adds some when one of you writes a new message. |
| `$s_wedding_affinity_info_desc3` | * A day on which one of you does not log in lowers affection. |
| `$s_wedding_billboard_title` | Wedding Board |
| `$s_wedding_billboard_sub_desc` | See which weddings are open to guests and join one. |
| `$s_wedding_billboard_couple` | The couple |
| `$s_wedding_billboard_date` | When |
| `$s_wedding_billboard_hall` | Where |
| `$s_wedding_billboard_attend` | Join |
| `$s_wedding_billboard_refresh` | Reload |
| `$s_wedding_billboard_empty` | No wedding is open to guests right now. |
| `$s_wedding_dialog_title` | Marriage |
| `$s_wedding_dialog_info_tooltip` | Click to see where your affection came from. |
| `$s_wedding_dialog_my_message` | From me |
| `$s_wedding_dialog_partner_message` | From my partner |
| `$s_wedding_dialog_default_message` | Write something here |
| `$s_wedding_dialog_message_save` | Save |
| `$s_wedding_dialog_message_cancel` | Cancel |
| `$s_wedding_dialog_picture_change` | New picture |
| `$s_wedding_dialog_skill_receive` | Get |
| `$s_wedding_dialog_divorce` | Divorce |
| `$s_wedding_dialog_divorce_request_` | A divorce has been requested. |
| `$s_wedding_guest_title` | Add guests |
| `$s_wedding_guest_add` | Add |
| `$s_wedding_guest_tab_select_all` | Select all |
| `$s_wedding_guest_tab_stranger` | Type the name of a character to invite. |
| `$s_wedding_guest_tab_stranger_find` | Search |
| `$s_wedding_invitation_title` | Wedding Invitations |
| `$s_wedding_invitation_date` | When |
| `$s_wedding_invitation_hall` | Where |
| `$s_wedding_invitation_add` | Add |
| `$s_wedding_invitation_send` | Send |
| `$s_wedding_hall_list_title` | Weddings |
| `$s_wedding_hall_list_desc` | Pick the wedding you want to go to. |
| `$s_wedding_hall_list_open` | Starting soon |
| `$s_wedding_hall_list_progress` | Under way |
| `$s_wedding_hall_list_enter` | Enter |
| `$s_weddinghall_enter_message_type1` | Your wedding is about to begin. Step into the hall. |
| `$s_weddinghall_enter_button_type1` | Go in |
| `$s_weddinghall_enter_message_type2` | A wedding you can go to is about to begin. Open the list to pick one. |
| `$s_weddinghall_enter_button_type2` | Show the list |
| `$s_weddinghall_reservation_title` | Book a Wedding Hall |
| `$s_weddinghall_grade_1` | Cozy |
| `$s_weddinghall_grade_2` | Festive |
| `$s_weddinghall_grade_3` | Grand |
| `$s_weddinghall_reservation_item` | Included gifts |
| `$s_weddinghall_reservation_price` | Cost |
| `$s_weddinghall_reservation_publicable` | Who can come |
| `$s_weddinghall_reservation_public` | Anyone: the wedding is shown on the Wedding Board |
| `$s_weddinghall_reservation_private` | Only guests you invite |
| `$s_weddinghall_reservation_schedule_am` | AM |
| `$s_weddinghall_reservation_schedule_pm` | PM |
| `$s_weddinghall_reservation_schedule_tooltip` | A hall can be booked only for the first days after the engagement. |
| `$s_weddinghall_reservation_confirm_hall` | Hall |
| `$s_weddinghall_reservation_confirm_date` | Date and time |
| `$s_weddinghall_reservation_confirm_price` | Cost |
| `$s_weddinghall_reservation_confirm_publicable` | Who can come |
| `$s_weddinghall_reservation_confirm_public` | Anyone: the wedding is shown on the Wedding Board |
| `$s_weddinghall_reservation_confirm_private` | Only guests you invite |
| `$s_weddinghall_reservation_confirm_tooltip` | * Only the one who booked the hall can change or cancel the booking, and not in the last hours before the wedding. * Your partner has to agree before a booking is cancelled. |
| `$s_weddinghall_time_0` | 12:00 |
| `$s_weddinghall_time_1` | 1:00 |
| `$s_weddinghall_time_2` | 2:00 |
| `$s_weddinghall_time_3` | 3:00 |
| `$s_weddinghall_time_4` | 4:00 |
| `$s_weddinghall_time_5` | 5:00 |
| `$s_weddinghall_time_6` | 6:00 |
| `$s_weddinghall_time_7` | 7:00 |
| `$s_weddinghall_time_8` | 8:00 |
| `$s_weddinghall_time_9` | 9:00 |
| `$s_weddinghall_time_10` | 10:00 |
| `$s_weddinghall_time_11` | 11:00 |
| `$s_ugc_image_title_wedding_profile` | Couple Picture |
| `$s_tooltip_ugcupload_wedding_profile_apply` | Couple picture upload: tooltip of the button that uses the picture |
| `$s_mentoring_title` | Mentoring |
| `$s_mentoring_shop` | Shop |
| `$s_mentoring_online` | Online |
| `$s_mentoring_offline` | Offline |
| `$s_mentoring_party_request` | Ask to party |
| `$s_mentoring_find_mentee_notify` | Look for a mentee! |
| `$s_mentoring_mentee_mymentor` | Your mentor |
| `$s_mentoring_mentee_search_mentor` | Choose a mentor |
| `$s_mentoring_mentee_recommend_mentor` | Team up with a mentor and see Maple World together! |
| `$s_mentoring_mentee_coin_desc` | Mentee points today |
| `$s_mentoring_mentee_party_reward` | * Log in each day to earn mentee points. * Clear dungeons and raids for more. Harder ones give more points. |
| `$s_mentoring_mentor_mymentor` | Your mentees |
| `$s_mentoring_mentor_search_mentor` | Look for a mentee |
| `$s_mentoring_mentor_coin_desc` | Mentor points today |
| `$s_mentoring_mentor_party_reward` | * Clear dungeons and raids together with your mentee to earn mentor points. * Other returning players in your party give a small part of that. |
| `$s_mentoring_register_button` | Sign up |
| `$s_mentoring_register_mentee_user` | Each account can sign up one returning character. Sign up this one? |
| `$s_mentoring_register_mentor_user` | Each account can sign up one mentor. Sign up this character? |
| `$s_mentoring_buff_name` | Welcome Back |
| `$s_mentoring_buff_desc` | Good to have you back! The buff works while a returning character is in your party, on your channel and on your map. |
| `$s_mentoring_reward_title` | Rewards |
| `$s_mentoring_reward_coin` | Points |
| `$s_mentoring_reward_button` | Collect |
| `$s_mentoring_mission_reset` | For seven days, a new mentee mission opens at midnight. |
| `$s_mentoring_mission_day1` | Day 1 |
| `$s_mentoring_mission_day2` | Day 2 |
| `$s_mentoring_mission_day3` | Day 3 |
| `$s_mentoring_mission_day4` | Day 4 |
| `$s_mentoring_mission_day5` | Day 5 |
| `$s_mentoring_mission_day6` | Day 6 |
| `$s_mentoring_mission_day7` | Day 7 |
| `$s_mentoring_invite_mentee_page_title` | Invitations |
| `$s_mentoring_invite_mentee_desc` | Mentors who would like you as their mentee are listed here. |
| `$s_mentoring_invite_mentee_candidate_mento` | Mentors who invited you |
| `$s_mentoring_invite_mentee_renderer_accept` | Accept |
| `$s_mentoring_invite_mentee_renderer_reject` | Refuse |
| `$s_mentoring_invite_mentor_page_title` | Look for a Mentee |
| `$s_mentoring_invite_mentor_recommend_mentee` | Suggested mentees |
| `$s_mentoring_invite_mentor_invite_custom` | Invite someone by name |
| `$s_mentoring_invite_mentor_invite_button` | Invite |
| `$s_mentoring_invite_mentor_renderer_invite` | Invite |
| `$s_mentoring_invite_renderer_whisper` | Whisper |
| `$s_collect_item_group_event_dialog_guide` | Cores drop from monsters and also turn up while you fish or play music. Spend them on your badge to raise its bonus stats. |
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
| `$s_ms2godot_bag_more` | Bag on a phone: "More", button or menu row of a chosen item; guild page: the button that opens a player's menu |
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
| `$s_ms2godot_skill_put` | Skills on a phone: "Put in a slot", button of a chosen skill: the next tap says which quick slot |
| `$s_ms2godot_skill_move` | Skills on a phone: "Move to another slot", button of a chosen skill that is in a quick slot already |
| `$s_ms2godot_skill_take_out` | Skills on a phone: "Remove from slot", button of a tapped quick slot |
| `$s_ms2godot_skill_tap_place` | Skills on a phone: "Tap a slot", said while a skill waits for its quick slot |
| `$s_ms2godot_skill_swap` | Skills on a phone: "Tap another slot to swap", said while a skill of a quick slot waits for another one |
| `$s_ms2godot_skill_page` | Skills on a phone: "Page {0}", tab over the quick slots; {0} is the page's number |
| `$s_ms2godot_skill_same_places` | Skills on a phone: "Sizes and arrangement as in play.", under the quick slots, which look as the touch controls have them |
| `$s_ms2godot_skill_empty_place` | Skills on a phone: "This slot is empty. Choose a skill, then 'Put in a slot'.", said at a tap on an empty quick slot |
| `$s_ms2godot_skill_fixed_place` | Skills on a phone: "This slot cannot be changed now.", said on a button that cannot be used now |
| `$s_ms2godot_skill_passive` | Skills on a phone: "A passive skill always works. It needs no slot.", said on 'Put in a slot' of a passive skill |
| `$s_ms2godot_skill_learn_first` | Skills on a phone: "Learn this skill first.", said on 'Put in a slot' of a skill without a level |
| `$s_ms2godot_skill_save_first` | Skills on a phone: "Save the skills first.", said on 'Put in a slot' of a skill whose first level is not saved |
| `$s_ms2godot_skill_not_now` | Skills on a phone: "Not possible now.", said on a button that cannot be used now |
| `$s_ms2godot_skill_not_learnt` | Skills on a phone: "Not learned yet", under the name of a skill without a level |
| `$s_ms2godot_skill_level` | Skills on a phone: "Skill level", over the buttons that take a level off a skill or add one |
| `$s_ms2godot_skill_no_lower` | Skills on a phone: "This level cannot be taken back.", said on '-1' |
| `$s_ms2godot_skill_no_raise` | Skills on a phone: "This is the highest level.", said on '+1' |
| `$s_ms2godot_skill_no_points` | Skills on a phone: "No skill points left.", said on '+1' and on the presets' button |
| `$s_ms2godot_skill_no_reset` | Skills on a phone: "No skill points to take back.", said on the reset button |
| `$s_ms2godot_skill_no_save` | Skills on a phone: "Nothing to save.", said on the save button |
| `$s_ms2godot_skill_add_build` | Skills on a phone: "Add a build", button that adds one more tab of skills |
| `$s_ms2godot_skill_choose` | Skills on a phone: "Choose a skill", in the empty details |
| `$s_ms2godot_shop_not_now` | Shop on a phone: "Not possible now.", why a button is grey when the game gives no reason of its own |
| `$s_ms2godot_shop_locked` | Shop on a phone: "This item is locked.", why a locked item cannot be sold |
| `$s_ms2godot_shop_wait` | Shop on a phone: "One moment, please.", why the buttons are grey while the server's answer is awaited |
| `$s_ms2godot_shop_price_changed` | Shop on a phone: "The price has changed. Please look again.", said instead of buying when the price is another one than the one shown |
| `$s_ms2godot_shop_price` | Shop on a phone: "Price", word left of the price of a chosen product |
| `$s_ms2godot_shop_total` | Shop on a phone: "Total", the same, when more than one can be bought at once |
| `$s_ms2godot_shop_you_get` | Shop on a phone: "You get", word left of what the shop pays for the chosen item |
| `$s_ms2godot_shop_your_money` | Shop on a phone: "You have", heading of the list of the player's currencies |
| `$s_ms2godot_shop_take` | Shop on a phone: "OK", button that takes the number typed for the amount |
| `$s_ms2godot_shop_try_on` | Shop on a phone: "Try on", button that shows the product on the character |
| `$s_ms2godot_shop_recipe` | Shop on a phone: "Recipe", button that opens the recipe list of a maid's product |
| `$s_ms2godot_shop_empty` | Shop on a phone: "Nothing here.", an empty list |
| `$s_ms2godot_shop_none_found` | Shop on a phone: "Nothing found.", an empty list after a search |
| `$s_ms2godot_shop_restocks` | Shop on a phone: "New goods soon", below the goods, when the time to the restock is over |
| `$s_ms2godot_shop_time_days` | Shop on a phone: "New goods: {0} d {1} h", time to the restock: days and hours |
| `$s_ms2godot_shop_time_hours` | Shop on a phone: "New goods: {0} h {1} min", time to the restock: hours and minutes |
| `$s_ms2godot_shop_time_minutes` | Shop on a phone: "New goods: {0} min", time to the restock: minutes |
| `$s_ms2godot_market_own` | Black market on a phone: "My listings", tab of what the player has on sale, beside the bag |
| `$s_ms2godot_market_not_taken` | Black market on a phone: "This item cannot be sold on the Black Market.", after a tap on an item of the bag that cannot be |
| `$s_ms2godot_server_connect` | The big button of the server page before the login: connect to the chosen server |
| `$s_ms2godot_server_single` | Its button to play alone, without a server |
| `$s_ms2godot_server_add` | Button: add a server to the list; also the button of the dialog that adds it |
| `$s_ms2godot_server_add_title` | Title of the dialog that adds a server |
| `$s_ms2godot_server_edit_title` | Title of the dialog that changes a saved server |
| `$s_ms2godot_server_address` | Column head and field label: the internet address of a server |
| `$s_ms2godot_server_address_hint` | What the empty address field shows: the form of an address, a host name, a colon and the port number |
| `$s_ms2godot_server_game` | Column head: which game version a server runs, Korean or global |
| `$s_ms2godot_server_signal` | Column head: how well a server can be reached |
| `$s_ms2godot_server_korean` | A server of the Korean version |
| `$s_ms2godot_server_global` | A server of the global version |
| `$s_ms2godot_server_chinese` | Name of the Chinese game files; no server runs that version here |
| `$s_ms2godot_server_files_chinese` | Under the list, while Chinese game files are used: which servers they work with |
| `$s_ms2godot_server_checking` | State of a server that has not answered yet |
| `$s_ms2godot_server_up` | State of a server that answers |
| `$s_ms2godot_server_down` | State of a server that does not answer |
| `$s_ms2godot_server_ms` | The time a server took to answer, {0} is the number of milliseconds |
| `$s_ms2godot_server_last` | Mark of the server that was used last |
| `$s_ms2godot_server_empty` | In the middle of the empty server list |
| `$s_ms2godot_server_empty_hint` | Under it: what to do |
| `$s_ms2godot_server_ask_remove` | Question before a server is removed, {0} is its name |
| `$s_ms2godot_server_ask_quit` | Question before the program ends |
| `$s_ms2godot_server_ask_down` | Question before connecting to a server that did not answer, {0} is its name |
| `$s_ms2godot_server_streamer` | Why a server cannot be edited: its address would show on the stream |
| `$s_ms2godot_server_no_name` | Error in the dialog: the name is empty |
| `$s_ms2godot_server_no_address` | Error in the dialog: the address is empty |
| `$s_ms2godot_server_one_colon` | Error in the dialog |
| `$s_ms2godot_server_no_host` | Error in the dialog |
| `$s_ms2godot_server_host_spaces` | Error in the dialog |
| `$s_ms2godot_server_bad_port` | Error in the dialog |
| `$s_ms2godot_server_gone` | Error in the dialog |
| `$s_ms2godot_server_not_saved` | Under the list, after a change |
| `$s_ms2godot_server_not_read` | Under the list, after a change |
| `$s_ms2godot_server_choose` | Under the list: a button needs a chosen server |
| `$s_ms2godot_server_files` | Field label in the dialog of a server: which folder of game files it is played with |
| `$s_ms2godot_server_files_default` | The value there for the folder all servers use, and the button back to it |
| `$s_ms2godot_server_files_pick` | The button there that opens the choice of a folder |
| `$s_ms2godot_server_files_own` | In the list while streaming, instead of the folder: the server has its own game files |
| `$s_ms2godot_server_files_hint` | In the dialog after a folder was chosen |
| `$s_ms2godot_server_files_checking` | Under the list and in the dialog, while a folder is read |
| `$s_ms2godot_server_files_of` | Under the list, {0} is one of the next six texts: why the folder of a server cannot be used |
| `$s_ms2godot_server_files_none` | Why a folder of game files cannot be used; the setup screen says it too |
| `$s_ms2godot_server_files_gone` | The same |
| `$s_ms2godot_server_files_no_xml` | The same |
| `$s_ms2godot_server_files_no_model` | The same |
| `$s_ms2godot_server_files_unread` | The same |
| `$s_ms2godot_server_files_part` | The same: an archive that is split into parts lacks one |
| `$s_ms2godot_server_ask_global` | Question before connecting with game files of the other version, {0} is the server's name |
| `$s_ms2godot_server_ask_korean` | The same |
| `$s_ms2godot_server_ask_chinese` | The same: Chinese files on a global server |
| `$s_ms2godot_server_restarting` | Under the list, while the game starts itself again, {0} is the server's name |
| `$s_ms2godot_server_ask_close` | Question where the game cannot start itself again, {0} is the server's name |
| `$s_ms2godot_server_close` | The button of that question that ends the program |
| `$s_ms2godot_server_not_started` | Under the list |
| `$s_ms2godot_guild_choose` | Phone guild page: beside a list with nothing chosen in it |
| `$s_ms2godot_guild_none` | Phone guild page: in place of an empty list |
| `$s_ms2godot_guild_no_right` | Phone guild page: a button the player's rank may not use |
| `$s_ms2godot_guild_memo` | Phone guild page: the button that writes the player's own note in the member list |
| `$s_ms2godot_mail_wait` | Phone mail, party and guild pages: a second button while the server has not answered the first |
| `$s_ms2godot_mail_tick_first` | Phone mail page: collect or delete with no letter ticked |
| `$s_ms2godot_mail_no_ticks` | Phone mail page: "all" on a page whose letters cannot be ticked |
| `$s_ms2godot_mail_first_page` | Phone mail, party and guild pages: the page button at the first page |
| `$s_ms2godot_mail_last_page` | Phone mail, party and guild pages: the page button at the last page |
| `$s_ms2godot_mail_no_answer` | Phone mail page: reply to a letter of the game |
| `$s_ms2godot_mail_nothing_inside` | Phone mail page: collect on a letter with nothing in it |
| `$s_ms2godot_mail_offer_runs` | Phone mail page: delete on an offer that still runs |
| `$s_ms2godot_trade_open` | Phone trade page: the ground at my name while my side is not locked |
| `$s_ms2godot_trade_changed` | Phone trade page: the same at the partner's name after a change behind my lock |
| `$s_ms2godot_trade_they_changed` | Phone trade page: a note when the partner changes something behind my lock; mine may still be on |
| `$s_ms2godot_trade_mine_locked` | Phone trade page: why nothing can be moved, and the lock button, while my side is locked |
| `$s_ms2godot_trade_both_first` | Phone trade page: the last button before both sides are locked |
| `$s_ms2godot_trade_mesos` | Phone trade page: the title over the number pad |
| `$s_ms2godot_trade_put_in` | Phone trade page: the button of an item of the bag |
| `$s_ms2godot_trade_take_back` | Phone trade page: the button of an item on my side |
| `$s_ms2godot_trade_is_in` | Phone trade page: why an item of the bag cannot be put in |
| `$s_ms2godot_trade_open_bag` | Phone trade page: the button in the bag's place when the bag was closed |
| `$s_ms2godot_party_listed` | Phone party search: why the listing that stands cannot be changed |

The full English text of each key is in `src/Ms2.Formats/World/GameStrings.cs` (`OwnFlashText`) and `OwnDialogText.cs` beside it. A test checks that every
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
