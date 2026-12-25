namespace Ms2.Formats.Options;

/// <summary>The hover tooltips of our option rows, by settings key, in the client's tooltip form (gameoption movie,
/// tooltipData text): one sentence of what the row does, then a yellow line with its default and any caveat.</summary>
public static class OptionTooltips
{
    static readonly Dictionary<string, string> Texts = new(StringComparer.Ordinal)
    {
        ["camera_fov"] = "Widens or narrows the field camera's view angle.\n\n<FONT color='#FFD200' >Default: 0 (the original's angle). Range -15 to +45.</FONT>",
        ["camera_zoom_max"] = "Lets the follow camera zoom out further than the original limit.\n\n<FONT color='#FFD200' >Default: 100% (the original's range).</FONT>",
        ["quick_prop_fade"] = "Trees and props between you and the camera fade out sooner.\n\n<FONT color='#FFD200' >Default: On. Off = the original's fade timing.</FONT>",
        ["smooth_camera_switch"] = "Removes the edge flicker when a scene camera starts, and blends into boss framing.\n\n<FONT color='#FFD200' >Default: On. Off = the original's hard cut.</FONT>",
        ["smooth_camera_cuts"] = "After a scene camera ends, the camera glides back behind you in 0.3 s.\n\n<FONT color='#FFD200' >Default: Off. Off = the original's instant jump back.</FONT>",
        ["mount_glide_camera"] = "Pulls the camera back on tall mounts and while gliding so you see more.\n\n<FONT color='#FFD200' >Default: Off. Off = the original's framing.</FONT>",
        ["void_fall_fade"] = "Fades the screen out when you fall off the map.\n\n<FONT color='#FFD200' >Default: Off. Off = the original, no fade.</FONT>",
        ["camera_smooth_collision"] = "At walls the camera slides in and back out, and keeps your zoom level.\n\n<FONT color='#FFD200' >Default: Off. Off = the original's snap in at walls.</FONT>",
        ["camera_smooth_follow"] = "The camera follows at an even pace without small jumps.\n\n<FONT color='#FFD200' >Default: Off. Off = the original's follow.</FONT>",
        ["camera_zoom_no_stop"] = "Zooms out to the far limit in one go, without the stop before the last step.\n\n<FONT color='#FFD200' >Default: Off. Off = the original's stop.</FONT>",
        ["camera_mouse_sensitivity"] = "Speed of mouse wheel zoom and free camera look.\n\n<FONT color='#FFD200' >Default: 100% (the original's speed).</FONT>",
        ["camera_mouse_invert_y"] = "Swaps up and down for mouse look in the free and photo cameras.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["ground_snap"] = "Your feet stay on stairs and slopes when you run down them, instead of hopping.\n\n<FONT color='#FFD200' >Default: On. Off = the original's hops.</FONT>",
        ["ceiling_bump"] = "A jump that hits a low ceiling starts falling at once.\n\n<FONT color='#FFD200' >Default: Off. Off = the original, which slides along the ceiling.</FONT>",
        ["stair_smooth"] = "Your character and the camera glide over stair steps instead of popping up.\n\n<FONT color='#FFD200' >Default: On. Off = the original's step pops.</FONT>",
        ["opposite_keys_last_wins"] = "When you hold left and right (or up and down), the key pressed last moves you.\n\n<FONT color='#FFD200' >Default: Off. Off = the original, where the keys cancel out.</FONT>",
        ["crisp_diagonal_release"] = "Skips the short diagonal hold when you let go of two direction keys.\n\n<FONT color='#FFD200' >Default: Off. Off = the original's 50 ms hold.</FONT>",
        ["responsive_rope"] = "On ropes and ladders you turn at once, and holding Up grabs a rope.\n\n<FONT color='#FFD200' >Default: Off. Off = the original's rope handling.</FONT>",
        ["camera_pad_sensitivity"] = "Speed of right stick camera zoom.\n\n<FONT color='#FFD200' >Default: 100%.</FONT>",
        ["camera_pad_invert_y"] = "Swaps up and down on the right stick.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["pad_dead_zone"] = "How far the stick must move before the game reads it.\n\n<FONT color='#FFD200' >Default: 20%. Raise it if your character drifts.</FONT>",
        ["original_stick_deadzone"] = "Uses the original square dead zone, checked per axis, instead of a round one.\n\n<FONT color='#FFD200' >Default: Off. On = the original.</FONT>",
        ["pad_rumble_strength"] = "Game pad vibration strength. 0% turns rumble off.\n\n<FONT color='#FFD200' >Default: 100%.</FONT>",
        ["pad_radial"] = "Hold the left stick button for a wheel of quick slots, emotes and calls.\n\n<FONT color='#FFD200' >Default: On. The original had no wheel.</FONT>",
        ["pad_prompt_style"] = "Which button art the game pad prompts use.\n\n<FONT color='#FFD200' >Default: Original (the game's own art for your pad).</FONT>",
        ["touch_mode"] = "Shows a stick, skill buttons and action buttons on the screen. A key or a gamepad hides them until the next touch.\n\n<FONT color='#FFD200' >Default: Auto (on for a touch device). On also shows them at a desktop, where the mouse is one finger.</FONT>",
        ["touch_windows"] = "Draws windows large enough for a finger, the bag and the npc talk in a layout of their own. A window that is open keeps its form.\n\n<FONT color='#FFD200' >Default: Auto (large on a phone, somewhat larger on a tablet, off at a desktop). On also uses the phone's windows at a desktop.</FONT>",
        ["touch_size"] = "Size of the on-screen stick and buttons.\n\n<FONT color='#FFD200' >Default: 100%. Range 90 to 150%.</FONT>",
        ["touch_opacity"] = "How solid the on-screen controls are drawn.\n\n<FONT color='#FFD200' >Default: 80%. Range 30 to 100%.</FONT>",
        ["touch_left_handed"] = "Swaps the sides: the skill buttons on the left, the stick on the right.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["touch_menu_side"] = "The corner of the game menu's icons: the stick's, which leaves the other one to the skill buttons, or under the skill buttons.\n\n<FONT color='#FFD200' >Default: Beside the stick.</FONT>",
        ["touch_compact"] = "The quest tracker folds to the traced quest and its goal, below the party's members. A tap opens the whole list, a tap beside it closes it. It needs the native windows (Original windows off).\n\n<FONT color='#FFD200' >Default: Auto (on for a phone, off for a tablet). Off = the original's places and sizes.</FONT>",
        ["touch_keep_page"] = "The skill buttons stay on the page you turned to.\n\n<FONT color='#FFD200' >Default: Off. Off = back to the first page after a cast or 3 seconds.</FONT>",
        ["touch_compact_controls"] = "Shows less on the screen: one menu icon, a small map, six skills on four pages round a large attack button, and at most five buffs. Tap the menu, the map or the health globe for the rest.\n\n<FONT color='#FFD200' >Default: On phones. Tablets have the full version.</FONT>",
        ["touch_fade"] = "The skill buttons of the compact controls go faint 3 seconds after a fight. A touch on one works at once.\n\n<FONT color='#FFD200' >Default: On. Off = always shown.</FONT>",
        ["touch_page_return"] = "The compact controls go back to the first skill page 5 seconds after the last skill.\n\n<FONT color='#FFD200' >Default: Off. Off = the page you turned to stays.</FONT>",
        ["touch_camera_drag"] = "A drag on a free place turns the camera around you. Two fingers zoom in and out.\n\n<FONT color='#FFD200' >Default: On. The original has a fixed direction on each map; Off keeps it.</FONT>",
        ["touch_compact_chat"] = "The chat is one line and a button until you tap it. Group chats are tabs of it.\n\n<FONT color='#FFD200' >Default: Auto (on for a phone, off for a tablet). Off = the original's chat windows.</FONT>",
        ["touch_item1"] = "The quick slot of the first small button above the skills.\n\n<FONT color='#FFD200' >Default: Next item (the first quick slot that holds an item).</FONT>",
        ["touch_item2"] = "The quick slot of the second small button above the skills.\n\n<FONT color='#FFD200' >Default: Next item (the second quick slot that holds an item).</FONT>",
        ["touch_chain_place"] = "Turns one skill button into a chain button: each press uses the first of its slots that is ready. One press is one use.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["touch_chain1"] = "The quick slot the chain button tries first.\n\n<FONT color='#FFD200' >Default: None.</FONT>",
        ["touch_chain2"] = "The quick slot the chain button tries second.\n\n<FONT color='#FFD200' >Default: None.</FONT>",
        ["touch_chain3"] = "The quick slot the chain button tries third.\n\n<FONT color='#FFD200' >Default: None.</FONT>",
        ["touch_chain4"] = "The quick slot the chain button tries last.\n\n<FONT color='#FFD200' >Default: None.</FONT>",
        ["pad_keys"] = "Opens the game pad button settings.",
        ["ui_scale"] = "Scales the whole interface. The UI is vector art, so it stays sharp.\n\n<FONT color='#FFD200' >Default: 100%. Range 100 to 200%.</FONT>",
        ["hud_max_aspect"] = "On ultrawide screens, keeps the HUD in a centred 21:9 or 16:9 area.\n\n<FONT color='#FFD200' >Default: Full (the HUD uses the whole width).</FONT>",
        ["ui_native_res"] = "Draws the interface at your screen's resolution, so text and icons stay crisp in a large window.\n\n<FONT color='#FFD200' >Default: On. Off = the original, drawn at 1280x720 and stretched.</FONT>",
        ["remember_utility_panels"] = "Keeps the DPS meter, quest guide and minimap open or closed as you left them.\n\n<FONT color='#FFD200' >Default: Off. Off = the original, which resets them.</FONT>",
        ["classic_system_banners"] = "System banners use the original's timers and repeats.\n\n<FONT color='#FFD200' >Default: Off. Off = shorter banners without repeats.</FONT>",
        ["menu_button_labels"] = "Shows a caption under each menu button.\n\n<FONT color='#FFD200' >Default: On. The original had no captions.</FONT>",
        ["minimap_tab_toggle"] = "Tab opens and closes the large minimap. Esc also closes it.\n\n<FONT color='#FFD200' >Default: Off. Off = the original key.</FONT>",
        ["minimap_wheel_zoom"] = "The mouse wheel zooms the minimap. Shift+wheel resizes it.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["window_edge_snap"] = "Windows snap to screen edges and to each other. Hold Alt to drag freely.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["original_reward_toasts"] = "Reward pop-ups show for their full time, one per reward.\n\n<FONT color='#FFD200' >Default: Off. On = the original. Off = repeats are counted in one pop-up.</FONT>",
        ["original_inventory"] = "Draws the bag, the character window, the skill book, the shop, the storage, the quest journal, the npc talk, the chat, the item tooltips, the minimap, your own buffs and the target bar as the original's own windows, which takes longer.\n\n<FONT color='#FFD200' >Default: Off. On = the original. Chat, minimap, buffs and the target bar change at once, the rest the next time you open it.</FONT>",
        ["world_map_zoom_glide"] = "The world map glides between zoom levels.\n\n<FONT color='#FFD200' >Default: On. Off = the original's jump.</FONT>",
        ["msgbox_close_fade"] = "Message boxes fade out when they close.\n\n<FONT color='#FFD200' >Default: On. Off = the original, which closes at once.</FONT>",
        ["msgbox_key_hints"] = "Message box buttons show their key, such as [Enter] or [Esc].\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["system_cursor"] = "Your system draws the game cursor, so it never lags behind the mouse.\n\n<FONT color='#FFD200' >Default: Off. Off = the game draws it, as the original.</FONT>",
        ["cursor_size"] = "Size of the game and system cursor.\n\n<FONT color='#FFD200' >Default: 1x.</FONT>",
        ["tooltip_delay"] = "How long a tooltip waits before it shows.\n\n<FONT color='#FFD200' >Default: Classic (the original's delay).</FONT>",
        ["window_animation"] = "Speed of the open and close motion of windows.\n\n<FONT color='#FFD200' >Default: Classic (240 ms, the original).</FONT>",
        ["ui_scroll_speed"] = "How far lists and text move per mouse wheel notch.\n\n<FONT color='#FFD200' >Default: Classic (1 line, the original).</FONT>",
        ["talk_single_click"] = "One click picks an NPC talk choice.\n\n<FONT color='#FFD200' >Default: Off. Off = the original's select, then confirm.</FONT>",
        ["talk_fast"] = "NPC talk text shows faster. Hold the key to go through pages.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["screenshot_png"] = "Saves screenshots as lossless PNG files instead of JPEG.\n\n<FONT color='#FFD200' >Default: Off. PNG files are larger.</FONT>",
        ["screenshot_details"] = "Writes the map, channel and time into the screenshot file.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["screenshot_map_name"] = "Adds the map name to screenshot file names.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["screenshot_shift_no_ui"] = "Shift with the screenshot key takes the shot without the interface.\n\n<FONT color='#FFD200' >Default: On. With path tracing on, these shots are noisier.</FONT>",
        ["update_check"] = "Checks once a day whether a new client version is out.\n\n<FONT color='#FFD200' >Default: Off. Takes effect after a restart.</FONT>",
        ["export_settings"] = "Saves your key binds, window layout and options to one backup file.",
        ["import_settings"] = "Loads a backup file. Your current files are copied aside first.",
        ["settings_profiles"] = "Saves, loads and removes named sets of settings.\n\n<FONT color='#FFD200' >Keys are part of a set only if you tick them.</FONT>",
        ["map_pins"] = "Sets, names and removes your own marks on this map's minimap.\n\n<FONT color='#FFD200' >Shift+click on the minimap sets one there.</FONT>",
        ["bug_report_copy"] = "Copies the client version, system and display details for a bug report.\n\n<FONT color='#FFD200' >Holds no names or folder paths.</FONT>",
        ["open_screenshot_folder"] = "Opens the folder your screenshots are saved to.",
        ["open_log_folder"] = "Opens the folder with the game's log files.",
        ["whats_new"] = "The notes of the last versions.\n\n<FONT color='#FFD200' >After an update they open once by themselves.</FONT>",
        ["quick_setup"] = "Three short pages: display, controls and text size.",
        ["export_house_layout"] = "Saves the cubes of the house you are in to a file.\n\n<FONT color='#FFD200' >Only inside a house.</FONT>",
        ["import_house_layout"] = "Shows a saved layout as a plan of guide cubes in your house.\n\n<FONT color='#FFD200' >Only inside your house. Nothing is placed for you.</FONT>",
        ["clear_house_layout"] = "Removes the plan's guide cubes.",
        ["original_hit_shake"] = "Enemies shake every frame when hit, as in the original.\n\n<FONT color='#FFD200' >Default: Off. Off = a smoother shake.</FONT>",
        ["instant_hit_feedback"] = "Shows a hit spark and flash at once, before the server answers.\n\n<FONT color='#FFD200' >Default: Off. Looks only; damage still comes from the server.</FONT>",
        ["buff_expiring_pulse"] = "Buff and debuff icons pulse gently in their last 3 seconds.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["damage_number_spread"] = "Fast hits alternate left and right so damage numbers do not stack.\n\n<FONT color='#FFD200' >Default: Off. Off = the original.</FONT>",
        ["meso_pickup_sum"] = "Mesos picked up close together show as one sum.\n\n<FONT color='#FFD200' >Default: Off. Off = the original, one number per pickup.</FONT>",
        ["aoe_telegraph_projection"] = "Enemy area warnings are drawn onto the ground's shape, also on slopes and stairs.\n\n<FONT color='#FFD200' >Default: Off. Off = the original's flat decals.</FONT>",
        ["quickslot_unusable_cues"] = "Quick slots you cannot use are tinted by reason: no spirit, out of range and so on.\n\n<FONT color='#FFD200' >Default: Off. Off = the original's one grey.</FONT>",
        ["inactive_bar_cooldowns"] = "Shows cooldowns of skills on the other quick slot pages.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["low_hp_urgency"] = "A red screen pulse that grows below 15% HP.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["boss_debuff_filter"] = "Which debuffs show on a boss's HP bar.\n\n<FONT color='#FFD200' >Default: same as Status Text.</FONT>",
        ["boss_hp_format"] = "How the boss HP bar shows numbers: units, percent or the raw value.\n\n<FONT color='#FFD200' >Default: Compact + %. Raw = the original.</FONT>",
        ["damage_number_format"] = "Groups the digits of damage numbers, or shortens them to K, M and B.\n\n<FONT color='#FFD200' >Default: Original.</FONT>",
        ["cooldown_ready_alert"] = "A chime and an icon flash when a skill comes off cooldown.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["party_effect_opacity"] = "Dims your party's skill effects. 0% hides them.\n\n<FONT color='#FFD200' >Default: 100%. Lower values also save GPU time in big fights.</FONT>",
        ["other_effect_opacity"] = "Dims skill effects of players outside your party. 0% hides them.\n\n<FONT color='#FFD200' >Default: 100%. Lower values also save GPU time in towns.</FONT>",
        ["party_support_zones"] = "Keeps party heal and buff zones bright when party effects are dimmed.\n\n<FONT color='#FFD200' >Default: Full opacity.</FONT>",
        ["damage_text_scale"] = "Size of damage numbers, up to 200%.\n\n<FONT color='#FFD200' >Default: follows Damage Size on the Interface page.</FONT>",
        ["chat_timestamps"] = "Shows your local time [HH:MM] in front of each chat line.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["chat_timestamp_seconds"] = "Adds seconds to chat timestamps.\n\n<FONT color='#FFD200' >Default: Off. Needs Chat timestamps.</FONT>",
        ["chat_copy"] = "Right-click a chat line or a name to copy it.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["chat_log_file"] = "Writes your chat to a text file on disk.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["chat_web_links"] = "Web addresses in chat can be clicked. A box shows the address and asks before your browser opens.\n\n<FONT color='#FFD200' >Default: On.</FONT>",
        ["chat_name_mark"] = "Shows your name, or the whole line, in orange when another player writes your name in chat.\n\n<FONT color='#FFD200' >Default: Name. The original had no mark.</FONT>",
        ["alert_flash"] = "Flashes the taskbar when something needs you while the game is in the background.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["alert_desktop"] = "Shows a desktop notification when something needs you while the game is in the background.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["alert_whisper"] = "Alerts on whispers.\n\n<FONT color='#FFD200' >Default: On. Needs a taskbar or desktop alert.</FONT>",
        ["alert_party_invite"] = "Alerts on party invites.\n\n<FONT color='#FFD200' >Default: On. Needs a taskbar or desktop alert.</FONT>",
        ["alert_trade_request"] = "Alerts on trade requests.\n\n<FONT color='#FFD200' >Default: On. Needs a taskbar or desktop alert.</FONT>",
        ["alert_ready_check"] = "Alerts on party and dungeon ready checks.\n\n<FONT color='#FFD200' >Default: On. Needs a taskbar or desktop alert.</FONT>",
        ["alert_guild_invite"] = "Alerts on guild invites.\n\n<FONT color='#FFD200' >Default: On. Needs a taskbar or desktop alert.</FONT>",
        ["alert_own_death"] = "Alerts when your character dies.\n\n<FONT color='#FFD200' >Default: On. Needs a taskbar or desktop alert.</FONT>",
        ["alert_chat_name"] = "Flashes the taskbar when another player writes your name in chat while the game is in the background.\n\n<FONT color='#FFD200' >Default: On.</FONT>",
        ["trade_summary"] = "Before you confirm a trade, shows what you give and what you get.\n\n<FONT color='#FFD200' >Default: On. The original had no summary.</FONT>",
        ["streamer_mode"] = "Hides names, whispers, your guild and the server name on screen.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["discord_presence"] = "Shows your status, level and job in Discord.\n\n<FONT color='#FFD200' >Default: Off. Needs the Discord app running.</FONT>",
        ["discord_hide_map"] = "Leaves map and dungeon names out of Discord.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["frame_rate_loss"] = "Adds packet loss to the frame rate meter: the share of sent data that had to be resent.\n\n<FONT color='#FFD200' >Default: On. Needs Display FPS.</FONT>",
        ["handheld_preset"] = "Saves battery on a handheld: 30 FPS, 15 in the background, FSR, no lamp shadows, no ray tracing, no screen AA, normal view distance. Your own choices come back when you switch it off.\n\n<FONT color='#FFD200' >Default: Off. Lamp shadows and ray tracing change with the next map, path tracing at the next start.</FONT>",
        ["idle_frame_cap"] = "Draws 15 frames a second after this long without any input. The next input brings the full rate back. Never in a fight, a dungeon, a trade, while fishing or while you play music.\n\n<FONT color='#FFD200' >Default: Off. 5 minutes with the handheld preset.</FONT>",
        ["frame_limit"] = "Caps the frame rate while the game is in front. Custom allows 10 to 1000.\n\n<FONT color='#FFD200' >Default: Off. A cap saves power and heat.</FONT>",
        ["bg_frame_limit_on"] = "Caps the frame rate while the game is in the background or minimized.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["bg_frame_limit"] = "The frame rate cap in the background.\n\n<FONT color='#FFD200' >Default: 30 FPS.</FONT>",
        ["fsr"] = "Draws the 3D world at a lower resolution and upscales it with FSR 1. The interface stays sharp.\n\n<FONT color='#FFD200' >Default: Off. Raises the frame rate on slow GPUs.</FONT>",
        ["fsr_sharpness"] = "Sharpening for FSR 1: 0.0 is sharpest, 2.0 is softest.\n\n<FONT color='#FFD200' >Default: 0.2.</FONT>",
        ["anisotropic"] = "Keeps ground textures sharp at shallow angles.\n\n<FONT color='#FFD200' >Default: 4x. Higher costs a little GPU time.</FONT>",
        ["screen_aa"] = "Smooths jagged edges of the 3D view. SMAA is sharper, FXAA is cheaper.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["view_distance"] = "How far away effects, name tags and shadows are drawn.\n\n<FONT color='#FFD200' >Default: 100% (the original's distance). Further costs GPU time.</FONT>",
        ["day_night"] = "Towns and fields change with the time of day.\n\n<FONT color='#FFD200' >Default: Off. Takes effect on the next map.</FONT>",
        ["hdr_output"] = "Sends HDR to an HDR monitor.\n\n<FONT color='#FFD200' >Default: Off. Needs an HDR display on Windows or Wayland.</FONT>",
        ["hdr_peak_nits"] = "The brightest highlight your monitor shows.\n\n<FONT color='#FFD200' >Default: 1000 nits. Set it to your monitor's peak.</FONT>",
        ["hdr_paper_white_nits"] = "Brightness of the interface and of white in normal scenes.\n\n<FONT color='#FFD200' >Default: 200 nits.</FONT>",
        ["rt_shadows"] = "Sun shadows are ray traced.\n\n<FONT color='#FFD200' >Default: Off. Needs a ray tracing GPU. Takes effect on the next map.</FONT>",
        ["rt_ao"] = "Corners and contact points get ray traced shade.\n\n<FONT color='#FFD200' >Default: Off. Needs a ray tracing GPU. Takes effect on the next map.</FONT>",
        ["audio_device"] = "Speakers or headphones the game plays on.\n\n<FONT color='#FFD200' >Default: your system's output.</FONT>",
        ["audio_mono"] = "Plays both stereo channels in each ear.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["bg_volume"] = "Volume while the game is in the background.\n\n<FONT color='#FFD200' >Default: 100%. Needs Play Sounds in Background.</FONT>",
        ["combat_volume"] = "Volume of skills, hits and monsters.\n\n<FONT color='#FFD200' >Default: 100%.</FONT>",
        ["other_volume"] = "Volume of other players' skills, hits, voices and instruments.\n\n<FONT color='#FFD200' >Default: 100%.</FONT>",
        ["night_mode"] = "Softens loud hits so voices stay clear at low volume.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["master_limiter"] = "Turns down only the loudest peaks when many sounds add up, so they do not crackle. Quieter sound is not changed.\n\n<FONT color='#FFD200' >Default: On. Off = the original's raw mix.</FONT>",
        ["soft_volume_steps"] = "Makes the low volume steps quieter, so each step changes the loudness more evenly. Step 0 stays silent and step 10 is as loud as before. Your saved steps do not change.\n\n<FONT color='#FFD200' >Default: Off. Off = the original's straight line.</FONT>",
        ["music_short_pause"] = "Starts a map's song again after a few seconds, not after about 35.\n\n<FONT color='#FFD200' >Default: Off. Off = the original's pause.</FONT>",
        ["headphone_spatial_audio"] = "3D sound for headphones: you hear where sounds come from.\n\n<FONT color='#FFD200' >Default: Off. Use it with headphones only.</FONT>",
        ["readable_font"] = "Uses a plain, easy to read font for interface text.\n\n<FONT color='#FFD200' >Default: Off. Off = the original's font.</FONT>",
        ["text_size"] = "Scales reading text in windows. The fixed HUD keeps its size.\n\n<FONT color='#FFD200' >Default: 100%.</FONT>",
        ["tts"] = "Reads NPC talk pages aloud.\n\n<FONT color='#FFD200' >Default: Off. Uses your system's speech voices.</FONT>",
        ["tts_notices"] = "Reads system notices aloud.\n\n<FONT color='#FFD200' >Default: Off. Needs Text-to-speech.</FONT>",
        ["tts_chat"] = "Reads whispers and party chat aloud.\n\n<FONT color='#FFD200' >Default: Off. Needs Text-to-speech.</FONT>",
        ["screen_reader"] = "Reads menus aloud as Tab moves the focus.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["tts_voice"] = "The voice for text-to-speech.\n\n<FONT color='#FFD200' >Default: your system's voice.</FONT>",
        ["tts_rate"] = "How fast text-to-speech talks.\n\n<FONT color='#FFD200' >Default: 1.0.</FONT>",
        ["reduce_flashing"] = "Caps bright full-screen flashes.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["colour_blind"] = "Changes the colours of damage numbers and enemy area warnings.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["reduce_ui_motion"] = "Windows and pop-ups skip their slides and fades.\n\n<FONT color='#FFD200' >Default: Off.</FONT>",
        ["path_tracing"] = "Light, shadows and light bounces are fully traced.\n\n<FONT color='#FFD200' >Experimental. Default: Off. Needs an NVIDIA RTX 3060 or better. Takes effect after a restart. Large GPU cost.</FONT>",
        ["pt_ray_reconstruction"] = "Your DLSS Ray Reconstruction plugin cleans up the path tracing noise.\n\n<FONT color='#FFD200' >Experimental. Default: Off. Needs the plugin you build yourself. Takes effect on the next map.</FONT>",
        ["pt_rr_upscale"] = "Ray Reconstruction also upscales the image.\n\n<FONT color='#FFD200' >Experimental. Default: Off. Needs Ray Reconstruction. Takes effect on the next map.</FONT>",
        ["pt_effect_glow"] = "Glowing skill effects light up the scene.\n\n<FONT color='#FFD200' >Experimental. Default: Off. Takes effect on the next map. Costs GPU time.</FONT>",
        ["monitor"] = "The monitor the game uses in full screen and in a window.\n\n<FONT color='#FFD200' >Default: your main monitor.</FONT>",
    };

    /// <summary>The other languages of the tooltips above that have one, by settings key and string folder (the folders of
    /// docs/translations.md; English is the text above). Written for this client.</summary>
    static readonly Dictionary<string, Dictionary<string, string>> Translated = new(StringComparer.Ordinal)
    {
        ["master_limiter"] = new(StringComparer.Ordinal)
        {
            ["kr"] = "\uC18C\uB9AC\uAC00 \uACB9\uCCD0 \uAC00\uC7A5 \uD070 \uBD80\uBD84\uB9CC \uBD80\uB4DC\uB7FD\uAC8C \uB0AE\uCDB0 \uAE68\uC9C0\uB294 \uC18C\uB9AC\uB97C \uB9C9\uC2B5\uB2C8\uB2E4. \uB354 \uC791\uC740 \uC18C\uB9AC\uB294 \uBC14\uB00C\uC9C0 \uC54A\uC2B5\uB2C8\uB2E4.\n\n<FONT color='#FFD200' >\uAE30\uBCF8\uAC12: \uCF1C\uC9D0. \uB044\uBA74 \uC6D0\uC791 \uADF8\uB300\uB85C\uC758 \uC18C\uB9AC\uC785\uB2C8\uB2E4.</FONT>",
            ["jp"] = "\u97F3\u304C\u91CD\u306A\u3063\u305F\u3068\u304D\u306E\u4E00\u756A\u5927\u304D\u3044\u90E8\u5206\u3060\u3051\u3092\u306A\u3081\u3089\u304B\u306B\u4E0B\u3052\u3066\u3001\u97F3\u5272\u308C\u3092\u9632\u304E\u307E\u3059\u3002\u5C0F\u3055\u3044\u97F3\u306F\u5909\u308F\u308A\u307E\u305B\u3093\u3002\n\n<FONT color='#FFD200' >\u521D\u671F\u5024\uFF1A\u30AA\u30F3\u3002\u30AA\u30D5\u306B\u3059\u308B\u3068\u539F\u4F5C\u3069\u304A\u308A\u306E\u97F3\u306B\u306A\u308A\u307E\u3059\u3002</FONT>",
            ["cn"] = "\u591A\u4E2A\u58F0\u97F3\u53E0\u52A0\u65F6\uFF0C\u53EA\u67D4\u548C\u538B\u4F4E\u6700\u54CD\u7684\u90E8\u5206\uFF0C\u907F\u514D\u7206\u97F3\u3002\u8F83\u5C0F\u7684\u58F0\u97F3\u4E0D\u53D7\u5F71\u54CD\u3002\n\n<FONT color='#FFD200' >\u9ED8\u8BA4\uFF1A\u5F00\u542F\u3002\u5173\u95ED\u540E\u4E3A\u539F\u7248\u7684\u539F\u59CB\u6DF7\u97F3\u3002</FONT>",
            ["fr"] = "Baisse en douceur seulement les pics les plus forts quand beaucoup de sons s'additionnent, pour \u00E9viter la saturation. Les sons plus faibles ne changent pas.\n\n<FONT color='#FFD200' >Par d\u00E9faut : activ\u00E9. D\u00E9sactiv\u00E9 = le mixage brut de l'original.</FONT>",
            ["de"] = "Senkt nur die lautesten Spitzen sanft ab, wenn sich viele Kl\u00E4nge addieren, damit nichts \u00FCbersteuert. Leisere Kl\u00E4nge bleiben unver\u00E4ndert.\n\n<FONT color='#FFD200' >Standard: An. Aus = die ungefilterte Mischung des Originals.</FONT>",
            ["pt"] = "Baixa suavemente apenas os picos mais altos quando muitos sons se somam, para n\u00E3o estourar. Sons mais baixos n\u00E3o mudam.\n\n<FONT color='#FFD200' >Padr\u00E3o: ligado. Desligado = a mistura bruta do original.</FONT>",
            ["es"] = "Baja con suavidad solo los picos m\u00E1s fuertes cuando se suman muchos sonidos, para que no se saturen. Los sonidos m\u00E1s bajos no cambian.\n\n<FONT color='#FFD200' >Predeterminado: activado. Desactivado = la mezcla sin procesar del original.</FONT>",
        },
        ["soft_volume_steps"] = new(StringComparer.Ordinal)
        {
            ["kr"] = "\uB0AE\uC740 \uBCFC\uB968 \uB2E8\uACC4\uB97C \uB354 \uC791\uAC8C \uB9CC\uB4E4\uC5B4 \uB2E8\uACC4\uB9C8\uB2E4 \uD06C\uAE30\uAC00 \uACE0\uB974\uAC8C \uBCC0\uD569\uB2C8\uB2E4. 0\uB2E8\uACC4\uB294 \uADF8\uB300\uB85C \uBB34\uC74C\uC774\uACE0 10\uB2E8\uACC4\uB294 \uC774\uC804\uACFC \uAC19\uC740 \uD06C\uAE30\uC785\uB2C8\uB2E4. \uC800\uC7A5\uB41C \uB2E8\uACC4\uB294 \uBC14\uB00C\uC9C0 \uC54A\uC2B5\uB2C8\uB2E4.\n\n<FONT color='#FFD200' >\uAE30\uBCF8\uAC12: \uAEBC\uC9D0. \uB044\uBA74 \uC6D0\uC791\uC758 \uC9C1\uC120 \uACE1\uC120\uC785\uB2C8\uB2E4.</FONT>",
            ["jp"] = "\u4F4E\u3044\u97F3\u91CF\u306E\u6BB5\u968E\u3092\u3088\u308A\u5C0F\u3055\u304F\u3057\u3066\u3001\u6BB5\u968E\u3054\u3068\u306E\u97F3\u306E\u5927\u304D\u3055\u306E\u5909\u5316\u3092\u5747\u7B49\u306B\u3057\u307E\u3059\u30020\u6BB5\u968E\u306F\u7121\u97F3\u306E\u307E\u307E\u300110\u6BB5\u968E\u306F\u4ECA\u307E\u3067\u3068\u540C\u3058\u5927\u304D\u3055\u3067\u3059\u3002\u4FDD\u5B58\u3055\u308C\u305F\u6BB5\u968E\u306F\u5909\u308F\u308A\u307E\u305B\u3093\u3002\n\n<FONT color='#FFD200' >\u521D\u671F\u5024\uFF1A\u30AA\u30D5\u3002\u30AA\u30D5\u306B\u3059\u308B\u3068\u539F\u4F5C\u306E\u76F4\u7DDA\u7684\u306A\u97F3\u91CF\u3067\u3059\u3002</FONT>",
            ["cn"] = "\u8BA9\u8F83\u4F4E\u7684\u97F3\u91CF\u6863\u4F4D\u66F4\u8F7B\uFF0C\u4F7F\u6BCF\u4E00\u6863\u7684\u97F3\u91CF\u53D8\u5316\u66F4\u5747\u5300\u30020 \u6863\u4ECD\u4E3A\u9759\u97F3\uFF0C10 \u6863\u97F3\u91CF\u4E0E\u4EE5\u524D\u76F8\u540C\u3002\u5DF2\u4FDD\u5B58\u7684\u6863\u4F4D\u4E0D\u4F1A\u6539\u53D8\u3002\n\n<FONT color='#FFD200' >\u9ED8\u8BA4\uFF1A\u5173\u95ED\u3002\u5173\u95ED\u540E\u4E3A\u539F\u7248\u7684\u76F4\u7EBF\u97F3\u91CF\u66F2\u7EBF\u3002</FONT>",
            ["fr"] = "Rend les premiers crans de volume plus faibles, pour que chaque cran change le volume plus r\u00E9guli\u00E8rement. Le cran 0 reste muet et le cran 10 est aussi fort qu'avant. Vos crans enregistr\u00E9s ne changent pas.\n\n<FONT color='#FFD200' >Par d\u00E9faut : d\u00E9sactiv\u00E9. D\u00E9sactiv\u00E9 = la ligne droite de l'original.</FONT>",
            ["de"] = "Macht die unteren Lautst\u00E4rkestufen leiser, sodass sich jede Stufe gleichm\u00E4\u00DFiger anh\u00F6rt. Stufe 0 bleibt stumm, Stufe 10 ist so laut wie zuvor. Deine gespeicherten Stufen \u00E4ndern sich nicht.\n\n<FONT color='#FFD200' >Standard: Aus. Aus = die gerade Kurve des Originals.</FONT>",
            ["pt"] = "Deixa os n\u00EDveis baixos de volume mais suaves, para que cada n\u00EDvel mude o volume de forma mais uniforme. O n\u00EDvel 0 continua mudo e o n\u00EDvel 10 \u00E9 t\u00E3o alto quanto antes. Os n\u00EDveis salvos n\u00E3o mudam.\n\n<FONT color='#FFD200' >Padr\u00E3o: desligado. Desligado = a linha reta do original.</FONT>",
            ["es"] = "Hace que los niveles bajos de volumen suenen m\u00E1s suaves, para que cada nivel cambie el volumen de forma m\u00E1s pareja. El nivel 0 sigue en silencio y el nivel 10 suena igual que antes. Tus niveles guardados no cambian.\n\n<FONT color='#FFD200' >Predeterminado: desactivado. Desactivado = la l\u00EDnea recta del original.</FONT>",
        },
    };

    /// <summary>The string folder the tooltips are shown in (the game's language: kr, jp, en, cn, fr, de, pt, es). English until
    /// the options window says otherwise.</summary>
    public static string Folder { get; set; } = "en";

    static Dictionary<string, string> keyOfEnglish;

    /// <summary>The tip text as it is shown in <see cref="Folder"/>: the translation of a tooltip that has one, else
    /// <paramref name="tip"/> as it is (English, or a text that is not one of the tooltips above).</summary>
    public static string Localize(string tip)
    {
        if (string.IsNullOrEmpty(tip) || Folder == "en") return tip;
        if (keyOfEnglish == null)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var key in Translated.Keys) map[Texts[key]] = key;
            keyOfEnglish = map;
        }
        return keyOfEnglish.TryGetValue(tip, out var k) && Translated[k].TryGetValue(Folder, out var text) ? text : tip;
    }

    /// <summary>The folders that have a translation of <paramref name="key"/> (for the tests).</summary>
    public static IReadOnlyCollection<string> FoldersOf(string key) => key != null && Translated.TryGetValue(key, out var d) ? d.Keys : System.Array.Empty<string>();

    /// <summary>The tooltip of the row for <paramref name="key"/>, null when it has none.</summary>
    public static string Of(string key) => key != null && Texts.TryGetValue(key, out var t) ? t : null;
}
