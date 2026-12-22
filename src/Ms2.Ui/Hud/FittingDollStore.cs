using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// A live fitting doll entity on the field (FittingDollPC, client/ms2/fittingdollslot_1.cpp:258-509), created by
/// CSceneStateGame::OnFittingDoll mode 0 (@0x14172b350, scenestategame.cpp:12136) and updated by modes 1, 6, 7 and 8.
/// </summary>
public sealed class FittingDollEntity
{
    /// <summary>FittingDollPC::vfunc_19 (@0x14121c1c0, fittingdollslot_1.cpp:359): the doll hovers +10 Z above its cell.</summary>
    public const float HoverZ = 10f;

    public int ObjectId { get; init; }
    public long InstanceId { get; init; }
    public int ItemId { get; init; }
    public bool Skin { get; init; }
    public int Gender { get; init; }
    public string Asset { get; init; } = "";
    public Vector3 Position { get; init; }
    public Vector3 Rotation { get; init; }
    public int[] DefaultItems { get; init; } = Array.Empty<int>();
    public SkinColor SkinColor { get; init; }
    public readonly Dictionary<byte, EquipItem> Worn = new();
    public int LastPoseResult { get; set; }

    public FittingDollView ToView() => new(ItemId, Skin, Gender);

    /// <summary>Combined visual equipment list: default items first, overridden by any currently equipped doll items.</summary>
    public List<EquipItem> VisualEquips(Func<int, EquipSlot> slotOfId = null)
    {
        var list = new List<EquipItem>(DefaultItems.Length + Worn.Count);
        foreach (int id in DefaultItems)
        {
            if (id <= 0) continue;
            var slot = slotOfId != null ? slotOfId(id) : 0;
            list.Add(new EquipItem { Id = id, Slot = slot });
        }
        foreach (var kv in Worn) list.Add(kv.Value);
        return list;
    }
}

/// <summary>
/// Field-scoped registry of spawned <see cref="FittingDollEntity"/> instances, driven by <see cref="FittingDollMessage"/>
/// (CSceneStateGame::OnFittingDoll @0x14172b350, scenestategame.cpp:12129-12253).
/// </summary>
public sealed class FittingDollStore
{
    readonly Dictionary<long, FittingDollEntity> byUid = new();
    readonly Dictionary<int, FittingDollEntity> byObjectId = new();

    /// <summary>Resolves doll metadata (gender, skin type, default items, skin colour pair, kfm asset name) from a doll item id
    /// (FittingDollPC::InitFromItem @0x14121bab0, fittingdollslot_1.cpp:258-289).</summary>
    public Func<int, (int Gender, bool Skin, int[] DefaultItems, SkinColor SkinColor, string Asset)?> ResolveDollItem;

    public event Action<FittingDollEntity> Spawned;
    public event Action<int, long> Removed;
    public event Action<FittingDollEntity> EquipmentChanged;
    public event Action<FittingDollEntity, int> Posed;

    public int Count => byUid.Count;
    public IEnumerable<FittingDollEntity> All => byUid.Values;
    public FittingDollEntity Get(long uid) => byUid.GetValueOrDefault(uid);
    public FittingDollEntity GetByObjectId(int objectId) => byObjectId.GetValueOrDefault(objectId);

    /// <summary>Parses a fittingdollSkinColor "r,g,b" attribute via FUN_14028c0d0 (commonutil.cpp:314-325) and unpacks
    /// 0xffRRGGBB via FUN_141b6dea0 (fittingdollslot_1.cpp:280-281).</summary>
    public static Rgba ParseSkinColor(string text)
    {
        uint packed = Ms2.Formats.World.ObjectData.ParseRgbColor(text);
        return packed != 0 ? UserSkinColor.UnpackRgb(unchecked((int)packed)) : default;
    }

    /// <summary>Reads FittingDoll metadata from <see cref="GameTables"/> (ItemData.InstallObjCode -> ObjectData.Cube.Doll;
    /// fittingdollslot_1.cpp:270-288, :450-461).</summary>
    public static (int Gender, bool Skin, int[] DefaultItems, SkinColor SkinColor, string Asset)? ResolveFromTables(GameTables tables, int itemId)
    {
        var item = tables?.Items.Get(itemId);
        if (item == null || item.InstallObjCode == 0) return null;
        var doll = tables.ObjectDataOf(item.InstallObjCode)?.Cube?.Doll;
        if (doll == null) return null;
        var c0 = doll.SkinColors[0] != 0 ? UserSkinColor.UnpackRgb(unchecked((int)doll.SkinColors[0])) : default;
        var c1 = doll.SkinColors[2] != 0 ? UserSkinColor.UnpackRgb(unchecked((int)doll.SkinColors[2])) : default;
        return (doll.Gender, doll.Type != 0, doll.DefaultItems ?? Array.Empty<int>(), new SkinColor(c0, c1), doll.Asset ?? "");
    }

    /// <summary>Applies an inbound <see cref="FittingDollMessage"/> (modes 0, 1, 6, 7, 8).</summary>
    public void Apply(FittingDollMessage message)
    {
        switch (message)
        {
            case FittingDollMessage.Spawn s:
                if (byUid.TryGetValue(s.InstanceId, out var prev)) byObjectId.Remove(prev.ObjectId);
                if (byObjectId.TryGetValue(s.Kind, out var prevObj)) byUid.Remove(prevObj.InstanceId);
                var meta = ResolveDollItem?.Invoke(s.Field28);
                var entity = new FittingDollEntity
                {
                    ObjectId = s.Kind,
                    InstanceId = s.InstanceId,
                    ItemId = s.Field28,
                    Gender = meta?.Gender ?? 0,
                    Skin = meta?.Skin ?? false,
                    Asset = meta?.Asset ?? "",
                    Position = s.Position,
                    Rotation = s.Rotation,
                    DefaultItems = meta?.DefaultItems ?? Array.Empty<int>(),
                    SkinColor = meta?.SkinColor ?? default,
                };
                if (s.Items != null)
                {
                    foreach (var di in s.Items)
                    {
                        if (di?.Item == null) continue;
                        di.Item.Slot = (EquipSlot)di.Slot;
                        entity.Worn[di.Slot] = di.Item;
                    }
                }
                byUid[entity.InstanceId] = entity;
                byObjectId[entity.ObjectId] = entity;
                Spawned?.Invoke(entity);
                break;

            case FittingDollMessage.Remove r:
                if (byObjectId.Remove(r.Id, out var gone))
                {
                    byUid.Remove(gone.InstanceId);
                    Removed?.Invoke(gone.ObjectId, gone.InstanceId);
                }
                break;

            case FittingDollMessage.Equip e:
                if (byUid.TryGetValue(e.DollUid, out var ed) && e.Item?.Item != null)
                {
                    e.Item.Item.Slot = (EquipSlot)e.Item.Slot;
                    ed.Worn[e.Item.Slot] = e.Item.Item;
                    EquipmentChanged?.Invoke(ed);
                }
                break;

            case FittingDollMessage.Unequip u:
                if (byUid.TryGetValue(u.DollUid, out var ud) && ud.Worn.Remove(u.Slot))
                    EquipmentChanged?.Invoke(ud);
                break;

            case FittingDollMessage.Pose p:
                if (byUid.TryGetValue(p.DollUid, out var pd))
                {
                    pd.LastPoseResult = p.Result;
                    if (p.Result != 0x19) Posed?.Invoke(pd, p.Result);
                }
                break;
        }
    }

    public void Clear()
    {
        byUid.Clear();
        byObjectId.Clear();
    }

    /// <summary>Nearest doll within <paramref name="maxDistance"/> in MS2 axes (FittingDollAction::vfunc_1 @0x14095b7d0 through
    /// CubeMapInformationService::FUN_1410cb1b0, cubemapinformationservice_3.cpp:3109-3130: the pc's point to each doll's cell point,
    /// at most ClientConstants FunctionCubeDistance2 (+0xfd8), which Define reads from the "FunctionCubeDistance" key with 135 as
    /// its default, unit_1402ab440_constantsblocks.cpp:775-776).</summary>
    public FittingDollEntity FindNearest(Vector3 playerPos, float maxDistance = FunctionCubes.DefaultActionRange)
    {
        if (byUid.Count == 0) return null;
        FittingDollEntity best = null;
        float bestSq = maxDistance * maxDistance;
        foreach (var d in byUid.Values)
        {
            float dSq = Vector3.DistanceSquared(playerPos, d.Position);
            if (dSq <= bestSq)
            {
                bestSq = dSq;
                best = d;
            }
        }
        return best;
    }

    /// <summary>Plot ownership guard: an unowned/offline plot (owner == 0) is never owned even when accountId == 0.</summary>
    public static bool OwnsPlot(long plotOwner, long accountId) => plotOwner != 0 && plotOwner == accountId;

    /// <summary>FittingDollAction::vfunc_6 (@0x14095ba60, actionkeyobject.cpp:2179): Common(0x646) + " - " + itemName.</summary>
    public static string ActionCaption(string baseAction, string itemName) => $"{baseAction} - {itemName}";

    /// <summary>
    /// UIFittingDollDialog::CanWearEquipment (@0x141934430, uifittingdolldialog.cpp:411-487): whether the player can swap
    /// equipment with the doll, 0 yes, else the notice's code, in the client's order.
    /// 1. No doll, player or plot: <see cref="FittingDollDialogController.NoDoll"/>; the plot of another account: 2.
    /// 2. The items the doll shows (CollectShownItems), its default ones too, except the body kinds (hair, face, face
    ///    decoration, ear): FittingDollPC::FUN_14121c870 (@0x14121c870, fittingdollslot_1.cpp:472-486) asks whether the player can
    ///    put it on: 0xb a dead player, 6 an item use error, 5 CanEquipItem refuses (which shows its own box). A dead player is
    ///    only refused here, at an item. One of them with a binding rule and no binding yet becomes the player's: Bound, which
    ///    asks first (:442-443, box 0x303).
    /// 3. The player's worn items of layers 1 and 0 (FUN_1411e22c0(1), equipment.cpp:936; never the variant-2 outfit): the
    ///    body kinds and the doll's other kind are skipped (:453-458), so a costume is no reason to refuse a game doll; the rest
    ///    must allow the doll's gender (FUN_14121c910, :490-500: 7 a male doll, 8 a female one). Its own kind codes 3 and 4
    ///    can't come up after the skip.
    /// </summary>
    /// <param name="dollItems">The doll's slots, <see cref="FittingDollEntity.VisualEquips"/>.</param>
    /// <param name="worn">The player's slots.</param>
    /// <param name="useError">Unk_Inventory::GetItemUseError.</param>
    /// <param name="canEquip">Unk_Inventory::CanEquipItem(item, slot, 0) (FUN_140a63900, inventory.cpp:1412).</param>
    public static (int Result, bool Bound) CanWearEquipment(
        FittingDollEntity doll,
        bool playerDead,
        bool ownsPlot,
        EquipmentSlots dollItems,
        EquipmentSlots worn,
        ItemModelTable models,
        Func<Item, int> useError,
        Func<Item, int, bool> canEquip)
    {
        if (doll == null) return (FittingDollDialogController.NoDoll, false);
        if (!ownsPlot) return (2, false);
        bool bound = false;
        if (dollItems != null)
            foreach (var item in dollItems.Shown())
            {
                if (WornEquipment.IsBodyKind(item.Data, models)) continue;
                if (playerDead) return (0xb, false);
                if (useError(item) != 0) return (6, false);
                if (!canEquip(item, EquipSlotOf(item, models))) return (5, false);
                if (InventoryController.NeedsBindConfirm(item)) bound = true;
            }
        if (worn != null)
            foreach (var item in worn.ShownDownFrom(1))
            {
                var d = item.Data;
                if (WornEquipment.IsBodyKind(d, models)) continue;
                // FUN_14053c810 for a skin doll, FUN_14053c870 for a game one (itemdata.cpp:572, :584)
                if (doll.Skin ? d.EquipSubtype is 0x13 or 0x15 : d.EquipSubtype == 0) continue;
                if (d.HasSkinType != doll.Skin) continue;
                if (!d.IsGenderAllowed(doll.Gender)) return (doll.Gender == 0 ? 7 : 8, false);
            }
        return (0, bound);
    }

    /// <summary>CItem::FUN_140527a20 (@0x140527a20, item.cpp:1278): the slot an item is put on at: its own for a dual-wield
    /// weapon that has one, else its model's first group.</summary>
    static int EquipSlotOf(Item item, ItemModelTable models) =>
        item.Record is { Slot: not 0 } r && WornEquipment.IsDualWieldWeapon(item.Data)
            ? (int)r.Slot : models.Get(item.Data.ItemPreset)?.FirstSlotType ?? 0;
}
