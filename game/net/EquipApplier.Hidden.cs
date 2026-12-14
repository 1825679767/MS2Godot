using Godot;

namespace Ms2Godot.Net;

public sealed partial class EquipApplier
{
    /// <summary>
    /// A pc's worn item effects as its models are tagged hidden or untagged (CEquipment::FUN_1411e8eb0 / FUN_1411e9020,
    /// equipment.cpp:1865-1896, from PC::vfunc_23 and the optimizer's PC::vfunc_24): each model's vfunc_17
    /// (equipmodel.cpp:434-441) stops its effect handles when hidden (FUN_1412034e0, :1232-1239) and starts its idle effects
    /// again when shown (FUN_141202bd0, :1113-1131, the slots empty after the stop, so nothing is kept), and
    /// CEquipItem::FUN_1411dd280 (equipitem.cpp:499-518) hangs the enchant glow again on every tag change. A restarted effect
    /// begins at its start: the parts that start late (a census: every item idle part loops, some start up to 1.2 s late)
    /// wait their delay again. Hidden here frees the idle effects and the glows; shown plays them as a fresh dress does.
    /// While hidden nothing starts them again (<see cref="BuiltLook.EffectsHidden"/>): a stance change, a reapply, a new apply
    /// or the glow option leave the pc bare, and the show plays the effects of the stance and items it then has.
    /// </summary>
    public void SetItemEffectsShown(Node3D visual, bool shown)
    {
        if (visual == null || !GodotObject.IsInstanceValid(visual) || !looks.TryGetValue(visual, out var look)) return;
        var model = visual.GetNodeOrNull<Node3D>(ModelPath);
        if (model == null) return;
        look.EffectsHidden = !shown;
        if (shown) PlayIdleEffects(visual, look, look.Worn);
        else foreach (var fx in model.FindChildren("itemfx_*", "", true, false)) { fx.Name = "old_" + fx.Name; fx.QueueFree(); }
        PlayEnchantGlows(visual, look, shown && EnchantEffectShown());
    }
}
