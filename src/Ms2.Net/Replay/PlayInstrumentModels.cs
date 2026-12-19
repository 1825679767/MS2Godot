using Ms2.Net.Packets;

namespace Ms2.Net.Replay;

/// <summary>The instrument fields StatePlayInstrument's models read: the item held in the hands (<paramref name="HeldItemId"/>,
/// 0 for none; the item itself when its ItemPreset is set, CItemData::GetItemPreset) and the slot of its model's first group
/// (<paramref name="HeldSlot"/>: the slot CEquipment::FUN_1411ec190 shows it in, equipment.cpp:2174-2196), the row's
/// m_strAsset and m_strAnimationReady.</summary>
public readonly record struct InstrumentModelRow(int HeldItemId, EquipSlot HeldSlot, string Asset, string Ready);

/// <summary>
/// The instrument's own models of StatePlayInstrument (state 0x2f) on a field PC, the own one or another (the item preview
/// avatar has its own, ui/AvatarView). Enter (StatePlayInstrument::vfunc_4 @0x140dde460, stateplayinstrumentdata.cpp:247-316),
/// in the client's order:
/// <list type="bullet">
/// <item>a row asset with ".kfm" in it is an "MS2Actor" entity of its own (EntityWorldManager::FUN_1411ce7c0, :250-279): its
/// KfmAsset is "urn:gamebryo-animation:" + the asset's file name (FUN_141b6ed00 -> FUN_141b6eb80, util.cpp:461-471,
/// <see cref="KfmName"/>), at the owner's position and rotation (vfunc_18, vfunc_20), scale 1, its AnimationReady the row's
/// ready animation (property 0x3ff293c8), shown (0xa0b6b179) as the owner is not an AvatarPC;</item>
/// <item>any other asset is a model of the "Effect" archive hung under the owner entity's scene root (:281-298);</item>
/// <item>an item with an ItemPreset is put on as a new item of the same id with Variant 5 (PC::vfunc_127, :300-316;
/// FUN_1417b8370 is the DynamicCast to PC, so any PC), in the slots of its model's groups: an LH-only model leaves the
/// worn right hand item (FUN_1411ec190); a data set whose instrument items name no preset holds the row's equip item
/// (<see cref="InstrumentModelRow.HeldItemId"/>).</item>
/// </list>
/// Every state animation the PC plays (FUN_140de0780 @0x140de0780, :661-670) plays by the same name on the kfm entity too,
/// at the PC's animation speed (FUN_14165eb80): <see cref="Anim"/>.
/// Exit (vfunc_5 @0x140ddf110, :333-369): the hung model is detached, the item taken off (vfunc_128), the entity's node
/// detached and the entity destroyed. Every way out of the state runs it; an owner that goes with the state on
/// (a despawn, a field change, a relogin) takes its models with it: <see cref="Drop"/>.
/// The owner gives the hooks: the field's effect layer for the hung model, the field's actors for the entity, its redress
/// for the held item (<see cref="Held"/> on layer 5, before the held object weapon).
/// </summary>
public sealed class PlayInstrumentModels
{
    /// <summary>The item's preset flag and the row's asset and ready animation; null without an instrument row (vfunc_4
    /// returns before any model).</summary>
    public Func<int, InstrumentModelRow?> Lookup;
    /// <summary>The same fields by instrument row id, for a GMS2 record (it names the instrument, not the item).</summary>
    public Func<int, InstrumentModelRow?> LookupInstrument;
    /// <summary>The held item changed (<see cref="Held"/>): the owner dresses its body again (vfunc_127 / vfunc_128).</summary>
    public Action HeldChanged;
    /// <summary>The Effect archive model hung on the owner: its handle, 0 when it did not load.</summary>
    public Func<string, int> Hang;
    /// <summary>The hung model taken off (detached and dropped).</summary>
    public Action<int> Unhang;
    /// <summary>The kfm entity of a name (<see cref="KfmName"/>) with its ready animation, at the owner now; null when the
    /// kfm is missing.</summary>
    public Func<string, string, object> Spawn;
    /// <summary>A sequence by name on the kfm entity at a speed (AnimSvc PlayAnimation, bForce false).</summary>
    public Action<object, string, float> Play;
    /// <summary>The kfm entity destroyed.</summary>
    public Action<object> Destroy;
    /// <summary>The field's effect layer now (null without one): a hung model is taken off only in the layer it was hung in.</summary>
    public Func<object> Layer;

    int model;
    object modelLayer;

    /// <summary>The item worn on layer 5 for the state (m_spItem), null when none.</summary>
    public EquipItem Held { get; private set; }
    /// <summary>The hung model's handle (m_spEffect), 0 when none.</summary>
    public int Model => model;
    /// <summary>The kfm entity (m_spEntity), null when none.</summary>
    public object Actor { get; private set; }

    /// <summary>The entity's kfm name of a row asset (FUN_141b6ed00: the file name, no folder and no extension).</summary>
    public static string KfmName(string asset)
    {
        if (string.IsNullOrEmpty(asset)) return "";
        string s = asset.Replace('\\', '/');
        int slash = s.LastIndexOf('/');
        if (slash >= 0) s = s.Substring(slash + 1);
        int dot = s.LastIndexOf('.');
        return dot > 0 ? s.Substring(0, dot) : s;
    }

    /// <summary>Whether a row asset is a kfm entity (m_strAsset.Find(".kfm") != -1, case as written), else an Effect model.</summary>
    public static bool IsKfm(string asset) => asset != null && asset.Contains(".kfm", StringComparison.Ordinal);

    /// <summary>vfunc_4's models for <paramref name="itemId"/>, or on GMS2 for the record's <paramref name="instrumentId"/>
    /// (<see cref="LookupInstrument"/>); the last state's are taken off first.</summary>
    public void Enter(int itemId, int instrumentId = 0)
    {
        Exit();
        if ((instrumentId > 0 ? LookupInstrument?.Invoke(instrumentId) : Lookup?.Invoke(itemId)) is not { } row) return;
        if (!string.IsNullOrEmpty(row.Asset))
        {
            if (IsKfm(row.Asset)) Actor = Spawn?.Invoke(KfmName(row.Asset), row.Ready);
            else
            {
                model = Hang?.Invoke(row.Asset) ?? 0;
                modelLayer = model != 0 ? Layer?.Invoke() : null;
            }
        }
        if (row.HeldItemId != 0)
        {
            Held = new EquipItem { Id = row.HeldItemId, Slot = row.HeldSlot, Amount = 1, Variant = 5 };
            HeldChanged?.Invoke();
        }
    }

    /// <summary>FUN_140de0780's entity half: the PC's state animation by name on the kfm entity.</summary>
    public void Anim(string name, float speed)
    {
        if (Actor != null && !string.IsNullOrEmpty(name)) Play?.Invoke(Actor, name, speed);
    }

    /// <summary>vfunc_5: the hung model, the held item and the kfm entity go, in the client's order.</summary>
    public void Exit()
    {
        TakeModel();
        if (Held != null)
        {
            Held = null;
            HeldChanged?.Invoke();
        }
        TakeActor();
    }

    /// <summary>The owner goes with the state on: the models go, and the body is not dressed again (it goes too).</summary>
    public void Drop()
    {
        TakeModel();
        Held = null;
        TakeActor();
    }

    void TakeModel()
    {
        if (model != 0 && ReferenceEquals(modelLayer, Layer?.Invoke())) Unhang?.Invoke(model);
        model = 0;
        modelLayer = null;
    }

    void TakeActor()
    {
        if (Actor != null) Destroy?.Invoke(Actor);
        Actor = null;
    }
}
