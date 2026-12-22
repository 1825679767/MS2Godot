using System.Linq;
using Godot;
using Ms2.Avm2.Flash;

namespace Ms2Godot.Ui;

/// <summary>The scripted live run's slot tooltip hook: the viewport point over a slot of an open window, so the run can put the
/// mouse there and the movie asks its own tooltip (getSlotTooltip) as a hover does.</summary>
public partial class HudScene
{
    /// <summary>The middle of the slot bound as <paramref name="slot"/> in the window <paramref name="which"/> ("bag", "pet" or "other"),
    /// in viewport pixels; null when that window or slot is not there.</summary>
    public Vector2? SlotScreenPointScripted(string which, string slot)
    {
        MovieDialog movie = which switch { "bag" => inventoryMovie, "pet" => petSystemMovie, "other" => otherPetMovie, _ => null };
        if (which == "bag" && NativeBag is { } bag && inventoryMovie.View is { } bagView)
            return NativeSlotPoint(bag, slot) is { } p ? bagView.GetGlobalTransformWithCanvas() * p : null;
        if (movie?.View is not { } view || movie.Host.BindingScope(slot) is not AsDisplayObject obj) return null;
        var b = obj.GetBounds(null);
        return view.GetGlobalTransformWithCanvas() * new Vector2((float)(b.X + b.W / 2), (float)(b.Y + b.H / 2));
    }

    /// <summary>The slot name of the own pet's window (the pet item's slot) and of an other player's pet window.</summary>
    public string PetWindowSlotScripted(bool other) => other ? otherPet?.SlotBinding : petSystem?.SlotBinding;

    /// <summary>How many tooltips the tooltip movie shows now.</summary>
    public static int OpenTooltipsScripted() => Ms2.Ui.UiHost.Tooltips is Ms2.Ui.TooltipController t ? t.Open.Count : -1;

    /// <summary>The pet window's collect tab, then the tooltip the movie asks for the card of pet <paramref name="pet"/> pinned on the
    /// window ("getTooltip", "collect_pet", pet: the same TooltipManager route a hover takes); the log line, with how many tooltips
    /// the tooltip movie shows afterwards.</summary>
    public string PinPetCollectTipScripted(uint pet)
    {
        if (petSystemMovie is not { } movie || !PetSystemOpen) return "no pet window";
        petSystem.OpenCollectTab(1);
        if (movie.Host.Entity is not AsDisplayObject field) return "no window object";
        var p = movie.Player;
        var rt = p.RT;
        if (rt.GetClass("scaleform.ms2.manager.TooltipManager") is not { } tm) return "no TooltipManager class";
        var manager = p.Call(tm, "init", p.Stage);
        if (Ms2.Avm2.Rt.IsNullish(manager)) return "no tooltip manager";
        var id = p.Call(rt.GetClass("scaleform.ms2.common.CommonDef"), "getID", field);
        var data = p.Call(rt.GetClass("scaleform.ms2.Data.MS2DataModel"), "getUserData", id, "getTooltip", "collect_pet", (double)pet);
        if (Ms2.Avm2.Rt.IsNullish(data)) return $"collect_pet {pet} gave nothing";
        object CallOwn(string local, params object[] args)
        {
            var ns = (manager as Ms2.Avm2.AsObject)?.Traits?.All.FirstOrDefault(b => b.Local == local && b.Kind == Ms2.Avm2.BindingKind.Method)?.Ns ?? Ms2.Avm2.Ns.Public;
            object r = null;
            rt.Guard("invoke " + ns + "::" + local, () => r = rt.CallProperty(manager, new Ms2.Avm2.Name(local, new[] { ns }), args));
            return r;
        }
        CallOwn("destroyTooltipByOwner", field);
        CallOwn("createTooltip", data, field);
        return $"collect_pet {pet} -> createTooltip, tooltips open {OpenTooltipsScripted()}";
    }
}
