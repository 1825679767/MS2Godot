using System;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2Godot.Ui;

/// <summary>
/// UIItemBillBoardDialog (0x4f4f, <see cref="ItemBillboardDialogController"/>): the install form the item function InstallBillBoard opens
/// (@0x140d20690) and the card of an installed billboard the server's PlayerHost mode 6 opens. Its ctor registers the packet handler for the
/// life of the object, so <see cref="WatchItemBillboard"/> subscribes once while the HUD lives. Live only.
/// <see cref="BuildBillboardInstallEnv"/> gives CanInstallBillboard the field's cube cells, interact objects, portals, friendly npcs and
/// restricted entities; the server answers a refused place with the mode 7 failure notice. STILL-OPEN: the spammer level gate and the
/// shutdown event (FUN_1409313b0, FUN_1407d1d00) are not decoded and stay passing.
/// </summary>
public partial class HudScene
{
    ItemBillboardDialogController itemBillboard;     // from open until the close
    MovieDialog itemBillboardMovie;                  // the movie, from open until the unload
    bool itemBillboardWatched;
    Action unwatchItemBillboard;

    bool ItemBillboardOpen => itemBillboard != null && !itemBillboard.IsClosed;

    void WatchItemBillboard()
    {
        if (itemBillboardWatched || Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        itemBillboardWatched = true;
        Action<ItemBillboardMessage> got = OnItemBillboardPacket;
        live.ItemBillboardReceived += got;
        if (live.InteractObjects != null)
            live.InteractObjects.OpenBillboardOwner = () => ItemBillboardOpen ? itemBillboard.ActiveBillboardOwner : 0;
        unwatchItemBillboard = () =>
        {
            live.ItemBillboardReceived -= got;
            if (live.InteractObjects != null) live.InteractObjects.OpenBillboardOwner = null;
            itemBillboardWatched = false;
        };
    }

    ItemBillboardDialogController MakeItemBillboard(Ms2Godot.Net.LiveSession live)
    {
        var tables = hudModel.Tables;
        var c = new ItemBillboardDialogController
        {
            Tables = tables,
            Send = live.SendItemBillboard,
            Banner = SystemNoticeText,
            Notice = SystemNoticeText,
            // CBanTextChecker::CheckBillboardTitle and CheckBillboardDescription (uiitembillboarddialog.cpp:547-552)
            CheckTitle = t => MarketChecker().CheckBillboardTitle(t, out var msg) == 0 ? null : msg ?? "",
            CheckDescription = t => MarketChecker().CheckBillboardDescription(t, out var msg) == 0 ? null : msg ?? "",
            GmLevel = () => ChatLog?.GmLevel() ?? 0,
            FindItem = BagItem,                                 // g_143ab2a90.FindItemByUid
            RequestUse = (item, arg) => inventory?.FunctionUse(item, arg) ?? false,    // FUN_140a63880
            ProfilePath = (id, name) => Ms2Godot.Net.ProfileImageService.Images.Path(id, name, true),
            LocalTime = t => Ms2.Net.MsTime.LocalTm(t),
            // FUN_1418fd6c0 (uicommon.cpp:487): MyPC::SendRequestMoveFieldMode2(0, 0, 0, id, L"")
            OpenHome = id => { if (hudModel.HasLocalPlayer) live.PortalAction.SendMode2(0, 0, 0, id, ""); },
            CanInstall = () => ItemBillboardDialogController.CanInstallBillboard(BuildBillboardInstallEnv(live), tables, SystemNoticeText),
        };
        c.Unloaded += () => { itemBillboardMovie?.Host.Unload(); itemBillboardMovie?.QueueFree(); itemBillboardMovie = null; };
        return c;
    }

    /// <summary>Builds the field snapshot for UIItemBillBoardDialog::CanInstallBillboard (@0x140c323f0, uiitembillboarddialog.cpp:367-513).</summary>
    BillboardInstallEnv BuildBillboardInstallEnv(Ms2Godot.Net.LiveSession live)
    {
        var p = OwnPlayer();
        var ms2Pos = p != null ? Ms2Godot.World.FieldPortals.ToMs2(p.GlobalPosition) : default;
        var cells = p?.Cubes?.Cells;
        int fieldId = live.FieldId ?? 0;
        var interactPositions = new System.Collections.Generic.List<System.Numerics.Vector3>();
        if (live.InteractObjects != null)
            foreach (var o in live.InteractObjects.All)
                interactPositions.Add(new System.Numerics.Vector3((float)o.Position.X, (float)o.Position.Y, (float)o.Position.Z));
        var npcPositions = new System.Collections.Generic.List<System.Numerics.Vector3>();
        foreach (var npc in live.LiveNpcs)
        {
            if (npc.Row?.Friendly != 2 || npc.Root == null || !GodotObject.IsInstanceValid(npc.Root)) continue;
            if (live.NpcDead(npc.ObjectId)) continue;
            var np = Ms2Godot.World.FieldPortals.ToMs2(npc.Root.GlobalPosition);
            npcPositions.Add(new System.Numerics.Vector3((float)np.X, (float)np.Y, (float)np.Z));
        }
        // DAT_143ab2944: RefreshSelection's highest level over the character list (the session's list is what the dialog's m_1a8
        // held at its last list, add or delete); DAT_143ab2964 / 2970: OnGvg kind 34's minimums
        int highest = Ms2.Ui.CharacterListController.HighestLevel(System.Linq.Enumerable.Select(
            Ms2Godot.Flow.Session.Characters ?? new(), c => (int)(c.User?.Level ?? 0)));
        var me = live.Me?.User;
        return new BillboardInstallEnv
        {
            HasLocalPlayer = hudModel.HasLocalPlayer && p != null,
            HasFieldData = fieldId != 0,
            SpammerBlockError = BillboardInstallEnv.SpammerBlock(highest, me?.Level ?? 0, me?.PrestigeLevel ?? 0, live.SpammerMinLevel, live.SpammerMinAdventureLevel),
            MinSpammerLevel = live.SpammerMinLevel,
            MinSpammerAdventureLevel = live.SpammerMinAdventureLevel,
            // FUN_140930b10() || !FUN_140930b70() || massiveEventField == 1 (uiitembillboarddialog.cpp:385-386)
            FieldDisallowsBillboard = live.CurrentFieldType != 0 || live.CurrentInstanceType != 0 || live.CurrentFieldIsMassiveEvent,
            PlayerStateId = p?.ClientStateId ?? 0,
            BillboardShutdown = BillboardInstallEnv.ShutdownFrom(live.EventStates),
            SubSceneId = MovieLayerHost.Layers.CurrentSubScene,
            PlayerPos = new System.Numerics.Vector3((float)ms2Pos.X, (float)ms2Pos.Y, (float)ms2Pos.Z),
            InteractPositions = interactPositions,
            HasPortalAt = pt => live.Portals != null && System.Linq.Enumerable.Any(live.Portals.At(new Ms2.Formats.Model.Vec3(pt.X, pt.Y, pt.Z))),
            FriendlyNpcPositions = npcPositions,
            RestrictedEntityPositions = BillboardInstallEnv.RestrictedPositionsOf(
                (GetTree().GetFirstNodeInGroup(Ms2Godot.World.FieldContents.Group) as Ms2Godot.World.FieldContents)?.Map?.Entities),
            CubeAtCell = BillboardInstallEnv.CubeLookup(cells),
        };
    }

    void LoadItemBillboard(ItemBillboardDialogController c)
    {
        if (itemBillboardMovie != null) { itemBillboardMovie.Host.Unload(); itemBillboardMovie.QueueFree(); itemBillboardMovie = null; }
        itemBillboard = c;
        itemBillboardMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        GD.Print($"item billboard: install={c.Installing} load={itemBillboardMovie.Loaded}");
        uiRoot.AddChild(itemBillboardMovie);
    }

    /// <summary>InstallBillBoard (@0x140d20690): the dialog's CanInstallBillboard, then the install form of the item.</summary>
    void OpenItemBillboardInstall(Item item)
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) { GD.Print("item billboard: needs the live session"); return; }
        var c = ItemBillboardOpen ? itemBillboard : MakeItemBillboard(live);
        if (!c.CanInstall()) return;
        if (!c.OpenInstall(item.Uid)) return;
        LoadItemBillboard(c);
    }

    /// <summary>OnBillboardPacket (@0x140c32020).</summary>
    void OnItemBillboardPacket(ItemBillboardMessage m)
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        var c = ItemBillboardOpen ? itemBillboard : MakeItemBillboard(live);
        if (c.OnPacket(m)) LoadItemBillboard(c);
    }

    // the live run's steps
    internal bool ItemBillboardIsOpen => ItemBillboardOpen;
    internal string ItemBillboardState => itemBillboard == null ? "none" : $"loaded={itemBillboardMovie?.Loaded} install={itemBillboard.Installing} title={itemBillboard.Info.Title} closed={itemBillboard.IsClosed}";
    internal void ItemBillboardCloseScripted() { if (ItemBillboardOpen) itemBillboard.Close(); }
}
