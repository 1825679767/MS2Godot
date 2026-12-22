using Godot;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2Godot.Net;

/// <summary>The closet's packets (UIClosetDialog::OnPacket, uiclosetdialog.cpp) and the skin items of CSceneStateGame::OnItemSkinPutOn / OnItemSkinPutOff.</summary>
public partial class LiveSession
{
    /// <summary>RecvOp::Wardrobe type 5: a closet tab came and is in <see cref="ClosetTabs"/> (the open closet shows it): its index.</summary>
    public event Action<int> ClosetTabReceived;
    /// <summary>The item event hub's put on / off for a skin item of the own PC (the open closet marks its slot): the item's uid.</summary>
    public event Action<long> OwnSkinChanged;

    /// <summary>The closet's tabs for the game session: the server's, with the edits made in the window.</summary>
    public readonly Ms2.Ui.Hud.ClosetTabStore ClosetTabs = new();
    /// <summary>The skin items each PC wears (CSceneStateGame::OnItemSkinPutOn stores them on the PC's container), by object id then uid.</summary>
    public readonly Dictionary<int, Dictionary<long, EquipItem>> SkinItems = new();
    public int WardrobeSent;

    void OnWardrobe(WardrobeMessage m)
    {
        if (m.Tab != null && ClosetTabs.Receive(m.Tab)) ClosetTabReceived?.Invoke(m.Tab.Index);
        if (LiveCheck) GD.Print($"live: wardrobe type {m.Type}{(m.Tab != null ? $" tab {m.Tab.Index} layer {m.Tab.Layer} \"{m.Tab.Name}\" {m.Tab.Slots.Count} slots" : "")}");
    }

    void OnSkinPutOn(ItemSkinPutOn o)
    {
        if (!SkinItems.TryGetValue(o.ObjectId, out var worn)) SkinItems[o.ObjectId] = worn = new();
        worn[o.Item.Uid] = o.Item;
        if (o.ObjectId == selfObject) OwnSkinChanged?.Invoke(o.Item.Uid);
        if (LiveCheck) GD.Print($"live: skin put on {o.Item.Id} uid {o.Item.Uid} slot {o.Item.Slot} by {o.ObjectId}");
    }

    void OnSkinPutOff(ItemSkinPutOff o)
    {
        if (SkinItems.TryGetValue(o.ObjectId, out var worn)) worn.Remove(o.ItemUid);
        if (o.ObjectId == selfObject) OwnSkinChanged?.Invoke(o.ItemUid);
        if (LiveCheck) GD.Print($"live: skin put off uid {o.ItemUid} by {o.ObjectId}");
    }

    /// <summary>SendOp::Wardrobe (the closet's Save, Apply, Clear, SetKey and Rename).</summary>
    public void SendWardrobe(IOutPacket packet)
    {
        WardrobeSent++;
        if (LiveCheck) GD.Print($"live: wardrobe sent {packet}");
        Send(packet);
    }
}
