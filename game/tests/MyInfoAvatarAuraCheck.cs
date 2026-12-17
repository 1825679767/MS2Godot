using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Net.Packets;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/myinfo_avatar_aura.tscn): the own character window's avatar (AvatarPC) shows the own
/// continuous keep effect of an item it wears (ClonePC::vfunc_151, clonepc.cpp:580-650). The window's avatar wears a weapon
/// whose AdditionalEffect lists 90009500 (a keep effect with keepCondition 99, no duration and no cool down, in both data
/// sets); the own player gets and loses that effect through the HUD's own buff path (CSceneStateGame::OnBuff ->
/// UIMyInfoDialog FUN_141a5a640 -> m_210 -> vfunc_15's AvatarPC::FUN_1409f64a0), and the avatar drops the weapon. Quits with
/// 0 when all checks pass, else 1.
/// </summary>
public partial class MyInfoAvatarAuraCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new MyInfoAvatarAuraDriver());
    }
}

/// <summary>Driver at tree root so it outlives the ChangeSceneToFile into res://ui/hud.tscn.</summary>
public partial class MyInfoAvatarAuraDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const int Weapon = 15200193;
    const uint Aura = 90009500;
    const int Key = 0x7a0001;
    HudScene hud;
    AvatarView view;
    Ms2.Ui.Skills.AdditionalBuffList own;
    int stage, wait;
    readonly List<string> fails = new();
    readonly ulong startMs = Time.GetTicksMsec();

    void Check(bool ok, string what) { GD.Print($"myinfo_avatar_aura {(ok ? "ok" : "FAIL")}: {what}"); if (!ok) fails.Add(what); }

    void Finish()
    {
        GD.Print(fails.Count == 0 ? "myinfo_avatar_aura OK" : $"myinfo_avatar_aura {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        SetProcess(false);
    }

    T Get<T>(string name) => (T)typeof(HudScene).GetField(name, Private)!.GetValue(hud);
    void Call(string name, params object[] args) => typeof(HudScene).GetMethod(name, Private)!.Invoke(hud, args);

    public override void _Ready() => GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");

    /// <summary>The HUD's own buff path (HudScene's onBuff): the list applies the packet, then the window hears it.</summary>
    void OwnBuff(byte mode)
    {
        int me = own.UpperTargetId;
        var b = new BuffPacket(mode, me, Key, me, 0, mode == BuffPacket.Add ? new BuffState(0, 0, Aura, 1, 1, 1) : null, 0);
        var before = own.Find(Key);
        own.Apply(b);
        Call("OwnBuffToMyInfo", b, before, own.Find(Key));
    }

    /// <summary>The window avatar's items with the weapon in the right hand (the left hand off).</summary>
    void Wear(bool on)
    {
        Func<IReadOnlyList<EquipItem>, IReadOnlyList<EquipItem>> dress = on
            ? items => items.Where(e => e.Slot != EquipSlot.RH && e.Slot != EquipSlot.LH)
                .Append(new EquipItem { Id = Weapon, Uid = 9101, Slot = EquipSlot.RH, Rarity = 1, Amount = 1 }).ToList()
            : null;
        typeof(AvatarView).GetField("dress", Private)!.SetValue(view, dress);
        view.Refresh();
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 240_000) { fails.Add($"timed out at stage {stage}"); Finish(); return; }
        try
        {
            switch (stage)
            {
                case 0:
                    if (GetTree().CurrentScene is not HudScene h || !Ms2Godot.Field.LoadComplete) return;
                    if (++wait < 30) return;
                    hud = h;
                    own = Get<Ms2.Ui.Skills.AdditionalBuffList>("ownBuffs");
                    var tables = Get<Ms2.Ui.UiModel>("hudModel").Tables;
                    var lv = tables.Additional.GetLevel(Aura, 1);
                    Check(lv is { KeepEffect.Length: > 0, DurationTick: 0, CoolDownTime: 0f }, $"{Aura} is a continuous keep effect ({lv?.KeepEffect})");
                    var item = tables.Items.Get(Weapon);
                    Check(item != null && item.AdditionalEffectIds.Contains(Aura.ToString()), $"{Weapon} grants {Aura}");
                    if (own == null || fails.Count > 0) { Finish(); return; }
                    Call("ToggleMyInfo");
                    wait = 0; stage = 1;
                    return;
                case 1:
                    view = hud.GetChildren().OfType<AvatarView>().LastOrDefault(v => !v.IsQueuedForDeletion());
                    if (view == null && ++wait < 600) return;
                    Check(view != null, "the window's avatar is built");
                    if (view == null) { Finish(); return; }
                    Wear(true);
                    wait = 0; stage = 2;
                    return;
                case 2:
                    if (++wait < 10) return;
                    Check(view.ClonedKeepEffectsShown == 0, "the weapon alone shows no aura (the player has no effect)");
                    OwnBuff(BuffPacket.Add);
                    wait = 0; stage = 3;
                    return;
                case 3:   // m_218 runs out 100 ms after the change
                    if (view.ClonedKeepEffectsShown == 0 && ++wait < 300) return;
                    Check(view.ClonedKeepEffectsShown == 1, $"the player's {Aura} shows on the avatar ({view.ClonedKeepEffectsShown})");
                    OwnBuff(BuffPacket.Remove);
                    wait = 0; stage = 4;
                    return;
                case 4:
                    if (view.ClonedKeepEffectsShown != 0 && ++wait < 300) return;
                    Check(view.ClonedKeepEffectsShown == 0, "the effect's removal clears it from the avatar");
                    OwnBuff(BuffPacket.Add);
                    wait = 0; stage = 5;
                    return;
                case 5:
                    if (view.ClonedKeepEffectsShown == 0 && ++wait < 300) return;
                    Check(view.ClonedKeepEffectsShown == 1, "added again, it shows again");
                    Wear(false);
                    wait = 0; stage = 6;
                    return;
                case 6:
                    if (++wait < 10) return;
                    Check(view.ClonedKeepEffectsShown == 0, "the avatar without the weapon shows no aura");
                    Wear(true);   // the rebuild is deferred to the frame's end
                    wait = 0; stage = 7;
                    return;
                case 7:
                    if (++wait < 10) return;
                    Check(view.ClonedKeepEffectsShown == 1, "the weapon back on, the aura is cloned again");
                    OwnBuff(BuffPacket.Remove);
                    Finish();
                    return;
            }
        }
        catch (Exception e) { fails.Add($"stage {stage} threw " + e); Finish(); }
    }
}
