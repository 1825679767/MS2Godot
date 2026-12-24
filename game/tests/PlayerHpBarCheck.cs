using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2Godot.Movement;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/player_hp_bar.tscn, runs on KMS and GMS2 data) of the own PC's head HP bar
/// (<see cref="PlayerHpBar"/>; MyPC::vfunc_80 @0x141523390, UIHpBar::Entity uihpbar.cpp:184-376):
/// <list type="bullet">
/// <item>Option off keeps the bar hidden across hurt spawn, stance, stat and hit.</item>
/// <item>Option on (via GameOptions.Current.StatusOption.DisplayMyHpGauge, including StatusOptionPage's StatusOption
/// replacement): full-HP spawn stays hidden until Stat + Stance; hurt spawn activates at once and shows on Stat; stance
/// off and heal to full keep the bar visible via keep-alive; Hit alone does not set shown.</item>
/// <item>Runtime toggle off hides the bar on the next frame; toggle back on shows it on the next frame.</item>
/// <item>Death hides the bar immediately; revive restores it; field move resets entity state and hides the clip.</item>
/// <item>Mount: nameTagHide hides the bar; hpBarOffsetY shifts the bar Y by hpBarOffsetY * u; dismount restores it.</item>
/// <item>The own tag's DisplayMyName and DisplayPlayerSymbol options, which a global Mushking Royale field does not read.</item>
/// <item>Layout relative to PlayerNameTag: PlayerHpBar draws on CommonDepth.HpBar (over NameTag), sits
/// (OffsetPcHpbar - OffsetPcNametag) * u below the NameTag origin, and stays fixed when guild, title, insignia or
/// nameplate skin change; resize rescales cleanly.</item>
/// </list>
/// Uses only the public surface present on the base branch so fail-before runs with zero test edits.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class PlayerHpBarCheck : Node3D
{
    static MovieClipNode ClipOf(PlayerHpBar bar)
    {
        for (int i = 0; i < bar.GetChildCount(); i++)
            if (bar.GetChild(i) is MovieClipNode mc) return mc;
        return null;
    }

    static bool IsDrawn(PlayerHpBar bar) => ClipOf(bar) is { Visible: true };

    public override async void _Ready()
    {
        var fails = new List<string>();
        int checks = 0;
        void Check(bool ok, string what) { checks++; if (!ok) fails.Add(what); }

        var savedStatus = GameOptions.Current.StatusOption.Clone();
        try
        {
            var packs = PackSet.Shared(Settings.DataDir);
            var ui = new UiAssets(packs);
            var constants = Ms2.Ui.FeatureElements.Constants(packs);
            var window = new Vector2(1280, 720);
            float u = UiScale.For(window);
            float nameOffset = constants.Float("OffsetPcNametag", 30);
            float hpOffset = constants.Float("OffsetPcHpbar", 32);

            // Real Field (creates the Field, Player with Eff_UI dummy, and Camera3D) + PlayerNameTag + PlayerHpBar
            var field = new Field { Name = "Field" };
            AddChild(field);

            async System.Threading.Tasks.Task Step(int frames = 2)
            {
                for (int i = 0; i < frames; i++)
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }

            await Step(2);
            var player = GetTree().GetFirstNodeInGroup(Player.Group) as Player;
            Check(player != null, "field did not create Player");
            if (player == null) { GD.Print($"player hp bar: {checks} checks, FAIL: no player"); GetTree().Quit(1); return; }

            var tag = new PlayerNameTag(ui, constants, "TestPlayer", window);
            AddChild(tag);
            var bar = new PlayerHpBar(ui, constants, tag, window);
            AddChild(bar);
            await Step(2);

            void SetOption(bool on)
            {
                // Matches StatusOptionPage.Save (GameOptionDialog.cs:1083): replaces GameOptions.Current.StatusOption with a clone
                var next = GameOptions.Current.StatusOption.Clone();
                next.DisplayMyHpGauge = on;
                GameOptions.Current.StatusOption = next;
            }

            // Layer order: HP bar draws over NameTag (CommonDepth.HpBar > CommonDepth.NameTag)
            Check(bar.Layer > tag.Layer, $"PlayerHpBar layer ({bar.Layer}) must draw over PlayerNameTag ({tag.Layer})");

            // 1. Option OFF: hurt spawn, stance, stat, hit -> never created, never drawn
            SetOption(false);
            bar.Spawn(500, 1000);
            bar.Stance(true);
            bar.Stat(400, 1000);
            bar.Hit(true);
            await Step();
            Check(!IsDrawn(bar), "option off: bar must not draw");

            // 2. Option ON: spawn full HP -> hidden until Stat + Stance
            SetOption(true);
            bar.FieldChanged();
            bar.Spawn(1000, 1000);
            await Step();
            Check(!IsDrawn(bar), "full HP spawn alone should not draw");
            bar.Stat(1000, 1000);
            await Step();
            Check(!IsDrawn(bar), "full HP Stat alone sets shown without active");
            bar.Stance(true);
            await Step();
            Check(IsDrawn(bar), "full HP Stat + Stance should draw");

            // 3. Stance off and heal to full: keep-alive keeps bar drawn
            bar.Stat(600, 1000);
            await Step();
            Check(IsDrawn(bar), "damaged bar stays drawn");
            bar.Stat(1000, 1000);
            bar.Stance(false);
            await Step(4);
            Check(IsDrawn(bar), "healed to full + stance off stays drawn via keep-alive");

            // 4. Runtime toggle OFF -> hides on next frame; toggle ON -> shows on next frame
            SetOption(false);
            await Step();
            Check(!IsDrawn(bar), "runtime toggle off must hide bar immediately");

            SetOption(true);
            await Step();
            Check(IsDrawn(bar), "runtime toggle back on must show bar immediately");

            // 5. Position relative to NameTag across guild, title, insignia, nameplate skin
            float BarStageY() => ClipOf(bar) is { } mc ? mc.Position.Y / u : float.NaN;
            float baseDelta = BarStageY() - tag.StagePosition.Y;
            float wantDelta = hpOffset - nameOffset;
            Check(MathF.Abs(baseDelta - wantDelta) < 1.5f, $"bar-tag stage Y delta {baseDelta:F2}, want {wantDelta:F2}");

            tag.SetGuild("TestGuild");
            tag.SetName("<Title> TestPlayer");
            tag.SetSymbol(11, true, 60, 10);
            var commonEntry = packs.List("Resource/Gfx").First(e => System.IO.Path.GetFileNameWithoutExtension(e).Equals("commonnametag", StringComparison.OrdinalIgnoreCase));
            var lib = Ms2.Swf.SwfMovie.Parse(packs.Read("Resource/Gfx", commonEntry));
            var firstSkin = lib.Exports.Values.Concat(lib.SymbolClasses.Values).FirstOrDefault(c => c.StartsWith("nametag_bg_"));
            if (firstSkin != null) tag.SetSkin(firstSkin.Substring(11));
            await Step();
            float styledDelta = BarStageY() - tag.StagePosition.Y;
            Check(MathF.Abs(styledDelta - wantDelta) < 1.5f, $"styled bar-tag stage Y delta {styledDelta:F2}, want {wantDelta:F2}");

            // 6. Death hides immediately; revive restores immediately
            bar.Died(true);
            await Step();
            Check(!IsDrawn(bar), "death must hide bar");
            bar.Died(false);
            await Step();
            Check(IsDrawn(bar), "revive must restore bar");

            // 7. Mount: NameTagHide hides bar; HpBarOffsetY shifts bar Y; dismount restores
            var rideHide = new Mount { Data = new RideData { NameTagHide = true, HpBarOffsetY = -40f, NameTagOffsetY = 0f }, Visual = new Node3D() };
            player.RideOn(rideHide);
            await Step();
            Check(!IsDrawn(bar), "mount with NameTagHide must hide bar");
            var rideShow = new Mount { Data = new RideData { NameTagHide = false, HpBarOffsetY = -40f, NameTagOffsetY = 0f }, Visual = new Node3D() };
            player.RideOn(rideShow);
            await Step();
            Check(IsDrawn(bar), "mount without NameTagHide must show bar");
            float mountedDelta = BarStageY() - tag.StagePosition.Y;
            float wantMountedDelta = hpOffset - 40f - nameOffset;
            Check(MathF.Abs(mountedDelta - wantMountedDelta) < 1.5f, $"mount bar-tag stage Y delta {mountedDelta:F2}, want {wantMountedDelta:F2}");
            player.RideOff();
            await Step();
            float dismountedDelta = BarStageY() - tag.StagePosition.Y;
            Check(IsDrawn(bar) && MathF.Abs(dismountedDelta - wantDelta) < 1.5f, $"dismount bar-tag stage Y delta {dismountedDelta:F2}, want {wantDelta:F2}");

            // 8. Field change resets entity state and hides clip
            bar.FieldChanged();
            await Step();
            Check(!IsDrawn(bar), "FieldChanged must hide clip and reset state");

            // 9. Hurt spawn on new field activates immediately and shows on same-HP Stat (not on Hit alone)
            bar.Spawn(700, 1000);
            await Step();
            Check(!IsDrawn(bar), "hurt spawn activates without showing yet");
            bar.Hit(true);
            await Step();
            Check(!IsDrawn(bar), "Hit alone does not set shown on MyPC");
            bar.Stat(700, 1000);
            await Step();
            Check(IsDrawn(bar), "same-HP Stat after hurt spawn shows bar");

            // 10. The own tag's options: DisplayMyName hides the name, guild and skin lines, the tag stays while DisplayPlayerSymbol
            // is on; a global Mushking Royale field reads neither
            var tagClip = tag.GetChildren().OfType<MovieClipNode>().First();
            void SetNames(bool name, bool symbol)
            {
                var next = GameOptions.Current.StatusOption.Clone();
                next.DisplayMyName = name;
                next.DisplayPlayerSymbol = symbol;
                GameOptions.Current.StatusOption = next;
            }
            bool Line(string clip) => tagClip.FindClip(clip) is { Visible: true };
            async System.Threading.Tasks.Task Tag(bool name, bool symbol, bool wantTag, bool wantName, string what)
            {
                SetNames(name, symbol);
                await Step();
                Check(tagClip.Visible == wantTag, $"{what}: tag drawn {tagClip.Visible}, want {wantTag}");
                if (!wantTag) return;
                Check(Line("m_name") == wantName && Line("m_guild") == wantName, $"{what}: name {Line("m_name")}, guild {Line("m_guild")}, want {wantName}");
                if (firstSkin != null) Check(Line("m_bgSkin") == wantName, $"{what}: skin {Line("m_bgSkin")}, want {wantName}");
            }
            await Tag(true, true, true, true, "own name and symbol on");
            await Tag(false, true, true, false, "own name off");
            if (firstSkin != null)
            {
                tag.SetSkin(firstSkin.Substring(11));
                Check(!Line("m_bgSkin"), "a skin set while the own name is off shows");
            }
            await Tag(false, false, false, false, "own name and symbol off");
            await Tag(true, false, true, true, "own name on, symbol off");
            tag.SurvivalSquad = () => true;
            await Tag(false, false, true, true, "own name and symbol off on a global survival field");
            tag.SurvivalSquad = null;
            await Tag(true, true, true, true, "the options on again");

            // 11. Resize keeps bar drawn
            bar.Resize(new Vector2(1920, 1080));
            tag.Resize(new Vector2(1920, 1080));
            await Step();
            Check(IsDrawn(bar), "resize keeps bar drawn");
        }
        finally
        {
            GameOptions.Current.StatusOption = savedStatus;
        }

        GD.Print($"player hp bar: {checks} checks, {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
