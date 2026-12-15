using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Items;
using Ms2Godot.Look;
using Ms2Godot.Ui.Create;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/create_customize_flags.tscn) of the customize flags character creation reads for the hairs and
/// face decals it offers: for every job and gender, each HR and FD row's <see cref="ItemCustomize"/> edit flags (EditItems::GetFlags)
/// equal the item's controller in the item tables (<see cref="ItemModelTable.CustomizeFor"/>), and some hair and some decal is
/// editable. The GMS2 presets keep the flags in the part's &lt;customize&gt; child (&lt;HR scale pony&gt;, &lt;FD scale rotation
/// translation&gt;) where the KMS rows carry them on the element. Needs MS2_DATA (or local.cfg). Quits with 0 when all hold, else 1.
/// </summary>
public partial class CreateCustomizeFlagsCheck : Node
{
    public override void _Ready()
    {
        var fails = new List<string>();
        try { Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"create customize flags: {(fails.Count == 0 ? "ok" : $"FAIL ({fails.Count})\n  " + string.Join("\n  ", fails.Take(40)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static void Run(List<string> fails)
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var items = new ItemDataTable(packs);
        var models = new ItemModelTable(packs);
        var look = new CreateLook(packs, ColorPalettes.Of(packs), "ko");
        var seen = new HashSet<int>();
        int hairs = 0, decals = 0, editHair = 0, editDecal = 0;
        foreach (int job in Enumerable.Range(1, 200))
            foreach (int gender in new[] { 0, 1 })
            {
                look.JobCode = job; look.Gender = gender;
                foreach (var slot in new[] { EquipSlot.HR, EquipSlot.FD })
                    foreach (var row in look.SlotRows(slot))
                    {
                        if (!seen.Add(row.Id)) continue;
                        var c = look.Customize(row.Id);
                        var m = models.CustomizeFor(items.Get(row.Id));
                        if (slot == EquipSlot.HR) { hairs++; if (c.EditFlags != 0) editHair++; }
                        else { decals++; if (c.EditFlags != 0) editDecal++; }
                        if (c.EditFlags != m.EditFlags)
                            fails.Add($"{slot} {row.Id}: creation flags {c.EditFlags}, item tables {m.EditFlags}");
                    }
            }
        GD.Print($"create customize flags: hair {editHair}/{hairs} editable, decal {editDecal}/{decals} editable");
        if (editHair == 0) fails.Add($"no editable hair among the {hairs} offered");
        if (editDecal == 0) fails.Add($"no editable face decal among the {decals} offered");
    }
}
