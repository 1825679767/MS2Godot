using System.Collections.Generic;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/effect_light_follow.tscn, game data) that a light part of an effect on an actor follows the
/// node it hangs under (CLightEffect::vfunc_3 @0x14144a2d0, lighteffectparam.cpp:329-347; vfunc_9 @0x14144acc0 to
/// FUN_14144b0d0 @0x14144b0d0: the light's place is the node's world translate each update), on an actor built as a model
/// is: a Y-up actor, its model node in the nif's Z-up frame, a skeleton under it.
/// - the Temple of the Forgotten's keep light (BG/Common/Eff_Light_defalt03.xml, parent "Scene Root", translate (0, -250, 150),
///   all update bits), kept on the actor through RegionSkills.SpawnOn: it starts at the model root's place of the translate,
///   and after the actor walks and turns it is at the new one (it stayed at the spawn before);
/// - CH/Common/Eff_Light.xml (parent Eff_UI, no such node so the model root; update translate only, a SeparateNode): the
///   translate is added to the root's place unturned, whatever way the actor faces;
/// - the same keep light played on the actor through CombatLayer.PlayEffectOn follows too;
/// - a move below the step does not rewrite the light; 1000 frames of a walking actor allocate 0 B.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class EffectLightFollowCheck : Node3D
{
    const string Keep = "BG/Common/Eff_Light_defalt03.xml", TranslateOnly = "CH/Common/Eff_Light.xml";
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    static Vector3 Godot(Ms2.Formats.Model.Vec3 c) => new((float)c.X, (float)c.Z, (float)-c.Y);

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var table = new EffectTable(packs);
        Check(table.Get(Keep) is { } k && k.Exists(p => p.Type == "light" && p.ParentNode == "Scene Root"), $"{Keep} has no light part on Scene Root");
        Check(table.Get(TranslateOnly) is { } t && t.Exists(p => p.Type == "light" && p.UpdateTranslate && !p.UpdateRotation && !p.UpdateScale),
            $"{TranslateOnly} has no translate-only light part");
        var set = FieldLightSet.Read(new List<FieldEntity>());
        FieldLights.Add(set, 1f);

        var field = new FieldStub(packs);
        AddChild(field);
        var fx = new RegionSkills(packs, builder);
        field.AddChild(fx);
        var combat = new CombatLayer(packs, builder, table, field) { ViewerOf = () => null };
        fx.ViewerOf = () => null;

        // the actor as ModelBuilder makes one: Y up, the model node in the nif's Z-up frame, its skeleton under it
        var actor = new Node3D { Name = "Actor" };
        field.AddChild(actor);
        var model = new Node3D { Name = "Model", Transform = Ui.EffectNif.ZUp };
        actor.AddChild(model);
        model.AddChild(new Skeleton3D { Name = "Skeleton" });

        void Place(Vector3 at, float yaw) => actor.GlobalTransform = new Transform3D(new Basis(Vector3.Up, yaw), at);
        // the keep light: nif (0, -250, 150) is Godot (0, 150, 250) under the model node, turned with the actor
        Vector3 KeepAt(Vector3 at, float yaw) => at + new Basis(Vector3.Up, yaw) * new Vector3(0, 150, 250);
        // translate only: the root's place plus client (-35, -35, -80), Godot (-35, -80, 35), never turned
        Vector3 UiAt(Vector3 at) => at + new Vector3(-35, -80, 35);
        FieldLight Slot(int i) => i < set.Effects.Length ? set.Effects[i] : null;
        string Near(FieldLight l, Vector3 want) => l == null ? "no light" : (Godot(l.Position) - want).Length() < 0.5f ? null : $"at {Godot(l.Position)}, want {want}";

        Place(new Vector3(1000, 50, -2000), 0f);
        int h = fx.SpawnOn(Keep, actor, 0);
        Check(h != 0, "the keep light effect did not spawn");
        fx._Process(0.016);
        var keep = Slot(0);
        Check(Near(keep, KeepAt(new Vector3(1000, 50, -2000), 0f)) is null, $"keep light at the start: {Near(keep, KeepAt(new Vector3(1000, 50, -2000), 0f))}");
        Place(new Vector3(1800, 60, -1500), 1.2f);
        fx._Process(0.016);
        Check(Near(keep, KeepAt(new Vector3(1800, 60, -1500), 1.2f)) is null, $"keep light after the walk and turn: {Near(keep, KeepAt(new Vector3(1800, 60, -1500), 1.2f))}");
        var before = keep?.Position ?? default;
        Place(new Vector3(1800.5f, 60, -1500), 1.2f);
        fx._Process(0.016);
        Check(keep == null || keep.Position == before, "a move below the step rewrote the light");

        int h2 = fx.SpawnOn(TranslateOnly, actor, 0);
        Check(h2 != 0, "the translate-only light effect did not spawn");
        fx._Process(0.016);
        var ui = Slot(1);
        Check(Near(ui, UiAt(new Vector3(1800.5f, 60, -1500))) is null, $"translate-only light at the start: {Near(ui, UiAt(new Vector3(1800.5f, 60, -1500)))}");
        Place(new Vector3(500, 0, 300), -2.5f);
        fx._Process(0.016);
        Check(Near(ui, UiAt(new Vector3(500, 0, 300))) is null, $"translate-only light after the walk and turn: {Near(ui, UiAt(new Vector3(500, 0, 300)))}");

        combat.PlayEffectOn(Keep, actor, 0);
        combat.Process(0.016f);
        var fromCombat = Slot(2);
        Check(Near(fromCombat, KeepAt(new Vector3(500, 0, 300), -2.5f)) is null, $"combat keep light at the start: {Near(fromCombat, KeepAt(new Vector3(500, 0, 300), -2.5f))}");
        Place(new Vector3(-700, 20, 900), 0.4f);
        combat.Process(0.016f);
        Check(Near(fromCombat, KeepAt(new Vector3(-700, 20, 900), 0.4f)) is null, $"combat keep light after the walk: {Near(fromCombat, KeepAt(new Vector3(-700, 20, 900), 0.4f))}");

        int step = 0;
        long bytes = CheckAlloc.Least(() =>
        {
            for (int i = 0; i < 1000; i++)
            {
                Place(new Vector3(-700 + (++step & 1) * 5, 20, 900), 0.4f);
                fx._Process(0.001);
                combat.Process(0.001f);
            }
        });
        Check(bytes == 0, $"1000 frames of a walking actor with three following lights allocated {bytes} B");

        GD.Print($"effect light follow: keep {Godot(keep?.Position ?? default)}, translate-only {Godot(ui?.Position ?? default)}, combat {Godot(fromCombat?.Position ?? default)}, bytes {bytes}");
        FieldLights.Clear(set);
        foreach (var f in fails) GD.PrintErr("FAIL " + f);
        GD.Print(fails.Count == 0 ? "effect light follow: ok" : $"effect light follow: {fails.Count} FAILED");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
