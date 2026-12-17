using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Net.Packets;
using Ms2Godot.Movement;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/pc_info_gem_doll.tscn): the other character's window (0x4ec8) wears the record's
/// transparency gem on its paper doll (uipcinfodialog.cpp:436-446), so the gem's hidden cap stays off the doll's look, and
/// MyPC's ride with hidePCInfo above 1 closes the window (mypc.cpp:3311) while a hidePCInfo 0 ride keeps it. The HUD opens
/// the window over a record of another character wearing a cap and a transparency gem that hides the cap slot. Quits with
/// 0 when all checks pass, else 1.
/// </summary>
public partial class PcInfoGemDollCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new PcInfoGemDollDriver());
    }
}

/// <summary>Driver at tree root so it outlives the ChangeSceneToFile into res://ui/hud.tscn.</summary>
public partial class PcInfoGemDollDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const int Cap = 11300001;
    const int PlainMount = 50600171, HidingMount = 99910320;   // hidePCInfo 0 and 2
    HudScene hud;
    Ms2.Ui.RideeRow plain, hiding;
    int stage, wait, gemId;
    readonly List<string> fails = new();
    readonly ulong startMs = Time.GetTicksMsec();

    void Check(bool ok, string what) { GD.Print($"pc_info_gem_doll {(ok ? "ok" : "FAIL")}: {what}"); if (!ok) fails.Add(what); }

    void Finish()
    {
        GD.Print(fails.Count == 0 ? "pc_info_gem_doll OK" : $"pc_info_gem_doll {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
        SetProcess(false);
    }

    T Get<T>(string name) => (T)typeof(HudScene).GetField(name, Private)!.GetValue(hud);
    bool PcInfoOpen => (bool)typeof(HudScene).GetProperty("PcInfoOpen", Private)!.GetValue(hud)!;
    void Ride(Ms2.Ui.RideeRow row) => typeof(HudScene).GetMethod("OnOwnRide", Private)!.Invoke(hud, new object[] { row });

    public override void _Ready()
    {
        try
        {
            var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
            plain = RideData.Load(packs, PlainMount)?.UiRow;
            hiding = RideData.Load(packs, HidingMount)?.UiRow;
            if (plain == null || hiding == null) { fails.Add("mount rows missing"); Finish(); return; }
            GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
        }
        catch (Exception e) { fails.Add("setup threw " + e); Finish(); }
    }

    /// <summary>A transparency gem (gem subtype 1) of the item table, so the record avatar's CanUseItem has its data.</summary>
    int TransparencyGem()
    {
        var items = Get<Ms2.Ui.UiModel>("hudModel").Tables.Items;
        for (int id = 70000001; id < 71000000; id++)
            if (items.Get(id) is { IsGemItem: true, GemSubtype: Ms2.Ui.Hud.GemEquip.TransparencyType }) return id;
        return 0;
    }

    void OpenRecord()
    {
        var me = (MyCharacter)typeof(HudScene).GetMethod("OfflineMe", Private)!.Invoke(hud, null)!;
        var info = me.ToPcInfo(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        info.IsLocal = false;
        info.CharacterId = 777_000_777;   // no field PC: the record avatar is a PC bang and VIP wearer
        var flags = new bool[10]; flags[0] = true;   // the first flag hides the cap (EquipSlot CP)
        info.Equips = (info.Equips ?? Array.Empty<EquipItem>()).Where(e => e.Slot != EquipSlot.CP)
            .Append(new EquipItem { Id = Cap, Uid = 9001, Slot = EquipSlot.CP, Rarity = 1, Amount = 1 }).ToList();
        info.Gems = new[] { new EquipItem { Id = gemId, Uid = 9002, GemType = 1, GemId = gemId, GemHidden = flags, Amount = 1, Rarity = 1 } };
        Get<Ms2.Ui.Hud.PcInfoRequests>("pcInfoRequests").Info = info;
        typeof(HudScene).GetMethod("OpenPcInfo", Private)!.Invoke(hud, null);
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
                    gemId = TransparencyGem();
                    Check(gemId != 0, $"a transparency gem in the item table ({gemId})");
                    if (gemId == 0) { Finish(); return; }
                    OpenRecord();
                    wait = 0; stage = 1;
                    return;
                case 1:
                    if (Get<AvatarView>("pcInfoView") == null && ++wait < 600) return;
                    var view = Get<AvatarView>("pcInfoView");
                    Check(PcInfoOpen, "the window opens over the record");
                    Check(view != null, "the doll is built");
                    if (view == null) { Finish(); return; }
                    var look = (Ms2Godot.Net.CharacterLook)typeof(AvatarView).GetField("otherLook", Private)!.GetValue(view)!;
                    Check(look.Items.All(e => e.Slot != EquipSlot.CP), "the transparency gem keeps the cap off the doll");
                    Check(look.Items.Count > 0, $"the doll wears the rest ({look.Items.Count} items)");
                    Ride(plain);
                    Check(PcInfoOpen, $"riding {PlainMount} (hidePCInfo {plain.HidePCInfo}) keeps it");
                    Ride(null);
                    Ride(hiding);
                    wait = 0; stage = 2;
                    return;
                case 2:   // Close runs the movie's close; IsClosed turns at its end (UiController closeState 2)
                    if (PcInfoOpen && ++wait < 300) return;
                    Check(!PcInfoOpen, $"riding {HidingMount} (hidePCInfo {hiding.HidePCInfo}) closes it");
                    Ride(null);
                    Finish();
                    return;
            }
        }
        catch (Exception e) { fails.Add($"stage {stage} threw " + e); Finish(); }
    }
}
