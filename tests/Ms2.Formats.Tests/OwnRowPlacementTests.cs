using System;
using System.Collections.Generic;
using Ms2.Formats.Options;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>Each of our option rows sits on the page of the options layout (riyukuro/MS2Godot#242): Game holds the
/// client's five pages plus Movement, Combat, Windows, Chat, Notifications, Privacy, Screenshots, Housing and Backup &amp; Support;
/// Graphics adds Performance, HDR Monitor and Lighting; Sound adds Output; Controls opens on Gamepad Settings.</summary>
public class OwnRowPlacementTests
{
    static readonly (OwnOptionTab Tab, string Keys)[] Layout =
    {
        (OwnOptionTab.Camera, "camera_fov camera_zoom_max quick_prop_fade smooth_camera_switch smooth_camera_cuts mount_glide_camera void_fall_fade camera_smooth_collision camera_smooth_follow camera_zoom_no_stop camera_mouse_sensitivity camera_mouse_invert_y"),
        (OwnOptionTab.Movement, "ground_snap ceiling_bump stair_smooth opposite_keys_last_wins crisp_diagonal_release responsive_rope"),
        (OwnOptionTab.GamePad, "camera_pad_sensitivity camera_pad_invert_y pad_dead_zone original_stick_deadzone pad_rumble_strength pad_radial pad_prompt_style pad_keys"),
        (OwnOptionTab.Interface, "ui_scale hud_max_aspect ui_native_res classic_system_banners menu_button_labels original_reward_toasts original_inventory system_cursor cursor_size"),
        (OwnOptionTab.Windows, "remember_utility_panels minimap_tab_toggle minimap_wheel_zoom window_edge_snap world_map_zoom_glide msgbox_close_fade msgbox_key_hints tooltip_delay window_animation ui_scroll_speed map_pins talk_single_click talk_fast"),
        (OwnOptionTab.Screenshots, "screenshot_png screenshot_details screenshot_map_name screenshot_shift_no_ui open_screenshot_folder"),
        (OwnOptionTab.Backup, "update_check export_settings import_settings settings_profiles bug_report_copy open_log_folder quick_setup whats_new"),
        (OwnOptionTab.Housing, "export_house_layout import_house_layout clear_house_layout"),
        (OwnOptionTab.Touch, "touch_mode touch_windows touch_size touch_opacity touch_left_handed touch_menu_side touch_compact touch_keep_page touch_compact_controls touch_fade touch_page_return touch_camera_drag touch_compact_chat touch_item1 touch_item2 touch_chain_place touch_chain1 touch_chain2 touch_chain3 touch_chain4"),
        (OwnOptionTab.Combat, "original_hit_shake instant_hit_feedback buff_expiring_pulse aoe_telegraph_projection quickslot_unusable_cues inactive_bar_cooldowns low_hp_urgency boss_debuff_filter boss_hp_format cooldown_ready_alert party_effect_opacity other_effect_opacity party_support_zones"),
        (OwnOptionTab.Battle, "damage_number_spread meso_pickup_sum damage_number_format damage_text_scale"),
        (OwnOptionTab.Chat, "chat_timestamps chat_timestamp_seconds chat_copy chat_log_file chat_web_links chat_name_mark"),
        (OwnOptionTab.Notifications, "alert_flash alert_desktop alert_whisper alert_party_invite alert_trade_request alert_ready_check alert_guild_invite alert_own_death alert_chat_name"),
        (OwnOptionTab.Community, "trade_summary"),
        (OwnOptionTab.Privacy, "streamer_mode discord_presence discord_hide_map"),
        (OwnOptionTab.Graphics, "frame_rate_loss monitor"),
        (OwnOptionTab.Performance, "handheld_preset frame_limit bg_frame_limit_on bg_frame_limit idle_frame_cap fsr fsr_sharpness anisotropic screen_aa view_distance"),
        (OwnOptionTab.Lighting, "day_night rt_shadows rt_ao path_tracing pt_ray_reconstruction pt_rr_upscale pt_effect_glow"),
        (OwnOptionTab.HdrMonitor, "hdr_output hdr_peak_nits hdr_paper_white_nits"),
        (OwnOptionTab.SoundOutput, "audio_device audio_mono headphone_spatial_audio"),
        (OwnOptionTab.Sound, "bg_volume combat_volume other_volume night_mode master_limiter soft_volume_steps music_short_pause"),
        (OwnOptionTab.Accessibility, "readable_font text_size tts tts_notices tts_chat screen_reader tts_voice tts_rate reduce_flashing colour_blind reduce_ui_motion"),
    };

    [Test]
    public void EveryOwnRowSitsOnItsLayoutPage()
    {
        var wrong = new List<string>();
        int n = 0;
        foreach (var (tab, keys) in Layout)
            foreach (var key in keys.Split(' '))
            {
                n++;
                OwnOptionTab at;
                try { at = ExperimentalOptionPage.TabOf(key); }
                catch (ArgumentException) { wrong.Add(key + ": no row"); continue; }
                if (at != tab) wrong.Add($"{key}: {at}, wants {tab}");
            }
        Assert.That(wrong, Is.Empty);
        Assert.That(n, Is.EqualTo(163));
    }
}
